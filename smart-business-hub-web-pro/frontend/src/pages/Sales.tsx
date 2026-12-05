import { useEffect, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { Printer, Undo2, Truck, MessageCircle } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, num, dateTime, todayIso, monthStartIso, whatsappLink } from '../lib/format';
import { Alert, Field, Input, Modal, Pager, Select, Table, useToast, usePrint } from '../components/ui';
import { PageHead } from '../components/Layout';
import { DateRange, useCashAccounts } from '../components/Finance';
import { InvoiceDoc } from '../components/Docs';

export default function Sales() {
  const { t, lang } = useI18n();
  const [sp, setSp] = useSearchParams();
  const [q, setQ] = useState('');
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const [ret, setRet] = useState('');
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/sales' + qs({ q: dq, from, to, returns: ret || undefined, page }));
  const openId = sp.get('open') ? Number(sp.get('open')) : null;
  useEffect(() => setPage(1), [dq, from, to, ret]);
  return (
    <div className="stack">
      <PageHead title={t('sales.title')} />
      <div className="card spread">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        <div className="row">
          <Input style={{ width: 220 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
          <Select style={{ width: 160 }} value={ret} onChange={(e) => setRet(e.target.value)}><option value="">{t('all')}</option><option value="false">{t('invoice')}</option><option value="true">{t('sales.creditNote')}</option></Select>
        </div>
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setSp({ open: String(r.id) })} columns={[
          { key: 'number', label: t('number'), render: (r: any) => <><span className="mono">{r.number}</span> {r.isReturn && <span className="badge err">{t('returnWord')}</span>}</> },
          { key: 'issuedAt', label: t('date'), render: (r: any) => dateTime(r.issuedAt, lang) },
          { key: 'customer', label: t('customer'), render: (r: any) => r.customer ?? t('walkIn') },
          { key: 'methods', label: t('method'), render: (r: any) => r.methods.map((m: string) => t(('pos.' + m) as MessageKey)).join(', ') },
          { key: 'cashier', label: t('sales.cashier') },
          { key: 'vatTotal', label: t('vat'), num: true, render: (r: any) => money(r.vatTotal, '') },
          { key: 'total', label: t('total'), num: true, render: (r: any) => <b>{money(r.isReturn ? -r.total : r.total, '')}</b> },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {openId && <SaleDetail id={openId} onClose={() => { sp.delete('open'); setSp(sp, { replace: true }); }} onChanged={() => void reload()} />}
    </div>
  );
}

function SaleDetail({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const { t, lang } = useI18n();
  const { can, mod } = useAuth();
  const print = usePrint();
  const toast = useToast();
  const nav = useNavigate();
  const { data, reload } = useApi<any>('/sales/' + id);
  const [ret, setRet] = useState(false);
  if (!data) return null;
  const s = data.sale;
  const returnable = !s.isReturn && s.lines.some((l: any) => Number(l.quantity) > Number(l.returned));
  const deliveryNote = async () => {
    try { const r = await api.post<{ id: number; number: string }>(`/sales/${id}/delivery-note`); toast(`${t('saved')} ${r.number}`); nav('/documents?open=' + r.id); } catch (e) { toast(errMsg(e), true); }
  };
  const wa = `${data.company.name}\n${t('invoice')} ${s.number}\n${t('total')}: ${money(s.total, data.company.currency)}\n${dateTime(s.issuedAt, lang)}`;
  return (
    <Modal size="wide" title={s.number} onClose={onClose} footer={<>
      {s.customer?.phone && <a className="btn" href={whatsappLink(s.customer.phone, wa)} target="_blank" rel="noreferrer"><MessageCircle size={16} />{t('whatsapp')}</a>}
      {!s.isReturn && mod('quotations') && <button className="btn" onClick={() => void deliveryNote()}><Truck size={16} />{t('sales.deliveryNote')}</button>}
      {returnable && can('sales.return') && <button className="btn danger" onClick={() => setRet(true)}><Undo2 size={16} />{t('sales.return')}</button>}
      <button className="btn" onClick={() => print(<InvoiceDoc data={data} paper="58" lang={lang} />, '58')}><Printer size={16} />58mm</button>
      <button className="btn" onClick={() => print(<InvoiceDoc data={data} paper="80" lang={lang} />, '80')}><Printer size={16} />80mm</button>
      <button className="btn primary" onClick={() => print(<InvoiceDoc data={data} paper="a4" lang={lang} />, 'a4')}><Printer size={16} />A4 / PDF</button>
    </>}>
      <div className="preview-frame"><InvoiceDoc data={data} paper="a4" lang={lang} /></div>
      {ret && <ReturnModal sale={s} onClose={() => setRet(false)} onDone={() => { setRet(false); void reload(); onChanged(); }} />}
    </Modal>
  );
}

function ReturnModal({ sale, onClose, onDone }: { sale: any; onClose: () => void; onDone: () => void }) {
  const { t } = useI18n();
  const toast = useToast();
  const accounts = useCashAccounts();
  const [qty, setQty] = useState<Record<number, string>>({});
  const [method, setMethod] = useState('cash');
  const [accountId, setAccountId] = useState('');
  const [reason, setReason] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    setBusy(true); setErr('');
    try {
      const lines = Object.entries(qty).filter(([, v]) => Number(v) > 0).map(([k, v]) => ({ saleLineId: Number(k), quantity: v }));
      const r = await api.post<{ number: string }>(`/sales/${sale.id}/return`, { lines, refundMethod: method, accountId: accountId || null, reason: reason || null });
      toast(`${t('saved')} ${r.number}`); onDone();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal size="mid" title={t('sales.return') + ' · ' + sale.number} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn danger" disabled={busy} onClick={() => void submit()}>{t('confirm')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <Table rows={sale.lines} columns={[
          { key: 'description', label: t('product') },
          { key: 'quantity', label: t('quantity'), num: true, render: (l: any) => `${num(l.quantity)} ${l.unitCode}` },
          { key: 'returned', label: t('sales.returned'), num: true, render: (l: any) => num(l.returned) },
          { key: 'rq', label: t('sales.returnQty'), render: (l: any) => {
            const max = Number(l.quantity) - Number(l.returned);
            return max > 0 ? <Input style={{ width: 100 }} inputMode="decimal" value={qty[l.id] ?? ''} placeholder={'≤ ' + num(max)}
              onChange={(e) => { const v = e.target.value.replace(',', '.'); if (/^\d*(\.\d{0,3})?$/.test(v) && Number(v || 0) <= max) setQty({ ...qty, [l.id]: v }); }} /> : '—';
          } },
          { key: 'all', label: '', render: (l: any) => { const max = Number(l.quantity) - Number(l.returned); return max > 0 ? <button className="btn sm" onClick={() => setQty({ ...qty, [l.id]: String(max) })}>{t('all')}</button> : null; } },
        ]} />
        <div className="grid3">
          <Field label={t('sales.refundMethod')}><Select value={method} onChange={(e) => setMethod(e.target.value)}>
            {['cash', 'card', 'bank', ...(sale.customer ? ['credit'] : [])].map((m) => <option key={m} value={m}>{t(('pos.' + m) as MessageKey)}</option>)}</Select></Field>
          {method !== 'credit' && <Field label={t('account')}><Select value={accountId} onChange={(e) => setAccountId(e.target.value)}><option value="">auto</option>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>}
          <Field label={t('reason')}><Input value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        </div>
      </div>
    </Modal>
  );
}
