import { useState } from 'react';
import { Download, Upload } from 'lucide-react';
import { useI18n } from '../i18n';
import { api, download } from '../lib/api';
import { errMsg } from '../lib/hooks';
import { Alert, Field, Select, Table, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';

interface Row { line: number; values: Record<string, string>; errors: string[]; warnings: string[]; status: 'new' | 'duplicate' | 'error' }

export default function Import() {
  const { t } = useI18n();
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
      const r = await api.post<{ created: number; skipped: number }>('/import/commit', { target, rows: rows.filter((x) => x.status === 'new').map((x) => x.values) });
      setResult(t('imp.done', { created: r.created, skipped: r.skipped })); toast(t('saved')); setRows(null); setSummary(null); setFile(null);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const cols = ['sku', 'name_en', 'name_ar', 'barcode', 'category', 'unit', 'purchase_price', 'selling_price', 'vat_rate'];
  return (
    <div className="stack">
      <PageHead title={t('imp.title')}><button className="btn" onClick={() => void download('/import/template', 'product-import-template.csv')}><Download size={16} />{t('imp.template')}</button></PageHead>
      <Alert kind="info">{t('imp.note')}</Alert>
      <div className="card grid3" style={{ alignItems: 'end' }}>
        <Field label={t('imp.target')}><Select value={target} onChange={(e) => { setTarget(e.target.value as any); setRows(null); }}><option value="products">{t('imp.toProducts')}</option><option value="master">{t('imp.toLibrary')}</option></Select></Field>
        <Field label={t('imp.file')}><input className="input" type="file" accept=".xlsx,.csv,.tsv,.txt" onChange={(e) => { setFile(e.target.files?.[0] ?? null); setRows(null); }} /></Field>
        <button className="btn primary" disabled={!file || busy} onClick={() => void parse()}><Upload size={16} />{t('imp.preview')}</button>
      </div>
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
