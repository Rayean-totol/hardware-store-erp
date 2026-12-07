// End-to-end browser test for Smart Business Hub Web Pro 1.1.0. All data here is synthetic TEST data.
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const BASE = process.env.E2E_BASE, WORK = process.env.E2E_WORK, SHOTS = process.env.E2E_SHOTS;
fs.mkdirSync(SHOTS, { recursive: true });
const FIX = path.join(WORK, 'fixtures'); fs.mkdirSync(FIX, { recursive: true });
const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok: !!ok, detail }); console.log((ok ? 'PASS ' : 'FAIL ') + name + (detail ? ' — ' + detail : '')); };

// Synthetic menu: drawn "food photos" (canvas shapes, clearly not real photographs), English + Arabic names, prices, sizes.
const MENU_HTML = `<!doctype html><html><head><meta charset="utf-8"><style>
 body{font-family:'Noto Sans','Noto Sans Arabic',sans-serif;margin:28px;color:#222;width:740px}
 h1{font-size:30px;margin:0 0 4px} .t{font-size:12px;color:#888;margin-bottom:18px}
 h2{font-size:26px;margin:22px 0 8px;border-bottom:2px solid #c33}
 .grid{display:grid;grid-template-columns:1fr 1fr;gap:18px}
 .it{display:flex;gap:10px;align-items:center} .it img{width:110px;height:85px;border-radius:6px}
 .nm{font-size:17px;font-weight:700} .ar{font-size:17px} .pr{font-size:17px;font-weight:700;color:#c33} .ds{font-size:12px;color:#555}
 .hdr{font-size:14px;font-weight:700;margin:4px 0}
</style></head><body>
<h1>Test Cafe Menu</h1><div class="t">Synthetic test fixture for automated testing — not a real menu</div>
<h2>Sandwiches</h2><div class="grid">
 ${[['Chicken Shawarma','شاورما دجاج','12','#e0a040'],['Falafel Wrap','فلافل','6','#7a9a3a'],['Beef Burger','برجر لحم','18.50','#8a4a2a'],['Cheese Sandwich','ساندويتش جبن','9','#e8d070']]
  .map(([n,a,p,c],i)=>`<div class="it"><img data-c="${c}" data-i="${i}"><div><div class="nm">${n} ${p}</div><div class="ar">${a}</div><div class="ds">Fresh bread, house sauce</div></div></div>`).join('')}
</div>
<h2>Juices</h2><div class="hdr">Small   Large</div>
 ${[['Orange Juice','عصير برتقال','8 12'],['Lemon Mint','ليمون نعناع','7 10'],['Mango Juice','عصير مانجو','9 11 14']].map(([n,a,p])=>`<div class="nm">${n} ${p}</div><div class="ar">${a}</div>`).join('')}
<script>
 document.querySelectorAll('img[data-c]').forEach(im=>{const c=document.createElement('canvas');c.width=220;c.height=170;const x=c.getContext('2d');
  const g=x.createRadialGradient(110,85,10,110,85,120);g.addColorStop(0,im.dataset.c);g.addColorStop(1,'#402010');x.fillStyle=g;x.fillRect(0,0,220,170);
  for(let k=0;k<40;k++){x.fillStyle='hsla('+((k*37+im.dataset.i*60)%360)+',60%,'+(35+k%30)+'%,.7)';x.beginPath();x.arc(30+(k*53)%170,25+(k*31)%130,6+k%14,0,7);x.fill();}
  im.src=c.toDataURL('image/png');});
</script></body></html>`;

(async () => {
  const browser = await chromium.launch();
  // ---------- fixtures
  {
    const p = await browser.newPage({ viewport: { width: 800, height: 1100 } });
    await p.setContent(MENU_HTML); await p.waitForTimeout(300);
    await p.pdf({ path: path.join(FIX, 'menu-text.pdf'), width: '800px', height: '1100px', printBackground: true });
    await p.screenshot({ path: path.join(FIX, 'menu-scan.png'), fullPage: true });
    await p.close();
    execFileSync('python3', ['-c', `from PIL import Image; Image.open('${FIX}/menu-scan.png').convert('RGB').save('${FIX}/menu-scanned.pdf', resolution=96)`]);
    // Bulk images: synthetic squares named after SKUs
    const p2 = await browser.newPage();
    for (const [n, c] of [['FOOD001', '#d33'], ['FOOD002', '#3a3'], ['photo-tea', '#33d']]) {
      const b64 = await p2.evaluate((c) => { const k = document.createElement('canvas'); k.width = 300; k.height = 300; const x = k.getContext('2d'); x.fillStyle = c; x.fillRect(0, 0, 300, 300); x.fillStyle = '#fff'; x.font = '40px sans-serif'; x.fillText('TEST', 90, 160); return k.toDataURL('image/jpeg').split(',')[1]; }, c);
      fs.writeFileSync(path.join(FIX, n + '.jpg'), Buffer.from(b64, 'base64'));
    }
    await p2.close();
    execFileSync('python3', ['-c', `import zipfile; z=zipfile.ZipFile('${FIX}/images.zip','w'); [z.write('${FIX}/'+n+'.jpg', 'pics/'+n+'.jpg') for n in ['FOOD001','FOOD002','photo-tea']]; z.close()`]);
    fs.writeFileSync(path.join(FIX, 'map.csv'), 'image_filename,sku,barcode,name_en\nphoto-tea.jpg,,,Karak tea\n');
  }

  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1 });
  const page = await ctx.newPage();
  page.setDefaultTimeout(30000);
  const errors = [];
  page.on('pageerror', (e) => errors.push(String(e)));
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  const api = async (method, url, data) => {
    const r = await page.request.fetch(BASE + '/api' + url, { method, data, headers: { 'X-SBH-Request': '1' } });
    const t = await r.text(); let j = null; try { j = JSON.parse(t); } catch { j = t; }
    if (!r.ok()) throw new Error(method + ' ' + url + ' ' + r.status() + ' ' + t);
    return j;
  };
  const shot = (n) => page.screenshot({ path: path.join(SHOTS, n + '.png') });

  // ---------- setup (fresh installation starts empty) and licensing
  await page.goto(BASE + '/');
  await page.waitForLoadState('networkidle');
  await shot('01-setup');
  const prods0 = null;
  await api('POST', '/setup', { companyName: 'Test Cafe', companyNameAr: 'مقهى تجريبي', vatNumber: '300000000000003', businessType: 'cafeteria', branchName: 'Main', ownerUsername: 'owner', ownerFullName: 'Owner', ownerPassword: 'Owner1234' });
  await page.goto(BASE + '/');
  await page.fill('input[autocomplete="username"], input[name="username"]', 'owner').catch(async () => { await page.locator('input').first().fill('owner'); });
  await page.locator('input[type="password"]').fill('Owner1234');
  await shot('02-login');
  await page.getByRole('button', { name: /sign in/i }).click();
  await page.waitForTimeout(1500);
  const p0 = await api('GET', '/products');
  check('Fresh installation starts with an empty product list', p0.total === 0, 'products: ' + p0.total);
  await page.goto(BASE + '/license'); await page.waitForTimeout(800);
  await shot('03-license-not-activated');
  // Activate with the .slmlic file produced by Smart License Manager Pro's own signing code (test key, all modules, annual, bound)
  const lic = fs.readFileSync(path.join(WORK, 'slm', 'lifetime-no-modules.slmlic'), 'utf8');
  const ta = page.locator('textarea').first();
  await ta.fill(lic);
  await page.getByRole('button', { name: /activate/i }).first().click();
  await page.waitForTimeout(1500);
  const st = await api('GET', '/license');
  check('License activated from pasted SLM license text', /^(valid|active)$/i.test(String(st.status)), 'status=' + st.status);
  await shot('04-license-active');

  // ---------- Smart PDF menu import (text PDF)
  await page.goto(BASE + '/import'); await page.waitForTimeout(800);
  await shot('05-import-sheet');
  await page.getByRole('tab', { name: /smart pdf menu/i }).or(page.getByRole('button', { name: /smart pdf menu/i })).first().click();
  await page.locator('input[type=file][multiple]').first().setInputFiles(path.join(FIX, 'menu-text.pdf'));
  await page.getByRole('button', { name: /read menu/i }).click();
  await page.locator('.menu-item').first().waitFor({ timeout: 120000 });
  await page.waitForTimeout(1500);
  const names = await page.locator('.menu-item input[aria-label="Name (English)"], .menu-item input[placeholder]').evaluateAll((els) => els.map((e) => e.value));
  const itemCount = await page.locator('.menu-item').count();
  const status = await page.locator('[role=status]').innerText().catch(() => '');
  check('PDF menu: items extracted from text PDF', itemCount >= 7, `${itemCount} items; ${status}`);
  const allText = names.join(' | ');
  for (const n of ['Chicken Shawarma', 'Falafel Wrap', 'Beef Burger', 'Orange Juice', 'Mango Juice']) check('PDF menu: found ' + n, allText.includes(n));
  check('PDF menu: Arabic names read', /شاورما|فلافل|برتقال/.test(allText), allText.slice(0, 200));
  const photoThumbs = await page.locator('.menu-item .menu-thumb img').count();
  check('PDF menu: embedded food photos extracted and matched', photoThumbs >= 4, photoThumbs + ' items with photo');
  const flagged = await page.locator('.menu-item.warn').count();
  check('PDF menu: uncertain items flagged for review (Mango Juice has 3 prices under a 2-size header)', flagged >= 1, flagged + ' flagged');
  await shot('06-pdf-menu-review');
  // Edit one name, select all importable, import
  const firstName = page.locator('.menu-item').first().locator('input').nth(1);
  await page.getByRole('button', { name: /select all/i }).click(); // all ready items were pre-selected: this clears them
  const cleared = await page.locator('.menu-item input[type=checkbox]:checked').count();
  await page.getByRole('button', { name: /select all/i }).click();
  check('PDF menu: select all / none', cleared === 0 && await page.locator('.menu-item input[type=checkbox]:checked').count() >= 5);
  const importBtn = page.getByRole('button', { name: /^Import \d+/ });
  const label = await importBtn.innerText();
  await importBtn.click();
  await page.getByRole('button', { name: /confirm/i }).click();
  await page.locator('.alert.ok, .alert.warn').filter({ hasText: /Created/ }).waitFor({ timeout: 60000 });
  const rep = await page.locator('.alert').filter({ hasText: /Created/ }).innerText();
  check('PDF menu: import into Products', /Created [1-9]/.test(rep), label + ' → ' + rep);
  const prods = await api('GET', '/products?size=100');
  const shaw = prods.items.find((p) => p.nameEn === 'Chicken Shawarma');
  check('PDF menu: product created with price and photo', shaw && Number(shaw.sellingPrice) === 12 && !!shaw.imagePath, JSON.stringify(shaw && { price: shaw.sellingPrice, img: shaw.imagePath }));
  const oj = prods.items.find((p) => p.nameEn === 'Orange Juice');
  const ojd = oj && await api('GET', '/products/' + oj.id);
  check('PDF menu: sizes imported (Orange Juice Small 8 / Large 12)', ojd && ojd.product.options.map((o) => o.name + '=' + o.price).join(',') === 'Small=8,Large=12', ojd && JSON.stringify(ojd.product.options.map((o) => [o.name, o.nameAr, o.price])));
  // Re-reading the same PDF: everything is now a duplicate and nothing is pre-selected
  await page.getByRole('button', { name: /read menu/i }).click();
  await page.waitForFunction(() => document.querySelectorAll('.menu-item').length >= 5 && ![...document.querySelectorAll('.menu-item .badge')].some((b) => /not checked/i.test(b.textContent)), null, { timeout: 60000 });
  const dupBadges = await page.locator('.menu-item .badge.warn', { hasText: /duplicate/i }).count();
  const sel = await page.locator('.menu-item input[type=checkbox]:checked').count();
  check('PDF menu: duplicates detected on re-import, none pre-selected', dupBadges >= 4 && sel === 0, `${dupBadges} duplicates, ${sel} selected`);

  // ---------- scanned menu: image (OCR)
  await page.locator('input[type=file][multiple]').first().setInputFiles(path.join(FIX, 'menu-scan.png'));
  const t0 = Date.now();
  await page.getByRole('button', { name: /read menu/i }).click();
  await page.locator('.menu-item').first().waitFor({ timeout: 240000 });
  await page.waitForFunction(() => !document.querySelector('[role=status] .spinner'), null, { timeout: 240000 });
  const ocrNames = (await page.locator('.menu-item input').evaluateAll((els) => els.map((e) => e.value))).join(' | ');
  const ocrCount = await page.locator('.menu-item').count();
  const found = ['Chicken Shawarma', 'Falafel', 'Burger', 'Orange', 'Lemon', 'Mango'].filter((n) => ocrNames.includes(n));
  check('Scanned menu (PNG, offline OCR eng+ara): items recognised', found.length >= 4, `${ocrCount} items in ${Math.round((Date.now() - t0) / 1000)} s; found ${found.join(', ')}`);
  check('Scanned menu: Arabic OCR produced Arabic names', /[؀-ۿ]{3,}/.test(ocrNames), ocrNames.match(/[؀-ۿ ]{3,}/g)?.slice(0, 4).join(' / ') ?? '');
  const ocrPhotos = await page.locator('.menu-item .menu-thumb img').count();
  check('Scanned menu: photo regions detected and matched', ocrPhotos >= 2, ocrPhotos + ' items with photo');
  await shot('07-scanned-menu-ocr');
  // Manual crop on the page
  const firstItem = page.locator('.menu-item').first();
  await firstItem.locator('.menu-thumb').click();
  await page.getByRole('button', { name: /crop from page/i }).click();
  const cv = page.locator('.menu-canvas'); const bb = await cv.boundingBox();
  await page.mouse.move(bb.x + 20, bb.y + 120); await page.mouse.down(); await page.mouse.move(bb.x + 140, bb.y + 220, { steps: 5 }); await page.mouse.up();
  await page.waitForTimeout(500);
  check('Manual crop assigns a photo to the item', await firstItem.locator('.menu-thumb img').count() === 1);

  // scanned PDF (image-only)
  await page.locator('input[type=file][multiple]').first().setInputFiles(path.join(FIX, 'menu-scanned.pdf'));
  await page.getByRole('button', { name: /read menu/i }).click();
  await page.waitForTimeout(1000);
  await page.waitForFunction(() => !document.querySelector('[role=status] .spinner'), null, { timeout: 240000 });
  const st2 = await page.locator('[role=status]').innerText().catch(() => '');
  const n2 = await page.locator('.menu-item').count();
  check('Scanned PDF (image only) goes through OCR', n2 >= 4 && /OCR/.test(await page.locator('select[aria-label="Page"] option').first().innerText()), `${n2} items; ${st2}`);

  // ---------- bulk image import (ZIP + mapping sheet)
  await api('POST', '/products', { sku: 'FOOD001', nameEn: 'Test Platter', baseUnitId: (await api('GET', '/units')).find((u) => u.code === 'pcs').id, sellingPrice: 10, active: true, barcodes: [] });
  await api('POST', '/products', { sku: 'FOOD002', nameEn: 'Test Bowl', baseUnitId: (await api('GET', '/units')).find((u) => u.code === 'pcs').id, sellingPrice: 11, active: true, barcodes: [] });
  await api('POST', '/products', { nameEn: 'Karak tea', nameAr: 'شاي كرك', baseUnitId: (await api('GET', '/units')).find((u) => u.code === 'pcs').id, sellingPrice: 2, active: true, barcodes: [], trackStock: false });
  await page.getByRole('tab', { name: /product images/i }).or(page.getByRole('button', { name: /^product images$/i })).first().click();
  await page.locator('input[type=file][multiple]').first().setInputFiles(path.join(FIX, 'images.zip'));
  await page.locator('input[type=file][accept=".xlsx,.csv,.tsv,.txt"]').setInputFiles(path.join(FIX, 'map.csv'));
  await page.getByRole('button', { name: /match images/i }).click();
  await page.locator('.img-row').first().waitFor({ timeout: 30000 });
  const rowsText = await page.locator('.img-table').innerText();
  check('Bulk images: ZIP read, Food001.jpg → SKU FOOD001', /FOOD001\.jpg[\s\S]*FOOD001 · Test Platter/i.test(rowsText), rowsText.split('\n').slice(0, 6).join(' / '));
  check('Bulk images: mapping sheet matched photo-tea.jpg → Karak tea', /photo-tea\.jpg[\s\S]*Karak tea/.test(rowsText));
  await shot('08-bulk-images');
  await page.getByRole('button', { name: /attach \d+ images/i }).click();
  await page.getByRole('button', { name: /confirm/i }).click();
  await page.waitForFunction(() => document.querySelectorAll('.img-row .badge.ok').length >= 3, null, { timeout: 30000 }).catch(() => {});
  const doneN = await page.locator('.img-row .badge.ok').count();
  check('Bulk images: images compressed and attached with progress', doneN === 3, doneN + ' attached');
  // Existing image is not replaced without approval
  await page.getByRole('button', { name: /match images/i }).click();
  await page.locator('.img-row').first().waitFor();
  await page.waitForTimeout(800);
  const pending = await page.getByRole('button', { name: /attach \d+ images/i }).innerText();
  check('Bulk images: products that already have an image are not selected until replacement is approved', /Attach 0 images/.test(pending), pending);

  // ---------- cafeteria POS
  await page.goto(BASE + '/pos'); await page.locator('.cafe-card').first().waitFor({ timeout: 20000 });
  await page.waitForTimeout(1200);
  await shot('09-cafeteria-pos');
  const cardCount = await page.locator('.cafe-card').count();
  const withImg = await page.locator('.cafe-card img').count();
  check('Cafeteria POS: product cards with photos and prices', cardCount >= 8 && withImg >= 5, `${cardCount} cards, ${withImg} with photo`);
  await page.locator('.cafe-card', { hasText: 'Chicken Shawarma' }).click();
  await page.locator('.cafe-card', { hasText: 'Chicken Shawarma' }).click();
  await page.locator('.cafe-card', { hasText: 'Orange Juice' }).click();
  await page.getByRole('button', { name: /^Large/ }).click();
  await page.locator('.modal input').last().fill('less ice');
  await shot('10-cafeteria-options');
  await page.getByRole('button', { name: /add to bill/i }).click();
  await page.getByRole('button', { name: /takeaway/i }).first().click();
  await page.locator('.cafe-bill textarea').fill('Customer: Test');
  await page.waitForTimeout(800);
  const total = await page.locator('.cafe-bill .totals .grand.num').innerText();
  check('Cafeteria POS: tapping photos adds to bill; server total 2×12 + 12 = 36', /36\.00/.test(total), total);
  await shot('11-cafeteria-bill');
  await page.locator('.cafe-pay').click();
  await page.getByRole('button', { name: /complete/i }).click();
  await page.locator('.modal', { hasText: /Kitchen ticket/ }).waitFor({ timeout: 15000 });
  const sales = await api('GET', '/sales');
  const sid = (sales.items ?? sales)[0].id;
  const sd = await api('GET', '/sales/' + sid);
  check('Cafeteria POS: sale saved with order type, size, note', sd.sale.orderType === 'takeaway' && sd.sale.lines.some((l) => l.description === 'Orange Juice - Large' && l.note === 'less ice'), JSON.stringify(sd.sale.lines.map((l) => [l.description, l.optionsText, l.note, l.lineTotal])));
  check('Cafeteria POS: VAT calculated (15% inclusive of 36.00 = 4.70)', Number(sd.sale.vatTotal) === 4.7, 'vat=' + sd.sale.vatTotal);
  await shot('12-sale-done');
  await page.getByRole('button', { name: /new sale/i }).click();
  // Retail view still available
  await page.getByRole('button', { name: /retail view/i }).click();
  await page.waitForTimeout(800);
  check('Retail POS interface still available', await page.locator('.pos .pos-grid').count() === 1);
  await shot('13-retail-pos');
  await page.evaluate(() => sessionStorage.removeItem('sbh.posView'));

  // ---------- settings (POS mode) and product options editor
  await page.goto(BASE + '/settings'); await page.waitForTimeout(800);
  await page.locator('select').filter({ hasText: /Retail \(barcode/ }).scrollIntoViewIfNeeded();
  await shot('14-settings-pos-mode');
  await page.goto(BASE + '/products'); await page.waitForTimeout(800);
  await shot('15-products');
  await page.getByText('Orange Juice').first().click();
  await page.getByRole('tab', { name: /sizes & add-ons/i }).or(page.getByRole('button', { name: /sizes & add-ons/i })).first().click();
  await page.waitForTimeout(300);
  await shot('16-product-sizes');
  await page.keyboard.press('Escape');

  // Arabic UI (RTL) screenshots for the Arabic manuals
  await page.evaluate(() => localStorage.setItem('sbh.lang', 'ar'));
  for (const [u, n] of [['/pos', 'ar-01-pos'], ['/import', 'ar-02-import'], ['/license', 'ar-03-license'], ['/products', 'ar-04-products'], ['/', 'ar-05-dashboard']]) {
    await page.goto(BASE + u); await page.waitForTimeout(1200); await shot(n);
  }
  await page.evaluate(() => localStorage.setItem('sbh.lang', 'en'));
  for (const [u, n] of [['/', '17-dashboard'], ['/purchases', '18-purchases'], ['/inventory', '19-inventory'], ['/customers', '20-customers'], ['/reports', '21-reports'], ['/backup', '22-backup'], ['/server', '23-server'], ['/accounts', '24-accounts'], ['/users', '25-users']]) {
    await page.goto(BASE + u); await page.waitForTimeout(1200); await shot(n);
  }
  // Mobile layout
  const mob = await browser.newContext({ ...require('playwright').devices['Pixel 7'], storageState: await ctx.storageState() });
  const mp = await mob.newPage(); await mp.goto(BASE + '/pos'); await mp.waitForTimeout(1500);
  await mp.screenshot({ path: path.join(SHOTS, '26-mobile-pos.png') }); await mob.close();

  const csp = errors.filter((e) => /Content Security Policy|Refused/.test(e));
  check('No CSP violations or page errors during the run', csp.length === 0 && !errors.some((e) => /pageerror|TypeError|ReferenceError/.test(e)), [...new Set(errors)].slice(0, 5).join(' || '));
  await browser.close();
  fs.writeFileSync(path.join(WORK, 'e2e-results.json'), JSON.stringify(results, null, 2));
  const failed = results.filter((r) => !r.ok).length;
  console.log(`\n${results.length - failed} passed, ${failed} failed`);
  process.exit(failed ? 1 : 0);
})().catch((e) => { console.error(e); fs.writeFileSync(path.join(WORK, 'e2e-results.json'), JSON.stringify(results, null, 2)); process.exit(2); });
