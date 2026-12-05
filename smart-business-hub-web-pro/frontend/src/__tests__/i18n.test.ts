import { describe, expect, it } from 'vitest';
import en from '../i18n/en';
import ar from '../i18n/ar';
import bn from '../i18n/bn';
import { translate } from '../i18n';

const placeholders = (s: string) => (s.match(/\{\w+\}/g) ?? []).sort().join(',');

describe('translations', () => {
  for (const [name, dict] of Object.entries({ ar, bn })) {
    it(`${name} has exactly the English keys`, () => {
      expect(Object.keys(dict).sort()).toEqual(Object.keys(en).sort());
    });
    it(`${name} has no empty strings and keeps every {placeholder}`, () => {
      for (const k of Object.keys(en) as (keyof typeof en)[]) {
        expect(dict[k].trim().length, k).toBeGreaterThan(0);
        expect(placeholders(dict[k]), k).toBe(placeholders(en[k]));
      }
    });
  }
  it('Arabic is actually translated (not copied English) for most keys', () => {
    const keys = Object.keys(en) as (keyof typeof en)[];
    const arabic = keys.filter((k) => /[؀-ۿ]/.test(ar[k])).length;
    expect(arabic / keys.length).toBeGreaterThan(0.9);
  });
  it('Bangla is actually translated for most keys', () => {
    const keys = Object.keys(en) as (keyof typeof en)[];
    const bangla = keys.filter((k) => /[ঀ-৿]/.test(bn[k])).length;
    expect(bangla / keys.length).toBeGreaterThan(0.85);
  });
  it('interpolates variables', () => {
    expect(translate('en', 'dash.daysLeft', { n: 12 })).toBe('12 days left');
    expect(translate('ar', 'imp.done', { created: 3, skipped: 1 })).toContain('3');
  });
});
