import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ChefHat, Expand, Minimize, Minus, Pause, Inbox, Plus, Printer, ShoppingBag, Store, Trash2, UtensilsCrossed, X, LayoutGrid } from 'lucide-react';
import { useI18n } from '../i18n';
import { api } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced, uuid } from '../lib/hooks';
import { money } from '../lib/format';
import { Alert, Field, Input, Modal, TextArea, useToast, usePrint } from '../components/ui';
import { InvoiceDoc, KitchenTicketDoc, type Paper } from '../components/Docs';
import { HeldModal, PaymentModal } from './Pos';

export interface CafeOption { id: number; kind: 'size' | 'addon'; name: string; nameAr: string | null; price: number }
export interface CafeProduct {
  id: number; sku: string; nameEn: string; nameAr: string | null; sellingPrice: number; vatRate: number; imagePath: string | null;
  categoryId: number | null; description: string | null; options: CafeOption[]; baseUnitId: number;
}
export interface CafeLine { key: string; product: CafeProduct; qty: number; sizeId: number | null; addonIds: number[]; note: string }
interface Preview { lines: { productId: number; description: string; optionsText: string | null; unitPrice: number; quantity: number; total: number }[]; subtotal: number; vatTotal: number; total: number }

type CardSize = 's' | 'm' | 'l';
const cardWidth: Record<CardSize, number> = { s: 130, m: 175, l: 230 };

/** Same product + same size + same add-ons + same note = same bill line (quantity increases). */
export const lineKey = (productId: number, sizeId: number | null, addonIds: number[], note: string) =>
  [productId, sizeId ?? '-', [...addonIds].sort((a, b) => a - b).join('.'), note.trim()].join('|');

/** Price shown on a card: the product price, or "from" the cheapest size. Totals always come from the server. */
export function cardPrice(p: CafeProduct): { price: number; from: boolean } {
  const sizes = p.options.filter((o) => o.kind === 'size');
  if (!sizes.length) return { price: p.sellingPrice, from: false };
  const min = Math.min(...sizes.map((s) => s.price));
  return { price: min, from: sizes.some((s) => s.price !== min) };
}

export default function CafePos({ onRetail }: { onRetail: () => void }) {
  const { t, lang } = useI18n();
  const { me, can } = useAuth();
  const toast = useToast();
  const print = usePrint();
  const [q, setQ] = useState('');
  const dq = useDebounced(q, 150);
  const [cat, setCat] = useState<number | null>(null);
  const [all, setAll] = useState<CafeProduct[]>([]);
  const [cart, setCart] = useState<CafeLine[]>([]);
  const [orderType, setOrderType] = useState<'dine_in' | 'takeaway'>('dine_in');
  const [notes, setNotes] = useState('');
  const [size, setSize] = useState<CardSize>(() => (localStorage.getItem('sbh.cafeCard') as CardSize) || 'm');
  const [full, setFull] = useState(false);
  const [pick, setPick] = useState<{ product: CafeProduct; line?: CafeLine } | null>(null);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [previewErr, setPreviewErr] = useState('');
  const [payOpen, setPayOpen] = useState(false);
  const [heldOpen, setHeldOpen] = useState(false);
  const [newCat, setNewCat] = useState(false);
  const [done, setDone] = useState<any | null>(null);
  const { data: categories, reload: reloadCats } = useApi<any[]>('/categories');
  const rootRef = useRef<HTMLDivElement>(null);

  // The whole active menu is loaded once; search and category filtering are instant on the device.
  useEffect(() => { api.get<CafeProduct[]>('/pos/products?take=1000').then(setAll).catch((e) => toast(errMsg(e), true)); }, [toast]);
  useEffect(() => { localStorage.setItem('sbh.cafeCard', size); }, [size]);
  useEffect(() => {
    const h = () => setFull(!!document.fullscreenElement);
    document.addEventListener('fullscreenchange', h);
    return () => document.removeEventListener('fullscreenchange', h);
  }, []);
  const toggleFull = async () => {
    try { if (document.fullscreenElement) await document.exitFullscreen(); else await (rootRef.current ?? document.documentElement).requestFullscreen(); }
    catch { toast(t('cafe.fullscreenNo'), true); }
  };

  const shown = useMemo(() => {
    const n = dq.trim().toLowerCase();
    return all.filter((p) => (cat === null || p.categoryId === cat)
      && (!n || p.nameEn.toLowerCase().includes(n) || (p.nameAr ?? '').includes(dq.trim()) || p.sku.toLowerCase().includes(n)));
  }, [all, cat, dq]);
  const usedCats = useMemo(() => (categories ?? []).filter((c) => all.some((p) => p.categoryId === c.id)), [categories, all]);

  const addLine = useCallback((product: CafeProduct, sizeId: number | null, addonIds: number[], note: string, qty = 1, replaceKey?: string) => {
    const key = lineKey(product.id, sizeId, addonIds, note);
    setCart((c) => {
      const base = replaceKey ? c.filter((l) => l.key !== replaceKey) : c;
      const i = base.findIndex((l) => l.key === key);
      if (i >= 0) { const n = [...base]; n[i] = { ...n[i], qty: replaceKey ? qty : n[i].qty + qty }; return n; }
      return [...base, { key, product, qty, sizeId, addonIds, note }];
    });
  }, []);

  /** Tapping the photo adds the item; items with sizes or add-ons open the choice first. */
  const tap = (p: CafeProduct) => {
    if (p.options.length) setPick({ product: p });
    else addLine(p, null, [], '');
  };

  const req = useMemo(() => ({
    lines: cart.map((l) => ({ productId: l.product.id, quantity: String(l.qty), unitPrice: null, discount: '0', sizeOptionId: l.sizeId, addonIds: l.addonIds, note: l.note || null })),
    payments: [], priceMode: 'retail', pricesIncludeVat: me?.company.pricesIncludeVat ?? true, invoiceKind: 'simplified', orderType, notes: notes.trim() || null,
  }), [cart, me, orderType, notes]);
  const dreq = useDebounced(req, 120);
  useEffect(() => {
    if (!dreq.lines.length) { setPreview(null); setPreviewErr(''); return; }
    let live = true;
    api.post<Preview>('/sales/preview', dreq).then((p) => { if (live) { setPreview(p); setPreviewErr(''); } }).catch((e) => live && setPreviewErr(errMsg(e)));
    return () => { live = false; };
  }, [dreq]);

  const setQty = (key: string, qty: number) => setCart((c) => (qty <= 0 ? c.filter((l) => l.key !== key) : c.map((l) => (l.key === key ? { ...l, qty } : l))));
  const clear = () => { setCart([]); setNotes(''); setPreview(null); };
  const hold = async () => {
    if (!cart.length) return;
    const label = prompt(t('pos.holdLabel'), orderType === 'dine_in' ? t('cafe.dineIn') : t('cafe.takeaway')) ?? undefined;
    if (label === undefined) return;
    try { await api.post('/held-sales', { label, payload: { cafe: true, cart, orderType, notes } }); clear(); toast(t('saved')); }
    catch (e) { toast(errMsg(e), true); }
  };
  const resume = (h: any) => {
    const p = typeof h.payload === 'string' ? JSON.parse(h.payload) : h.payload;
    if (!p.cafe) { toast(t('cafe.heldRetail'), true); return; }
    setCart(p.cart ?? []); setOrderType(p.orderType ?? 'dine_in'); setNotes(p.notes ?? '');
    void api.del('/held-sales/' + h.id); setHeldOpen(false);
  };
  const printKitchen = (sale: any) => print(<KitchenTicketDoc data={sale} lang={lang} />, '80');
  const paper = (localStorage.getItem('sbh.receipt') as Paper) ?? '80';
  const optName = (o: CafeOption) => (lang === 'ar' && o.nameAr ? o.nameAr : o.name);

  return (
    <div className="cafe" ref={rootRef}>
      <section className="cafe-menu">
        <div className="row" style={{ flexWrap: 'nowrap' }}>
          <input className="input cafe-search" value={q} placeholder={t('cafe.search')} aria-label={t('search')} onChange={(e) => setQ(e.target.value)} />
          <div className="chips" role="group" aria-label={t('cafe.cardSize')}>
            {(['s', 'm', 'l'] as CardSize[]).map((s) => <button key={s} className={'chip ' + (size === s ? 'on' : '')} onClick={() => setSize(s)} title={t('cafe.cardSize')}>{s.toUpperCase()}</button>)}
          </div>
          <button className="btn" onClick={() => void toggleFull()} title={t('cafe.fullscreen')}>{full ? <Minimize size={18} /> : <Expand size={18} />}</button>
          <button className="btn" onClick={onRetail} title={t('cafe.retailView')}><Store size={18} /><span className="desktop-only">{t('cafe.retailView')}</span></button>
        </div>
        <div className="chips cafe-tabs">
          <button className={'chip ' + (cat === null ? 'on' : '')} onClick={() => setCat(null)}><LayoutGrid size={14} /> {t('pos.allCategories')}</button>
          {usedCats.map((c) => <button key={c.id} className={'chip ' + (cat === c.id ? 'on' : '')} onClick={() => setCat(c.id)}>{lang === 'ar' && c.nameAr ? c.nameAr : c.name}</button>)}
          {can('products.manage') && <button className="chip" onClick={() => setNewCat(true)}><Plus size={14} /> {t('cafe.newCategory')}</button>}
        </div>
        <div className="cafe-grid" style={{ gridTemplateColumns: `repeat(auto-fill, minmax(${cardWidth[size]}px, 1fr))` }}>
          {shown.length === 0 && <div className="empty" style={{ gridColumn: '1/-1' }}>{all.length ? t('noData') : t('cafe.noMenu')}</div>}
          {shown.map((p) => {
            const cp = cardPrice(p);
            return (
              <button key={p.id} className="cafe-card" onClick={() => tap(p)} aria-label={p.nameEn}>
                <div className="ph" style={{ height: Math.round(cardWidth[size] * 0.72) }}>
                  {p.imagePath ? <img src={'/api/images/products/' + p.imagePath} alt="" loading="lazy" draggable={false} /> : <span className="ph-empty">{(p.nameAr || p.nameEn).slice(0, 2)}</span>}
                </div>
                <span className="nm">{p.nameEn}</span>
                {p.nameAr && <span className="nm ar" dir="rtl">{p.nameAr}</span>}
                <span className="pr">{cp.from ? t('cafe.from') + ' ' : ''}{money(cp.price, '')}</span>
              </button>
            );
          })}
        </div>
      </section>

      <section className="cafe-bill">
        <div className="chips cafe-type">
          <button className={'chip lg ' + (orderType === 'dine_in' ? 'on' : '')} onClick={() => setOrderType('dine_in')}><UtensilsCrossed size={16} /> {t('cafe.dineIn')}</button>
          <button className={'chip lg ' + (orderType === 'takeaway' ? 'on' : '')} onClick={() => setOrderType('takeaway')}><ShoppingBag size={16} /> {t('cafe.takeaway')}</button>
        </div>
        <div className="card flush cart">
          {cart.length === 0 && <div className="empty">{t('cafe.empty')}</div>}
          {cart.map((l, i) => {
            const pl = preview?.lines[i];
            const sizeO = l.product.options.find((o) => o.id === l.sizeId);
            const adds = l.product.options.filter((o) => l.addonIds.includes(o.id));
            return (
              <div key={l.key} className="cafe-line">
                <button className="cafe-line-main" onClick={() => l.product.options.length && setPick({ product: l.product, line: l })}>
                  <b>{lang === 'ar' && l.product.nameAr ? l.product.nameAr : l.product.nameEn}{sizeO ? ' – ' + optName(sizeO) : ''}</b>
                  {adds.length > 0 && <span className="small muted">{adds.map((a) => '+ ' + optName(a)).join(', ')}</span>}
                  {l.note && <span className="small" style={{ color: 'var(--warn)' }}>✎ {l.note}</span>}
                </button>
                <span className="num" style={{ fontWeight: 700 }}>{pl ? money(pl.total, '') : '…'}</span>
                <span className="qty big">
                  <button className="btn" onClick={() => setQty(l.key, l.qty - 1)} aria-label="-"><Minus size={18} /></button>
                  <b className="num">{l.qty}</b>
                  <button className="btn" onClick={() => setQty(l.key, l.qty + 1)} aria-label="+"><Plus size={18} /></button>
                </span>
                <button className="icon-btn" onClick={() => setQty(l.key, 0)} aria-label={t('delete')}><Trash2 size={18} /></button>
              </div>
            );
          })}
        </div>
        <TextArea rows={2} value={notes} maxLength={500} placeholder={t('cafe.orderNotes')} aria-label={t('cafe.orderNotes')} onChange={(e) => setNotes(e.target.value)} />
        {previewErr && <Alert kind="err">{previewErr}</Alert>}
        <div className="card flush">
          <div className="totals">
            <span className="muted">{t('subtotal')}</span><span className="num">{money(preview?.subtotal ?? 0, '')}</span>
            <span className="muted">{t('vat')}</span><span className="num">{money(preview?.vatTotal ?? 0, '')}</span>
            <span className="grand">{t('total')}</span><span className="grand num">{money(preview?.total ?? 0, me?.company.currency)}</span>
          </div>
          <div className="row" style={{ padding: '0 10px 10px', flexWrap: 'nowrap' }}>
            <button className="btn lg" onClick={() => void hold()} disabled={!cart.length} title={t('pos.hold')}><Pause size={18} /></button>
            <button className="btn lg" onClick={() => setHeldOpen(true)} title={t('pos.held')}><Inbox size={18} /></button>
            <button className="btn lg" onClick={clear} disabled={!cart.length} title={t('pos.clear')}><X size={18} /></button>
            <button className="btn primary lg grow cafe-pay" disabled={!cart.length || !preview || !!previewErr || !me?.license.allowsTransactions} onClick={() => setPayOpen(true)}>
              {t('pos.pay')} {preview ? money(preview.total, '') : ''}
            </button>
          </div>
        </div>
      </section>

      {pick && (
        <OptionPicker product={pick.product} line={pick.line} onClose={() => setPick(null)}
          onAdd={(sizeId, addonIds, note, qty) => { addLine(pick.product, sizeId, addonIds, note, qty, pick.line?.key); setPick(null); }} />
      )}
      {newCat && <NewCategory onClose={() => setNewCat(false)} onSaved={(id) => { setNewCat(false); void reloadCats(); setCat(id); toast(t('cafe.categoryHint')); }} />}
      {payOpen && preview && (
        <PaymentModal total={preview.total} customer={null} kind="simplified" setKind={() => {}} onClose={() => setPayOpen(false)}
          onSubmit={async (payments) => {
            const res = await api.post<{ id: number }>('/sales', { ...req, payments, clientUuid: uuid() });
            setPayOpen(false);
            const sale = await api.get<any>('/sales/' + res.id);
            setDone(sale); clear();
            if (me?.company.kitchenTicketAuto) printKitchen(sale);
          }} />
      )}
      {heldOpen && <HeldModal onClose={() => setHeldOpen(false)} onResume={resume} />}
      {done && (
        <Modal title={t('pos.completed')} onClose={() => setDone(null)}
          footer={<>
            <button className="btn" onClick={() => printKitchen(done)}><ChefHat size={16} />{t('cafe.kitchen')}</button>
            <button className="btn primary" autoFocus onClick={() => print(<InvoiceDoc data={done} paper={paper} lang={lang} />, paper)}><Printer size={16} />{t('pos.printReceipt')}</button>
            <button className="btn" onClick={() => setDone(null)}>{t('pos.newSale')}</button>
          </>}>
          <div className="stack" style={{ alignItems: 'center', textAlign: 'center' }}>
            <div className="muted">{done.sale.number} · {done.sale.orderType === 'takeaway' ? t('cafe.takeaway') : t('cafe.dineIn')}</div>
            <div style={{ fontSize: 30, fontWeight: 800 }}>{money(done.sale.total, me?.company.currency)}</div>
            {Number(done.sale.changeAmount) > 0 && <div style={{ fontSize: 22 }}>{t('pos.change')}: <b>{money(done.sale.changeAmount, '')}</b></div>}
          </div>
        </Modal>
      )}
    </div>
  );
}

function OptionPicker({ product, line, onClose, onAdd }: {
  product: CafeProduct; line?: CafeLine; onClose: () => void; onAdd: (sizeId: number | null, addonIds: number[], note: string, qty: number) => void;
}) {
  const { t, lang } = useI18n();
  const sizes = product.options.filter((o) => o.kind === 'size');
  const addons = product.options.filter((o) => o.kind === 'addon');
  const [sizeId, setSizeId] = useState<number | null>(line?.sizeId ?? sizes[0]?.id ?? null);
  const [addonIds, setAddonIds] = useState<number[]>(line?.addonIds ?? []);
  const [note, setNote] = useState(line?.note ?? '');
  const [qty, setQty] = useState(line?.qty ?? 1);
  const nm = (o: CafeOption) => (lang === 'ar' && o.nameAr ? o.nameAr : o.name) + (lang !== 'ar' && o.nameAr ? ' · ' + o.nameAr : '');
  const indicative = (sizes.find((s) => s.id === sizeId)?.price ?? product.sellingPrice) + addons.filter((a) => addonIds.includes(a.id)).reduce((s, a) => s + a.price, 0);
  return (
    <Modal title={(lang === 'ar' && product.nameAr ? product.nameAr : product.nameEn)} onClose={onClose}
      footer={<>
        <span className="qty big"><button className="btn" onClick={() => setQty(Math.max(1, qty - 1))}><Minus size={18} /></button><b className="num">{qty}</b><button className="btn" onClick={() => setQty(qty + 1)}><Plus size={18} /></button></span>
        <div className="grow" />
        <button className="btn primary lg" onClick={() => onAdd(sizeId, addonIds, note, qty)}>{line ? t('save') : t('cafe.addToBill')} · {money(indicative * qty, '')}</button>
      </>}>
      <div className="stack">
        {product.description && <div className="muted small">{product.description}</div>}
        {sizes.length > 0 && <>
          <b>{t('cafe.size')}</b>
          <div className="cafe-opts">{sizes.map((s) => <button key={s.id} className={'chip lg ' + (sizeId === s.id ? 'on' : '')} onClick={() => setSizeId(s.id)}>{nm(s)} · {money(s.price, '')}</button>)}</div>
        </>}
        {addons.length > 0 && <>
          <b>{t('cafe.addons')}</b>
          <div className="cafe-opts">{addons.map((a) => <button key={a.id} className={'chip lg ' + (addonIds.includes(a.id) ? 'on' : '')}
            onClick={() => setAddonIds(addonIds.includes(a.id) ? addonIds.filter((x) => x !== a.id) : [...addonIds, a.id])}>{nm(a)}{a.price > 0 ? ' +' + money(a.price, '') : ''}</button>)}</div>
        </>}
        <Field label={t('cafe.itemNote')}><Input value={note} maxLength={300} placeholder={t('cafe.itemNoteHint')} onChange={(e) => setNote(e.target.value)} /></Field>
        <div className="small muted">{t('cafe.priceServer')}</div>
      </div>
    </Modal>
  );
}

function NewCategory({ onClose, onSaved }: { onClose: () => void; onSaved: (id: number) => void }) {
  const { t } = useI18n();
  const [name, setName] = useState(''); const [nameAr, setNameAr] = useState(''); const [err, setErr] = useState('');
  const save = async () => {
    try { const r = await api.post<{ id: number }>('/categories', { name, nameAr: nameAr || null, nameBn: null, parentId: null }); onSaved(r.id); }
    catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={t('cafe.newCategory')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" disabled={!name.trim()} onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        <Field label={t('name')}><Input autoFocus value={name} placeholder="Sandwiches, Burgers, Shawarma, Drinks, Tea, Juice…" onChange={(e) => setName(e.target.value)} /></Field>
        <Field label={t('nameAr')}><Input dir="rtl" value={nameAr} placeholder="سندويتشات، برجر، شاورما، مشروبات، شاي، عصير…" onChange={(e) => setNameAr(e.target.value)} /></Field>
        {err && <Alert kind="err">{err}</Alert>}
        <div className="small muted">{t('cafe.categoryHint')}</div>
      </div>
    </Modal>
  );
}
