// Exact decimal arithmetic for client-side previews (the server recomputes authoritatively).
// Values are BigInt scaled by 10^8. Rounding: half away from zero, like the server.
const SCALE = 100000000n;

export type Dec = bigint;

export function d(v: number | string | null | undefined): Dec {
  if (v === null || v === undefined || v === '') return 0n;
  const s = typeof v === 'number' ? v.toFixed(8) : v.trim();
  if (!/^-?\d*(\.\d*)?$/.test(s)) return 0n;
  const neg = s.startsWith('-');
  const [i, f = ''] = s.replace('-', '').split('.');
  const frac = (f + '00000000').slice(0, 8);
  const r = BigInt(i || '0') * SCALE + BigInt(frac || '0');
  return neg ? -r : r;
}

export const add = (a: Dec, b: Dec) => a + b;
export const sub = (a: Dec, b: Dec) => a - b;
export const mul = (a: Dec, b: Dec): Dec => divRound(a * b, SCALE);
export const div = (a: Dec, b: Dec): Dec => (b === 0n ? 0n : divRound(a * SCALE, b));

function divRound(n: bigint, m: bigint): bigint {
  const neg = (n < 0n) !== (m < 0n);
  const an = n < 0n ? -n : n;
  const am = m < 0n ? -m : m;
  let q = an / am;
  if ((an % am) * 2n >= am) q += 1n;
  return neg ? -q : q;
}

/** Round to `places` decimals, half away from zero. */
export function round(a: Dec, places = 2): Dec {
  const f = 10n ** BigInt(8 - places);
  return divRound(a, f) * f;
}

export function toNumber(a: Dec): number {
  return Number(a) / Number(SCALE);
}

export function toFixed(a: Dec, places = 2): string {
  const r = round(a, places);
  const neg = r < 0n;
  const abs = neg ? -r : r;
  const i = abs / SCALE;
  const f = (abs % SCALE).toString().padStart(8, '0').slice(0, places);
  return (neg ? '-' : '') + i.toString() + (places > 0 ? '.' + f : '');
}

/** Same rules as the server's Money.Line. */
export function line(qty: Dec, price: Dec, discount: Dec, vatRatePercent: Dec, pricesIncludeVat: boolean) {
  const gross = round(mul(qty, price));
  const after = gross - round(discount);
  const rate = div(vatRatePercent, d(100));
  if (pricesIncludeVat) {
    const net = round(div(after, d(1) + rate));
    return { net, vat: after - net, total: after };
  }
  const vat = round(mul(after, rate));
  return { net: after, vat, total: after + vat };
}
