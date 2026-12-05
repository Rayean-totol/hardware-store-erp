import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Download, Printer, Play } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, download, qs } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi } from '../lib/hooks';
import { todayIso, monthStartIso } from '../lib/format';
import { Alert, Field, Select, usePrint } from '../components/ui';
import { PageHead } from '../components/Layout';
import { DateRange } from '../components/Finance';
import { ReportDoc, ReportTable } from '../components/Docs';

const groups: { title: MessageKey; items: string[]; financial?: boolean }[] = [
  { title: 'nav.groupSales', items: ['sales-daily', 'sales-monthly', 'sales-yearly', 'sales-by-product', 'sales-by-category', 'sales-by-staff', 'sales-by-branch', 'sales-invoices', 'customers'] },
  { title: 'nav.groupStock', items: ['purchases', 'suppliers', 'stock', 'low-stock', 'expiry'] },
  { title: 'nav.groupFinance', items: ['expenses', 'cash-closings', 'vat', 'profit-loss', 'trial-balance', 'balance-sheet', 'cash-flow'], financial: true },
];
const financial = new Set(['profit-loss', 'trial-balance', 'balance-sheet', 'cash-flow', 'vat']);

export default function Reports() {
  const { t } = useI18n();
  const { can, me } = useAuth();
  const print = usePrint();
  const [sp, setSp] = useSearchParams();
  const name = sp.get('name') ?? 'sales-daily';
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const [branchId, setBranch] = useState('');
  const [warehouseId, setWh] = useState('');
  const [report, setReport] = useState<any>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const { data: branches } = useApi<any[]>('/branches');
  const { data: whs } = useApi<any[]>('/warehouses');
  const params = qs({ from, to, branchId, warehouseId });
  const run = async () => {
    setBusy(true); setErr('');
    try { setReport(await api.get('/reports/' + name + params)); } catch (e) { setErr(errMsg(e)); setReport(null); } finally { setBusy(false); }
  };
  useEffect(() => { void run(); /* eslint-disable-next-line react-hooks/exhaustive-deps */ }, [name]);
  const allowed = (n: string) => !financial.has(n) || can('reports.financial');
  return (
    <div className="stack">
      <PageHead title={t('rep.title')} />
      <div className="card spread">
        <Field label={t('rep.title')}>
          <Select style={{ minWidth: 260 }} value={name} onChange={(e) => setSp({ name: e.target.value })}>
            {groups.map((g) => <optgroup key={g.title} label={t(g.title)}>{g.items.filter(allowed).map((n) => <option key={n} value={n}>{t(('rep.' + n) as MessageKey)}</option>)}</optgroup>)}
          </Select>
        </Field>
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        {(branches?.length ?? 0) > 1 && <Field label={t('branch')}><Select value={branchId} onChange={(e) => setBranch(e.target.value)}><option value="">{t('all')}</option>{branches?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</Select></Field>}
        {(whs?.length ?? 0) > 1 && ['stock', 'low-stock', 'expiry'].includes(name) && <Field label={t('warehouse')}><Select value={warehouseId} onChange={(e) => setWh(e.target.value)}><option value="">{t('all')}</option>{whs?.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select></Field>}
        <div className="row" style={{ alignSelf: 'end' }}>
          <button className="btn primary" disabled={busy} onClick={() => void run()}><Play size={16} />{t('rep.run')}</button>
          <button className="btn" onClick={() => void download('/reports/' + name + params + '&format=csv', name + '.csv').catch((e) => setErr(errMsg(e)))}><Download size={16} />{t('rep.csv')}</button>
          <button className="btn" onClick={() => void download('/reports/' + name + params + '&format=xlsx', name + '.xlsx').catch((e) => setErr(errMsg(e)))}><Download size={16} />{t('rep.xlsx')}</button>
          <button className="btn" disabled={!report} title={t('rep.pdfHint')} onClick={() => print(<ReportDoc report={report} company={me?.company.name ?? ''} />)}><Printer size={16} />{t('rep.pdf')}</button>
        </div>
      </div>
      {err && <Alert kind="err">{err}</Alert>}
      {report && (
        <div className="card flush">
          <div style={{ padding: '12px 14px 0' }}><h2>{t(('rep.' + name) as MessageKey)}</h2>{report.subtitle && <p className="muted">{report.subtitle}</p>}</div>
          <div className="table-wrap"><ReportTable report={report} /></div>
        </div>
      )}
    </div>
  );
}
