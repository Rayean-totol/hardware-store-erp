import { useEffect, useRef, useState } from 'react';
import { Download, Images, Search, Upload } from 'lucide-react';
import { unzipSync } from 'fflate';
import { useI18n } from '../i18n';
import { api, download, type Page } from '../lib/api';
import { errMsg, useDebounced } from '../lib/hooks';
import { Alert, Confirm, Field, Input, Modal, Select, useToast } from '../components/ui';
import { compressImage } from '../lib/menuReader';
import { attachImage, isImageExists, matchImages, type ImageTarget, type MatchCandidate } from '../lib/imageApply';

interface Img { key: string; fileName: string; blob: Blob; url: string }
interface Row extends Img {
  status: 'matched' | 'ambiguous' | 'none';
  matches: MatchCandidate[];
  pick: MatchCandidate | null;
  include: boolean;
  replace: boolean;          // explicit approval to replace an existing image
  result?: 'done' | 'skipped' | 'error';
  message?: string;
  mapped?: boolean;          // matched through the mapping sheet
}
interface MapRow { imageFilename: string; sku?: string | null; barcode?: string | null; name?: string | null }

const IMG_RE = /\.(jpe?g|png|webp)$/i;
const MAX_FILE = 15 * 1024 * 1024;
const mime = (n: string) => (/\.png$/i.test(n) ? 'image/png' : /\.webp$/i.test(n) ? 'image/webp' : 'image/jpeg');

/** Reads image files, and image files inside ZIP packages, in the browser. */
export async function collectImages(files: File[], onSkip: (name: string, why: string) => void): Promise<{ fileName: string; blob: Blob }[]> {
  const out: { fileName: string; blob: Blob }[] = [];
  for (const f of files) {
    if (/\.zip$/i.test(f.name)) {
      let entries: Record<string, Uint8Array>;
      try { entries = unzipSync(new Uint8Array(await f.arrayBuffer()), { filter: (e) => IMG_RE.test(e.name) && !e.name.startsWith('__MACOSX/') && e.originalSize <= MAX_FILE }); }
      catch { onSkip(f.name, 'zip'); continue; }
      for (const [path, data] of Object.entries(entries)) {
        const name = path.split('/').pop()!;
        if (!name || name.startsWith('.')) continue;
        out.push({ fileName: name, blob: new Blob([data as BlobPart], { type: mime(name) }) });
      }
    } else if (IMG_RE.test(f.name)) {
      if (f.size > MAX_FILE) onSkip(f.name, 'size'); else out.push({ fileName: f.name, blob: f });
    } else onSkip(f.name, 'type');
  }
  return out;
}

export default function ImageImport() {
  const { t } = useI18n();
  const toast = useToast();
  const [target, setTarget] = useState<ImageTarget>('products');
  const [files, setFiles] = useState<File[]>([]);
  const [sheet, setSheet] = useState<File | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [skipped, setSkipped] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null);
  const [err, setErr] = useState('');
  const [manual, setManual] = useState<string | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [filter, setFilter] = useState<'all' | 'matched' | 'review'>('all');
  const urls = useRef<string[]>([]);
  useEffect(() => () => { urls.current.forEach((u) => URL.revokeObjectURL(u)); }, []);

  const analyse = async () => {
    setErr(''); setBusy(true); setRows([]); setProgress(null);
    urls.current.forEach((u) => URL.revokeObjectURL(u)); urls.current = [];
    const skips: string[] = [];
    try {
      const imgs = await collectImages(files, (n, why) => skips.push(`${n}: ${t(('img.skip.' + why) as any)}`));
      if (!imgs.length) throw new Error(t('img.noImages'));
      let mapping: MapRow[] = [];
      if (sheet) {
        const fd = new FormData(); fd.append('file', sheet);
        mapping = (await api.upload<{ rows: MapRow[] }>('/images/mapping', fd)).rows;
        const names = new Set(imgs.map((i) => i.fileName.toLowerCase()));
        for (const m of mapping) if (!names.has(m.imageFilename.toLowerCase())) skips.push(`${m.imageFilename}: ${t('img.skip.missing')}`);
      }
      const byFile = new Map(mapping.map((m) => [m.imageFilename.toLowerCase(), m]));
      const list: Img[] = imgs.map((i, n) => {
        const url = URL.createObjectURL(i.blob); urls.current.push(url);
        return { key: 'i' + n, fileName: i.fileName, blob: i.blob, url };
      });
      const res = await matchImages(target, list.map((i) => {
        const m = byFile.get(i.fileName.toLowerCase());
        return { key: i.key, fileName: i.fileName, sku: m?.sku || undefined, barcode: m?.barcode || undefined, name: m?.name || undefined };
      }));
      const byKey = new Map(res.map((r) => [r.key, r]));
      // One product should not receive two images in the same run: later duplicates are left for review.
      const taken = new Set<number>();
      setRows(list.map((i) => {
        const r = byKey.get(i.key)!;
        const pick = r.status === 'matched' ? r.matches[0] : null;
        const dup = pick ? taken.has(pick.id) : false;
        if (pick && !dup) taken.add(pick.id);
        return { ...i, status: dup ? 'ambiguous' : r.status, matches: r.matches, pick: dup ? null : pick, include: !!pick && !dup && !pick.imagePath, replace: false, mapped: byFile.has(i.fileName.toLowerCase()) };
      }));
      setSkipped(skips);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };

  const upd = (key: string, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const ready = rows.filter((r) => r.include && r.pick && !r.result && (!r.pick.imagePath || r.replace));
  const replaceCount = ready.filter((r) => r.pick!.imagePath).length;

  const apply = async () => {
    setBusy(true); setErr('');
    let done = 0;
    setProgress({ done: 0, total: ready.length });
    for (const r of ready) {
      try {
        const blob = await compressImage(r.blob);
        await attachImage(target, r.pick!.id, blob, r.fileName, r.replace);
        upd(r.key, { result: 'done', message: '' });
      } catch (e) {
        upd(r.key, { result: isImageExists(e) ? 'skipped' : 'error', message: errMsg(e) });
      }
      setProgress({ done: ++done, total: ready.length });
    }
    setBusy(false); toast(t('saved'));
  };

  const reportCsv = () => {
    const q = (s: string) => '"' + String(s ?? '').replace(/"/g, '""') + '"';
    const lines = ['file,status,matched_by,product_id,sku,name,result,message',
      ...rows.map((r) => [r.fileName, r.status, r.pick?.by ?? '', r.pick?.id ?? '', r.pick?.sku ?? '', r.pick?.name ?? '', r.result ?? (r.include ? 'pending' : 'not selected'), r.message ?? ''].map((x) => q(String(x))).join(',')),
      ...skipped.map((s) => [s, 'skipped', '', '', '', '', 'skipped', ''].map(q).join(','))];
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv' }));
    a.download = 'image-import-report.csv'; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000);
  };

  const shown = rows.filter((r) => filter === 'all' || (filter === 'matched' ? r.pick : !r.pick || r.status !== 'matched'));
  const errorsN = rows.filter((r) => r.result === 'error').length;

  return (
    <div className="stack">
      <Alert kind="info">{t('img.intro')}</Alert>
      <div className="card grid4" style={{ alignItems: 'end' }}>
        <Field label={t('imp.target')}><Select value={target} onChange={(e) => { setTarget(e.target.value as ImageTarget); setRows([]); }}>
          <option value="products">{t('imp.toProducts')}</option><option value="master">{t('imp.toLibrary')}</option></Select></Field>
        <Field label={t('img.files')} hint={t('img.filesHint')}>
          <input className="input" type="file" multiple accept=".jpg,.jpeg,.png,.webp,.zip,image/jpeg,image/png,image/webp,application/zip" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} />
        </Field>
        <Field label={t('img.sheet')} hint={t('img.sheetHint')}>
          <input className="input" type="file" accept=".xlsx,.csv,.tsv,.txt" onChange={(e) => setSheet(e.target.files?.[0] ?? null)} />
        </Field>
        <div className="row">
          <button className="btn primary" disabled={!files.length || busy} onClick={() => void analyse()}><Images size={16} />{t('img.match')}</button>
          <button className="btn" onClick={() => void download('/import/templates/images', 'images-import-template.xlsx')}><Download size={16} />{t('imp.tplImages')}</button>
        </div>
      </div>
      {err && <Alert kind="err">{err}</Alert>}
      {skipped.length > 0 && <Alert kind="warn"><b>{t('img.skippedN', { n: skipped.length })}</b><ul>{skipped.slice(0, 20).map((s, i) => <li key={i}>{s}</li>)}</ul></Alert>}
      {rows.length > 0 && (
        <>
          <div className="row">
            <span className="badge ok">{t('img.matched')}: {rows.filter((r) => r.pick).length}</span>
            <span className="badge warn">{t('img.review')}: {rows.filter((r) => !r.pick).length}</span>
            <span className="badge info">{t('img.hasImage')}: {rows.filter((r) => r.pick?.imagePath).length}</span>
            <div className="chips">
              {(['all', 'matched', 'review'] as const).map((f) => <button key={f} className={'chip ' + (filter === f ? 'on' : '')} onClick={() => setFilter(f)}>{t(('img.f.' + f) as any)}</button>)}
            </div>
            <div className="grow" />
            <button className="btn" onClick={reportCsv}><Download size={16} />{t('img.report')}</button>
            <button className="btn primary" disabled={busy || !ready.length} onClick={() => setConfirm(true)}><Upload size={16} />{t('img.apply', { n: ready.length })}</button>
          </div>
          {progress && (
            <div className="stack" style={{ gap: 4 }}>
              <progress max={progress.total} value={progress.done} style={{ width: '100%' }} />
              <span className="small muted">{t('img.progress', { done: progress.done, total: progress.total })}{errorsN ? ' · ' + t('img.errorsN', { n: errorsN }) : ''}</span>
            </div>
          )}
          <div className="img-table">
            {shown.map((r) => (
              <div key={r.key} className={'img-row card' + (r.result === 'error' ? ' warn' : '')}>
                <input type="checkbox" aria-label={t('menu.selectItem')} checked={r.include} disabled={!r.pick || !!r.result} onChange={(e) => upd(r.key, { include: e.target.checked })} />
                <img src={r.url} alt="" className="img-thumb" />
                <div className="grow stack" style={{ gap: 2, minWidth: 0 }}>
                  <b className="mono small" style={{ overflowWrap: 'anywhere' }}>{r.fileName}</b>
                  {r.pick ? (
                    <span>→ <b>{r.pick.sku ? r.pick.sku + ' · ' : ''}{r.pick.name}</b> <span className="small muted">({r.mapped ? t('img.bySheet') + ': ' : ''}{r.pick.by})</span></span>
                  ) : <span className="small" style={{ color: 'var(--warn)' }}>{r.status === 'ambiguous' ? t('img.ambiguous') : t('img.noMatch')}</span>}
                  {r.status === 'ambiguous' && !r.result && (
                    <Select value={r.pick?.id ?? ''} onChange={(e) => { const m = r.matches.find((x) => x.id === Number(e.target.value)) ?? null; upd(r.key, { pick: m, include: !!m && !m.imagePath, replace: false }); }}>
                      <option value="">{t('img.choose')}</option>
                      {r.matches.map((m) => <option key={m.id} value={m.id}>{(m.sku ? m.sku + ' · ' : '') + m.name}</option>)}
                    </Select>
                  )}
                  {r.pick?.imagePath && !r.result && (
                    <label className="row small" style={{ gap: 6 }}>
                      <img src={'/api/images/products/' + r.pick.imagePath} alt="" className="img-thumb sm" />
                      <input type="checkbox" checked={r.replace} onChange={(e) => upd(r.key, { replace: e.target.checked, include: e.target.checked || r.include })} />
                      {t('img.replaceApprove')}
                    </label>
                  )}
                  {r.result === 'done' && <span className="badge ok">{t('img.done')}</span>}
                  {r.result && r.result !== 'done' && <span className="badge err">{r.message}</span>}
                </div>
                {!r.result && <button className="btn sm" onClick={() => setManual(r.key)}><Search size={14} />{t('img.manual')}</button>}
              </div>
            ))}
          </div>
        </>
      )}
      {manual && <ManualMatch target={target} onClose={() => setManual(null)} onPick={(m) => { upd(manual, { pick: m, status: 'matched', include: !m.imagePath, replace: false, mapped: false }); setManual(null); }} />}
      {confirm && <Confirm text={t('img.confirm', { n: ready.length, r: replaceCount })} onYes={() => void apply()} onClose={() => setConfirm(false)} />}
    </div>
  );
}

function ManualMatch({ target, onClose, onPick }: { target: ImageTarget; onClose: () => void; onPick: (m: MatchCandidate) => void }) {
  const { t } = useI18n();
  const [q, setQ] = useState('');
  const dq = useDebounced(q, 250);
  const [items, setItems] = useState<MatchCandidate[]>([]);
  useEffect(() => {
    if (dq.trim().length < 2) { setItems([]); return; }
    const url = target === 'products' ? '/products?size=30&q=' : '/master-products?size=30&q=';
    api.get<Page<any>>(url + encodeURIComponent(dq.trim())).then((r) => setItems(r.items.map((p) => ({ id: p.id, sku: p.sku ?? null, name: p.nameEn, nameAr: p.nameAr, imagePath: p.imagePath, by: 'manual' })))).catch(() => setItems([]));
  }, [dq, target]);
  return (
    <Modal title={t('img.manual')} onClose={onClose}>
      <div className="stack">
        <Input autoFocus value={q} placeholder={t('search')} onChange={(e) => setQ(e.target.value)} />
        {items.map((m) => (
          <button key={m.id} className="btn" style={{ justifyContent: 'start' }} onClick={() => onPick(m)}>
            {m.imagePath ? <img src={'/api/images/products/' + m.imagePath} alt="" className="img-thumb sm" /> : null}
            {(m.sku ? m.sku + ' · ' : '') + m.name}{m.nameAr ? ' · ' + m.nameAr : ''}
          </button>
        ))}
        {dq.trim().length >= 2 && !items.length && <div className="empty">{t('noData')}</div>}
      </div>
    </Modal>
  );
}
