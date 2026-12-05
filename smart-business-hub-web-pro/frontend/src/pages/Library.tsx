import { useEffect, useState } from 'react';
import { Plus, PackagePlus } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money } from '../lib/format';
import { Alert, Check, Confirm, Field, Input, Modal, Pager, Select, Table, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';

export default function Library() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [q, setQ] = useState('');
  const [notImported, setNI] = useState(false);
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/master-products' + qs({ q: dq, notImported: notImported || undefined, page, size: 50 }));
  const [edit, setEdit] = useState<any | null>(null);
  const [adding, setAdding] = useState<any | null>(null);
  const [del, setDel] = useState<any | null>(null);
  const toast = useToast();
  useEffect(() => setPage(1), [dq, notImported]);
  return (
    <div className="stack">
      <PageHead title={t('lib.title')}>{can('products.manage') && <button className="btn primary" onClick={() => setEdit({})}><Plus size={16} />{t('add')}</button>}</PageHead>
      <div className="card row">
        <Input style={{ maxWidth: 360 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
        <Check label={t('lib.notImported')} checked={notImported} onChange={setNI} />
      </div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'name', label: t('name'), render: (r: any) => <>{localName(lang, r)}<div className="small muted">{[r.nameAr, r.nameBanglish].filter(Boolean).join(' · ')}</div></> },
          { key: 'barcode', label: t('barcode'), render: (r: any) => <span className="mono">{r.barcode}</span> },
          { key: 'categoryName', label: t('category') }, { key: 'brandName', label: t('brand') }, { key: 'unitCode', label: t('unit') }, { key: 'size', label: t('prod.size') },
          { key: 'suggestedPrice', label: t('lib.suggested'), num: true, render: (r: any) => (r.suggestedPrice != null ? money(r.suggestedPrice, '') : '') },
          { key: 'st', label: t('status'), render: (r: any) => (r.importedProductId ? <span className="badge ok">{t('lib.imported')}</span> : <span className="badge">{t('lib.notImported')}</span>) },
          { key: 'act', label: '', render: (r: any) => can('products.manage') && (
            <div className="row" style={{ flexWrap: 'nowrap' }}>
              {!r.importedProductId && <button className="btn sm primary" onClick={() => setAdding(r)}><PackagePlus size={14} />{t('lib.addToInventory')}</button>}
              <button className="btn sm" onClick={() => setEdit(r)}>{t('edit')}</button>
              <button className="btn sm danger" onClick={() => setDel(r)}>{t('delete')}</button>
            </div>) },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {edit && <MasterForm item={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void reload(); }} />}
      {adding && <AddToInventory item={adding} onClose={() => setAdding(null)} onSaved={() => { setAdding(null); void reload(); }} />}
      {del && <Confirm danger text={t('confirmDelete') + ' ' + del.nameEn} onClose={() => setDel(null)} onYes={() => api.del('/master-products/' + del.id).then(() => { toast(t('saved')); void reload(); }).catch((e) => toast(errMsg(e), true))} />}
    </div>
  );
}

function MasterForm({ item, onClose, onSaved }: { item: any; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const keys = ['nameEn', 'nameAr', 'nameBn', 'nameBanglish', 'barcode', 'categoryName', 'brandName', 'unitCode', 'size', 'suggestedPrice', 'description'] as const;
  const [f, setF] = useState<Record<string, string>>(Object.fromEntries(keys.map((k) => [k, item[k] == null ? '' : String(item[k])])));
  const [err, setErr] = useState('');
  const labels: Record<string, any> = { nameEn: 'nameEn', nameAr: 'nameAr', nameBn: 'nameBn', nameBanglish: 'nameBanglish', barcode: 'barcode', categoryName: 'category', brandName: 'brand', unitCode: 'unit', size: 'prod.size', suggestedPrice: 'lib.suggested', description: 'description' };
  const save = async () => {
    try {
      const body = Object.fromEntries(keys.map((k) => [k, f[k] === '' ? null : f[k]]));
      if (item.id) await api.put('/master-products/' + item.id, body); else await api.post('/master-products', body);
      onSaved();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal size="mid" title={item.id ? t('edit') : t('add')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('save')}</button></>}>
      {err && <Alert kind="err">{err}</Alert>}
      <div className="grid2" style={{ marginTop: 8 }}>{keys.map((k) => <Field key={k} label={t(labels[k])}><Input dir={k === 'nameAr' ? 'rtl' : undefined} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} /></Field>)}</div>
    </Modal>
  );
}

function AddToInventory({ item, onClose, onSaved }: { item: any; onClose: () => void; onSaved: () => void }) {
  const { t, lang } = useI18n();
  const toast = useToast();
  const { data: cats } = useApi<any[]>('/categories');
  const [sell, setSell] = useState(item.suggestedPrice != null ? String(item.suggestedPrice) : '');
  const [buy, setBuy] = useState('0');
  const [cat, setCat] = useState('');
  const [err, setErr] = useState('');
  const save = async () => {
    try {
      const r = await api.post<{ sku: string }>(`/master-products/${item.id}/import`, { sellingPrice: sell || '0', purchasePrice: buy || '0', categoryId: cat || null });
      toast(`${t('saved')} ${r.sku}`); onSaved();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={t('lib.addToInventory') + ': ' + localName(lang, item)} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('lib.addToInventory')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <Field label={t('prod.sellingPrice')}><Input inputMode="decimal" value={sell} onChange={(e) => setSell(e.target.value)} autoFocus /></Field>
        <Field label={t('prod.purchasePrice')}><Input inputMode="decimal" value={buy} onChange={(e) => setBuy(e.target.value)} /></Field>
        <Field label={t('category')}><Select value={cat} onChange={(e) => setCat(e.target.value)}><option value="">{item.categoryName ?? '—'}</option>{cats?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>
      </div>
    </Modal>
  );
}
