import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Plus, ImagePlus } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, num, dateTime, date } from '../lib/format';
import { Alert, Check, Field, Input, Modal, Pager, Select, Table, Tabs, TextArea, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';

export default function Products() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [sp, setSp] = useSearchParams();
  const [q, setQ] = useState('');
  const [cat, setCat] = useState('');
  const [low, setLow] = useState(false);
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/products' + qs({ q: dq, categoryId: cat, lowStock: low || undefined, page, size: 50 }));
  const { data: cats } = useApi<any[]>('/categories');
  const editId = sp.get('open') ? Number(sp.get('open')) : sp.get('new') ? 0 : null;
  const close = () => { sp.delete('open'); sp.delete('new'); setSp(sp, { replace: true }); };
  useEffect(() => setPage(1), [dq, cat, low]);
  return (
    <div className="stack">
      <PageHead title={t('nav.products')}>
        {can('products.manage') && <button className="btn primary" onClick={() => setSp({ new: '1' })}><Plus size={16} />{t('prod.new')}</button>}
      </PageHead>
      <div className="card row">
        <Input style={{ maxWidth: 360 }} placeholder={t('pos.searchPlaceholder')} value={q} onChange={(e) => setQ(e.target.value)} />
        <Select style={{ maxWidth: 220 }} value={cat} onChange={(e) => setCat(e.target.value)}><option value="">{t('category')}: {t('all')}</option>{cats?.map((c) => <option key={c.id} value={c.id}>{localName(lang, c)}</option>)}</Select>
        <Check label={t('prod.lowOnly')} checked={low} onChange={setLow} />
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setSp({ open: String(r.id) })} columns={[
          { key: 'img', label: '', width: 48, render: (r: any) => r.imagePath ? <img src={'/api/images/products/' + r.imagePath} alt="" style={{ width: 36, height: 36, objectFit: 'contain' }} /> : null },
          { key: 'sku', label: t('sku'), render: (r: any) => <span className="mono">{r.sku}</span> },
          { key: 'name', label: t('name'), render: (r: any) => <>{localName(lang, r)}{r.size && <span className="muted"> · {r.size}</span>}{!r.active && <span className="badge"> {t('inactive')}</span>}<div className="small muted">{[r.nameAr, r.nameBanglish].filter(Boolean).join(' · ')}</div></> },
          { key: 'barcode', label: t('barcode'), render: (r: any) => <span className="mono small">{r.barcodes.join(', ')}</span> },
          { key: 'category', label: t('category') },
          { key: 'sellingPrice', label: t('prod.sellingPrice'), num: true, render: (r: any) => money(r.sellingPrice, '') },
          { key: 'wholesalePrice', label: t('prod.wholesalePrice'), num: true, render: (r: any) => money(r.wholesalePrice, '') },
          { key: 'stock', label: t('pos.stock'), num: true, render: (r: any) => <span className={r.minStock > 0 && r.stock <= r.minStock ? 'badge warn' : ''}>{num(r.stock)} {r.unit}</span> },
          { key: 'rack', label: t('prod.rack'), render: (r: any) => r.rackLocation },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {editId !== null && <ProductForm id={editId || null} onClose={close} onSaved={() => { void reload(); }} />}
    </div>
  );
}

const blank = { sku: '', nameEn: '', nameAr: '', nameBn: '', nameBanglish: '', description: '', categoryId: '', brandId: '', baseUnitId: '', size: '', variant: '',
  purchasePrice: '0', sellingPrice: '0', wholesalePrice: '0', vatRate: '', minStock: '0', rackLocation: '', trackBatches: false, active: true, barcodes: '', version: null as number | null };

export function ProductForm({ id, onClose, onSaved }: { id: number | null; onClose: () => void; onSaved: (p: { id: number }) => void }) {
  const { t, lang } = useI18n();
  const { can, me } = useAuth();
  const toast = useToast();
  const [tab, setTab] = useState<'general' | 'pricing' | 'units' | 'options' | 'stock' | 'history'>('general');
  const [f, setF] = useState({ ...blank, vatRate: String(me?.company.defaultVatRate ?? 15) });
  type Opt = { kind: 'size' | 'addon'; name: string; nameAr: string; price: string; active: boolean };
  const [opts, setOpts] = useState<Opt[]>([]);
  const [trackStock, setTrackStock] = useState(true);
  const [units, setUnits] = useState<{ unitId: string; factor: string; sellingPrice: string; wholesalePrice: string }[]>([]);
  const [detail, setDetail] = useState<any>(null);
  const [dups, setDups] = useState<any[]>([]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [image, setImage] = useState<File | null>(null);
  const { data: allUnits } = useApi<any[]>('/units');
  const { data: cats } = useApi<any[]>('/categories');
  const { data: brands } = useApi<any[]>('/brands');
  const { data: history } = useApi<any[]>(id && tab === 'history' ? `/products/${id}/price-history` : null);
  const { data: purchases } = useApi<any[]>(id && tab === 'history' && can('purchases.view') ? `/products/${id}/purchase-history` : null);
  const canEdit = can('products.manage');
  const canPrice = can('products.prices') || !id;

  useEffect(() => {
    if (!id) { if (allUnits && !f.baseUnitId) setF((x) => ({ ...x, baseUnitId: String(allUnits.find((u) => u.code === 'pcs')?.id ?? allUnits[0]?.id ?? '') })); return; }
    api.get<any>('/products/' + id).then((r) => {
      const p = r.product; setDetail(r);
      setF({ sku: p.sku, nameEn: p.nameEn, nameAr: p.nameAr ?? '', nameBn: p.nameBn ?? '', nameBanglish: p.nameBanglish ?? '', description: p.description ?? '',
        categoryId: p.categoryId ? String(p.categoryId) : '', brandId: p.brandId ? String(p.brandId) : '', baseUnitId: String(p.baseUnitId), size: p.size ?? '', variant: p.variant ?? '',
        purchasePrice: String(p.purchasePrice), sellingPrice: String(p.sellingPrice), wholesalePrice: String(p.wholesalePrice), vatRate: String(p.vatRate), minStock: String(p.minStock),
        rackLocation: p.rackLocation ?? '', trackBatches: p.trackBatches, active: p.active, barcodes: p.barcodes.map((b: any) => b.barcode).join('\n'), version: p.version });
      setOpts((p.options ?? []).map((o: any) => ({ kind: o.kind, name: o.name, nameAr: o.nameAr ?? '', price: String(o.price), active: o.active })));
      setTrackStock(p.trackStock ?? true);
      setUnits(p.units.map((u: any) => ({ unitId: String(u.unitId), factor: String(u.factor), sellingPrice: u.sellingPrice == null ? '' : String(u.sellingPrice), wholesalePrice: u.wholesalePrice == null ? '' : String(u.wholesalePrice) })));
    }).catch((e) => setErr(errMsg(e)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, allUnits]);

  // Duplicate detection while typing (name or barcode).
  const dn = useDebounced(f.nameEn, 400), db = useDebounced(f.barcodes.split('\n')[0] ?? '', 400);
  useEffect(() => {
    if (dn.trim().length < 3 && db.trim().length < 3) { setDups([]); return; }
    api.get<any[]>('/products/duplicates' + qs({ name: dn.trim(), barcode: db.trim(), excludeId: id ?? undefined })).then(setDups).catch(() => setDups([]));
  }, [dn, db, id]);

  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => setF({ ...f, [k]: e.target.value });
  const save = async () => {
    setErr(''); setBusy(true);
    try {
      const body = { ...f, sku: f.sku || null, categoryId: f.categoryId || null, brandId: f.brandId || null, baseUnitId: f.baseUnitId, vatRate: f.vatRate === '' ? null : f.vatRate,
        barcodes: f.barcodes.split(/\r?\n/).map((s) => s.trim()).filter(Boolean),
        units: units.filter((u) => u.unitId && u.factor).map((u) => ({ unitId: u.unitId, factor: u.factor, sellingPrice: u.sellingPrice || null, wholesalePrice: u.wholesalePrice || null })),
        trackStock, options: opts.filter((o) => o.name.trim()).map((o) => ({ kind: o.kind, name: o.name.trim(), nameAr: o.nameAr.trim() || null, price: o.price || '0', active: o.active })) };
      const r = id ? await api.put<{ id: number }>('/products/' + id, body) : await api.post<{ id: number }>('/products', body);
      if (image) { const fd = new FormData(); fd.append('file', image); await api.upload(`/products/${r.id}/image`, fd); }
      toast(t('saved')); onSaved(r); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal size="mid" title={id ? t('prod.edit') : t('prod.new')} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button>{canEdit && <button className="btn primary" disabled={busy} onClick={() => void save()}>{t('save')}</button>}</>}>
      <Tabs value={tab} onChange={setTab} items={[
        { id: 'general', label: t('prod.general') }, { id: 'pricing', label: t('prod.pricing') }, { id: 'units', label: t('prod.units') }, { id: 'options', label: t('prod.options') },
        ...(id ? [{ id: 'stock' as const, label: t('prod.stockInfo') }, { id: 'history' as const, label: t('prod.priceHistory') }] : []),
      ]} />
      {err && <Alert kind="err">{err}</Alert>}
      {dups.length > 0 && <Alert kind="warn">{t('prod.duplicates')}: {dups.map((d) => `${d.sku} ${d.nameEn}${d.reason ? ' (' + d.reason + ')' : ''}`).join(' · ')}</Alert>}
      <fieldset disabled={!canEdit} style={{ border: 'none', padding: 0, margin: '12px 0 0' }}>
        {tab === 'general' && (
          <div className="grid2">
            <Field label={t('nameEn')}><Input value={f.nameEn} onChange={set('nameEn')} required autoFocus /></Field>
            <Field label={t('nameAr')}><Input dir="rtl" value={f.nameAr} onChange={set('nameAr')} /></Field>
            <Field label={t('nameBn')}><Input value={f.nameBn} onChange={set('nameBn')} /></Field>
            <Field label={t('nameBanglish')}><Input value={f.nameBanglish} onChange={set('nameBanglish')} /></Field>
            <Field label={t('sku')} hint={t('prod.generateSku')}><Input className="mono" value={f.sku} onChange={set('sku')} /></Field>
            <Field label={t('category')}><Select value={f.categoryId} onChange={set('categoryId')}><option value="">—</option>{cats?.map((c) => <option key={c.id} value={c.id}>{localName(lang, c)}</option>)}</Select></Field>
            <Field label={t('brand')}><Select value={f.brandId} onChange={set('brandId')}><option value="">—</option>{brands?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
            <Field label={t('prod.baseUnit')}><Select value={f.baseUnitId} onChange={set('baseUnitId')} disabled={!!detail}>{allUnits?.map((u) => <option key={u.id} value={u.id}>{u.code} — {localName(lang, u)}</option>)}</Select></Field>
            <Field label={t('prod.size')}><Input value={f.size} onChange={set('size')} /></Field>
            <Field label={t('prod.variant')}><Input value={f.variant} onChange={set('variant')} /></Field>
            <Field label={t('prod.rack')}><Input value={f.rackLocation} onChange={set('rackLocation')} /></Field>
            <Field label={t('prod.minStock')}><Input inputMode="decimal" value={f.minStock} onChange={set('minStock')} /></Field>
            <Field label={t('prod.barcodes')} hint={t('prod.noBarcodeHint')}><TextArea className="mono" value={f.barcodes} onChange={set('barcodes')} /></Field>
            <Field label={t('description')}><TextArea value={f.description} onChange={set('description')} /></Field>
            <Field label={t('prod.image')}>
              <label className="btn"><ImagePlus size={16} />{image?.name ?? t('upload')}<input type="file" accept=".jpg,.jpeg,.png,.webp" hidden onChange={(e) => setImage(e.target.files?.[0] ?? null)} /></label>
            </Field>
            <div className="stack" style={{ justifyContent: 'end' }}>
              <Check label={t('prod.trackBatches')} checked={f.trackBatches} onChange={(v) => setF({ ...f, trackBatches: v })} />
              <Check label={t('active')} checked={f.active} onChange={(v) => setF({ ...f, active: v })} />
              <Check label={t('prod.trackStock')} checked={trackStock} onChange={setTrackStock} />
            </div>
          </div>
        )}
        {tab === 'pricing' && (
          <div className="grid2">
            {!canPrice && <div style={{ gridColumn: '1/-1' }}><Alert kind="info">products.prices</Alert></div>}
            <Field label={t('prod.purchasePrice')}><Input inputMode="decimal" value={f.purchasePrice} onChange={set('purchasePrice')} disabled={!canPrice} /></Field>
            <Field label={t('prod.sellingPrice')} hint={me?.company.pricesIncludeVat ? t('pos.inclVat') : undefined}><Input inputMode="decimal" value={f.sellingPrice} onChange={set('sellingPrice')} disabled={!canPrice} /></Field>
            <Field label={t('prod.wholesalePrice')}><Input inputMode="decimal" value={f.wholesalePrice} onChange={set('wholesalePrice')} disabled={!canPrice} /></Field>
            <Field label={t('prod.vatRate')}><Input inputMode="decimal" value={f.vatRate} onChange={set('vatRate')} disabled={!canPrice} /></Field>
            {detail && <Field label={t('prod.avgCost')}><Input value={money(detail.product.averageCost, '')} disabled /></Field>}
          </div>
        )}
        {tab === 'units' && (
          <div className="stack">
            {units.map((u, i) => (
              <div key={i} className="grid4" style={{ alignItems: 'end' }}>
                <Field label={t('prod.extraUnit')}><Select value={u.unitId} onChange={(e) => setUnits(units.map((x, j) => (j === i ? { ...x, unitId: e.target.value } : x)))}><option value="">—</option>{allUnits?.filter((a) => String(a.id) !== f.baseUnitId).map((a) => <option key={a.id} value={a.id}>{a.code}</option>)}</Select></Field>
                <Field label={t('prod.factor')}><Input inputMode="decimal" value={u.factor} onChange={(e) => setUnits(units.map((x, j) => (j === i ? { ...x, factor: e.target.value } : x)))} /></Field>
                <Field label={t('prod.sellingPrice')}><Input inputMode="decimal" value={u.sellingPrice} placeholder="auto" onChange={(e) => setUnits(units.map((x, j) => (j === i ? { ...x, sellingPrice: e.target.value } : x)))} disabled={!canPrice} /></Field>
                <div className="row" style={{ flexWrap: 'nowrap' }}>
                  <Field label={t('prod.wholesalePrice')}><Input inputMode="decimal" value={u.wholesalePrice} placeholder="auto" onChange={(e) => setUnits(units.map((x, j) => (j === i ? { ...x, wholesalePrice: e.target.value } : x)))} disabled={!canPrice} /></Field>
                  <button className="btn danger sm" onClick={() => setUnits(units.filter((_, j) => j !== i))}>{t('delete')}</button>
                </div>
              </div>
            ))}
            <div><button className="btn" onClick={() => setUnits([...units, { unitId: '', factor: '', sellingPrice: '', wholesalePrice: '' }])}><Plus size={14} />{t('add')}</button></div>
            <p className="small muted">1 {t('unit')} = N × {allUnits?.find((a) => String(a.id) === f.baseUnitId)?.code}</p>
          </div>
        )}
        {tab === 'options' && (
          <div className="stack">
            <p className="small muted">{t('prod.optionsHint')}</p>
            {opts.map((o, i) => {
              const up = (k: keyof Opt, v: any) => setOpts(opts.map((x, j) => (j === i ? { ...x, [k]: v } : x)));
              return (
                <div key={i} className="grid4" style={{ alignItems: 'end' }}>
                  <Field label={t('type')}><Select value={o.kind} onChange={(e) => up('kind', e.target.value)}><option value="size">{t('cafe.size')}</option><option value="addon">{t('cafe.addon')}</option></Select></Field>
                  <Field label={t('nameEn')}><Input value={o.name} maxLength={100} onChange={(e) => up('name', e.target.value)} /></Field>
                  <Field label={t('nameAr')}><Input dir="rtl" value={o.nameAr} maxLength={100} onChange={(e) => up('nameAr', e.target.value)} /></Field>
                  <div className="row" style={{ flexWrap: 'nowrap', alignItems: 'end' }}>
                    <Field label={t('price')}><Input inputMode="decimal" value={o.price} onChange={(e) => up('price', e.target.value)} disabled={!canPrice} /></Field>
                    <Check label={t('active')} checked={o.active} onChange={(v) => up('active', v)} />
                    <button className="btn danger sm" onClick={() => setOpts(opts.filter((_, j) => j !== i))}>{t('delete')}</button>
                  </div>
                </div>
              );
            })}
            <div className="row">
              <button className="btn" onClick={() => setOpts([...opts, { kind: 'size', name: '', nameAr: '', price: '', active: true }])}><Plus size={14} />{t('cafe.size')}</button>
              <button className="btn" onClick={() => setOpts([...opts, { kind: 'addon', name: '', nameAr: '', price: '', active: true }])}><Plus size={14} />{t('cafe.addon')}</button>
            </div>
          </div>
        )}
      </fieldset>
      {tab === 'stock' && detail && (
        <Table rows={detail.stock} columns={[
          { key: 'warehouse', label: t('warehouse') },
          { key: 'batchKey', label: t('pur.batch'), render: (r: any) => (r.batchKey ? '#' + r.batchKey : '—') },
          { key: 'quantity', label: t('quantity'), num: true, render: (r: any) => num(r.quantity) },
        ]} />
      )}
      {tab === 'history' && (
        <div className="stack">
          <Table rows={history} columns={[
            { key: 'changedAt', label: t('date'), render: (r: any) => dateTime(r.changedAt ?? r.createdAt, lang) },
            { key: 'field', label: t('type'), render: (r: any) => r.field ?? r.priceType },
            { key: 'oldValue', label: '←', num: true, render: (r: any) => money(r.oldValue ?? r.oldPrice, '') },
            { key: 'newValue', label: '→', num: true, render: (r: any) => money(r.newValue ?? r.newPrice, '') },
            { key: 'source', label: t('acc.source'), render: (r: any) => r.source ?? r.reason },
          ]} />
          {purchases && <><h3>{t('prod.purchaseHistory')}</h3><Table rows={purchases} columns={[
            { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'number', label: t('number') }, { key: 'supplier', label: t('supplier') },
            { key: 'quantity', label: t('quantity'), num: true, render: (r: any) => num(r.quantity) },
            { key: 'unitCost', label: t('pur.unitCost'), num: true, render: (r: any) => money(r.unitCost, '') },
          ]} /></>}
        </div>
      )}
    </Modal>
  );
}
