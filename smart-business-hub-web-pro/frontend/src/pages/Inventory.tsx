import { useEffect, useState } from 'react';
import { Plus, Trash2, Printer, ClipboardCheck } from 'lucide-react';
import JsBarcode from 'jsbarcode';
import { useI18n, localName } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, num, date, dateTime, todayIso, addDays } from '../lib/format';
import { Alert, Field, Input, Modal, Pager, Select, Table, Tabs, useToast, usePrint, Check } from '../components/ui';
import { PageHead } from '../components/Layout';
import { ProductPicker } from '../components/Pickers';
import { DateRange } from '../components/Finance';

export default function Inventory() {
  const { t } = useI18n();
  const { can, mod } = useAuth();
  const [tab, setTab] = useState<'balances' | 'movements' | 'transfers' | 'batches'>('balances');
  const [dlg, setDlg] = useState<'adjust' | 'transfer' | null>(null);
  const [key, setKey] = useState(0);
  return (
    <div className="stack">
      <PageHead title={t('nav.inventory')}>
        {can('inventory.adjust') && <button className="btn primary" onClick={() => setDlg('adjust')}><Plus size={16} />{t('inv.adjust')}</button>}
        {can('inventory.transfer') && <button className="btn" onClick={() => setDlg('transfer')}><Plus size={16} />{t('inv.transfer')}</button>}
      </PageHead>
      <Tabs value={tab} onChange={setTab} items={[
        { id: 'balances', label: t('inv.balances') }, { id: 'movements', label: t('inv.movements') }, { id: 'transfers', label: t('inv.transfer') },
        ...(mod('batches_expiry') ? [{ id: 'batches' as const, label: t('inv.batches') }] : []),
      ]} />
      <div key={key}>
        {tab === 'balances' && <Balances />}
        {tab === 'movements' && <Movements />}
        {tab === 'transfers' && <Transfers />}
        {tab === 'batches' && <Batches />}
      </div>
      {dlg && <StockDialog mode={dlg} onClose={() => setDlg(null)} onSaved={() => { setDlg(null); setKey(key + 1); }} />}
    </div>
  );
}

function useWarehouses() { return useApi<any[]>('/warehouses').data ?? []; }

function Balances() {
  const { t } = useI18n();
  const whs = useWarehouses();
  const [wh, setWh] = useState('');
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data } = useApi<Page<any>>('/stock' + qs({ warehouseId: wh, q: dq, page }));
  useEffect(() => setPage(1), [wh, dq]);
  return (
    <div className="stack">
      <div className="card row">
        <Select style={{ width: 220 }} value={wh} onChange={(e) => setWh(e.target.value)}><option value="">{t('warehouse')}: {t('all')}</option>{whs.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select>
        <Input style={{ width: 300 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'sku', label: t('sku'), render: (r: any) => <span className="mono">{r.sku}</span> }, { key: 'name', label: t('product') }, { key: 'warehouse', label: t('warehouse') },
          { key: 'batch', label: t('pur.batch'), render: (r: any) => (r.batch ? `${r.batch.batchNo}${r.batch.expiryDate ? ' · ' + date(r.batch.expiryDate) : ''}` : '') },
          { key: 'rackLocation', label: t('prod.rack') },
          { key: 'quantity', label: t('quantity'), num: true, render: (r: any) => <span className={r.minStock > 0 && r.quantity <= r.minStock ? 'badge warn' : r.quantity < 0 ? 'badge err' : ''}>{num(r.quantity)} {r.unit}</span> },
          { key: 'averageCost', label: t('prod.avgCost'), num: true, render: (r: any) => money(r.averageCost, '') },
          { key: 'value', label: t('inv.value'), num: true, render: (r: any) => money(r.value, '') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
    </div>
  );
}

const movementTypes = ['purchase', 'purchase_return', 'sale', 'sale_return', 'opening', 'adjust_in', 'adjust_out', 'damage', 'expired', 'transfer_in', 'transfer_out', 'count'];

function Movements() {
  const { t, lang } = useI18n();
  const whs = useWarehouses();
  const [wh, setWh] = useState('');
  const [type, setType] = useState('');
  const [from, setFrom] = useState(addDays(todayIso(), -6));
  const [to, setTo] = useState(todayIso());
  const [page, setPage] = useState(1);
  const { data } = useApi<Page<any>>('/stock/movements' + qs({ warehouseId: wh, type, from, to, page }));
  useEffect(() => setPage(1), [wh, type, from, to]);
  return (
    <div className="stack">
      <div className="card spread">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        <div className="row">
          <Select style={{ width: 200 }} value={wh} onChange={(e) => setWh(e.target.value)}><option value="">{t('warehouse')}: {t('all')}</option>{whs.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select>
          <Select style={{ width: 180 }} value={type} onChange={(e) => setType(e.target.value)}><option value="">{t('type')}: {t('all')}</option>{movementTypes.map((m) => <option key={m} value={m}>{m}</option>)}</Select>
        </div>
      </div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'createdAt', label: t('date'), render: (r: any) => dateTime(r.createdAt, lang) },
          { key: 'type', label: t('type'), render: (r: any) => <span className="badge">{r.type}</span> },
          { key: 'product', label: t('product'), render: (r: any) => <>{r.product}<div className="small muted">{r.sku}</div></> },
          { key: 'warehouse', label: t('warehouse') },
          { key: 'quantity', label: t('quantity'), num: true, render: (r: any) => <span style={{ color: r.quantity < 0 ? 'var(--danger)' : 'var(--ok)' }}>{r.quantity > 0 ? '+' : ''}{num(r.quantity)}</span> },
          { key: 'balanceAfter', label: t('balance'), num: true, render: (r: any) => num(r.balanceAfter) },
          { key: 'unitCost', label: t('pur.unitCost'), num: true, render: (r: any) => money(r.unitCost, '') },
          { key: 'refNumber', label: t('reference') }, { key: 'user', label: t('user') }, { key: 'note', label: t('notes') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
    </div>
  );
}

function Transfers() {
  const { t, lang } = useI18n();
  const whs = useWarehouses();
  const [page, setPage] = useState(1);
  const { data } = useApi<Page<any>>('/stock/transfers' + qs({ page }));
  const wn = (id: number) => whs.find((w) => w.id === id)?.name ?? id;
  return (
    <div className="card flush">
      <Table rows={data?.items} columns={[
        { key: 'number', label: t('number') }, { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) },
        { key: 'from', label: t('inv.fromWh'), render: (r: any) => wn(r.fromWarehouseId) }, { key: 'to', label: t('inv.toWh'), render: (r: any) => wn(r.toWarehouseId) },
        { key: 'lines', label: t('nav.products'), num: true }, { key: 'notes', label: t('notes') },
      ]} />
      <Pager page={data} onPage={setPage} />
    </div>
  );
}

function Batches() {
  const { t, lang } = useI18n();
  const [days, setDays] = useState('');
  const { data } = useApi<any[]>('/batches' + qs({ expiringDays: days }));
  const today = todayIso();
  return (
    <div className="stack">
      <div className="card row"><Select style={{ width: 220 }} value={days} onChange={(e) => setDays(e.target.value)}><option value="">{t('all')}</option><option value="30">≤ 30</option><option value="90">≤ 90</option></Select></div>
      <div className="card flush">
        <Table rows={data} columns={[
          { key: 'product', label: t('product') }, { key: 'batchNo', label: t('pur.batch') },
          { key: 'expiryDate', label: t('pur.expiry'), render: (r: any) => r.expiryDate && <span className={'badge ' + (r.expiryDate < today ? 'err' : r.expiryDate <= addDays(today, 30) ? 'warn' : '')}>{date(r.expiryDate, lang)}</span> },
          { key: 'quantity', label: t('quantity'), num: true, render: (r: any) => num(r.quantity) },
        ]} />
      </div>
    </div>
  );
}

interface SLine { productId: number; name: string; unit: string; quantity: string; unitCost: string; batchNo: string; expiryDate: string; track: boolean }

function StockDialog({ mode, onClose, onSaved }: { mode: 'adjust' | 'transfer'; onClose: () => void; onSaved: () => void }) {
  const { t, lang } = useI18n();
  const { mod } = useAuth();
  const toast = useToast();
  const whs = useWarehouses().filter((w) => w.active);
  const [wh, setWh] = useState('');
  const [toWh, setToWh] = useState('');
  const [type, setType] = useState('adjust_in');
  const [note, setNote] = useState('');
  const [lines, setLines] = useState<SLine[]>([]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (!wh && whs[0]) setWh(String(whs[0].id)); }, [whs, wh]);
  const incoming = mode === 'adjust' && (type === 'opening' || type === 'adjust_in');
  const add = async (p: any) => {
    const full = (await api.get<any>('/products/' + p.id)).product;
    setLines((ls) => [...ls, { productId: p.id, name: localName(lang, p), unit: p.unit, quantity: '', unitCost: String(full.averageCost || full.purchasePrice || 0), batchNo: '', expiryDate: '', track: full.trackBatches }]);
  };
  const save = async () => {
    setBusy(true); setErr('');
    try {
      const ls = lines.map((l) => ({ productId: l.productId, quantity: l.quantity, unitCost: incoming ? l.unitCost : null, batchNo: l.batchNo || null, expiryDate: l.expiryDate || null }));
      if (mode === 'adjust') await api.post('/stock/adjust', { warehouseId: wh, type, lines: ls, note: note || null });
      else await api.post('/stock/transfers', { fromWarehouseId: wh, toWarehouseId: toWh, lines: ls, notes: note || null });
      toast(t('saved')); onSaved();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal size="wide" title={t(mode === 'adjust' ? 'inv.adjust' : 'inv.transfer')} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" disabled={busy || !lines.length} onClick={() => void save()}>{t('confirm')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid3">
          <Field label={mode === 'adjust' ? t('warehouse') : t('inv.fromWh')}><Select value={wh} onChange={(e) => setWh(e.target.value)}>{whs.map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select></Field>
          {mode === 'transfer' && <Field label={t('inv.toWh')}><Select value={toWh} onChange={(e) => setToWh(e.target.value)}><option value="">—</option>{whs.filter((w) => String(w.id) !== wh).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select></Field>}
          {mode === 'adjust' && <Field label={t('type')}><Select value={type} onChange={(e) => setType(e.target.value)}>{['opening', 'adjust_in', 'adjust_out', 'damage', 'expired'].map((x) => <option key={x} value={x}>{t(('inv.' + x) as MessageKey)}</option>)}</Select></Field>}
          <Field label={t('reason')}><Input value={note} onChange={(e) => setNote(e.target.value)} /></Field>
        </div>
        <ProductPicker onPick={(p) => void add(p)} />
        <Table rows={lines.map((l, i) => ({ ...l, id: i }))} columns={[
          { key: 'name', label: t('product') },
          { key: 'q', label: t('quantity'), render: (l: any) => <span className="row" style={{ flexWrap: 'nowrap' }}><Input style={{ width: 100 }} inputMode="decimal" value={l.quantity} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, quantity: e.target.value.replace(',', '.') } : x)))} />{l.unit}</span> },
          ...(incoming ? [{ key: 'c', label: t('inv.unitCostOpt'), render: (l: any) => <Input style={{ width: 110 }} inputMode="decimal" value={l.unitCost} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, unitCost: e.target.value.replace(',', '.') } : x)))} /> }] : []),
          ...(incoming && mod('batches_expiry') ? [
            { key: 'b', label: t('pur.batch'), render: (l: any) => <Input style={{ width: 100 }} disabled={!l.track} value={l.batchNo} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, batchNo: e.target.value } : x)))} /> },
            { key: 'e', label: t('pur.expiry'), render: (l: any) => <Input style={{ width: 140 }} type="date" disabled={!l.track} value={l.expiryDate} onChange={(e) => setLines(lines.map((x, j) => (j === l.id ? { ...x, expiryDate: e.target.value } : x)))} /> },
          ] : []),
          { key: 'x', label: '', render: (l: any) => <button className="icon-btn" onClick={() => setLines(lines.filter((_, j) => j !== l.id))} aria-label={t('delete')}><Trash2 size={16} /></button> },
        ]} />
      </div>
    </Modal>
  );
}

// ---------------------------------------------------------------- stock counts
export function Counts() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const whs = useWarehouses();
  const { data: cats } = useApi<any[]>('/categories');
  const { data, reload } = useApi<any[]>('/stock/counts');
  const [open, setOpen] = useState<number | null>(null);
  const [starting, setStarting] = useState(false);
  const [wh, setWh] = useState('');
  const [cat, setCat] = useState('');
  const [notes, setNotes] = useState('');
  const start = async () => {
    try { const r = await api.post<{ id: number }>('/stock/counts', { warehouseId: wh || whs[0]?.id, categoryId: cat || null, notes: notes || null }); setStarting(false); void reload(); setOpen(r.id); }
    catch (e) { toast(errMsg(e), true); }
  };
  return (
    <div className="stack">
      <PageHead title={t('nav.counts')}>{can('inventory.count') && <button className="btn primary" onClick={() => setStarting(true)}><Plus size={16} />{t('inv.newCount')}</button>}</PageHead>
      <div className="card flush">
        <Table rows={data} onRow={(r: any) => setOpen(r.id)} columns={[
          { key: 'number', label: t('number') }, { key: 'createdAt', label: t('date'), render: (r: any) => dateTime(r.createdAt, lang) },
          { key: 'warehouse', label: t('warehouse'), render: (r: any) => whs.find((w) => w.id === r.warehouseId)?.name },
          { key: 'status', label: t('status'), render: (r: any) => <span className={'badge ' + (r.status === 'posted' ? 'ok' : 'warn')}>{r.status === 'posted' ? t('pur.posted') : t('pur.draft')}</span> },
          { key: 'progress', label: t('inv.counted'), num: true, render: (r: any) => `${r.counted} / ${r.lines}` }, { key: 'notes', label: t('notes') },
        ]} />
      </div>
      {starting && (
        <Modal title={t('inv.newCount')} onClose={() => setStarting(false)} footer={<><button className="btn" onClick={() => setStarting(false)}>{t('cancel')}</button><button className="btn primary" onClick={() => void start()}>{t('confirm')}</button></>}>
          <div className="stack">
            <Field label={t('warehouse')}><Select value={wh} onChange={(e) => setWh(e.target.value)}>{whs.filter((w) => w.active).map((w) => <option key={w.id} value={w.id}>{w.name}</option>)}</Select></Field>
            <Field label={t('category')}><Select value={cat} onChange={(e) => setCat(e.target.value)}><option value="">{t('all')}</option>{cats?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
            <Field label={t('notes')}><Input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
          </div>
        </Modal>
      )}
      {open && <CountSheet id={open} onClose={() => { setOpen(null); void reload(); }} />}
    </div>
  );
}

function CountSheet({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const { data, reload } = useApi<any>('/stock/counts/' + id);
  const [vals, setVals] = useState<Record<number, string>>({});
  const [scan, setScan] = useState('');
  const [onlyDiff, setOnlyDiff] = useState(false);
  useEffect(() => { if (data) setVals(Object.fromEntries(data.lines.map((l: any) => [l.id, l.countedQuantity == null ? '' : String(l.countedQuantity)]))); }, [data]);
  if (!data) return null;
  const draft = data.count.status === 'draft';
  const dirty = data.lines.filter((l: any) => (l.countedQuantity == null ? '' : String(l.countedQuantity)) !== (vals[l.id] ?? ''));
  const saveLines = async () => {
    await api.put(`/stock/counts/${id}/lines`, dirty.map((l: any) => ({ lineId: l.id, countedQuantity: vals[l.id] === '' ? null : vals[l.id] })));
    toast(t('saved')); void reload();
  };
  const post = async () => {
    try { if (dirty.length) await saveLines(); await api.post(`/stock/counts/${id}/post`); toast(t('saved')); onClose(); } catch (e) { toast(errMsg(e), true); }
  };
  // Scanning a barcode adds one to that product's count.
  const onScan = () => {
    const l = data.lines.find((x: any) => x.barcodes.includes(scan.trim()) || x.sku === scan.trim().toUpperCase());
    if (!l) { toast(t('pos.notFound'), true); return; }
    setVals({ ...vals, [l.id]: String(Number(vals[l.id] || 0) + 1) }); setScan('');
  };
  const rows = data.lines.filter((l: any) => !onlyDiff || (vals[l.id] !== '' && Number(vals[l.id]) !== Number(l.systemQuantity)));
  return (
    <Modal size="wide" title={data.count.number} onClose={onClose} footer={draft && <>
      {can('inventory.count') && <button className="btn" disabled={!dirty.length} onClick={() => void saveLines().catch((e) => toast(errMsg(e), true))}>{t('save')}</button>}
      {can('inventory.adjust') && <button className="btn primary" onClick={() => void post()}><ClipboardCheck size={16} />{t('inv.postCount')}</button>}
    </>}>
      <div className="row" style={{ marginBottom: 10 }}>
        {draft && <Input style={{ width: 260 }} placeholder={t('barcode')} value={scan} onChange={(e) => setScan(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter') onScan(); }} />}
        <Check label={t('inv.difference')} checked={onlyDiff} onChange={setOnlyDiff} />
      </div>
      <Table rows={rows} columns={[
        { key: 'sku', label: t('sku') }, { key: 'nameEn', label: t('product') }, { key: 'rackLocation', label: t('prod.rack') },
        { key: 'systemQuantity', label: t('inv.system'), num: true, render: (l: any) => num(l.systemQuantity) },
        { key: 'c', label: t('inv.counted'), render: (l: any) => draft ? <Input style={{ width: 100 }} inputMode="decimal" value={vals[l.id] ?? ''} onChange={(e) => setVals({ ...vals, [l.id]: e.target.value.replace(',', '.') })} /> : num(l.countedQuantity) },
        { key: 'd', label: t('inv.difference'), num: true, render: (l: any) => { const v = vals[l.id]; if (v === '' || v == null) return ''; const df = Number(v) - Number(l.systemQuantity); return <span style={{ color: df < 0 ? 'var(--danger)' : df > 0 ? 'var(--ok)' : undefined }}>{df > 0 ? '+' : ''}{num(df)}</span>; } },
      ]} />
    </Modal>
  );
}

// ---------------------------------------------------------------- labels
export function Labels() {
  const { t, lang } = useI18n();
  const print = usePrint();
  const [items, setItems] = useState<{ p: any; copies: string }[]>([]);
  const [showPrice, setShowPrice] = useState(true);
  const sheet = (
    <div className="label-sheet">
      {items.flatMap(({ p, copies }) => Array.from({ length: Math.min(Number(copies) || 0, 500) }, (_, i) => <LabelCard key={p.id + '-' + i} p={p} showPrice={showPrice} lang={lang} />))}
    </div>
  );
  return (
    <div className="stack">
      <PageHead title={t('inv.labels')}><button className="btn primary" disabled={!items.length} onClick={() => print(sheet, 'label')}><Printer size={16} />{t('inv.printLabels')}</button></PageHead>
      <div className="card stack">
        <ProductPicker onPick={(p) => setItems((x) => [...x, { p, copies: '1' }])} />
        <Check label={t('price')} checked={showPrice} onChange={setShowPrice} />
        <Table rows={items.map((x, i) => ({ ...x, id: i }))} columns={[
          { key: 'n', label: t('product'), render: (r: any) => localName(lang, r.p) },
          { key: 'b', label: t('barcode'), render: (r: any) => <span className="mono">{r.p.barcodes[0] ?? r.p.sku}</span> },
          { key: 'c', label: t('inv.copies'), render: (r: any) => <Input style={{ width: 90 }} type="number" min={1} max={500} value={r.copies} onChange={(e) => setItems(items.map((x, j) => (j === r.id ? { ...x, copies: e.target.value } : x)))} /> },
          { key: 'x', label: '', render: (r: any) => <button className="icon-btn" onClick={() => setItems(items.filter((_, j) => j !== r.id))} aria-label={t('delete')}><Trash2 size={16} /></button> },
        ]} />
      </div>
      {items.length > 0 && <div className="preview-frame">{sheet}</div>}
    </div>
  );
}

function LabelCard({ p, showPrice, lang }: { p: any; showPrice: boolean; lang: any }) {
  const [svg, setSvg] = useState<SVGSVGElement | null>(null);
  const code = p.barcodes[0] ?? p.sku;
  useEffect(() => {
    if (!svg) return;
    const ean = /^\d{13}$/.test(code) ? 'EAN13' : /^\d{8}$/.test(code) ? 'EAN8' : 'CODE128';
    try { JsBarcode(svg, code, { format: ean, height: 40, width: 1.4, fontSize: 11, margin: 0, displayValue: true }); }
    catch { JsBarcode(svg, code, { format: 'CODE128', height: 40, width: 1.4, fontSize: 11, margin: 0 }); }
  }, [svg, code]);
  return (
    <div className="plabel">
      <div className="ln">{localName(lang, p)}{p.size ? ' ' + p.size : ''}</div>
      <svg ref={setSvg} />
      {showPrice && <div className="lp">{money(p.sellingPrice)}</div>}
    </div>
  );
}
