import type { Lang } from '../i18n';

const locales: Record<Lang, string> = { en: 'en-SA', ar: 'ar-SA', bn: 'bn-BD' };
export const TZ = 'Asia/Riyadh';

/** Money: always Latin digits with 2 decimals for unambiguous reading on receipts and screens. */
export function money(v: number | string | null | undefined, currency = 'SAR'): string {
  const n = typeof v === 'string' ? Number(v) : v ?? 0;
  const s = Math.abs(n).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  return (n < 0 ? '-' : '') + s + (currency ? ' ' + currency : '');
}
export const num = (v: number | string | null | undefined, max = 3) =>
  Number(v ?? 0).toLocaleString('en-US', { maximumFractionDigits: max });

function toDate(v: string | Date): Date {
  if (v instanceof Date) return v;
  // DateOnly values ("2026-12-05") are calendar dates: anchor at noon UTC so they never shift a day.
  if (/^\d{4}-\d{2}-\d{2}$/.test(v)) return new Date(v + 'T12:00:00Z');
  // Server DateTime values are UTC; some arrive without a zone suffix.
  return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(v) ? v : v + 'Z');
}

export function date(v: string | Date | null | undefined, lang: Lang = 'en'): string {
  if (!v) return '';
  return toDate(v).toLocaleDateString(locales[lang], { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit', numberingSystem: 'latn' });
}
export function dateTime(v: string | Date | null | undefined, lang: Lang = 'en'): string {
  if (!v) return '';
  return toDate(v).toLocaleString(locales[lang], { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', numberingSystem: 'latn' });
}
/** Hijri (Umm al-Qura) date, as used in Saudi Arabia. */
export function hijri(v: string | Date | null | undefined, lang: Lang = 'en'): string {
  if (!v) return '';
  const loc = lang === 'ar' ? 'ar-SA-u-ca-islamic-umalqura-nu-latn' : 'en-SA-u-ca-islamic-umalqura';
  try {
    return toDate(v).toLocaleDateString(loc, { timeZone: TZ, year: 'numeric', month: 'long', day: 'numeric' });
  } catch {
    return '';
  }
}
/** Today's calendar date in Riyadh as yyyy-MM-dd. */
export function todayIso(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit' }).format(new Date());
}
export function addDays(iso: string, n: number): string {
  const d = new Date(iso + 'T12:00:00Z');
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
}
export function monthStartIso(): string { return todayIso().slice(0, 8) + '01'; }
export function bytes(n: number): string {
  if (n < 1024) return n + ' B';
  if (n < 1048576) return (n / 1024).toFixed(1) + ' KB';
  return (n / 1048576).toFixed(1) + ' MB';
}
/** wa.me link with Saudi numbers normalised (05xxxxxxxx -> 9665xxxxxxxx). */
export function whatsappLink(phone: string | null | undefined, text: string): string {
  let p = (phone ?? '').replace(/\D/g, '');
  if (p.startsWith('00')) p = p.slice(2);
  if (p.startsWith('05') && p.length === 10) p = '966' + p.slice(1);
  return `https://wa.me/${p}?text=${encodeURIComponent(text)}`;
}
