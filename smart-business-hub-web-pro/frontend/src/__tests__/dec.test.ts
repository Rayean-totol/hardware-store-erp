import { describe, expect, it } from 'vitest';
import { d, line, toFixed, round, mul, div, add } from '../lib/dec';

describe('decimal arithmetic', () => {
  it('avoids binary floating point errors', () => {
    expect(toFixed(add(d('0.1'), d('0.2')))).toBe('0.30');
    expect(toFixed(mul(d('1.15'), d('3')))).toBe('3.45');
  });
  it('rounds half away from zero like the server', () => {
    expect(toFixed(round(d('2.345')))).toBe('2.35');
    expect(toFixed(round(d('-2.345')))).toBe('-2.35');
    expect(toFixed(round(d('2.344')))).toBe('2.34');
  });
  it('divides with rounding', () => {
    expect(toFixed(div(d('10'), d('3')), 4)).toBe('3.3333');
  });
  // Same cases as the backend Money.Line unit tests.
  it('VAT-inclusive line', () => {
    const r = line(d('1'), d('115'), d('0'), d('15'), true);
    expect([toFixed(r.net), toFixed(r.vat), toFixed(r.total)]).toEqual(['100.00', '15.00', '115.00']);
  });
  it('VAT-exclusive line with discount', () => {
    const r = line(d('3'), d('10.333'), d('1'), d('15'), false);
    // gross 31.00 (30.999 rounded), after discount 30.00, VAT 4.50
    expect([toFixed(r.net), toFixed(r.vat), toFixed(r.total)]).toEqual(['30.00', '4.50', '34.50']);
  });
  it('fractional hardware quantities', () => {
    const r = line(d('2.5'), d('12.40'), d('0'), d('15'), true);
    expect(toFixed(r.total)).toBe('31.00');
    expect(toFixed(add(r.net, r.vat))).toBe('31.00');
  });
});
