import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Plus, Printer, Trash2, ArrowRightLeft, Ban } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, num, date, todayIso, addDays } from '../lib/format';
import { Alert, Check, Field, Input, Modal, Pager, Select, Table, TextArea, useToast, usePrint, Confirm } from '../components/ui';
import { PageHead } from '../components/Layout';
import { CustomerPicker, ProductPicker } from '../components/Pickers';
import { SalesDocDoc } from '../components/Docs';

const types = ['quotation', 'proforma', 'delivery_note'] as const;

export default function Documents() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [sp, setSp] = useSearchParams();
  const [type, setType] = useState('');
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/documents' + qs({ type, status, q: dq, page }));
  const openId = sp.get('open') ? Number(sp.get('open')) : null;
  const newType = sp.get('new');
  useEffect(() => setPage(1), [type, status, dq]);
  const close = () => { sp.delete('open'); sp.delete('new'); setSp(sp, { replace: true }); };
  return (
    <div className="stack">
      <PageHead title={t('nav.documents')}>
        {can('quotations.manage') && <><button className="btn primary" onClick={() => setSp({ new: 'quotation' })}><Plus size={16} />{t('doc.quotation')}</button>
          <button className="btn" onClick={() => setSp({ new: 'proforma' })}><Plus size={16} />{t('doc.proforma')}</button>
          <button className="btn" onClick={() => setSp({ new: 'delivery_note' })}><Plus size={16} />{t('doc.delivery_note')}</button></>}
      </PageHead>
      <div className="card row">
        <Select style={{ width: 200 }} value={type} onChange={(e) => setType(e.target.value)}><option value="">{t('type')}: {t('all')}</option>{types.map((x) => <option key={x} value={x}>{t(('doc.' + x) as MessageKey)}</option>)}</Select>
        <Select style={{ width: 180 }} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{t('status')}: {t('all')}</option>{['open', 'converted', 'cancelled'].map((x) => <option key={x} value={x}>{t(('doc.s.' + x) as MessageKey)}</option>)}</Select>
        <Input style={{ width: 240 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setSp({ open: String(r.id) })} columns={[
          { key: 'number', label: t('number'), render: (r: any) => <span className="mono">{r.number}</span> },
          { key: 'docType', label: t('type'), render: (r: any) => t(('doc.' + r.docType) as MessageKey) },
          { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) },
          { key: 'validUntil', label: t('doc.validUntil'), render: (r: any) => date(r.validUntil, lang) },
          { key: 'customer', label: t('customer'), render: (r: any) => r.customer ?? t('walkIn') },
          { key: 'status', label: t('status'), render: (r: any) => <span className={'badge ' + (r.status === 'open' ? 'info' : r.status === 'converted' ? 'ok' : '')}>{t(('doc.s.' + r.status) as MessageKey)}</span> },
          { key: 'total', label: t('total'), num: true, render: (r: any) => money(r.total, '') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {newType && <DocEditor docType={newType} onClose={close} onSaved={(id) => { void reload(); setSp({ open: String(id) }); }} />}
      {openId && <DocView id={openId} onClose={close} onChanged={() => void reload()} />}
    </div>
  );
}

interface Line { productId: number; name: string; units: { id: number; code: string }[]; unitId: number; quantity: string; unitPrice: string; discount: string }

function DocEditor({ docType, existing, onClose, onSaved }: { docType: string; existing?: any; onClose: () => void; onSaved: (id: number) => void }) {
  const { t, lang } = useI18n();
  const { me, can } = useAuth();
  const toast = useToast();
  const [customer, setCustomer] = useState<any | null>(existing?.customer ?? null);
  const [projects, setProjects] = useState<any[]>([]);
  const [projectId, setProjectId] = useState<string>(existing?.projectId ? String(existing.projectId) : '');
  const [dateV, setDate] = useState(existing?.date ?? todayIso());
  const [validUntil, setValid] = useState(existing?.validUntil ?? (docType === 'delivery_note' ? '' : addDays(todayIso(), 14)));
  const [priceMode, setPriceMode] = useState(existing?.priceMode ?? 'retail');
  const [incl, setIncl] = useState<boolean>(existing?.pricesIncludeVat ?? me?.company.pricesIncludeVat ?? true);
  const [notes, setNotes] = useState(existing?.notes ?? '');
  const [lines, setLines] = useState<Line[]>([]);
  const [preview, setPreview] = useState<any>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!existing) return;
    Promise.all(existing.lines.map(async (l: any) => {
      const p = (await api.get<any>('/products/' + l.productId)).product;
      return { productId: l.productId, name: l.description, units: [{ id: p.baseUnitId, code: p.baseUnit?.code ?? '' }, ...p.units.map((u: any) => ({ id: u.unitId, code: u.unit?.code ?? '' }))],
        unitId: l.unitId, quantity: String(l.quantity), unitPrice: String(l.unitPrice), discount: String(l.discount) } as Line;
    })).then(setLines).catch((e) => setErr(errMsg(e)));
  }, [existing]);
  useEffect(() => {
    if (customer?.id) api.get<any>('/customers/' + customer.id).then((r) => setProjects(r.projects.filter((p: any) => p.active))).catch(() => setProjects([]));
    else setProjects([]);
  }, [customer]);
  const addProduct = async (p: any) => {
    const full = (await api.get<any>('/products/' + p.id)).product;
    setLines((ls) => [...ls, { productId: p.id, name: localName(lang, p), units: [{ id: full.baseUnitId, code: full.baseUnit?.code ?? p.unit }, ...full.units.map((u: any) => ({ id: u.unitId, code: u.unit?.code ?? '' }))],
      unitId: full.baseUnitId, quantity: '1', unitPrice: '', discount: '0' }]);
  };
  const body = () => ({ docType, customerId: customer?.id ?? null, projectId: projectId || null, date: dateV, validUntil: validUntil || null, priceMode, pricesIncludeVat: incl, notes: notes || null,
    lines: lines.map((l) => ({ productId: l.productId, unitId: l.unitId, quantity: l.quantity || '0', unitPrice: l.unitPrice === '' ? null : l.unitPrice, discount: l.discount || '0' })) });
  useEffect(() => {
    if (!lines.length) { setPreview(null); return; }
    const h = setTimeout(() => {
      const b = body();
      api.post('/sales/preview', { lines: b.lines, payments: [], customerId: b.customerId, priceMode, pricesIncludeVat: incl }).then(setPreview).catch(() => setPreview(null));
    }, 250);
    return () => clearTimeout(h);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [lines, customer, priceMode, incl]);
  const save = async () => {
    setBusy(true); setErr('');
    try {
      if (existing) { await api.put('/documents/' + existing.id, body()); toast(t('saved')); onSaved(existing.id); }
      else { const r = await api.post<{ id: number; number: string }>('/documents', body()); toast(`${t('saved')} ${r.number}`); onSaved(r.id); }
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const canPrice = can('pos.discount') || can('products.prices');
  return (
    <Modal size="wide" title={(existing ? existing.number + ' · ' : '') + t(('doc.' + docType) as MessageKey)} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" disabled={busy || !lines.length} onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid4">
          <Field label={t('customer')}><CustomerPicker value={customer} onChange={setCustomer} /></Field>
          {projects.length > 0 && <Field label={t('pos.project')}><Select value={projectId} onChange={(e) => setProjectId(e.target.value)}><option value="">—</option>{projects.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}</Select></Field>}
          <Field label={t('date')}><Input type="date" value={dateV} onChange={(e) => setDate(e.target.value)} /></Field>
          {docType !== 'delivery_note' && <Field label={t('doc.validUntil')}><Input type="date" value={validUntil} onChange={(e) => setValid(e.target.value)} /></Field>}
          <Field label={t('pos.priceMode')}><Select value={priceMode} onChange={(e) => setPriceMode(e.target.value)}><option value="retail">{t('retail')}</option><option value="wholesale">{t('wholesale')}</option></Select></Field>
          <div style={{ alignSelf: 'end' }}><Check label={t('pos.inclVat')} checked={incl} onChange={setIncl} /></div>
        </div>
        <ProductPicker onPick={(p) => void addProduct(p)} placeholder={t('doc.addLine')} />
        <Table rows={lines.map((l, i) => ({ ...l, id: i }))} columns={[
          { key: 'name', label: t('product') },
          { key: 'unit', label: t('unit'), render: (l: any) => <Select style={{ width: 90 }} value={l.unitId} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, unitId: Number(e.target.value), unitPrice: '' } : x)))}>{l.units.map((u: any) => <option key={u.id} value={u.id}>{u.code}</option>)}</Select> },
          { key: 'q', label: t('quantity'), render: (l: any) => <Input style={{ width: 90 }} inputMode="decimal" value={l.quantity} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, quantity: e.target.value.replace(',', '.') } : x)))} /> },
          { key: 'p', label: t('price'), render: (l: any) => <Input style={{ width: 100 }} inputMode="decimal" disabled={!canPrice} value={l.unitPrice} placeholder={preview?.lines[l.id] ? String(preview.lines[l.id].unitPrice) : 'auto'} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, unitPrice: e.target.value.replace(',', '.') } : x)))} /> },
          { key: 'd', label: t('discount'), render: (l: any) => <Input style={{ width: 90 }} inputMode="decimal" disabled={!can('pos.discount')} value={l.discount} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, discount: e.target.value.replace(',', '.') } : x)))} /> },
          { key: 'tot', label: t('total'), num: true, render: (l: any) => (preview?.lines[l.id] ? money(preview.lines[l.id].total, '') : '') },
          { key: 'x', label: '', render: (l: any) => <button className="icon-btn" onClick={() => setLines(lines.filter((_, j) => j !== l.id))} aria-label={t('delete')}><Trash2 size={16} /></button> },
        ]} foot={preview ? <tr><td colSpan={5}>{t('subtotal')} {money(preview.subtotal, '')} · {t('vat')} {money(preview.vatTotal, '')}</td><td className="num">{money(preview.total, '')}</td><td /></tr> : undefined} />
        <Field label={t('notes')}><TextArea value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function DocView({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const print = usePrint();
  const toast = useToast();
  const { data, reload } = useApi<any>('/documents/' + id);
  const [editing, setEditing] = useState(false);
  const [converting, setConverting] = useState(false);
  const [cancel, setCancel] = useState(false);
  if (!data) return null;
  const d = data.document;
  const open = d.status === 'open';
  return (
    <Modal size="wide" title={`${d.number} · ${t(('doc.' + d.docType) as MessageKey)}`} onClose={onClose} footer={<>
      {open && can('quotations.manage') && <button className="btn danger" onClick={() => setCancel(true)}><Ban size={16} />{t('doc.cancelDoc')}</button>}
      {open && can('quotations.manage') && <button className="btn" onClick={() => setEditing(true)}>{t('edit')}</button>}
      {open && d.docType !== 'delivery_note' && can('pos.sell') && <button className="btn" onClick={() => setConverting(true)}><ArrowRightLeft size={16} />{t('doc.convert')}</button>}
      <button className="btn primary" onClick={() => print(<SalesDocDoc data={data} lang={lang} />)}><Printer size={16} />{t('print')} / PDF</button>
    </>}>
      <div className="preview-frame"><SalesDocDoc data={data} lang={lang} /></div>
      {editing && <DocEditor docType={d.docType} existing={{ ...d, customer: d.customer }} onClose={() => setEditing(false)} onSaved={() => { setEditing(false); void reload(); onChanged(); }} />}
      {converting && <ConvertModal doc={d} onClose={() => setConverting(false)} onDone={() => { setConverting(false); void reload(); onChanged(); }} />}
      {cancel && <Confirm danger text={t('doc.cancelDoc') + ' ' + d.number + '?'} onClose={() => setCancel(false)} onYes={() => api.post(`/documents/${id}/cancel`).then(() => { void reload(); onChanged(); }).catch((e) => toast(errMsg(e), true))} />}
    </Modal>
  );
}

function ConvertModal({ doc, onClose, onDone }: { doc: any; onClose: () => void; onDone: () => void }) {
  const { t } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const [method, setMethod] = useState('cash');
  const [kind, setKind] = useState(doc.customerId ? 'standard' : 'simplified');
  const [err, setErr] = useState('');
  const submit = async () => {
    try {
      const payments = method === 'credit' ? [] : [{ method, amount: String(doc.total) }];
      const r = await api.post<{ id: number; number: string }>(`/documents/${doc.id}/convert`, { payments, invoiceKind: kind });
      toast(`${t('saved')} ${r.number}`); onDone();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={t('doc.convert')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void submit()}>{t('confirm')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="spread"><span>{t('total')}</span><b style={{ fontSize: 20 }}>{money(doc.total)}</b></div>
        <Field label={t('method')}><Select value={method} onChange={(e) => setMethod(e.target.value)}>
          {['cash', 'card', 'bank', ...(doc.customerId && can('pos.credit') ? ['credit'] : [])].map((m) => <option key={m} value={m}>{t(('pos.' + m) as MessageKey)}</option>)}</Select></Field>
        <Field label={t('pos.invoiceKind')}><Select value={kind} onChange={(e) => setKind(e.target.value)}><option value="simplified">{t('pos.simplified')}</option>{doc.customerId && <option value="standard">{t('pos.standard')}</option>}</Select></Field>
        <p className="small muted">{num(doc.lines.length)} × {t('product')}</p>
      </div>
    </Modal>
  );
}
