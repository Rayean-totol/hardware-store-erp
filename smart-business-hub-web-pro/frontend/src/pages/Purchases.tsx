import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Plus, Trash2, Paperclip, Undo2, Download } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import { api, download, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, num, date, todayIso, monthStartIso, bytes } from '../lib/format';
import { d, line as decLine, add, toFixed } from '../lib/dec';
import { Alert, Check, Field, Input, Modal, Pager, Select, Table, TextArea, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';
import { DateRange, useCashAccounts } from '../components/Finance';
import { ProductPicker, SupplierPicker } from '../components/Pickers';

export default function Purchases() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [sp, setSp] = useSearchParams();
  const [q, setQ] = useState('');
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/purchases' + qs({ q: dq, from, to, status, page }));
  const openId = sp.get('open') ? Number(sp.get('open')) : null;
  const isNew = sp.get('new') === '1';
  useEffect(() => setPage(1), [dq, from, to, status]);
  const close = () => { sp.delete('open'); sp.delete('new'); setSp(sp, { replace: true }); };
  return (
    <div className="stack">
      <PageHead title={t('nav.purchases')}>{can('purchases.manage') && <button className="btn primary" onClick={() => setSp({ new: '1' })}><Plus size={16} />{t('pur.new')}</button>}</PageHead>
      <div className="card spread">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        <div className="row">
          <Input style={{ width: 220 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
          <Select style={{ width: 150 }} value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{t('all')}</option><option value="draft">{t('pur.draft')}</option><option value="posted">{t('pur.posted')}</option></Select>
        </div>
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setSp({ open: String(r.id) })} columns={[
          { key: 'number', label: t('number'), render: (r: any) => <><span className="mono">{r.number}</span> {r.isReturn && <span className="badge err">{t('returnWord')}</span>}</> },
          { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) },
          { key: 'supplier', label: t('supplier') }, { key: 'supplierInvoiceNo', label: t('pur.supplierInvoice') },
          { key: 'status', label: t('status'), render: (r: any) => <span className={'badge ' + (r.status === 'posted' ? 'ok' : 'warn')}>{t(r.status === 'posted' ? 'pur.posted' : 'pur.draft')}</span> },
          { key: 'attachments', label: <Paperclip size={14} />, num: true, render: (r: any) => (r.attachments ? r.attachments : '') },
          { key: 'total', label: t('total'), num: true, render: (r: any) => <b>{money(r.total, '')}</b> },
          { key: 'paidAmount', label: t('paid'), num: true, render: (r: any) => money(r.paidAmount, '') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {isNew && <PurchaseEditor onClose={close} onSaved={(id) => { void reload(); setSp({ open: String(id) }); }} />}
      {openId && <PurchaseView id={openId} onClose={close} onChanged={() => void reload()} />}
    </div>
  );
}

interface PLine { productId: number; name: string; units: { id: number; code: string }[]; unitId: number; quantity: string; unitCost: string; discount: string; vatRate: string; batchNo: string; expiryDate: string; track: boolean }

function PurchaseEditor({ existing, onClose, onSaved }: { existing?: any; onClose: () => void; onSaved: (id: number) => void }) {
  const { t, lang } = useI18n();
  const { mod } = useAuth();
  const toast = useToast();
  const accounts = useCashAccounts();
  const { data: whs } = useApi<any[]>('/warehouses');
  const [supplier, setSupplier] = useState<any | null>(existing ? { id: existing.supplierId, name: existing.supplier } : null);
  const [warehouseId, setWh] = useState(existing ? String(existing.warehouseId) : '');
  const [dateV, setDate] = useState(existing?.date ?? todayIso());
  const [dueDate, setDue] = useState(existing?.dueDate ?? '');
  const [invNo, setInv] = useState(existing?.supplierInvoiceNo ?? '');
  const [notes, setNotes] = useState(existing?.notes ?? '');
  const [lines, setLines] = useState<PLine[]>([]);
  const [paid, setPaid] = useState('0');
  const [paidFrom, setPaidFrom] = useState('');
  const [updateCosts, setUpdateCosts] = useState(true);
  const [files, setFiles] = useState<File[]>([]);
  const [review, setReview] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (whs && !warehouseId) setWh(String(whs.find((w) => w.active)?.id ?? '')); }, [whs, warehouseId]);
  useEffect(() => {
    if (!existing) return;
    Promise.all(existing.lines.map(async (l: any) => {
      const p = (await api.get<any>('/products/' + l.productId)).product;
      return { productId: l.productId, name: l.name, units: [{ id: p.baseUnitId, code: p.baseUnit?.code ?? '' }, ...p.units.map((u: any) => ({ id: u.unitId, code: u.unit?.code ?? '' }))], unitId: l.unitId,
        quantity: String(l.quantity), unitCost: String(l.unitCost), discount: String(l.discount), vatRate: String(l.vatRate), batchNo: l.batchNo ?? '', expiryDate: l.expiryDate ?? '', track: p.trackBatches } as PLine;
    })).then(setLines).catch((e) => setErr(errMsg(e)));
  }, [existing]);
  const addProduct = async (p: any) => {
    const full = (await api.get<any>('/products/' + p.id)).product;
    setLines((ls) => [...ls, { productId: p.id, name: localName(lang, p), units: [{ id: full.baseUnitId, code: full.baseUnit?.code ?? p.unit }, ...full.units.map((u: any) => ({ id: u.unitId, code: u.unit?.code ?? '' }))],
      unitId: full.baseUnitId, quantity: '1', unitCost: String(full.purchasePrice), discount: '0', vatRate: String(full.vatRate), batchNo: '', expiryDate: '', track: full.trackBatches }]);
  };
  const set = (i: number, patch: Partial<PLine>) => setLines(lines.map((x, j) => (j === i ? { ...x, ...patch } : x)));
  // Purchase costs are entered excluding VAT (same rule as the server).
  const totals = useMemo(() => lines.reduce((s, l) => { const r = decLine(d(l.quantity), d(l.unitCost), d(l.discount), d(l.vatRate), false); return { net: add(s.net, r.net), vat: add(s.vat, r.vat), total: add(s.total, r.total) }; }, { net: 0n, vat: 0n, total: 0n }), [lines]);
  const save = async (post: boolean) => {
    if (!supplier) return;
    setBusy(true); setErr('');
    try {
      const body = { supplierId: supplier.id, warehouseId, date: dateV, dueDate: dueDate || null, supplierInvoiceNo: invNo || null, notes: notes || null, post,
        paidAmount: post ? paid || '0' : '0', paidFromAccountId: paidFrom || null, updateProductCosts: updateCosts,
        lines: lines.map((l) => ({ productId: l.productId, unitId: l.unitId, quantity: l.quantity, unitCost: l.unitCost, discount: l.discount || '0', vatRate: l.vatRate, batchNo: l.batchNo || null, expiryDate: l.expiryDate || null })) };
      const r = existing ? await api.put<{ id: number; number: string }>('/purchases/' + existing.id, body) : await api.post<{ id: number; number: string }>('/purchases', body);
      for (const f of files) { const fd = new FormData(); fd.append('file', f); await api.upload(`/purchases/${r.id}/attachments`, fd); }
      toast(`${t('saved')} ${r.number}`); onSaved(r.id); onClose();
    } catch (e) { setErr(errMsg(e)); setReview(false); } finally { setBusy(false); }
  };
  return (
    <Modal size="wide" title={existing ? existing.number : t('pur.new')} onClose={onClose} footer={<>
      <button className="btn" onClick={onClose}>{t('cancel')}</button>
      <button className="btn" disabled={busy || !supplier || !lines.length} onClick={() => void save(false)}>{t('pur.saveDraft')}</button>
      <button className="btn primary" disabled={busy || !supplier || !lines.length} onClick={() => setReview(true)}>{t('pur.review')}</button>
    </>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid4">
          <Field label={t('supplier')}><SupplierPicker value={supplier} onChange={setSupplier} /></Field>
          <Field label={t('pur.supplierInvoice')}><Input value={invNo} onChange={(e) => setInv(e.target.value)} /></Field>
          <Field label={t('date')}><Input type="date" value={dateV} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field label={t('pur.dueDate')}><Input type="date" value={dueDate} onChange={(e) => setDue(e.target.value)} /></Field>
          <Field label={t('warehouse')}><Select value={warehouseId} onChange={(e) => setWh(e.target.value)}>{whs?.filter((w) => w.active).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select></Field>
        </div>
        <ProductPicker onPick={(p) => void addProduct(p)} placeholder={t('doc.addLine')} />
        <div className="table-wrap"><table className="tbl">
          <thead><tr><th>{t('product')}</th><th>{t('unit')}</th><th>{t('quantity')}</th><th>{t('pur.unitCost')}</th><th>{t('discount')}</th><th>{t('vat')} %</th>
            {mod('batches_expiry') && <><th>{t('pur.batch')}</th><th>{t('pur.expiry')}</th></>}<th className="num">{t('total')}</th><th /></tr></thead>
          <tbody>
            {lines.length === 0 && <tr><td colSpan={10} className="empty">{t('noData')}</td></tr>}
            {lines.map((l, i) => {
              const r = decLine(d(l.quantity), d(l.unitCost), d(l.discount), d(l.vatRate), false);
              return (
                <tr key={i}>
                  <td>{l.name}</td>
                  <td><Select style={{ width: 80 }} value={l.unitId} onChange={(e) => set(i, { unitId: Number(e.target.value) })}>{l.units.map((u) => <option key={u.id} value={u.id}>{u.code}</option>)}</Select></td>
                  <td><Input style={{ width: 80 }} inputMode="decimal" value={l.quantity} onChange={(e) => set(i, { quantity: e.target.value.replace(',', '.') })} /></td>
                  <td><Input style={{ width: 100 }} inputMode="decimal" value={l.unitCost} onChange={(e) => set(i, { unitCost: e.target.value.replace(',', '.') })} /></td>
                  <td><Input style={{ width: 80 }} inputMode="decimal" value={l.discount} onChange={(e) => set(i, { discount: e.target.value.replace(',', '.') })} /></td>
                  <td><Input style={{ width: 64 }} inputMode="decimal" value={l.vatRate} onChange={(e) => set(i, { vatRate: e.target.value.replace(',', '.') })} /></td>
                  {mod('batches_expiry') && <>
                    <td><Input style={{ width: 100 }} value={l.batchNo} disabled={!l.track} onChange={(e) => set(i, { batchNo: e.target.value })} /></td>
                    <td><Input style={{ width: 140 }} type="date" value={l.expiryDate} disabled={!l.track} onChange={(e) => set(i, { expiryDate: e.target.value })} /></td>
                  </>}
                  <td className="num">{toFixed(r.total)}</td>
                  <td><button className="icon-btn" onClick={() => setLines(lines.filter((_, j) => j !== i))} aria-label={t('delete')}><Trash2 size={16} /></button></td>
                </tr>
              );
            })}
          </tbody>
          <tfoot><tr><td colSpan={mod('batches_expiry') ? 8 : 6}>{t('subtotal')} {toFixed(totals.net)} · {t('vat')} {toFixed(totals.vat)}</td><td className="num">{toFixed(totals.total)}</td><td /></tr></tfoot>
        </table></div>
        <div className="grid3">
          <Field label={t('pur.paidNow')}><Input inputMode="decimal" value={paid} onChange={(e) => setPaid(e.target.value.replace(',', '.'))} /></Field>
          <Field label={t('pur.paidFrom')}><Select value={paidFrom} onChange={(e) => setPaidFrom(e.target.value)}><option value="">auto</option>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
          <div style={{ alignSelf: 'end' }}><Check label={t('pur.updateCosts')} checked={updateCosts} onChange={setUpdateCosts} /></div>
        </div>
        <Field label={t('pur.attachments')} hint={t('pur.ocrNote')}><input className="input" type="file" multiple accept=".pdf,.jpg,.jpeg,.png,.webp" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} /></Field>
        <Field label={t('notes')}><TextArea value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
      </div>
      {review && (
        <Modal title={t('pur.review')} onClose={() => setReview(false)} footer={<><button className="btn" onClick={() => setReview(false)}>{t('back')}</button><button className="btn primary" disabled={busy} onClick={() => void save(true)}>{t('pur.post')}</button></>}>
          <div className="totals">
            <span>{t('supplier')}</span><b>{supplier?.name}</b>
            <span>{t('pur.supplierInvoice')}</span><span>{invNo || '—'}</span>
            <span>{t('nav.products')}</span><span className="num">{lines.length}</span>
            <span>{t('subtotal')}</span><span className="num">{money(toFixed(totals.net))}</span>
            <span>{t('vat')}</span><span className="num">{money(toFixed(totals.vat))}</span>
            <span className="grand">{t('total')}</span><span className="grand num">{money(toFixed(totals.total))}</span>
            <span>{t('pur.paidNow')}</span><span className="num">{money(paid || 0)}</span>
            <span>{t('pur.updateCosts')}</span><span>{updateCosts ? t('yes') : t('no')}</span>
          </div>
        </Modal>
      )}
    </Modal>
  );
}

function PurchaseView({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const accounts = useCashAccounts();
  const { data, reload } = useApi<any>('/purchases/' + id);
  const [editing, setEditing] = useState(false);
  const [posting, setPosting] = useState(false);
  const [ret, setRet] = useState(false);
  const [paid, setPaid] = useState('0');
  const [paidFrom, setPaidFrom] = useState('');
  const [retQty, setRetQty] = useState<Record<number, string>>({});
  const [refundAcc, setRefundAcc] = useState('');
  const [reason, setReason] = useState('');
  if (!data) return null;
  const p = data.purchase;
  const upload = async (f: File) => { const fd = new FormData(); fd.append('file', f); try { await api.upload(`/purchases/${id}/attachments`, fd); void reload(); onChanged(); } catch (e) { toast(errMsg(e), true); } };
  const post = async () => { try { await api.post(`/purchases/${id}/post`, { paidAmount: paid || '0', paidFromAccountId: paidFrom || null, updateProductCosts: true }); setPosting(false); void reload(); onChanged(); toast(t('saved')); } catch (e) { toast(errMsg(e), true); } };
  const doReturn = async () => {
    try {
      const lines = Object.entries(retQty).filter(([, v]) => Number(v) > 0).map(([k, v]) => ({ purchaseLineId: Number(k), quantity: v }));
      const r = await api.post<{ number: string }>(`/purchases/${id}/return`, { lines, refundAccountId: refundAcc || null, reason: reason || null });
      toast(`${t('saved')} ${r.number}`); setRet(false); void reload(); onChanged();
    } catch (e) { toast(errMsg(e), true); }
  };
  return (
    <Modal size="wide" title={`${p.number} · ${p.supplier}`} onClose={onClose} footer={<>
      {p.status === 'draft' && can('purchases.manage') && <><button className="btn" onClick={() => setEditing(true)}>{t('edit')}</button><button className="btn primary" onClick={() => setPosting(true)}>{t('pur.post')}</button></>}
      {p.status === 'posted' && !p.isReturn && can('purchases.manage') && <button className="btn danger" onClick={() => setRet(true)}><Undo2 size={16} />{t('pur.return')}</button>}
      {can('purchases.manage') && <label className="btn"><Paperclip size={16} />{t('upload')}<input type="file" hidden accept=".pdf,.jpg,.jpeg,.png,.webp" onChange={(e) => e.target.files?.[0] && void upload(e.target.files[0])} /></label>}
    </>}>
      <div className="grid4" style={{ marginBottom: 12 }}>
        <div><div className="muted small">{t('date')}</div>{date(p.date, lang)}</div>
        <div><div className="muted small">{t('pur.supplierInvoice')}</div>{p.supplierInvoiceNo || '—'}</div>
        <div><div className="muted small">{t('status')}</div><span className={'badge ' + (p.status === 'posted' ? 'ok' : 'warn')}>{t(p.status === 'posted' ? 'pur.posted' : 'pur.draft')}</span></div>
        <div><div className="muted small">{t('paid')}</div>{money(p.paidAmount)}</div>
      </div>
      <Table rows={p.lines} columns={[
        { key: 'name', label: t('product'), render: (l: any) => <>{l.name}<div className="small muted">{l.sku}</div></> },
        { key: 'quantity', label: t('quantity'), num: true, render: (l: any) => num(l.quantity) },
        { key: 'unitCost', label: t('pur.unitCost'), num: true, render: (l: any) => money(l.unitCost, '') },
        { key: 'discount', label: t('discount'), num: true, render: (l: any) => money(l.discount, '') },
        { key: 'vatAmount', label: t('vat'), num: true, render: (l: any) => money(l.vatAmount, '') },
        { key: 'batch', label: t('pur.batch'), render: (l: any) => [l.batchNo, l.expiryDate && date(l.expiryDate, lang)].filter(Boolean).join(' · ') },
        { key: 'lineTotal', label: t('total'), num: true, render: (l: any) => money(l.lineTotal, '') },
        ...(ret ? [{ key: 'r', label: t('sales.returnQty'), render: (l: any) => <Input style={{ width: 90 }} inputMode="decimal" value={retQty[l.id] ?? ''} onChange={(e) => setRetQty({ ...retQty, [l.id]: e.target.value.replace(',', '.') })} /> }] : []),
      ]} foot={<tr><td colSpan={6}>{t('subtotal')} {money(p.subtotal, '')} · {t('vat')} {money(p.vatTotal, '')}</td><td className="num">{money(p.total, '')}</td>{ret && <td />}</tr>} />
      {ret && (
        <div className="row" style={{ marginTop: 12 }}>
          <Select style={{ width: 220 }} value={refundAcc} onChange={(e) => setRefundAcc(e.target.value)}><option value="">{t('supplier')} ({t('balance')})</option>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select>
          <Input style={{ width: 240 }} placeholder={t('reason')} value={reason} onChange={(e) => setReason(e.target.value)} />
          <button className="btn danger" onClick={() => void doReturn()}>{t('confirm')}</button><button className="btn" onClick={() => setRet(false)}>{t('cancel')}</button>
        </div>
      )}
      {data.returns.length > 0 && <p className="muted">{t('pur.return')}: {data.returns.map((r: any) => `${r.number} (${money(r.total, '')})`).join(', ')}</p>}
      <h3 style={{ marginTop: 16 }}>{t('pur.attachments')}</h3>
      {data.attachments.length === 0 ? <p className="muted small">{t('pur.ocrNote')}</p> : (
        <div className="row">{data.attachments.map((a: any) => <button key={a.id} className="btn sm" onClick={() => void download('/attachments/' + a.id, a.fileName)}><Download size={14} />{a.fileName} <span className="muted">{bytes(a.sizeBytes)}</span></button>)}</div>
      )}
      {editing && <PurchaseEditor existing={p} onClose={() => setEditing(false)} onSaved={() => { void reload(); onChanged(); }} />}
      {posting && (
        <Modal title={t('pur.post')} onClose={() => setPosting(false)} footer={<><button className="btn" onClick={() => setPosting(false)}>{t('cancel')}</button><button className="btn primary" onClick={() => void post()}>{t('confirm')}</button></>}>
          <div className="stack">
            <div className="spread"><span>{t('total')}</span><b>{money(p.total)}</b></div>
            <Field label={t('pur.paidNow')}><Input inputMode="decimal" value={paid} onChange={(e) => setPaid(e.target.value)} /></Field>
            <Field label={t('pur.paidFrom')}><Select value={paidFrom} onChange={(e) => setPaidFrom(e.target.value)}><option value="">auto</option>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
          </div>
        </Modal>
      )}
    </Modal>
  );
}
