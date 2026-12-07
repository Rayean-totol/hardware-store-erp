import { useEffect, useMemo, useRef, useState } from 'react';
import { Crop, ImageOff, ImagePlus, Plus, ScanText, Trash2, Upload, CheckSquare, Square, AlertTriangle } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api } from '../lib/api';
import { errMsg } from '../lib/hooks';
import { Alert, Confirm, Field, Input, Modal, Select, useToast } from '../components/ui';
import { matchPhotos, parseMenuLines, sizesColumn, type Box, type MenuItem } from '../lib/menuParse';
import { compressImage, cropToBlob, OcrEngine, openPdf, scanImage, scanPdfPage, type PageScan } from '../lib/menuReader';
import { attachImage, isImageExists, matchImages, type ImageTarget } from '../lib/imageApply';

interface Photo { id: string; page: number; box: Box; blob: Blob; url: string; manual?: boolean }
interface PageView { page: number; url: string; w: number; h: number; scanned: boolean; ocrConf: number | null; label: string; canvas: HTMLCanvasElement }
interface Row extends MenuItem { selected: boolean; photoId: string | null; status?: 'new' | 'duplicate' | 'error'; messages?: string[]; sameName?: boolean }

const BLOCKING = ['name', 'price', 'sizeNames'];
const issueKey: Record<string, MessageKey> = {
  name: 'menu.issue.name', price: 'menu.issue.price', sizeNames: 'menu.issue.sizeNames', priceRange: 'menu.issue.priceRange', lowConfidence: 'menu.issue.lowConfidence',
};

/** Recomputes the blocking issues after the user edited an item (warnings stay until the user removes them). */
function recheck(r: Row): Row {
  const issues = r.issues.filter((i) => !BLOCKING.includes(i));
  if (!r.name.trim() && !r.nameAr.trim()) issues.push('name');
  if (!r.sizes.length && !/^\d{1,6}(\.\d{1,2})?$/.test(r.price.trim())) issues.push('price');
  if (r.sizes.length && r.sizes.some((s) => (!s.name.trim() && !s.nameAr.trim()) || !/^\d{1,6}(\.\d{1,2})?$/.test(s.price.trim()))) issues.push('sizeNames');
  return { ...r, issues };
}

export default function MenuImport() {
  const { t } = useI18n();
  const toast = useToast();
  const [target, setTarget] = useState<ImageTarget>('products');
  const [files, setFiles] = useState<File[]>([]);
  const [pages, setPages] = useState<PageView[]>([]);
  const [rows, setRows] = useState<Row[]>([]);
  const [photos, setPhotos] = useState<Photo[]>([]);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState('');
  const [err, setErr] = useState('');
  const [cur, setCur] = useState<string | null>(null);
  const [viewPage, setViewPage] = useState(1);
  const [cropFor, setCropFor] = useState<string | null>(null);
  const [photoPick, setPhotoPick] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<{ text: string; yes: () => void } | null>(null);
  const [report, setReport] = useState<{ created: number; skipped: number; photos: number; errors: string[] } | null>(null);
  const [onlyIssues, setOnlyIssues] = useState(false);
  const urls = useRef<string[]>([]);
  useEffect(() => () => { urls.current.forEach((u) => URL.revokeObjectURL(u)); }, []);
  const keepUrl = (b: Blob) => { const u = URL.createObjectURL(b); urls.current.push(u); return u; };

  const read = async () => {
    setErr(''); setReport(null); setBusy(true); setRows([]); setPhotos([]); setPages([]);
    const ocr = new OcrEngine((p) => setStatus(t('menu.ocrProgress', { p: Math.round(p * 100) })));
    const allRows: Row[] = [], allPhotos: Photo[] = [], allPages: PageView[] = [];
    let pageNo = 0;
    try {
      for (const f of files) {
        const scans: { scan: PageScan; label: string }[] = [];
        if (f.type === 'application/pdf' || f.name.toLowerCase().endsWith('.pdf')) {
          const doc = await openPdf(await f.arrayBuffer());
          if (doc.numPages > 60) throw new Error(t('menu.tooManyPages'));
          for (let n = 1; n <= doc.numPages; n++) {
            pageNo++;
            setStatus(t('menu.readingPage', { file: f.name, n, total: doc.numPages }));
            const s = await scanPdfPage(doc, n, ocr, () => setStatus(t('menu.ocrPage', { file: f.name, n })));
            scans.push({ scan: { ...s, page: pageNo, lines: s.lines.map((l) => ({ ...l, page: pageNo })) }, label: `${f.name} · ${n}` });
          }
          await doc.loadingTask.destroy();
        } else if (/^image\/(jpeg|png|webp)$/.test(f.type) || /\.(jpe?g|png|webp)$/i.test(f.name)) {
          pageNo++;
          setStatus(t('menu.ocrPage', { file: f.name, n: 1 }));
          scans.push({ scan: await scanImage(f, pageNo, ocr, () => {}), label: f.name });
        } else throw new Error(t('menu.badFile', { file: f.name }));

        for (const { scan, label } of scans) {
          const pageBlob = await new Promise<Blob>((res) => scan.canvas.toBlob((b) => res(b!), 'image/jpeg', 0.8));
          allPages.push({ page: scan.page, url: keepUrl(pageBlob), w: scan.canvas.width, h: scan.canvas.height, scanned: scan.scanned, ocrConf: scan.ocrConf, label, canvas: scan.canvas });
          const items = parseMenuLines(scan.lines, { idPrefix: 'p' + scan.page });
          const pagePhotos: Photo[] = [];
          for (const [i, b] of scan.photos.entries()) {
            const blob = await cropToBlob(scan.canvas, b);
            pagePhotos.push({ id: `ph-${scan.page}-${i}`, page: scan.page, box: b, blob, url: keepUrl(blob) });
          }
          const m = matchPhotos(items, pagePhotos);
          allPhotos.push(...pagePhotos);
          for (const it of items) {
            const blocking = it.issues.some((x) => BLOCKING.includes(x)) || it.issues.length > 0;
            allRows.push({ ...it, selected: !blocking, photoId: m.get(it.id) ?? null });
          }
        }
      }
      setPages(allPages); setPhotos(allPhotos); setRows(allRows); setViewPage(allPages[0]?.page ?? 1);
      setStatus(t('menu.readDone', { items: allRows.length, photos: allPhotos.length, pages: allPages.length }));
      if (allRows.length) await validate(allRows);
    } catch (e) { setErr(errMsg(e)); setStatus(''); } finally { await ocr.close(); setBusy(false); }
  };

  const toImportRow = (r: Row) => ({
    name_en: r.name.trim() || r.nameAr.trim(), name_ar: r.nameAr.trim(), category: r.category.trim(), description: r.description.trim(),
    selling_price: r.sizes.length ? '' : r.price.trim(), sizes: r.sizes.length ? sizesColumn(r.sizes) : '', track_stock: 'no',
  });

  const validate = async (list = rows) => {
    try {
      const res = await api.post<{ rows: { status: Row['status']; errors: string[]; warnings: string[] }[] }>('/import/validate', { target, rows: list.map(toImportRow) });
      setRows(list.map((r, i) => ({ ...r, status: res.rows[i].status, messages: [...res.rows[i].errors, ...res.rows[i].warnings], sameName: res.rows[i].warnings.some((w) => /same name/i.test(w)), selected: r.selected && res.rows[i].status === 'new' && res.rows[i].warnings.length === 0 })));
    } catch (e) { setErr(errMsg(e)); }
  };

  const upd = (id: string, patch: Partial<Row>) => setRows((rs) => rs.map((r) => (r.id === id ? recheck({ ...r, ...patch, status: undefined, sameName: false }) : r)));
  const importable = (r: Row) => r.status === 'new' && !r.issues.some((x) => BLOCKING.includes(x));
  const selected = rows.filter((r) => r.selected && importable(r));
  const allOn = rows.length > 0 && rows.filter(importable).every((r) => r.selected);
  const shown = useMemo(() => rows.filter((r) => !onlyIssues || r.issues.length || r.status !== 'new'), [rows, onlyIssues]);
  const photoOf = (r: Row) => photos.find((p) => p.id === r.photoId);
  const page = pages.find((p) => p.page === viewPage);

  const doImport = async () => {
    setBusy(true); setErr('');
    const list = selected;
    const errors: string[] = [];
    let photosDone = 0;
    try {
      const res = await api.post<{ created: number; skipped: number; results: { line: number; status: string; id: number | null }[] }>('/import/commit', { target, rows: list.map(toImportRow) });
      for (const r of res.results) {
        const row = list[r.line - 2];
        const ph = row && photoOf(row);
        if (r.status !== 'created' || !r.id || !ph) continue;
        setStatus(t('menu.uploadingPhotos', { n: photosDone + 1 }));
        try { await attachImage(target, r.id, await compressImage(ph.blob), row.name || row.nameAr); photosDone++; }
        catch (e) { errors.push(`${row.name || row.nameAr}: ${errMsg(e)}`); }
      }
      setReport({ created: res.created, skipped: res.skipped, photos: photosDone, errors });
      const done = new Set(list.map((r) => r.id));
      setRows((rs) => rs.filter((r) => !done.has(r.id)));
      setStatus(''); toast(t('saved'));
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };

  /** Duplicate: the photo may be attached to the EXISTING product, but only after the user confirms (and again to replace). */
  const photoToExisting = async (r: Row) => {
    const ph = photoOf(r); if (!ph) return;
    try {
      const [m] = await matchImages(target, [{ key: r.id, fileName: 'x.jpg', name: r.name || r.nameAr }]);
      if (m.status !== 'matched') { toast(m.status === 'none' ? t('img.noMatch') : t('img.ambiguous'), true); return; }
      const c = m.matches[0];
      const go = async (replace: boolean) => {
        try { await attachImage(target, c.id, await compressImage(ph.blob), c.name, replace); toast(t('saved')); upd(r.id, { selected: false }); }
        catch (e) {
          if (isImageExists(e) && !replace) setConfirm({ text: t('img.replaceConfirm', { name: c.name }), yes: () => void go(true) });
          else toast(errMsg(e), true);
        }
      };
      setConfirm({ text: t('menu.photoToExisting', { name: c.name }), yes: () => void go(false) });
    } catch (e) { toast(errMsg(e), true); }
  };

  const addManual = () => {
    const id = 'manual-' + Date.now();
    setRows((rs) => [...rs, recheck({ id, page: viewPage, box: { x: 0, y: 0, w: 0, h: 0 }, name: '', nameAr: '', price: '', sizes: [], category: '', description: '', conf: 100, issues: [], source: '', selected: false, photoId: null })]);
    setCur(id);
  };

  return (
    <div className="stack">
      <Alert kind="info">{t('menu.intro')}</Alert>
      <div className="card grid3" style={{ alignItems: 'end' }}>
        <Field label={t('imp.target')}><Select value={target} onChange={(e) => { setTarget(e.target.value as ImageTarget); setRows((rs) => rs.map((r) => ({ ...r, status: undefined }))); }}>
          <option value="products">{t('imp.toProducts')}</option><option value="master">{t('imp.toLibrary')}</option></Select></Field>
        <Field label={t('menu.files')} hint={t('menu.filesHint')}>
          <input className="input" type="file" multiple accept=".pdf,.jpg,.jpeg,.png,.webp,application/pdf,image/jpeg,image/png,image/webp" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} />
        </Field>
        <button className="btn primary" disabled={!files.length || busy} onClick={() => void read()}><ScanText size={16} />{t('menu.read')}</button>
      </div>
      {status && <div className="small muted" role="status">{busy && <span className="spinner" />} {status}</div>}
      {err && <Alert kind="err">{err}</Alert>}
      {report && (
        <Alert kind={report.errors.length ? 'warn' : 'ok'}>
          {t('menu.report', { created: report.created, skipped: report.skipped, photos: report.photos })}
          {report.errors.length > 0 && <ul>{report.errors.map((e, i) => <li key={i}>{e}</li>)}</ul>}
        </Alert>
      )}

      {pages.length > 0 && (
        <div className="menu-review">
          <section className="card menu-page">
            <div className="row">
              <Select value={viewPage} onChange={(e) => setViewPage(Number(e.target.value))} aria-label={t('menu.page')}>
                {pages.map((p) => <option key={p.page} value={p.page}>{p.label}{p.scanned ? ' · OCR ' + (p.ocrConf ?? '?') + '%' : ''}</option>)}
              </Select>
              {cropFor && <span className="badge warn"><Crop size={12} /> {t('menu.cropHint')}</span>}
              {cropFor && <button className="btn sm" onClick={() => setCropFor(null)}>{t('cancel')}</button>}
            </div>
            {page && (
              <PageCanvas page={page} rows={rows.filter((r) => r.page === page.page)} photos={photos.filter((p) => p.page === page.page)} current={cur}
                cropping={!!cropFor} onPick={(id) => setCur(id)}
                onCrop={async (box) => {
                  const blob = await cropToBlob(page.canvas, box);
                  const ph: Photo = { id: 'man-' + Date.now(), page: page.page, box, blob, url: keepUrl(blob), manual: true };
                  setPhotos((ps) => [...ps, ph]); upd(cropFor!, { photoId: ph.id }); setCropFor(null);
                }} />
            )}
            <div className="small muted">{t('menu.legend')}</div>
          </section>

          <section className="menu-items">
            <div className="row">
              <button className="btn sm" onClick={() => setRows((rs) => rs.map((r) => ({ ...r, selected: !allOn && importable(r) })))}>
                {allOn ? <CheckSquare size={14} /> : <Square size={14} />}{t('menu.selectAll')}</button>
              <label className="row small" style={{ gap: 4 }}><input type="checkbox" checked={onlyIssues} onChange={(e) => setOnlyIssues(e.target.checked)} />{t('menu.onlyIssues')}</label>
              <div className="grow" />
              <button className="btn sm" onClick={addManual}><Plus size={14} />{t('menu.addItem')}</button>
              <button className="btn sm" disabled={busy} onClick={() => void validate()}>{t('menu.check')}</button>
              <button className="btn primary" disabled={busy || !selected.length || rows.some((r) => r.status === undefined)}
                onClick={() => setConfirm({ text: t('menu.importConfirm', { n: selected.length, photos: selected.filter((r) => r.photoId).length }), yes: () => void doImport() })}>
                <Upload size={16} />{t('menu.import', { n: selected.length })}</button>
            </div>
            <div className="small muted">{t('menu.counts', { total: rows.length, sel: selected.length, issues: rows.filter((r) => r.issues.length).length, dups: rows.filter((r) => r.status === 'duplicate' || r.sameName).length })}</div>
            <div className="menu-list">
              {shown.map((r) => {
                const ph = photoOf(r);
                return (
                  <div key={r.id} className={'menu-item card' + (cur === r.id ? ' on' : '') + (r.issues.length || r.status === 'error' ? ' warn' : '')} onClick={() => { setCur(r.id); setViewPage(r.page); }}>
                    <div className="menu-item-head">
                      <input type="checkbox" aria-label={t('menu.selectItem')} checked={r.selected} disabled={!importable(r)} onChange={(e) => upd(r.id, { selected: e.target.checked })} onClick={(e) => e.stopPropagation()} />
                      <button className="menu-thumb" title={t('menu.photo')} onClick={(e) => { e.stopPropagation(); setPhotoPick(r.id); }}>
                        {ph ? <img src={ph.url} alt="" /> : <ImageOff size={22} />}
                      </button>
                      <div className="grow stack" style={{ gap: 4 }}>
                        <div className="grid2">
                          <Input value={r.name} placeholder={t('nameEn')} aria-label={t('nameEn')} onChange={(e) => upd(r.id, { name: e.target.value })} />
                          <Input dir="rtl" value={r.nameAr} placeholder={t('nameAr')} aria-label={t('nameAr')} onChange={(e) => upd(r.id, { nameAr: e.target.value })} />
                        </div>
                        <div className="grid3">
                          {r.sizes.length === 0
                            ? <Input inputMode="decimal" value={r.price} placeholder={t('price')} aria-label={t('price')} onChange={(e) => upd(r.id, { price: e.target.value })} />
                            : <span className="small muted" style={{ alignSelf: 'center' }}>{t('menu.sizesN', { n: r.sizes.length })}</span>}
                          <Input value={r.category} placeholder={t('category')} aria-label={t('category')} onChange={(e) => upd(r.id, { category: e.target.value })} />
                          <Input value={r.description} placeholder={t('description')} aria-label={t('description')} onChange={(e) => upd(r.id, { description: e.target.value })} />
                        </div>
                        {r.sizes.map((s, i) => (
                          <div key={i} className="row" style={{ flexWrap: 'nowrap' }}>
                            <Input value={s.name} placeholder={t('cafe.size') + ' (EN)'} aria-label={t('cafe.size')} onChange={(e) => upd(r.id, { sizes: r.sizes.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)) })} />
                            <Input dir="rtl" value={s.nameAr} placeholder={t('cafe.size') + ' (AR)'} aria-label={t('cafe.size') + ' AR'} onChange={(e) => upd(r.id, { sizes: r.sizes.map((x, j) => (j === i ? { ...x, nameAr: e.target.value } : x)) })} />
                            <Input inputMode="decimal" style={{ maxWidth: 100 }} value={s.price} aria-label={t('price')} onChange={(e) => upd(r.id, { sizes: r.sizes.map((x, j) => (j === i ? { ...x, price: e.target.value } : x)) })} />
                            <button className="icon-btn" aria-label={t('delete')} onClick={() => upd(r.id, { sizes: r.sizes.filter((_, j) => j !== i), price: r.sizes.length === 2 ? r.sizes.find((_, j) => j !== i)!.price : r.price })}><Trash2 size={14} /></button>
                          </div>
                        ))}
                        <div className="row small" style={{ gap: 6 }}>
                          <button className="btn sm" onClick={() => upd(r.id, { sizes: [...(r.sizes.length ? r.sizes : r.price ? [{ name: '', nameAr: '', price: r.price }] : []), { name: '', nameAr: '', price: '' }], price: '' })}><Plus size={12} />{t('cafe.size')}</button>
                          {r.status === 'new' && !r.sameName && <span className="badge ok">{t('imp.ok')}</span>}
                          {r.status === 'new' && r.sameName && <span className="badge warn">{t('menu.possibleDup')}</span>}
                          {r.status === 'duplicate' && <span className="badge warn">{t('imp.duplicate')}</span>}
                          {r.status === 'error' && <span className="badge err">{t('imp.error')}</span>}
                          {r.status === undefined && <span className="badge">{t('menu.unchecked')}</span>}
                          {r.issues.map((x) => <span key={x} className={'badge ' + (BLOCKING.includes(x) ? 'err' : 'warn')}><AlertTriangle size={11} /> {t(issueKey[x] ?? 'menu.issue.lowConfidence')}</span>)}
                          {r.issues.some((x) => !BLOCKING.includes(x)) && <button className="btn sm" onClick={() => upd(r.id, { issues: r.issues.filter((x) => BLOCKING.includes(x)) })}>{t('menu.markChecked')}</button>}
                          {(r.status === 'duplicate' || r.sameName) && ph && <button className="btn sm" onClick={() => void photoToExisting(r)}>{t('menu.usePhotoExisting')}</button>}
                          <div className="grow" />
                          <button className="icon-btn" aria-label={t('delete')} onClick={() => setRows((rs) => rs.filter((x) => x.id !== r.id))}><Trash2 size={14} /></button>
                        </div>
                        {r.messages && r.messages.length > 0 && <div className="small" style={{ color: 'var(--warn)' }}>{r.messages.join(' · ')}</div>}
                        {r.source && <details className="small muted"><summary>{t('menu.sourceText')} {r.conf < 100 ? `(OCR ${r.conf}%)` : ''}</summary><pre className="menu-src">{r.source}</pre></details>}
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>
          </section>
        </div>
      )}

      {photoPick && (() => {
        const r = rows.find((x) => x.id === photoPick)!;
        const pagePhotos = photos.filter((p) => p.page === r.page);
        return (
          <Modal size="mid" title={t('menu.photo') + ' · ' + (r.name || r.nameAr)} onClose={() => setPhotoPick(null)}
            footer={<>
              <button className="btn" onClick={() => { upd(r.id, { photoId: null }); setPhotoPick(null); }}><ImageOff size={14} />{t('menu.noPhoto')}</button>
              <label className="btn"><ImagePlus size={14} />{t('upload')}<input type="file" hidden accept=".jpg,.jpeg,.png,.webp" onChange={(e) => {
                const f = e.target.files?.[0]; if (!f) return;
                const ph: Photo = { id: 'file-' + Date.now(), page: r.page, box: { x: 0, y: 0, w: 0, h: 0 }, blob: f, url: keepUrl(f), manual: true };
                setPhotos((ps) => [...ps, ph]); upd(r.id, { photoId: ph.id }); setPhotoPick(null);
              }} /></label>
              <button className="btn primary" onClick={() => { setCropFor(r.id); setViewPage(r.page); setPhotoPick(null); }}><Crop size={14} />{t('menu.cropManual')}</button>
            </>}>
            {pagePhotos.length === 0 ? <div className="empty">{t('menu.noPhotosFound')}</div> : (
              <div className="img-grid">
                {pagePhotos.map((p) => {
                  const usedBy = rows.find((x) => x.photoId === p.id && x.id !== r.id);
                  return (
                    <button key={p.id} className={'img-cell' + (r.photoId === p.id ? ' on' : '')} onClick={() => { upd(r.id, { photoId: p.id }); setPhotoPick(null); }}>
                      <img src={p.url} alt="" />
                      {usedBy && <span className="small muted">{t('menu.usedBy', { name: usedBy.name || usedBy.nameAr })}</span>}
                    </button>
                  );
                })}
              </div>
            )}
          </Modal>
        );
      })()}
      {confirm && <Confirm text={confirm.text} onYes={confirm.yes} onClose={() => setConfirm(null)} />}
    </div>
  );
}

/** The original page with item (blue) and photo (green) boxes; drag to crop a photo manually. */
function PageCanvas({ page, rows, photos, current, cropping, onPick, onCrop }: {
  page: PageView; rows: Row[]; photos: Photo[]; current: string | null; cropping: boolean; onPick: (id: string) => void; onCrop: (b: Box) => void;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const [drag, setDrag] = useState<{ x0: number; y0: number; x1: number; y1: number } | null>(null);
  const pct = (b: Box) => ({ left: (b.x / page.w) * 100 + '%', top: (b.y / page.h) * 100 + '%', width: (b.w / page.w) * 100 + '%', height: (b.h / page.h) * 100 + '%' });
  const pos = (e: React.PointerEvent) => {
    const r = ref.current!.getBoundingClientRect();
    return { x: Math.max(0, Math.min(page.w, ((e.clientX - r.left) / r.width) * page.w)), y: Math.max(0, Math.min(page.h, ((e.clientY - r.top) / r.height) * page.h)) };
  };
  useEffect(() => {
    const it = rows.find((r) => r.id === current);
    if (it && ref.current) {
      const el = ref.current.querySelector(`[data-id="${it.id}"]`) as HTMLElement | null;
      el?.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
    }
  }, [current, rows]);
  return (
    <div className="menu-canvas" ref={ref} style={{ cursor: cropping ? 'crosshair' : 'default', touchAction: cropping ? 'none' : 'auto' }}
      onPointerDown={(e) => { if (!cropping) return; const p = pos(e); (e.target as HTMLElement).setPointerCapture?.(e.pointerId); setDrag({ x0: p.x, y0: p.y, x1: p.x, y1: p.y }); }}
      onPointerMove={(e) => { if (drag) { const p = pos(e); setDrag({ ...drag, x1: p.x, y1: p.y }); } }}
      onPointerUp={() => {
        if (!drag) return;
        const b = { x: Math.min(drag.x0, drag.x1), y: Math.min(drag.y0, drag.y1), w: Math.abs(drag.x1 - drag.x0), h: Math.abs(drag.y1 - drag.y0) };
        setDrag(null);
        if (b.w > 12 && b.h > 12) onCrop(b);
      }}>
      <img src={page.url} alt="" draggable={false} />
      {!cropping && photos.map((p) => <div key={p.id} className="menu-box photo" style={pct(p.box)} />)}
      {!cropping && rows.filter((r) => r.box.w > 0).map((r) => (
        <div key={r.id} data-id={r.id} className={'menu-box item' + (r.id === current ? ' on' : '') + (r.issues.length ? ' warn' : '')} style={pct(r.box)} onClick={() => onPick(r.id)} />
      ))}
      {drag && <div className="menu-box crop" style={pct({ x: Math.min(drag.x0, drag.x1), y: Math.min(drag.y0, drag.y1), w: Math.abs(drag.x1 - drag.x0), h: Math.abs(drag.y1 - drag.y0) })} />}
    </div>
  );
}
