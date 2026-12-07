/**
 * Smart PDF Menu Import: turns text lines read from a menu page (PDF text layer or offline OCR) into menu items.
 * Pure functions, no browser APIs, so they are unit-tested. Nothing is invented: every name, price and size label
 * comes from the page text. When the reading is unsure, the item is flagged for manual review instead of guessed.
 */

export interface Box { x: number; y: number; w: number; h: number }
export interface TextLine { text: string; box: Box; conf: number; page: number }

export interface MenuSize { name: string; nameAr: string; price: string }
export interface MenuItem {
  id: string;
  page: number;
  box: Box;
  name: string;          // English / Latin name read from the page
  nameAr: string;        // Arabic name read from the page
  price: string;         // single price (empty when the item has sizes)
  sizes: MenuSize[];
  category: string;
  description: string;
  conf: number;          // lowest OCR confidence of the lines used (100 for a real PDF text layer)
  issues: string[];      // machine-readable reasons for manual review
  source: string;        // the original text lines, shown to the user for checking
}

const ARABIC = /[؀-ۿݐ-ݿࢠ-ࣿﭐ-﷿ﹰ-﻿]/;
const LATIN = /[A-Za-z]/;

/** Arabic-Indic and Persian digits to 0-9; Arabic decimal/thousands separators to '.' / ''. */
export function latinDigits(s: string): string {
  return s
    .replace(/[٠-٩]/g, (c) => String(c.charCodeAt(0) - 0x0660))
    .replace(/[۰-۹]/g, (c) => String(c.charCodeAt(0) - 0x06F0))
    .replace(/٫/g, '.').replace(/٬/g, '');
}

const CURRENCY = String.raw`(?:SAR|SR|S\.R\.?|QR|AED|KWD|BHD|OMR|USD|\$|﷼|ر\.?\s?س\.?|ريال|رس|ر\.ق|درهم)`;
// A price: 1-4 digits, optional 1-2 decimals; optionally with a currency before/after. Not part of a longer number/word.
const PRICE_RE = new RegExp(String.raw`(?<![\w.,/])(?:${CURRENCY}\s*)?(\d{1,4}(?:[.,]\d{1,2})?)(?:\s*${CURRENCY})?(?![\w.,/%])`, 'giu');
const LEADERS = /[.·…_\-–—=]{3,}/g;

export interface PriceHit { value: string; index: number; length: number }

/** Finds price-like numbers. Numbers glued to letters (e.g. "7UP", "330ml") or followed by "%" are not prices. */
export function findPrices(text: string): PriceHit[] {
  const t = latinDigits(text);
  const hits: PriceHit[] = [];
  for (const m of t.matchAll(PRICE_RE)) {
    const raw = m[1];
    const after = t.slice((m.index ?? 0) + m[0].length);
    if (/^\s*(ml|l|g|kg|gm|pcs|pc|cm|inch|"|مل|لتر|جرام|غرام|كجم|حبة|قطع|قطعة|pieces?)\b/iu.test(after)) continue;
    hits.push({ value: normalizePrice(raw), index: m.index ?? 0, length: m[0].length });
  }
  return hits;
}

/** "12,50" → "12.50"; "12" → "12". Returns '' for anything that is not a plain amount. */
export function normalizePrice(raw: string): string {
  const s = latinDigits(raw).trim().replace(',', '.');
  return /^\d{1,4}(\.\d{1,2})?$/.test(s) ? s.replace(/^0+(?=\d)/, '') : '';
}

/** Splits text into its Arabic part and its Latin part (a bilingual line like "Tea شاي"). */
export function splitScripts(text: string): { en: string; ar: string } {
  const words = text.split(/\s+/).filter(Boolean);
  const en: string[] = [], ar: string[] = [];
  for (const w of words) {
    if (ARABIC.test(w)) ar.push(w);
    else if (LATIN.test(w) || /\d/.test(w)) en.push(w);
    else if (ar.length && !en.length) ar.push(w); else en.push(w);
  }
  const clean = (s: string) => s.replace(LEADERS, ' ').replace(/^[\s\-–—:|•*.,]+|[\s\-–—:|•*.,]+$/g, '').replace(/\s{2,}/g, ' ').trim();
  return { en: clean(en.join(' ')), ar: clean(ar.join(' ')) };
}

/** Known size words (English / Arabic). Used to recognise size labels and size header rows. */
const SIZE_WORDS: [RegExp, string, string][] = [
  [/^(small|sm|s|صغير|صغيرة|صغ)$/iu, 'Small', 'صغير'],
  [/^(medium|med|m|regular|reg|وسط|متوسط|عادي)$/iu, 'Medium', 'وسط'],
  [/^(large|lg|l|big|كبير|كبيرة|كب)$/iu, 'Large', 'كبير'],
  [/^(x-?large|xl|extra\s*large|جامبو|عائلي|jumbo|family)$/iu, '', ''],
  [/^(single|سنجل|سينجل|فردي)$/iu, '', ''],
  [/^(double|دبل|مزدوج)$/iu, '', ''],
  [/^(half|نص|نصف)$/iu, '', ''],
  [/^(full|كامل)$/iu, '', ''],
  [/^(cup|كوب|glass|كاس|كأس)$/iu, '', ''],
  [/^(meal|combo|وجبة|كومبو)$/iu, '', ''],
  [/^(sandwich|ساندويتش|سندويش|ساندوتش)$/iu, '', ''],
];
export const isSizeWord = (w: string) => SIZE_WORDS.some(([re]) => re.test(w.trim()));

/** A header row naming price columns, e.g. "Small  Medium  Large" or "صغير وسط كبير". Returns the labels in order. */
export function sizeHeader(text: string): string[] | null {
  if (findPrices(text).length) return null;
  const parts = text.split(/\s{2,}|\s*[|/]\s*|\t/).map((p) => p.trim()).filter(Boolean);
  const words = parts.length >= 2 ? parts : text.split(/\s+/).filter(Boolean);
  if (words.length < 2 || words.length > 4) return null;
  return words.every(isSizeWord) ? words : null;
}

export interface ParseOptions { idPrefix?: string }

/**
 * Builds menu items from the lines of one page. Lines must be in reading order (top to bottom, column by column).
 * Rules (all conservative):
 *  - A line with a price is an item; the text without the price is its name. Several prices = sizes.
 *  - A size label next to a price ("Small 8  Large 12") names that size; otherwise the column header row does;
 *    otherwise the size is left unnamed and flagged for review (never invented).
 *  - A short line without a price that is taller than normal text, or ends with ":", is a category heading.
 *  - A line without a price right after an item: the other-language name if the item lacks one, else its description.
 *  - A name line followed by a price-only line forms one item.
 */
export function parseMenuLines(lines: TextLine[], opts: ParseOptions = {}): MenuItem[] {
  const items: MenuItem[] = [];
  const heights = lines.map((l) => l.box.h).sort((a, b) => a - b);
  const medianH = heights.length ? heights[Math.floor(heights.length / 2)] : 0;
  let category = '';
  let header: string[] | null = null;
  let pendingName: TextLine | null = null;
  let last: MenuItem | null = null;
  let n = 0;

  const newItem = (l: TextLine, nameText: string, prices: PriceHit[], extraSource?: TextLine): MenuItem => {
    const text = latinDigits(l.text);
    const issues: string[] = [];
    let sizes: MenuSize[] = [];
    let price = '';
    let nameSrc = nameText;
    if (prices.length === 1) price = prices[0].value;
    else if (prices.length > 1) {
      // Size label directly before each price, e.g. "Small 8 Large 12" / "صغير ٨ كبير ١٢".
      const labelled: MenuSize[] = [];
      let allLabelled = true;
      prices.forEach((p, i) => {
        const before = text.slice(i === 0 ? 0 : prices[i - 1].index + prices[i - 1].length, p.index).trim();
        const lastWord = before.split(/\s+/).pop() ?? '';
        if (isSizeWord(lastWord)) labelled.push(sizeLabel(lastWord, p.value));
        else { allLabelled = false; labelled.push({ name: '', nameAr: '', price: p.value }); }
      });
      if (allLabelled) {
        sizes = labelled;
        nameSrc = text.slice(0, prices[0].index).replace(new RegExp(String.raw`\s*\S+\s*$`), '');
      } else if (header && header.length === prices.length) {
        sizes = prices.map((p, i) => sizeLabel(header![i], p.value));
      } else {
        sizes = prices.map((p) => ({ name: '', nameAr: '', price: p.value }));
        issues.push('sizeNames');
      }
    }
    const { en, ar } = splitScripts(nameSrc);
    if (!en && !ar) issues.push('name');
    if (!price && !sizes.length) issues.push('price');
    const all = [price, ...sizes.map((s) => s.price)].filter(Boolean).map(Number);
    if (all.some((v) => v <= 0 || v > 2000)) issues.push('priceRange');
    const conf = Math.min(l.conf, extraSource?.conf ?? 100);
    if (conf < 70) issues.push('lowConfidence');
    const box = extraSource ? union(extraSource.box, l.box) : l.box;
    return {
      id: (opts.idPrefix ?? 'm') + '-' + l.page + '-' + n++, page: l.page, box, name: en, nameAr: ar, price, sizes, category, description: '',
      conf, issues, source: (extraSource ? extraSource.text + '\n' : '') + l.text,
    };
  };

  for (const l of lines) {
    const raw = l.text.replace(/\s+/g, ' ').trim();
    if (!raw) continue;
    const text = latinDigits(raw);
    const prices = findPrices(text);
    const h = sizeHeader(text);
    if (h) { header = h; pendingName = null; continue; }

    if (prices.length) {
      const nameText = stripPrices(text, prices);
      const hasName = /[\p{L}]{2,}/u.test(nameText);
      if (!hasName && pendingName) {
        // Name on one line, price on the next.
        const it = newItem({ ...l, text: pendingName.text + ' ' + text }, pendingName.text, prices.map((p) => ({ ...p, index: p.index + pendingName!.text.length + 1 })), pendingName);
        items.push(it); last = it; pendingName = null; continue;
      }
      if (!hasName && last && last.page === l.page && !last.price && !last.sizes.length) {
        // A lone price that belongs to the previous name-only item.
        if (prices.length === 1) last.price = prices[0].value; else last.sizes = prices.map((p, i) => sizeLabel(header?.[i] ?? '', p.value));
        last.issues = last.issues.filter((x) => x !== 'price');
        if (last.sizes.length && last.sizes.some((s) => !s.name)) last.issues.push('sizeNames');
        last.source += '\n' + l.text; last.box = union(last.box, l.box); continue;
      }
      pendingName && flushPending();
      const it = newItem(l, nameText, prices);
      items.push(it); last = it; continue;
    }

    // No price on this line.
    const words = text.split(/\s+/).length;
    const isHeading = (text.endsWith(':') || (medianH > 0 && l.box.h >= medianH * 1.35)) && words <= 5;
    if (isHeading) {
      pendingName && flushPending();
      category = splitScripts(text.replace(/:$/, '')).en || splitScripts(text.replace(/:$/, '')).ar;
      // Bilingual heading: keep both, e.g. "Sandwiches / سندويتشات" → "Sandwiches".
      header = null; last = null; continue;
    }
    const { en, ar } = splitScripts(text);
    if (last && last.page === l.page && near(last.box, l.box, medianH)) {
      if (!last.nameAr && ar && !en && words <= 6) { last.nameAr = ar; last.source += '\n' + l.text; last.box = union(last.box, l.box); continue; }
      if (!last.name && en && !ar && words <= 6) { last.name = en; last.issues = last.issues.filter((x) => x !== 'name'); last.source += '\n' + l.text; last.box = union(last.box, l.box); continue; }
      if (words >= 3 || /[,،]/.test(text)) {
        last.description = (last.description ? last.description + ' ' : '') + text; last.source += '\n' + l.text; last.box = union(last.box, l.box); continue;
      }
    }
    if (words <= 6) { pendingName && flushPending(); pendingName = l; continue; }
  }
  pendingName && flushPending();
  return items;

  function flushPending() {
    // A name with no price anywhere near it: keep it, flagged, so the user decides (it may be a category or a sold-out item).
    const p = pendingName!; pendingName = null;
    const it = newItem(p, p.text, []);
    items.push(it); last = it;
  }
}

function sizeLabel(word: string, price: string): MenuSize {
  const w = word.trim();
  const hit = SIZE_WORDS.find(([re]) => re.test(w));
  if (ARABIC.test(w)) return { name: hit?.[1] ?? '', nameAr: w, price };
  return { name: w ? w[0].toUpperCase() + w.slice(1) : '', nameAr: hit?.[2] ?? '', price };
}

function stripPrices(text: string, prices: PriceHit[]): string {
  let out = '';
  let pos = 0;
  for (const p of prices) { out += text.slice(pos, p.index) + ' '; pos = p.index + p.length; }
  return (out + text.slice(pos)).replace(LEADERS, ' ');
}

export function union(a: Box, b: Box): Box {
  const x = Math.min(a.x, b.x), y = Math.min(a.y, b.y);
  return { x, y, w: Math.max(a.x + a.w, b.x + b.w) - x, h: Math.max(a.y + a.h, b.y + b.h) - y };
}

function near(a: Box, b: Box, medianH: number): boolean {
  const gap = b.y - (a.y + a.h);
  const overlapX = Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x);
  return gap < Math.max(medianH * 1.6, 4) && gap > -medianH && overlapX > -medianH * 2;
}

/**
 * Assigns photos to items on the same page: each photo goes to the nearest item (centre distance, items below or beside
 * the photo preferred), each item gets at most one photo, each photo at most one item. Unmatched photos stay available
 * for manual matching.
 */
export function matchPhotos<P extends { id: string; page: number; box: Box }>(items: MenuItem[], photos: P[]): Map<string, string> {
  const pairs: { item: string; photo: string; d: number }[] = [];
  for (const ph of photos) {
    const pc = centre(ph.box);
    for (const it of items) {
      if (it.page !== ph.page) continue;
      const ic = centre(it.box);
      const dx = (ic.x - pc.x) / Math.max(ph.box.w, 1), dy = (ic.y - pc.y) / Math.max(ph.box.h, 1);
      // Text just below the photo, or beside it, is the usual layout; text above is less likely.
      const d = Math.hypot(dx, dy < 0 ? dy * 1.6 : dy);
      if (d < 2.2) pairs.push({ item: it.id, photo: ph.id, d });
    }
  }
  pairs.sort((a, b) => a.d - b.d);
  const used = new Set<string>(), out = new Map<string, string>();
  for (const p of pairs) {
    if (out.has(p.item) || used.has(p.photo)) continue;
    out.set(p.item, p.photo); used.add(p.photo);
  }
  return out;
}

const centre = (b: Box) => ({ x: b.x + b.w / 2, y: b.y + b.h / 2 });

/** Groups text-layer fragments (PDF coordinates already converted to top-left origin) into lines. */
export interface Fragment { str: string; x: number; y: number; w: number; h: number }
export function groupFragments(frags: Fragment[], page: number, pageWidth: number): TextLine[] {
  const sorted = frags.filter((f) => f.str.trim()).sort((a, b) => a.y - b.y || a.x - b.x);
  const rows: Fragment[][] = [];
  for (const f of sorted) {
    const row = rows.find((r) => Math.abs(r[0].y + r[0].h / 2 - (f.y + f.h / 2)) < Math.max(r[0].h, f.h) * 0.5);
    if (row) row.push(f); else rows.push([f]);
  }
  const lines: TextLine[] = [];
  for (const r of rows) {
    r.sort((a, b) => a.x - b.x);
    // Split a visual row into separate lines at a wide gap, but only after a price (two menu columns side by side).
    let seg: Fragment[] = [];
    const flush = () => {
      if (!seg.length) return;
      const text = joinFragments(seg);
      const box = seg.map((f) => ({ x: f.x, y: f.y, w: f.w, h: f.h })).reduce(union);
      lines.push({ text, box, conf: 100, page });
      seg = [];
    };
    for (const f of r) {
      const prev = seg[seg.length - 1];
      // Split a visual row at a wide gap when a new name starts there: after a price ("Tea 2 | Coffee 5"), or when
      // both sides are in the same script (two Arabic names side by side). "Juice   8   12" (price columns) and
      // "Shawarma ..... شاورما 12" (one bilingual item) are not split.
      if (prev && f.x - (prev.x + prev.w) > pageWidth * 0.06 && /^\s*\p{L}/u.test(f.str)) {
        const left = joinFragments(seg);
        if (findPrices(left).length || scriptOf(left) === scriptOf(f.str)) flush();
      }
      seg.push(f);
    }
    flush();
  }
  // Reading order: left column first when the page has two clear columns.
  const mid = pageWidth / 2;
  const twoCols = lines.filter((l) => l.box.x + l.box.w < mid).length > 3 && lines.filter((l) => l.box.x > mid).length > 3
    && lines.filter((l) => l.box.x < mid && l.box.x + l.box.w > mid).length < lines.length * 0.25;
  return twoCols ? columnOrder(lines, mid) : lines;
}

/**
 * Reading order for two columns: left column, then right column, band by band. A line with nothing beside it in the
 * other column (a section heading, a full-width row) ends a band, so items under a later heading stay under it.
 */
export function columnOrder(lines: TextLine[], mid: number): TextLine[] {
  const col = (l: TextLine) => (l.box.x + l.box.w / 2 < mid ? 0 : 1);
  const overlapsY = (a: TextLine, b: TextLine) => a.box.y < b.box.y + b.box.h && b.box.y < a.box.y + a.box.h;
  const byY = [...lines].sort((a, b) => a.box.y - b.box.y || a.box.x - b.box.x);
  const alone = (l: TextLine) => !byY.some((o) => o !== l && col(o) !== col(l) && overlapsY(o, l));
  const out: TextLine[] = [];
  let band: TextLine[] = [];
  const flush = () => { out.push(...band.sort((a, b) => col(a) - col(b) || a.box.y - b.box.y)); band = []; };
  for (const l of byY) {
    if (alone(l) && (col(l) === 0 || !band.some((o) => col(o) === 1))) { flush(); out.push(l); } else band.push(l);
  }
  flush();
  return out;
}

const scriptOf = (s: string) => (ARABIC.test(s) && !LATIN.test(s) ? 'ar' : LATIN.test(s) ? 'en' : 'other');

/**
 * Arabic text from some PDFs (e.g. made by browsers) is stored as presentation forms in visual (left-to-right) order.
 * Detects that from the letter forms (a word that starts with a final form or ends with an initial form is reversed),
 * puts Arabic runs back in reading order, and converts presentation forms to normal letters (NFKC).
 */
export function fixArabicText(s: string): string {
  if (!/[\uFB50-\uFDFF\uFE70-\uFEFF]/.test(s)) return s;
  let visual = 0, logical = 0;
  for (const w of s.split(/\s+/)) {
    if (w.length < 2) continue;
    const a = formOf(w[0]), b = formOf(w[w.length - 1]);
    if (a === 'final' || a === 'medial' || b === 'initial' || b === 'medial') visual++;
    if (a === 'initial' || b === 'final') logical++;
  }
  let out = s;
  if (visual > logical) {
    out = s.replace(/[\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFF][\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFF\s]*[\u0600-\u06FF\uFB50-\uFDFF\uFE70-\uFEFF]|[\uFB50-\uFDFF\uFE70-\uFEFF]/g,
      (run) => Array.from(run).reverse().join(''));
  }
  return out.normalize('NFKC');
}

// Arabic presentation forms B: letters with 2 forms (isolated, final) and 4 forms (isolated, final, initial, medial).
const TWO_FORMS = [0xFE81, 0xFE83, 0xFE85, 0xFE87, 0xFE8D, 0xFE93, 0xFEA9, 0xFEAB, 0xFEAD, 0xFEAF, 0xFEED, 0xFEEF];
const FOUR_FORMS = [0xFE89, 0xFE8F, 0xFE95, 0xFE99, 0xFE9D, 0xFEA1, 0xFEA5, 0xFEB1, 0xFEB5, 0xFEB9, 0xFEBD, 0xFEC1, 0xFEC5, 0xFEC9,
  0xFECD, 0xFED1, 0xFED5, 0xFED9, 0xFEDD, 0xFEE1, 0xFEE5, 0xFEE9, 0xFEF1];
function formOf(ch: string): 'isolated' | 'final' | 'initial' | 'medial' | null {
  const c = ch.codePointAt(0)!;
  for (const b of FOUR_FORMS) if (c >= b && c < b + 4) return (['isolated', 'final', 'initial', 'medial'] as const)[c - b];
  for (const b of TWO_FORMS) if (c >= b && c < b + 2) return c === b ? 'isolated' : 'final';
  if (c >= 0xFEF5 && c <= 0xFEFC) return (c - 0xFEF5) % 2 === 0 ? 'isolated' : 'final'; // lam-alef ligatures
  return null;
}

function joinFragments(input: Fragment[]): string {
  // Positions are visual: consecutive right-to-left (Arabic) fragments are read from right to left.
  const seg: Fragment[] = [];
  for (let i = 0; i < input.length;) {
    if (scriptOf(input[i].str) !== 'ar') { seg.push(input[i++]); continue; }
    let j = i; while (j < input.length && scriptOf(input[j].str) === 'ar') j++;
    const run = input.slice(i, j);
    let text = '';
    for (let k = run.length - 1; k >= 0; k--) {
      const gap = k < run.length - 1 ? run[k + 1].x - (run[k].x + run[k].w) : 0;
      text += (k < run.length - 1 && gap > Math.min(run[k].h, run[k + 1].h) * 0.15 ? ' ' : '') + run[k].str;
    }
    const b = run.map((f) => ({ x: f.x, y: f.y, w: f.w, h: f.h })).reduce(union);
    seg.push({ str: text, ...b });
    i = j;
  }
  let out = '';
  seg.forEach((f, i) => {
    if (i > 0) { const p = seg[i - 1]; out += f.x - (p.x + p.w) > Math.min(p.h, f.h) * 0.15 ? ' ' : ''; }
    out += f.str;
  });
  return out.replace(/\s+/g, ' ').trim();
}

/** Serialises sizes for the import column "sizes": "Small/صغير=8|Large/كبير=12" (separators removed from labels). */
export function sizesColumn(sizes: MenuSize[]): string {
  const safe = (s: string) => s.replace(/[|=/]/g, ' ').replace(/\s+/g, ' ').trim();
  return sizes.map((s, i) => {
    const name = safe(s.name) || safe(s.nameAr) || 'Size ' + (i + 1);
    const ar = safe(s.nameAr);
    return name + (ar && ar !== name ? '/' + ar : '') + '=' + s.price;
  }).join('|');
}
