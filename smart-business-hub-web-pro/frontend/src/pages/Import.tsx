import { useState } from 'react';
import { Download, Upload } from 'lucide-react';
import MenuImport from './MenuImport';
import ImageImport, { collectImages } from './ImageImport';
import { compressImage } from '../lib/menuReader';
import { attachImage } from '../lib/imageApply';
import { useI18n } from '../i18n';
import { api, download } from '../lib/api';
import { errMsg } from '../lib/hooks';
import { Alert, Field, Select, Table, Tabs, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';

interface Row { line: number; values: Record<string, string>; errors: string[]; warnings: string[]; status: 'new' | 'duplicate' | 'error' }

export default function Import() {
  const { t } = useI18n();
  const [tab, setTab] = useState<'sheet' | 'menu' | 'images'>('sheet');
  const tpl = (k: string) => () => void download('/import/templates/' + k, k + '-import-template.xlsx');
  return (
    <div className="stack">
      <PageHead title={t('imp.title')}>
        <button className="btn" onClick={() => void download('/import/template', 'product-import-template.csv')}><Download size={16} />{t('imp.template')}</button>
      </PageHead>
      <div className="row small">
        <span className="muted">{t('imp.templates')}:</span>
        <button className="btn sm" onClick={tpl('hardware')}><Download size={14} />{t('imp.tplHardware')}</button>
        <button className="btn sm" onClick={tpl('supermarket')}><Download size={14} />{t('imp.tplSupermarket')}</button>
        <button className="btn sm" onClick={tpl('cafeteria')}><Download size={14} />{t('imp.tplCafeteria')}</button>
        <button className="btn sm" onClick={tpl('images')}><Download size={14} />{t('imp.tplImages')}</button>
      </div>
      <Tabs value={tab} onChange={setTab} items={[{ id: 'sheet', label: t('imp.tabSheet') }, { id: 'menu', label: t('imp.tabMenu') }, { id: 'images', label: t('imp.tabImages') }]} />
      {tab === 'sheet' && <SheetImport />}
      {tab === 'menu' && <MenuImport />}
      {tab === 'images' && <ImageImport />}
    </div>
  );
}

function SheetImport() {
  const { t } = useI18n();
  const [images, setImages] = useState<File[]>([]);
  const [imgReport, setImgReport] = useState<string[]>([]);
  const toast = useToast();
  const [target, setTarget] = useState<'products' | 'master'>('products');
  const [file, setFile] = useState<File | null>(null);
  const [rows, setRows] = useState<Row[] | null>(null);
  const [summary, setSummary] = useState<{ total: number; ok: number; duplicates: number; errors: number } | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<string>('');
  const parse = async () => {
    if (!file) return;
    setErr(''); setResult(''); setBusy(true);
    try {
      const fd = new FormData(); fd.append('file', file);
      const r = await api.upload<{ rows: Row[]; summary: any }>('/import/parse?target=' + target, fd);
      setRows(r.rows); setSummary(r.summary);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const commit = async () => {
    if (!rows) return;
    setBusy(true); setErr('');
    try {
      const r = await api.post<{ created: number; skipped: number; results: { status: string; id: number | null; imageFilename: string | null }[] }>('/import/commit', { target, rows: rows.filter((x) => x.status === 'new').map((x) => x.values) });
      let msg = t('imp.done', { created: r.created, skipped: r.skipped });
      // Optional images named in the image_filename column: attached to the NEW products only.
      const wanted = r.results.filter((x) => x.status === 'created' && x.id && x.imageFilename);
      if (wanted.length && images.length) {
        const rep: string[] = [];
        const imgs = await collectImages(images, (n, why) => rep.push(`${n}: ${t(('img.skip.' + why) as any)}`));
        const byName = new Map(imgs.map((i) => [i.fileName.toLowerCase(), i.blob]));
        let ok = 0;
        for (const w of wanted) {
          const b = byName.get(w.imageFilename!.toLowerCase());
          if (!b) { rep.push(`${w.imageFilename}: ${t('img.skip.missing')}`); continue; }
          try { await attachImage(target, w.id!, await compressImage(b), w.imageFilename!); ok++; } catch (e) { rep.push(`${w.imageFilename}: ${errMsg(e)}`); }
        }
        msg += ' ' + t('imp.imagesDone', { n: ok });
        setImgReport(rep);
      } else if (wanted.length) msg += ' ' + t('imp.imagesLater', { n: wanted.length });
      setResult(msg); toast(t('saved')); setRows(null); setSummary(null); setFile(null);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const base = ['sku', 'name_en', 'name_ar', 'barcode', 'category', 'unit', 'purchase_price', 'selling_price', 'vat_rate'];
  const cols = [...base, ...['sizes', 'addons', 'image_filename'].filter((c) => rows?.some((r) => r.values[c]))];
  return (
    <div className="stack">
      <Alert kind="info">{t('imp.note')}</Alert>
      <div className="card grid4" style={{ alignItems: 'end' }}>
        <Field label={t('imp.target')}><Select value={target} onChange={(e) => { setTarget(e.target.value as any); setRows(null); }}><option value="products">{t('imp.toProducts')}</option><option value="master">{t('imp.toLibrary')}</option></Select></Field>
        <Field label={t('imp.file')}><input className="input" type="file" accept=".xlsx,.csv,.tsv,.txt" onChange={(e) => { setFile(e.target.files?.[0] ?? null); setRows(null); }} /></Field>
        <Field label={t('imp.images')} hint={t('imp.imagesHint')}><input className="input" type="file" multiple accept=".jpg,.jpeg,.png,.webp,.zip" onChange={(e) => setImages(Array.from(e.target.files ?? []))} /></Field>
        <button className="btn primary" disabled={!file || busy} onClick={() => void parse()}><Upload size={16} />{t('imp.preview')}</button>
      </div>
      {imgReport.length > 0 && <Alert kind="warn"><ul>{imgReport.map((x, i) => <li key={i}>{x}</li>)}</ul></Alert>}
      {err && <Alert kind="err">{err}</Alert>}
      {result && <Alert kind="ok">{result}</Alert>}
      {summary && rows && (
        <>
          <div className="row">
            <span className="badge ok">{t('imp.ok')}: {summary.ok}</span><span className="badge warn">{t('imp.duplicate')}: {summary.duplicates}</span><span className="badge err">{t('imp.error')}: {summary.errors}</span>
            <div className="grow" />
            <button className="btn primary" disabled={busy || summary.ok === 0 || summary.errors > 0} onClick={() => void commit()}>{t('imp.commit', { n: summary.ok })}</button>
          </div>
          <div className="card flush" style={{ maxHeight: '60vh', overflow: 'auto' }}>
            <Table rows={rows.map((r) => ({ ...r, id: r.line }))} columns={[
              { key: 'line', label: '#', num: true },
              { key: 'status', label: t('status'), render: (r: Row) => <span className={'badge ' + (r.status === 'new' ? 'ok' : r.status === 'duplicate' ? 'warn' : 'err')}>{t(r.status === 'new' ? 'imp.ok' : r.status === 'duplicate' ? 'imp.duplicate' : 'imp.error')}</span> },
              ...cols.map((c) => ({ key: c, label: c, render: (r: Row) => r.values[c] ?? '' })),
              { key: 'msg', label: t('notes'), render: (r: Row) => <span className="small">{[...r.errors, ...r.warnings].join('; ')}</span> },
            ]} />
          </div>
          {summary.errors > 0 && <Alert kind="warn">{t('imp.error')}: {summary.errors}</Alert>}
        </>
      )}
    </div>
  );
}
