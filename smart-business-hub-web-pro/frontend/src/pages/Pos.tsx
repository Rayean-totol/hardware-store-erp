import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Camera, UtensilsCrossed, Pause, Play, Trash2, Plus, Minus, Printer, X, Inbox } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced, uuid } from '../lib/hooks';
import { money, num } from '../lib/format';
import { d, sub, toFixed, add } from '../lib/dec';
import { Alert, Check, Input, Modal, Select, useToast, usePrint } from '../components/ui';
import { CustomerPicker } from '../components/Pickers';
import { InvoiceDoc, type Paper } from '../components/Docs';
import CafePos from './CafePos';

interface PosProduct {
  id: number; sku: string; nameEn: string; nameAr: string | null; nameBn: string | null; nameBanglish: string | null; size: string | null; variant: string | null;
  sellingPrice: number; wholesalePrice: number; vatRate: number; imagePath: string | null; categoryId: number | null;
  baseUnitId: number; baseUnit: string; allowsFraction: boolean; stock: number; barcodes: string[];
  units: { unitId: number; code: string; factor: number; sellingPrice: number | null; wholesalePrice: number | null; allowsFraction: boolean }[];
}
interface CartLine { key: string; product: PosProduct; unitId: number; qty: string; discount: string; price: string | null }
interface Preview { lines: { productId: number; unitPrice: number; quantity: number; discount: number; vatRate: number; net: number; vat: number; total: number }[]; subtotal: number; vatTotal: number; total: number; discountTotal: number }
interface Pay { method: 'cash' | 'card' | 'bank' | 'credit'; amount: string; reference: string }

const unitOf = (p: PosProduct, unitId: number) => p.units.find((u) => u.unitId === unitId);
const fractionOk = (l: CartLine) => (l.unitId === l.product.baseUnitId ? l.product.allowsFraction : unitOf(l.product, l.unitId)?.allowsFraction ?? false);
const unitCode = (l: CartLine) => (l.unitId === l.product.baseUnitId ? l.product.baseUnit : unitOf(l.product, l.unitId)?.code ?? '');

export default function Pos() {
  const { me } = useAuth();
  const [retail, setRetail] = useState(() => sessionStorage.getItem('sbh.posView') === 'retail');
  if (me?.company.posMode === 'cafeteria' && !retail) return <CafePos onRetail={() => { sessionStorage.setItem('sbh.posView', 'retail'); setRetail(true); }} />;
  return <RetailPos onCafe={me?.company.posMode === 'cafeteria' ? () => { sessionStorage.removeItem('sbh.posView'); setRetail(false); } : undefined} />;
}

function RetailPos({ onCafe }: { onCafe?: () => void }) {
  const { t, lang } = useI18n();
  const { me, can, mod } = useAuth();
  const toast = useToast();
  const print = usePrint();
  const [q, setQ] = useState('');
  const dq = useDebounced(q, 200);
  const [cat, setCat] = useState<number | null>(null);
  const [products, setProducts] = useState<PosProduct[]>([]);
  const [cart, setCart] = useState<CartLine[]>([]);
  const [customer, setCustomer] = useState<any | null>(null);
  const [projects, setProjects] = useState<any[]>([]);
  const [projectId, setProjectId] = useState<number | null>(null);
  const [priceMode, setPriceMode] = useState<'retail' | 'wholesale'>('retail');
  const [incl, setIncl] = useState<boolean>(me?.company.pricesIncludeVat ?? true);
  const [kind, setKind] = useState<'simplified' | 'standard'>('simplified');
  const [preview, setPreview] = useState<Preview | null>(null);
  const [previewErr, setPreviewErr] = useState('');
  const [payOpen, setPayOpen] = useState(false);
  const [heldOpen, setHeldOpen] = useState(false);
  const [camOpen, setCamOpen] = useState(false);
  const [done, setDone] = useState<any | null>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const { data: categories } = useApi<any[]>('/categories');

  // Product grid / search
  useEffect(() => {
    let live = true;
    const qs = new URLSearchParams({ take: '60' });
    if (dq.trim()) qs.set('q', dq.trim());
    if (cat) qs.set('categoryId', String(cat));
    api.get<PosProduct[]>('/pos/products?' + qs).then((r) => live && setProducts(r)).catch(() => {});
    return () => { live = false; };
  }, [dq, cat]);

  useEffect(() => {
    setProjectId(null);
    if (customer?.isContractor) api.get<any>('/customers/' + customer.id).then((r) => setProjects(r.projects.filter((p: any) => p.active))).catch(() => setProjects([]));
    else setProjects([]);
    if (customer?.priceLevel) setPriceMode(customer.priceLevel);
  }, [customer]);

  const addProduct = useCallback((p: PosProduct, unitId?: number | null) => {
    const uid = unitId ?? p.baseUnitId;
    setCart((c) => {
      const i = c.findIndex((l) => l.product.id === p.id && l.unitId === uid && l.price === null && d(l.discount) === 0n);
      if (i >= 0) { const n = [...c]; n[i] = { ...n[i], qty: toFixed(add(d(n[i].qty), d(1)), fractionOk(n[i]) ? 3 : 0).replace(/\.?0+$/, '') || '1' }; return n; }
      return [...c, { key: uuid(), product: p, unitId: uid, qty: '1', discount: '0', price: null }];
    });
  }, []);

  /** Barcode scanners type the code and press Enter. Exact barcode/SKU match adds immediately. */
  const onScan = async (code: string) => {
    const c = code.trim();
    if (!c) return;
    try {
      const hit = await api.get<{ productId: number; unitId: number | null }>('/products/lookup?code=' + encodeURIComponent(c));
      const list = await api.get<PosProduct[]>('/pos/products?take=50&q=' + encodeURIComponent(c));
      const p = list.find((x) => x.id === hit.productId);
      if (p) { addProduct(p, hit.unitId); setQ(''); return; }
    } catch { /* not a barcode: fall through to name search */ }
    if (products.length === 1) { addProduct(products[0]); setQ(''); return; }
    if (products.length === 0) toast(t('pos.notFound'), true);
  };

  // Authoritative totals from the server (customer prices, VAT rounding).
  const req = useMemo(() => ({
    lines: cart.map((l) => ({ productId: l.product.id, unitId: l.unitId, quantity: l.qty || '0', unitPrice: l.price, discount: l.discount || '0' })),
    payments: [], customerId: customer?.id ?? null, projectId, priceMode, pricesIncludeVat: incl, invoiceKind: kind,
  }), [cart, customer, projectId, priceMode, incl, kind]);
  const dreq = useDebounced(req, 150);
  useEffect(() => {
    if (dreq.lines.length === 0) { setPreview(null); setPreviewErr(''); return; }
    let live = true;
    api.post<Preview>('/sales/preview', dreq).then((p) => { if (live) { setPreview(p); setPreviewErr(''); } }).catch((e) => live && setPreviewErr(errMsg(e)));
    return () => { live = false; };
  }, [dreq]);

  const setLine = (key: string, patch: Partial<CartLine>) => setCart((c) => c.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  const removeLine = (key: string) => setCart((c) => c.filter((l) => l.key !== key));
  const clear = () => { setCart([]); setCustomer(null); setPreview(null); setKind('simplified'); };

  const hold = async () => {
    if (!cart.length) return;
    const label = prompt(t('pos.holdLabel'), customer?.name ?? '') ?? undefined;
    if (label === undefined) return;
    try {
      await api.post('/held-sales', { label, payload: { cart, customer, projectId, priceMode, incl, kind } });
      clear(); toast(t('saved'));
    } catch (e) { toast(errMsg(e), true); }
  };
  const resume = (h: any) => {
    const p = typeof h.payload === 'string' ? JSON.parse(h.payload) : h.payload;
    if (p.cafe) { toast(t('cafe.heldCafe'), true); return; }
    setCart(p.cart ?? []); setCustomer(p.customer ?? null); setPriceMode(p.priceMode ?? 'retail'); setIncl(p.incl ?? true); setKind(p.kind ?? 'simplified');
    setTimeout(() => setProjectId(p.projectId ?? null), 300);
    void api.del('/held-sales/' + h.id);
    setHeldOpen(false);
  };

  const pLine = (i: number) => preview?.lines[i];
  const total = preview?.total ?? 0;

  useEffect(() => {
    const h = (e: KeyboardEvent) => {
      if (e.key === 'F2') { e.preventDefault(); searchRef.current?.focus(); }
      if (e.key === 'F9' && cart.length && preview && !previewErr) { e.preventDefault(); setPayOpen(true); }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [cart.length, preview, previewErr]);

  return (
    <div className="pos">
      <section className="pos-left">
        <div className="row" style={{ flexWrap: 'nowrap' }}>
          <input ref={searchRef} className="input" autoFocus value={q} placeholder={t('pos.searchPlaceholder')} aria-label={t('search')}
            onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void onScan(q); } }} />
          <button className="btn" onClick={() => setCamOpen(true)} title={t('pos.camera')}><Camera size={18} /></button>
          {onCafe && <button className="btn" onClick={onCafe} title={t('cafe.cafeView')}><UtensilsCrossed size={18} /></button>}
        </div>
        <div className="chips">
          <button className={'chip ' + (cat === null ? 'on' : '')} onClick={() => setCat(null)}>{t('pos.allCategories')}</button>
          {categories?.map((c) => <button key={c.id} className={'chip ' + (cat === c.id ? 'on' : '')} onClick={() => setCat(c.id)}>{localName(lang, c)}</button>)}
        </div>
        <div className="pos-grid">
          {products.length === 0 && <div className="empty" style={{ gridColumn: '1/-1' }}>{t('noData')}</div>}
          {products.map((p) => (
            <button key={p.id} className="pos-tile" onClick={() => addProduct(p)}>
              {p.imagePath && <img src={'/api/images/products/' + p.imagePath} alt="" loading="lazy" />}
              <span className="nm">{localName(lang, p)}{p.size ? ' · ' + p.size : ''}</span>
              <span className="small muted">{p.sku} · {t('pos.stock')}: {num(p.stock)} {p.baseUnit}</span>
              <span className="pr">{money(priceMode === 'wholesale' && p.wholesalePrice > 0 ? p.wholesalePrice : p.sellingPrice, '')}</span>
            </button>
          ))}
        </div>
      </section>

      <section className="pos-right">
        <div className="card stack" style={{ padding: 10, gap: 8 }}>
          {mod('customers') && <CustomerPicker value={customer} onChange={setCustomer} />}
          {projects.length > 0 && (
            <Select value={projectId ?? ''} onChange={(e) => setProjectId(e.target.value ? Number(e.target.value) : null)} aria-label={t('pos.project')}>
              <option value="">{t('pos.project')}: —</option>{projects.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
            </Select>
          )}
          <div className="row">
            <div className="chips">
              <button className={'chip ' + (priceMode === 'retail' ? 'on' : '')} onClick={() => setPriceMode('retail')}>{t('retail')}</button>
              <button className={'chip ' + (priceMode === 'wholesale' ? 'on' : '')} onClick={() => setPriceMode('wholesale')}>{t('wholesale')}</button>
            </div>
            <Check label={t('pos.inclVat')} checked={incl} onChange={setIncl} />
          </div>
        </div>
        <div className="card flush cart">
          {cart.length === 0 && <div className="empty">{t('pos.empty')}</div>}
          {cart.map((l, i) => {
            const pl = pLine(i);
            const unitOpts = [{ unitId: l.product.baseUnitId, code: l.product.baseUnit }, ...l.product.units.map((u) => ({ unitId: u.unitId, code: u.code }))];
            return (
              <div key={l.key} className="cart-line">
                <div style={{ minWidth: 0 }}>
                  <div style={{ fontWeight: 600 }}>{localName(lang, l.product)}</div>
                  <div className="small muted">{l.product.sku}{pl ? ` · ${money(pl.unitPrice, '')} · ${t('vat')} ${num(pl.vatRate)}%` : ''}</div>
                </div>
                <div className="num" style={{ fontWeight: 700 }}>{pl ? money(pl.total, '') : '…'}</div>
                <div className="row" style={{ gridColumn: '1/-1', gap: 6 }}>
                  <span className="qty">
                    <button className="btn sm" onClick={() => { const n = sub(d(l.qty), d(1)); if (n > 0n) setLine(l.key, { qty: toFixed(n, 3).replace(/\.?0+$/, '') }); }} aria-label="-"><Minus size={14} /></button>
                    <input className="input" inputMode="decimal" value={l.qty} aria-label={t('quantity')}
                      onChange={(e) => { const v = e.target.value.replace(',', '.'); if (/^\d*(\.\d{0,3})?$/.test(v)) setLine(l.key, { qty: fractionOk(l) ? v : v.split('.')[0] }); }} />
                    <button className="btn sm" onClick={() => setLine(l.key, { qty: toFixed(add(d(l.qty), d(1)), 3).replace(/\.?0+$/, '') })} aria-label="+"><Plus size={14} /></button>
                  </span>
                  {unitOpts.length > 1 ? (
                    <select className="input" style={{ width: 'auto', minHeight: 28, padding: '2px 6px' }} value={l.unitId} onChange={(e) => setLine(l.key, { unitId: Number(e.target.value), price: null })}>
                      {unitOpts.map((u) => <option key={u.unitId} value={u.unitId}>{u.code}</option>)}
                    </select>
                  ) : <span className="small muted">{unitCode(l)}</span>}
                  {can('pos.discount') && (
                    <input className="input" style={{ width: 90, minHeight: 28 }} inputMode="decimal" value={l.discount} placeholder={t('pos.lineDiscount')} title={t('pos.lineDiscount')}
                      onChange={(e) => { const v = e.target.value.replace(',', '.'); if (/^\d*(\.\d{0,2})?$/.test(v)) setLine(l.key, { discount: v }); }} />
                  )}
                  {(can('pos.discount') || can('products.prices')) && (
                    <input className="input" style={{ width: 90, minHeight: 28 }} inputMode="decimal" value={l.price ?? ''} placeholder={t('price')} title={t('price')}
                      onChange={(e) => { const v = e.target.value.replace(',', '.'); if (/^\d*(\.\d{0,4})?$/.test(v)) setLine(l.key, { price: v === '' ? null : v }); }} />
                  )}
                  <div className="grow" />
                  <button className="icon-btn" onClick={() => removeLine(l.key)} aria-label={t('delete')}><Trash2 size={16} /></button>
                </div>
              </div>
            );
          })}
        </div>
        {previewErr && <Alert kind="err">{previewErr}</Alert>}
        <div className="card flush">
          <div className="totals">
            <span className="muted">{t('subtotal')}</span><span className="num">{money(preview?.subtotal ?? 0, '')}</span>
            {(preview?.discountTotal ?? 0) > 0 && <><span className="muted">{t('discount')}</span><span className="num">{money(preview!.discountTotal, '')}</span></>}
            <span className="muted">{t('vat')}</span><span className="num">{money(preview?.vatTotal ?? 0, '')}</span>
            <span className="grand">{t('total')}</span><span className="grand num">{money(total, me?.company.currency)}</span>
            <span className="small muted">{t('pos.items', { n: cart.length })}</span>
          </div>
          <div className="row" style={{ padding: '0 10px 10px', flexWrap: 'nowrap' }}>
            <button className="btn" onClick={() => void hold()} disabled={!cart.length} title={t('pos.hold')}><Pause size={16} /><span className="desktop-only">{t('pos.hold')}</span></button>
            <button className="btn" onClick={() => setHeldOpen(true)} title={t('pos.held')}><Inbox size={16} /><span className="desktop-only">{t('pos.held')}</span></button>
            <button className="btn" onClick={clear} disabled={!cart.length} title={t('pos.clear')}><X size={16} /></button>
            <button className="btn primary lg grow" disabled={!cart.length || !preview || !!previewErr || !me?.license.allowsTransactions} onClick={() => setPayOpen(true)}>{t('pos.pay')} (F9)</button>
          </div>
        </div>
      </section>

      {payOpen && preview && (
        <PaymentModal total={preview.total} customer={customer} kind={kind} setKind={setKind} onClose={() => setPayOpen(false)}
          onSubmit={async (payments) => {
            const body = { ...req, payments, clientUuid: uuid() };
            const res = await api.post<{ id: number; number: string; total: number; changeAmount: number }>('/sales', body);
            setPayOpen(false);
            const full = await api.get<any>('/sales/' + res.id);
            setDone(full); clear();
          }} />
      )}
      {heldOpen && <HeldModal onClose={() => setHeldOpen(false)} onResume={resume} />}
      {camOpen && <CameraScanner onClose={() => setCamOpen(false)} onCode={(c) => { setCamOpen(false); void onScan(c); }} />}
      {done && (
        <Modal title={t('pos.completed')} onClose={() => { setDone(null); searchRef.current?.focus(); }}
          footer={<>
            <DrawerButton />
            <button className="btn" onClick={() => print(<InvoiceDoc data={done} paper="a4" lang={lang} />, 'a4')}><Printer size={16} />{t('pos.printA4')}</button>
            <button className="btn" onClick={() => print(<InvoiceDoc data={done} paper="58" lang={lang} />, '58')}><Printer size={16} />58mm</button>
            <button className="btn primary" autoFocus onClick={() => print(<InvoiceDoc data={done} paper={(localStorage.getItem('sbh.receipt') as Paper) ?? '80'} lang={lang} />, (localStorage.getItem('sbh.receipt') as Paper) ?? '80')}><Printer size={16} />{t('pos.printReceipt')}</button>
            <button className="btn" onClick={() => { setDone(null); searchRef.current?.focus(); }}>{t('pos.newSale')}</button>
          </>}>
          <div className="stack" style={{ alignItems: 'center', textAlign: 'center' }}>
            <div className="muted">{done.sale.number}</div>
            <div style={{ fontSize: 30, fontWeight: 800 }}>{money(done.sale.total, me?.company.currency)}</div>
            {Number(done.sale.changeAmount) > 0 && <div style={{ fontSize: 22 }}>{t('pos.change')}: <b>{money(done.sale.changeAmount, '')}</b></div>}
          </div>
        </Modal>
      )}
    </div>
  );
}

export function PaymentModal({ total, customer, kind, setKind, onClose, onSubmit }: {
  total: number; customer: any | null; kind: string; setKind: (k: 'simplified' | 'standard') => void; onClose: () => void; onSubmit: (p: any[]) => Promise<void>;
}) {
  const { t } = useI18n();
  const { can } = useAuth();
  const [pays, setPays] = useState<Pay[]>([{ method: 'cash', amount: toFixed(d(total)), reference: '' }]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const paid = pays.filter((p) => p.method !== 'credit').reduce((s, p) => add(s, d(p.amount)), 0n);
  const remaining = sub(d(total), paid);
  const nonCash = pays.filter((p) => p.method === 'card' || p.method === 'bank').reduce((s, p) => add(s, d(p.amount)), 0n);
  const cashIn = pays.filter((p) => p.method === 'cash').reduce((s, p) => add(s, d(p.amount)), 0n);
  const change = remaining < 0n ? (cashIn > -remaining ? -remaining : cashIn) : 0n;
  const methods: Pay['method'][] = ['cash', 'card', 'bank', ...(can('pos.credit') && customer ? ['credit' as const] : [])];
  const quick = [5, 10, 50, 100, 200, 500].map((n) => Math.ceil(total / n) * n).filter((v, i, a) => v >= total && a.indexOf(v) === i).slice(0, 4);
  const submit = async () => {
    setErr('');
    if (nonCash > d(total)) { setErr(t('pos.remaining')); return; }
    const payments = pays.filter((p) => p.method !== 'credit' && d(p.amount) > 0n).map((p) => ({ method: p.method, amount: toFixed(d(p.amount)), reference: p.reference || null }));
    if (remaining > 0n && pays.some((p) => p.method === 'credit')) payments.push({ method: 'credit', amount: toFixed(remaining), reference: null });
    setBusy(true);
    try { await onSubmit(payments); } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal title={t('pos.pay')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary lg" disabled={busy} onClick={() => void submit()}>{t('pos.complete')}</button></>}>
      <div className="stack">
        <div className="spread"><span>{t('total')}</span><span style={{ fontSize: 26, fontWeight: 800 }}>{money(total)}</span></div>
        <div className="chips">
          <button className={'chip ' + (kind === 'simplified' ? 'on' : '')} onClick={() => setKind('simplified')}>{t('pos.simplified')}</button>
          <button className={'chip ' + (kind === 'standard' ? 'on' : '')} onClick={() => setKind('standard')} disabled={!customer}>{t('pos.standard')}</button>
        </div>
        {pays.map((p, i) => (
          <div key={i} className="row" style={{ flexWrap: 'nowrap' }}>
            <Select style={{ width: 150 }} value={p.method} onChange={(e) => setPays(pays.map((x, j) => (j === i ? { ...x, method: e.target.value as Pay['method'] } : x)))}>
              {methods.map((m) => <option key={m} value={m}>{t(('pos.' + m) as MessageKey)}</option>)}
            </Select>
            {p.method === 'credit' ? <span className="grow muted">{money(toFixed(remaining > 0n ? remaining : 0n))}</span> : (
              <Input inputMode="decimal" value={p.amount} autoFocus={i === pays.length - 1} onFocus={(e) => e.target.select()}
                onChange={(e) => { const v = e.target.value.replace(',', '.'); if (/^\d*(\.\d{0,2})?$/.test(v)) setPays(pays.map((x, j) => (j === i ? { ...x, amount: v } : x))); }}
                onKeyDown={(e) => { if (e.key === 'Enter') void submit(); }} />
            )}
            {(p.method === 'card' || p.method === 'bank') && <Input style={{ width: 130 }} placeholder={t('reference')} value={p.reference} onChange={(e) => setPays(pays.map((x, j) => (j === i ? { ...x, reference: e.target.value } : x)))} />}
            {pays.length > 1 && <button className="icon-btn" onClick={() => setPays(pays.filter((_, j) => j !== i))} aria-label={t('delete')}><X size={16} /></button>}
          </div>
        ))}
        <div className="row">
          <button className="btn sm" onClick={() => setPays([...pays, { method: 'card', amount: toFixed(remaining > 0n ? remaining : 0n), reference: '' }])}><Plus size={14} />{t('pos.addPayment')}</button>
          {pays.length === 1 && pays[0].method === 'cash' && quick.map((v) => <button key={v} className="btn sm" onClick={() => setPays([{ ...pays[0], amount: String(v) }])}>{v}</button>)}
        </div>
        <div className="totals card" style={{ padding: 10 }}>
          <span>{t('paid')}</span><span className="num">{money(toFixed(paid))}</span>
          {remaining > 0n && <><span>{t('pos.remaining')}</span><span className="num" style={{ color: 'var(--danger)' }}>{money(toFixed(remaining))}</span></>}
          {change > 0n && <><span className="grand">{t('pos.change')}</span><span className="grand num">{money(toFixed(change))}</span></>}
        </div>
        {err && <Alert kind="err">{err}</Alert>}
      </div>
    </Modal>
  );
}

export function HeldModal({ onClose, onResume }: { onClose: () => void; onResume: (h: any) => void }) {
  const { t, lang } = useI18n();
  const { data, reload } = useApi<any[]>('/held-sales');
  return (
    <Modal title={t('pos.held')} onClose={onClose}>
      {!data?.length && <div className="empty">{t('noData')}</div>}
      <div className="stack">
        {data?.map((h) => {
          const p = typeof h.payload === 'string' ? JSON.parse(h.payload) : h.payload;
          return (
            <div key={h.id} className="spread card" style={{ padding: 10 }}>
              <div><b>{h.label}</b><div className="small muted">{new Date(h.createdAt + (h.createdAt.endsWith('Z') ? '' : 'Z')).toLocaleString(lang)} · {t('pos.items', { n: p.cart?.length ?? 0 })}</div></div>
              <div className="row">
                <button className="btn primary sm" onClick={() => onResume(h)}><Play size={14} />{t('pos.resume')}</button>
                <button className="btn sm danger" onClick={async () => { await api.del('/held-sales/' + h.id); void reload(); }} aria-label={t('delete')}><Trash2 size={14} /></button>
              </div>
            </div>
          );
        })}
      </div>
    </Modal>
  );
}

/** Camera barcode scanning via the browser BarcodeDetector API (Chrome/Edge on Android, Windows, macOS). */
function CameraScanner({ onClose, onCode }: { onClose: () => void; onCode: (c: string) => void }) {
  const { t } = useI18n();
  const video = useRef<HTMLVideoElement>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    const BD = (window as any).BarcodeDetector;
    if (!BD || !navigator.mediaDevices?.getUserMedia) { setErr(t('pos.cameraUnsupported')); return; }
    let stream: MediaStream | null = null, stop = false, timer = 0;
    const detector = new BD({ formats: ['ean_13', 'ean_8', 'upc_a', 'upc_e', 'code_128', 'code_39', 'qr_code', 'itf'] });
    navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } }).then(async (s) => {
      stream = s;
      if (!video.current) return;
      video.current.srcObject = s; await video.current.play();
      const tick = async () => {
        if (stop || !video.current) return;
        try { const r = await detector.detect(video.current); if (r.length) { onCode(r[0].rawValue); return; } } catch { /* frame not ready */ }
        timer = window.setTimeout(tick, 250);
      };
      void tick();
    }).catch((e) => setErr(String(e?.message ?? e) + ' — ' + t('pos.cameraUnsupported')));
    return () => { stop = true; clearTimeout(timer); stream?.getTracks().forEach((x) => x.stop()); };
  }, [onCode, t]);
  return (
    <Modal title={t('pos.camera')} onClose={onClose}>
      {err ? <Alert kind="warn">{err}</Alert> : <video ref={video} style={{ width: '100%', borderRadius: 8, background: '#000' }} playsInline muted />}
    </Modal>
  );
}

/**
 * Cash drawer kick (ESC p) through Web Serial, for drawers wired to a serial/USB-serial receipt printer.
 * Only shown where the browser supports Web Serial (Chrome/Edge desktop on localhost or HTTPS).
 * Most drawers are instead opened by the receipt printer driver's "open drawer" option when a receipt prints.
 */
function DrawerButton() {
  const { t } = useI18n();
  const toast = useToast();
  const serial = (navigator as any).serial;
  if (!serial) return null;
  const kick = async () => {
    try {
      const ports = await serial.getPorts();
      const port = ports[0] ?? (await serial.requestPort());
      if (!port.readable) await port.open({ baudRate: 9600 });
      const w = port.writable.getWriter();
      await w.write(new Uint8Array([0x1b, 0x70, 0x00, 0x19, 0xfa]));
      w.releaseLock();
    } catch (e) { toast(errMsg(e), true); }
  };
  return <button className="btn" onClick={() => void kick()}>{t('pos.drawer')}</button>;
}
