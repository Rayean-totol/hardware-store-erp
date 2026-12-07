/**
 * Browser side of the Smart PDF Menu Import. Everything runs on this device, offline:
 *  - pdf.js reads the PDF text layer, renders pages and locates the photographs embedded in the PDF;
 *  - tesseract.js (WebAssembly) performs OCR in Arabic + English for scanned pages and menu photos;
 *  - photo regions on scanned pages are found with a simple image analysis (no internet, no AI service).
 * The engines and language files are served by this application (/pdfjs, /ocr); nothing is downloaded from the internet.
 */
import { fixArabicText, groupFragments, type Box, type Fragment, type TextLine } from './menuParse';

export interface PageScan {
  page: number;
  canvas: HTMLCanvasElement;   // rendered page (or the uploaded image)
  lines: TextLine[];
  photos: Box[];               // canvas pixel coordinates
  scanned: boolean;            // true when OCR was used
  ocrConf: number | null;      // average OCR confidence
}

type Pdfjs = typeof import('pdfjs-dist');
let pdfjsP: Promise<Pdfjs> | null = null;
async function pdfjs(): Promise<Pdfjs> {
  pdfjsP ??= import('pdfjs-dist').then((m) => { m.GlobalWorkerOptions.workerSrc = '/pdfjs/pdf.worker.min.mjs'; return m; });
  return pdfjsP;
}

export async function openPdf(data: ArrayBuffer) {
  const lib = await pdfjs();
  return lib.getDocument({
    data: new Uint8Array(data), cMapUrl: '/pdfjs/cmaps/', cMapPacked: true, standardFontDataUrl: '/pdfjs/standard_fonts/',
    wasmUrl: '/pdfjs/wasm/', iccUrl: '/pdfjs/iccs/',
  }).promise;
}

const RENDER_SCALE = 2; // ~144 dpi: sharp enough for OCR and product photos

/** Reads one PDF page: text layer when present, OCR otherwise; photographs from the PDF's own images. */
export async function scanPdfPage(doc: Awaited<ReturnType<typeof openPdf>>, n: number, ocr: OcrEngine, onStatus: (s: string) => void): Promise<PageScan> {
  const lib = await pdfjs();
  const page = await doc.getPage(n);
  const vp = page.getViewport({ scale: RENDER_SCALE });
  const canvas = document.createElement('canvas');
  canvas.width = Math.ceil(vp.width); canvas.height = Math.ceil(vp.height);
  const ctx = canvas.getContext('2d', { willReadFrequently: true })!;
  ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, canvas.width, canvas.height);
  await page.render({ canvas, canvasContext: ctx, viewport: vp } as any).promise;

  // 1) Text layer
  const tc = await page.getTextContent();
  const frags: Fragment[] = [];
  for (const it of tc.items as any[]) {
    if (!it.str) continue;
    const [a, b, , , e, f] = lib.Util.transform(vp.transform, it.transform);
    const h = Math.hypot(a, b) || it.height * RENDER_SCALE;
    frags.push({ str: fixArabicText(it.str), x: e, y: f - h, w: it.width * RENDER_SCALE, h });
  }
  const textChars = frags.reduce((s, f) => s + f.str.trim().length, 0);

  // 2) Photographs embedded in the PDF (positions from the drawing commands, pixels from the rendered page)
  const ops = await page.getOperatorList();
  const boxes = embeddedImageBoxes(lib, ops, vp.transform, canvas.width, canvas.height);

  if (textChars >= 20) {
    return { page: n, canvas, lines: groupFragments(frags, n, canvas.width), photos: boxes, scanned: false, ocrConf: null };
  }
  // 3) Scanned page: OCR + photo detection. A full-page scan image is the page itself, not a product photo.
  onStatus('ocr');
  const r = await ocr.read(canvas, n);
  const photos = boxes.filter((b) => b.w * b.h < canvas.width * canvas.height * 0.6);
  const found = photos.length ? photos : detectPhotos(canvas, r.lines.map((l) => l.box));
  return { page: n, canvas, lines: r.lines, photos: found, scanned: true, ocrConf: r.conf };
}

/** Reads an uploaded menu image (JPG/PNG/WebP) with OCR and photo detection. */
export async function scanImage(file: Blob, page: number, ocr: OcrEngine, onStatus: (s: string) => void): Promise<PageScan> {
  const bmp = await createImageBitmap(file);
  const scale = Math.min(1, 3000 / Math.max(bmp.width, bmp.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(bmp.width * scale); canvas.height = Math.round(bmp.height * scale);
  const ctx = canvas.getContext('2d', { willReadFrequently: true })!;
  ctx.fillStyle = '#fff'; ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.drawImage(bmp, 0, 0, canvas.width, canvas.height);
  bmp.close();
  onStatus('ocr');
  const r = await ocr.read(canvas, page);
  return { page, canvas, lines: r.lines, photos: detectPhotos(canvas, r.lines.map((l) => l.box)), scanned: true, ocrConf: r.conf };
}

type M = [number, number, number, number, number, number];
const mul = (m: M, n: M): M => [m[0] * n[0] + m[2] * n[1], m[1] * n[0] + m[3] * n[1], m[0] * n[2] + m[2] * n[3], m[1] * n[2] + m[3] * n[3], m[0] * n[4] + m[2] * n[5] + m[4], m[1] * n[4] + m[3] * n[5] + m[5]];

/** Follows the page's transformation matrix through the operator list and returns where each image is drawn. */
export function embeddedImageBoxes(lib: Pick<Pdfjs, 'OPS'>, ops: { fnArray: number[]; argsArray: any[] }, viewport: number[], cw: number, ch: number): Box[] {
  const O = lib.OPS;
  let ctm: M = [1, 0, 0, 1, 0, 0];
  const stack: M[] = [];
  const out: Box[] = [];
  for (let i = 0; i < ops.fnArray.length; i++) {
    const fn = ops.fnArray[i], args = ops.argsArray[i];
    if (fn === O.save) stack.push(ctm);
    else if (fn === O.restore) ctm = stack.pop() ?? ctm;
    else if (fn === O.transform) ctm = mul(ctm, args as M);
    else if (fn === O.paintFormXObjectBegin) { stack.push(ctm); if (Array.isArray(args?.[0]) && args[0].length === 6) ctm = mul(ctm, args[0] as M); }
    else if (fn === O.paintFormXObjectEnd) ctm = stack.pop() ?? ctm;
    else if (fn === O.paintImageXObject || fn === O.paintInlineImageXObject || fn === O.paintImageXObjectRepeat) {
      const m = mul(viewport as M, ctm);
      const pts = [[0, 0], [1, 0], [0, 1], [1, 1]].map(([x, y]) => [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]]);
      const xs = pts.map((p) => p[0]), ys = pts.map((p) => p[1]);
      const x = Math.max(0, Math.min(...xs)), y = Math.max(0, Math.min(...ys));
      const w = Math.min(cw, Math.max(...xs)) - x, h = Math.min(ch, Math.max(...ys)) - y;
      // Ignore icons, separators and logos smaller than ~4% of the page width; and full-page backgrounds.
      if (w < cw * 0.06 || h < cw * 0.04) continue;
      if (w * h > cw * ch * 0.85) continue;
      if (!out.some((b) => Math.abs(b.x - x) < 2 && Math.abs(b.y - y) < 2 && Math.abs(b.w - w) < 2)) out.push({ x, y, w, h });
    }
  }
  return out;
}

/**
 * Finds photograph regions in a scanned page: photos are areas of continuous tone and colour, text and plain background
 * are not. Works on a small copy of the page in a grid of cells, then joins neighbouring photo cells.
 * Regions covered by recognised text are excluded. It is a heuristic: the user can always crop manually.
 */
export function detectPhotos(canvas: HTMLCanvasElement, textBoxes: Box[]): Box[] {
  const W = Math.min(480, canvas.width), scale = W / canvas.width, H = Math.max(1, Math.round(canvas.height * scale));
  const c = document.createElement('canvas'); c.width = W; c.height = H;
  const x = c.getContext('2d', { willReadFrequently: true })!;
  x.drawImage(canvas, 0, 0, W, H);
  const px = x.getImageData(0, 0, W, H).data;
  return photoCells(px, W, H, textBoxes.map((b) => ({ x: b.x * scale, y: b.y * scale, w: b.w * scale, h: b.h * scale }))).map((b) => ({
    x: b.x / scale, y: b.y / scale, w: b.w / scale, h: b.h / scale,
  }));
}

/** Pure part of photo detection (RGBA pixels in, boxes in the same pixel space out); unit-tested. */
export function photoCells(px: Uint8ClampedArray, W: number, H: number, text: Box[]): Box[] {
  const C = 6, cols = Math.ceil(W / C), rows = Math.ceil(H / C);
  const on = new Uint8Array(cols * rows);
  for (let cy = 0; cy < rows; cy++) for (let cx = 0; cx < cols; cx++) {
    let n = 0, sum = 0, sum2 = 0, mid = 0, sat = 0;
    for (let y = cy * C; y < Math.min(H, cy * C + C); y++) for (let xx = cx * C; xx < Math.min(W, cx * C + C); xx++) {
      const i = (y * W + xx) * 4, r = px[i], g = px[i + 1], b = px[i + 2];
      const l = 0.299 * r + 0.587 * g + 0.114 * b;
      n++; sum += l; sum2 += l * l;
      if (l > 35 && l < 225) mid++;
      sat += Math.max(r, g, b) - Math.min(r, g, b);
    }
    const mean = sum / n, sd = Math.sqrt(Math.max(0, sum2 / n - mean * mean));
    // Continuous tone (many mid-tones) with some texture or colour; plain fills and black-on-white text fail this.
    on[cy * cols + cx] = mid / n > 0.6 && (sd > 10 || sat / n > 40) ? 1 : 0;
  }
  // Text cells are never photo cells.
  for (const b of text) {
    for (let cy = Math.floor(b.y / C); cy <= Math.floor((b.y + b.h) / C); cy++) for (let cx = Math.floor(b.x / C); cx <= Math.floor((b.x + b.w) / C); cx++) {
      if (cy >= 0 && cy < rows && cx >= 0 && cx < cols) on[cy * cols + cx] = 0;
    }
  }
  // Connected components (4-neighbour), with a 1-cell closing so small gaps inside a photo do not split it.
  const closed = on.slice();
  for (let cy = 1; cy < rows - 1; cy++) for (let cx = 1; cx < cols - 1; cx++) {
    const i = cy * cols + cx;
    if (!on[i] && ((on[i - 1] && on[i + 1]) || (on[i - cols] && on[i + cols]))) closed[i] = 1;
  }
  const seen = new Uint8Array(cols * rows);
  const boxes: Box[] = [];
  for (let i = 0; i < closed.length; i++) {
    if (!closed[i] || seen[i]) continue;
    let minX = cols, minY = rows, maxX = 0, maxY = 0, count = 0;
    const q = [i]; seen[i] = 1;
    while (q.length) {
      const j = q.pop()!, cx = j % cols, cy = (j - cx) / cols;
      count++; minX = Math.min(minX, cx); maxX = Math.max(maxX, cx); minY = Math.min(minY, cy); maxY = Math.max(maxY, cy);
      for (const k of [j - 1, j + 1, j - cols, j + cols]) {
        if (k < 0 || k >= closed.length || seen[k] || !closed[k]) continue;
        if ((k === j - 1 && cx === 0) || (k === j + 1 && cx === cols - 1)) continue;
        seen[k] = 1; q.push(k);
      }
    }
    const bw = (maxX - minX + 1) * C, bh = (maxY - minY + 1) * C;
    const fill = count / ((maxX - minX + 1) * (maxY - minY + 1));
    if (bw * bh < W * H * 0.012 || fill < 0.45) continue;
    if (bw / bh > 4 || bh / bw > 4) continue;
    if (bw * bh > W * H * 0.7) continue;
    boxes.push({ x: minX * C, y: minY * C, w: Math.min(W, bw), h: Math.min(H, bh) });
  }
  return boxes;
}

/** Offline OCR engine (Arabic + English). Created on first use; the language files are served by this application. */
export class OcrEngine {
  private worker: Promise<any> | null = null;
  constructor(private onProgress: (p: number) => void = () => {}) {}
  private get() {
    this.worker ??= import('tesseract.js').then(({ createWorker }) => createWorker(['ara', 'eng'], 1, {
      workerPath: '/ocr/worker.min.js', corePath: '/ocr/', langPath: '/ocr/lang', gzip: true, workerBlobURL: false,
      logger: (m: any) => { if (m.status === 'recognizing text') this.onProgress(m.progress); },
    }));
    return this.worker;
  }
  async read(canvas: HTMLCanvasElement, page: number): Promise<{ lines: TextLine[]; conf: number }> {
    const w = await this.get();
    const r = await w.recognize(canvas, {}, { blocks: true, text: true });
    // Words, not Tesseract's lines: Tesseract joins two menu columns into one line, the word boxes let the same rules as
    // for PDF text split the columns and keep the reading order.
    const words: (Fragment & { conf: number })[] = [];
    for (const b of r.data.blocks ?? []) for (const p of b.paragraphs ?? []) for (const l of p.lines ?? []) {
      const ws = l.words?.length ? l.words : [l];
      for (const w0 of ws) {
        const str = String(w0.text ?? '').trim();
        if (str) words.push({ str, conf: w0.confidence ?? 0, x: w0.bbox.x0, y: w0.bbox.y0, w: w0.bbox.x1 - w0.bbox.x0, h: w0.bbox.y1 - w0.bbox.y0 });
      }
    }
    const lines = groupFragments(words, page, canvas.width).map((line) => {
      const inside = words.filter((w0) => w0.x + w0.w / 2 >= line.box.x && w0.x + w0.w / 2 <= line.box.x + line.box.w && w0.y + w0.h / 2 >= line.box.y && w0.y + w0.h / 2 <= line.box.y + line.box.h);
      return { ...line, conf: inside.length ? Math.round(inside.reduce((n, w0) => n + w0.conf, 0) / inside.length) : 0 };
    });
    return { lines, conf: Math.round(r.data.confidence ?? 0) };
  }
  async close() { if (this.worker) { const w = await this.worker; await w.terminate(); this.worker = null; } }
}

/** Crops a region of a canvas and returns it as a compressed image (WebP, JPEG fallback), at most `max` pixels wide/high. */
export function cropToBlob(src: HTMLCanvasElement | ImageBitmap, box: Box, max = 1024): Promise<Blob> {
  const s = Math.min(1, max / Math.max(box.w, box.h));
  const c = document.createElement('canvas');
  c.width = Math.max(1, Math.round(box.w * s)); c.height = Math.max(1, Math.round(box.h * s));
  const x = c.getContext('2d')!;
  x.fillStyle = '#fff'; x.fillRect(0, 0, c.width, c.height);
  x.imageSmoothingQuality = 'high';
  x.drawImage(src, box.x, box.y, box.w, box.h, 0, 0, c.width, c.height);
  return canvasBlob(c);
}

export async function canvasBlob(c: HTMLCanvasElement): Promise<Blob> {
  const webp = await new Promise<Blob | null>((res) => c.toBlob(res, 'image/webp', 0.85));
  if (webp && webp.type === 'image/webp') return webp;
  const jpg = await new Promise<Blob | null>((res) => c.toBlob(res, 'image/jpeg', 0.85));
  if (!jpg) throw new Error('Image could not be encoded.');
  return jpg;
}

/** Compresses a product photo for storage: longest side at most `max` px, WebP (JPEG fallback). Small files are kept as they are. */
export async function compressImage(file: Blob, max = 1200): Promise<Blob> {
  const bmp = await createImageBitmap(file);
  try {
    if (Math.max(bmp.width, bmp.height) <= max && file.size <= 300 * 1024) return file;
    return await cropToBlob(bmp, { x: 0, y: 0, w: bmp.width, h: bmp.height }, max);
  } finally { bmp.close(); }
}

export const blobExt = (b: Blob) => (b.type === 'image/webp' ? 'webp' : b.type === 'image/png' ? 'png' : 'jpg');
