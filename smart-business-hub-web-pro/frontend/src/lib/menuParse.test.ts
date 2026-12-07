import { describe, expect, it } from 'vitest';
import { photoCells } from './menuReader';
import { columnOrder, fixArabicText, findPrices, groupFragments, latinDigits, matchPhotos, parseMenuLines, sizeHeader, sizesColumn, splitScripts, type TextLine } from './menuParse';

const L = (text: string, y: number, h = 10, conf = 95, x = 10, w = 200): TextLine => ({ text, box: { x, y, w, h }, conf, page: 1 });

describe('menu parsing', () => {
  it('reads Arabic-Indic digits and prices with currency', () => {
    expect(latinDigits('١٢٫٥٠')).toBe('12.50');
    expect(findPrices('Chicken Shawarma ........ 12 SAR').map((p) => p.value)).toEqual(['12']);
    expect(findPrices('شاورما دجاج ١٥ ر.س').map((p) => p.value)).toEqual(['15']);
    expect(findPrices('Water 330ml 1.50').map((p) => p.value)).toEqual(['1.50']);
    expect(findPrices('7UP can').length).toBe(0);
  });
  it('splits bilingual names', () => {
    expect(splitScripts('Karak Tea شاي كرك')).toEqual({ en: 'Karak Tea', ar: 'شاي كرك' });
  });
  it('detects size headers', () => {
    expect(sizeHeader('Small   Medium   Large')).toEqual(['Small', 'Medium', 'Large']);
    expect(sizeHeader('صغير وسط كبير')).toEqual(['صغير', 'وسط', 'كبير']);
    expect(sizeHeader('Chicken Burger')).toBeNull();
  });
  it('builds items with categories, sizes, Arabic names and descriptions', () => {
    const items = parseMenuLines([
      L('SANDWICHES', 0, 18),
      L('Chicken Shawarma 12', 30),
      L('شاورما دجاج', 42),
      L('Arabic bread, garlic sauce, pickles', 54),
      L('Falafel Wrap فلافل 6', 80),
      L('JUICES', 110, 18),
      L('Small  Large', 135),
      L('Orange Juice 8 12', 150),
      L('Lemon Mint Small 7 Large 10', 170),
      L('Mango Juice 9 11 14', 190),
    ]);
    expect(items.map((i) => i.name)).toEqual(['Chicken Shawarma', 'Falafel Wrap', 'Orange Juice', 'Lemon Mint', 'Mango Juice']);
    expect(items[0]).toMatchObject({ category: 'SANDWICHES', price: '12', nameAr: 'شاورما دجاج', description: 'Arabic bread, garlic sauce, pickles', issues: [] });
    expect(items[1]).toMatchObject({ nameAr: 'فلافل', price: '6' });
    expect(items[2].sizes).toEqual([{ name: 'Small', nameAr: 'صغير', price: '8' }, { name: 'Large', nameAr: 'كبير', price: '12' }]);
    expect(items[3].sizes.map((s) => s.name)).toEqual(['Small', 'Large']);
    // Three prices under a two-column header: size names are NOT invented, the item is flagged.
    expect(items[4].sizes.map((s) => s.name)).toEqual(['', '', '']);
    expect(items[4].issues).toContain('sizeNames');
    expect(items[4].category).toBe('JUICES');
  });
  it('joins a name with a price on the next line and flags low confidence and missing prices', () => {
    const items = parseMenuLines([L('Beef Burger', 0), L('18.50', 12), L('Mystery Plate', 40, 10, 50)]);
    expect(items[0]).toMatchObject({ name: 'Beef Burger', price: '18.50' });
    expect(items[1].issues).toEqual(expect.arrayContaining(['price', 'lowConfidence']));
  });
  it('matches photos to the nearest item, one each', () => {
    const items = parseMenuLines([L('Tea 2', 120, 10, 95, 0, 100), L('Coffee 5', 120, 10, 95, 300, 100)]);
    const m = matchPhotos(items, [{ id: 'a', page: 1, box: { x: 0, y: 0, w: 100, h: 100 } }, { id: 'b', page: 1, box: { x: 300, y: 0, w: 100, h: 100 } }]);
    expect(m.get(items[0].id)).toBe('a');
    expect(m.get(items[1].id)).toBe('b');
  });
  it('groups PDF text fragments into lines and splits two side-by-side columns', () => {
    const lines = groupFragments([
      { str: 'Tea', x: 10, y: 10, w: 30, h: 10 }, { str: '2', x: 200, y: 10, w: 8, h: 10 },
      { str: 'Coffee', x: 320, y: 10, w: 50, h: 10 }, { str: '5', x: 560, y: 10, w: 8, h: 10 },
    ], 1, 600);
    expect(lines.map((l) => l.text)).toEqual(['Tea 2', 'Coffee 5']);
  });
  it('restores Arabic stored in visual order as presentation forms', () => {
    const logical = String.fromCodePoint(0xFEB7, 0xFE8E, 0xFEED, 0xFEAD, 0xFEE3, 0xFE8E); // شاورما as presentation forms
    expect(fixArabicText(Array.from(logical).reverse().join(''))).toBe('شاورما');
    expect(fixArabicText('شاورما دجاج')).toBe('شاورما دجاج');            // normal text unchanged
    expect(fixArabicText(logical)).toBe('شاورما');                       // presentation forms in logical order: only normalised
  });
  it('orders separate Arabic word fragments right to left', () => {
    const lines = groupFragments([{ str: 'دجاج', x: 100, y: 10, w: 30, h: 10 }, { str: 'شاورما', x: 140, y: 10, w: 40, h: 10 }], 1, 600);
    expect(lines[0].text).toBe('شاورما دجاج');
  });
  it('keeps right-column items under their own heading when ordering two columns', () => {
    const R = (text: string, y: number, x: number) => L(text, y, 10, 95, x, 150);
    const order = columnOrder([
      R('SANDWICHES', 0, 10), R('Shawarma 12', 20, 10), R('Falafel 6', 20, 320), R('Burger 18', 40, 10), R('Cheese 9', 40, 320),
      R('JUICES', 60, 10), R('Orange 8', 80, 10), R('Lemon 7', 80, 320),
    ], 300).map((l) => l.text);
    expect(order).toEqual(['SANDWICHES', 'Shawarma 12', 'Burger 18', 'Falafel 6', 'Cheese 9', 'JUICES', 'Orange 8', 'Lemon 7']);
  });
  it('finds two photos separated by a narrow gap, and not the text beside them', () => {
    const W = 120, H = 120, px = new Uint8ClampedArray(W * H * 4).fill(255);
    const paint = (x0: number, y0: number, x1: number, y1: number, f: (x: number, y: number) => number[]) => {
      for (let y = y0; y < y1; y++) for (let x = x0; x < x1; x++) px.set([...f(x, y), 255], (y * W + x) * 4);
    };
    const photo = (x: number, y: number) => [90 + ((x * 7 + y * 3) % 80), 60 + ((x * 5) % 70), 40 + ((y * 11) % 60)];
    paint(6, 6, 42, 42, photo); paint(6, 48, 42, 84, photo);                  // two photos, 6 px (one cell) apart
    paint(48, 12, 100, 16, () => [20, 20, 20]);                               // a line of black text
    const boxes = photoCells(px, W, H, []);
    expect(boxes).toEqual([{ x: 6, y: 6, w: 36, h: 36 }, { x: 6, y: 48, w: 36, h: 36 }]);
  });
  it('serialises sizes for the import column', () => {
    expect(sizesColumn([{ name: 'Small', nameAr: 'صغير', price: '8' }, { name: 'Large', nameAr: '', price: '12' }])).toBe('Small/صغير=8|Large=12');
  });
});
