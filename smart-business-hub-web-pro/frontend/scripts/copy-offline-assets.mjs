// Copies the offline PDF reader (pdf.js) and OCR engine (tesseract.js + Arabic/English language data) into public/,
// so the Smart PDF Menu Import works with no internet connection. Runs automatically before `dev` and `build`.
import { cpSync, mkdirSync, existsSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
const root = dirname(dirname(new URL(import.meta.url).pathname));
const pkg = (name) => dirname(require.resolve(name + '/package.json'));

const pdf = pkg('pdfjs-dist'), tjs = pkg('tesseract.js'), core = pkg('tesseract.js-core');
const out = join(root, 'public');
for (const d of ['pdfjs', 'ocr']) rmSync(join(out, d), { recursive: true, force: true });
mkdirSync(join(out, 'pdfjs'), { recursive: true });
mkdirSync(join(out, 'ocr', 'lang'), { recursive: true });

cpSync(join(pdf, 'build', 'pdf.worker.min.mjs'), join(out, 'pdfjs', 'pdf.worker.min.mjs'));
for (const d of ['cmaps', 'standard_fonts', 'wasm', 'iccs']) if (existsSync(join(pdf, d))) cpSync(join(pdf, d), join(out, 'pdfjs', d), { recursive: true });

cpSync(join(tjs, 'dist', 'worker.min.js'), join(out, 'ocr', 'worker.min.js'));
for (const f of ['tesseract-core-lstm.wasm.js', 'tesseract-core-simd-lstm.wasm.js', 'tesseract-core-relaxedsimd-lstm.wasm.js',]) {
  if (existsSync(join(core, f))) cpSync(join(core, f), join(out, 'ocr', f));
}
for (const l of ['eng', 'ara']) cpSync(join(pkg('@tesseract.js-data/' + l), '4.0.0_best_int', l + '.traineddata.gz'), join(out, 'ocr', 'lang', l + '.traineddata.gz'));
console.log('Offline PDF/OCR assets copied to public/pdfjs and public/ocr');
