import { describe, expect, it } from 'vitest';
import { money, whatsappLink, hijri, date, addDays } from '../lib/format';

describe('formatting', () => {
  it('money uses 2 decimals and Latin digits', () => {
    expect(money(1234.5)).toBe('1,234.50 SAR');
    expect(money(-3, '')).toBe('-3.00');
  });
  it('normalises Saudi mobile numbers for WhatsApp', () => {
    expect(whatsappLink('0551234567', 'hi')).toBe('https://wa.me/966551234567?text=hi');
    expect(whatsappLink('+966 55 123 4567', 'a b')).toBe('https://wa.me/966551234567?text=a%20b');
  });
  it('formats calendar dates without shifting the day', () => {
    expect(date('2026-12-05', 'en')).toContain('05');
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
  });
  it('produces an Umm al-Qura Hijri date', () => {
    // 2026-12-05 ≈ 25 Jumada al-Thani 1448 AH (±1 day depending on ICU data)
    expect(hijri('2026-12-05', 'en')).toMatch(/1448/);
  });
});
