// Builds the printable PDF manuals (A4) from the content below, with screenshots taken from the real application by
// e2e/e2e.cjs (docs/manuals/screenshots). Run: node docs/manuals/build-manuals.cjs [outDir]
// Screenshots show synthetic TEST data (a "Test Cafe"); diagrams drawn here are labelled "Illustrative diagram".
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const ROOT = path.resolve(__dirname, '../..');
const SHOTS = path.join(__dirname, 'screenshots');
const OUT = path.resolve(process.argv[2] || path.join(ROOT, 'artifacts', 'manuals'));
const VERSION = fs.readFileSync(path.join(ROOT, 'backend/Directory.Build.props'), 'utf8').match(/<Version>(.*)<\/Version>/)[1];
const FONTS = path.join(ROOT, 'frontend/node_modules/@fontsource');
const font = (fam, file, w) => `@font-face{font-family:'${fam}';font-weight:${w};src:url('file://${FONTS}/${file}') format('woff2')}`;
const CSS = [
  font('Noto Sans', 'noto-sans/files/noto-sans-latin-400-normal.woff2', 400), font('Noto Sans', 'noto-sans/files/noto-sans-latin-700-normal.woff2', 700),
  font('Noto Sans Arabic', 'noto-sans-arabic/files/noto-sans-arabic-arabic-400-normal.woff2', 400), font('Noto Sans Arabic', 'noto-sans-arabic/files/noto-sans-arabic-arabic-700-normal.woff2', 700),
  font('Noto Sans Bengali', 'noto-sans-bengali/files/noto-sans-bengali-bengali-400-normal.woff2', 400), font('Noto Sans Bengali', 'noto-sans-bengali/files/noto-sans-bengali-bengali-700-normal.woff2', 700),
  `@page{size:A4;margin:16mm 15mm 18mm}
  body{font-family:'Noto Sans','Noto Sans Arabic','Noto Sans Bengali',sans-serif;font-size:10.5pt;line-height:1.55;color:#1b2330}
  [dir=rtl] body, body[dir=rtl]{font-family:'Noto Sans Arabic','Noto Sans',sans-serif}
  .cover{height:245mm;display:flex;flex-direction:column;justify-content:center;page-break-after:always}
  .cover .brand{display:flex;align-items:center;gap:10px;color:#1e6fd0;font-weight:700;font-size:13pt}
  .cover .logo{width:34px;height:34px;border-radius:8px;background:#1e6fd0;color:#fff;display:flex;align-items:center;justify-content:center;font-size:20px}
  .cover h1{font-size:28pt;line-height:1.2;margin:18px 0 8px}
  .cover .sub{font-size:13pt;color:#5b6573}
  .cover .meta{margin-top:40px;font-size:10pt;color:#5b6573}
  h2{font-size:16pt;color:#1e6fd0;border-bottom:2px solid #1e6fd0;padding-bottom:3px;margin:22px 0 8px;page-break-after:avoid}
  h3{font-size:12pt;margin:14px 0 4px;page-break-after:avoid}
  p{margin:5px 0}
  ol,ul{margin:4px 0;padding-inline-start:22px} li{margin:2px 0}
  table{border-collapse:collapse;width:100%;margin:6px 0;font-size:9.5pt;page-break-inside:avoid}
  th,td{border:1px solid #cfd6de;padding:4px 6px;text-align:start;vertical-align:top} th{background:#eef3f9}
  figure{margin:8px 0 10px;page-break-inside:avoid;text-align:center}
  figure img{max-width:100%;max-height:118mm;border:1px solid #cfd6de;border-radius:4px}
  figure.small img{max-height:90mm} figure.phone img{max-height:110mm}
  figcaption{font-size:8.5pt;color:#5b6573;margin-top:3px}
  .note{border-inline-start:4px solid #1e6fd0;background:#eef5ff;padding:6px 10px;margin:8px 0;page-break-inside:avoid}
  .warn{border-inline-start:4px solid #b54708;background:#fff6e8;padding:6px 10px;margin:8px 0;page-break-inside:avoid}
  .danger{border-inline-start:4px solid #c62828;background:#fdecec;padding:6px 10px;margin:8px 0;page-break-inside:avoid}
  code,.mono{font-family:Consolas,'DejaVu Sans Mono',monospace;font-size:9pt;background:#f0f2f5;padding:0 3px;border-radius:3px;direction:ltr;unicode-bidi:embed}
  .toc li{margin:1px 0}
  .diagram{border:1px dashed #8a93a0;border-radius:6px;padding:10px;margin:8px 0;page-break-inside:avoid}
  .diagram .lbl{font-size:8pt;color:#8a93a0;text-transform:uppercase;letter-spacing:.05em;margin-bottom:6px}
  .flow{display:flex;align-items:stretch;gap:6px;flex-wrap:wrap;justify-content:center}
  .flow .box{border:1.5px solid #1e6fd0;border-radius:6px;padding:6px 8px;background:#f5f9ff;font-size:9pt;max-width:150px;text-align:center}
  .flow .box.owner{border-color:#b54708;background:#fff6e8} .flow .arrow{align-self:center;color:#5b6573;font-size:14pt}
  .pb{page-break-before:always}`,
].join('\n');

const img = (file, caption, cls = '') => fs.existsSync(path.join(SHOTS, file))
  ? `<figure class="${cls}"><img src="file://${path.join(SHOTS, file)}"><figcaption>${caption}</figcaption></figure>` : `<p class="warn">[missing screenshot ${file}]</p>`;

function render({ lang, title, subtitle, audience, sections, labels }) {
  const dir = lang === 'ar' ? 'rtl' : 'ltr';
  const toc = sections.map((s, i) => `<li>${i + 1}. ${s.h}</li>`).join('');
  return `<!doctype html><html lang="${lang}" dir="${dir}"><head><meta charset="utf-8"><style>${CSS}</style></head><body dir="${dir}">
  <div class="cover"><div class="brand"><div class="logo">⊕</div>Smart Business Hub Web Pro</div>
  <h1>${title}</h1><div class="sub">${subtitle}</div>
  <div class="meta">${labels.version} ${VERSION} · ${labels.product} SBH-001 · ${audience}<br>${labels.shots}</div>
  <h3 style="margin-top:40px">${labels.contents}</h3><ol class="toc" style="list-style:none;padding:0">${toc}</ol></div>
  ${sections.map((s, i) => `<h2 ${i && s.newPage ? 'class="pb"' : ''}>${i + 1}. ${s.h}</h2>${s.body}`).join('\n')}
  </body></html>`;
}

const docs = require('./manual-content.cjs')({ img });

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  const browser = await chromium.launch();
  const page = await browser.newPage();
  for (const d of docs) {
    const html = render(d);
    const htmlPath = path.join(OUT, d.file.replace(/\.pdf$/, '.html'));
    fs.writeFileSync(htmlPath, html);
    await page.goto('file://' + htmlPath, { waitUntil: 'load' });
    await page.evaluate(() => document.fonts.ready);
    await page.pdf({
      path: path.join(OUT, d.file), format: 'A4', printBackground: true, displayHeaderFooter: true,
      headerTemplate: '<span></span>',
      footerTemplate: `<div style="font-size:7pt;color:#8a93a0;width:100%;padding:0 15mm;display:flex;justify-content:space-between;font-family:sans-serif"><span>${d.footer}</span><span><span class="pageNumber"></span> / <span class="totalPages"></span></span></div>`,
      margin: { top: '16mm', bottom: '18mm', left: '15mm', right: '15mm' },
    });
    fs.unlinkSync(htmlPath);
    console.log('built', d.file);
  }
  await browser.close();
})();
