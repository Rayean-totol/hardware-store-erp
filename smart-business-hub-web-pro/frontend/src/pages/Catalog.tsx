import { useState } from 'react';
import { Plus } from 'lucide-react';
import { useI18n, localName } from '../i18n';
import { api } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi } from '../lib/hooks';
import { Alert, Check, Field, Input, Modal, Select, Table, Tabs, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';

type Kind = 'categories' | 'brands' | 'units';

export default function Catalog() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [tab, setTab] = useState<Kind>('categories');
  const [edit, setEdit] = useState<any | null>(null);
  const { data, reload } = useApi<any[]>('/' + tab);
  const cats = useApi<any[]>('/categories').data;
  return (
    <div className="stack">
      <PageHead title={t('nav.catalog')}>{can('products.manage') && <button className="btn primary" onClick={() => setEdit({})}><Plus size={16} />{t('add')}</button>}</PageHead>
      <Tabs value={tab} onChange={setTab} items={[{ id: 'categories', label: t('cat.categories') }, { id: 'brands', label: t('cat.brands') }, { id: 'units', label: t('cat.units') }]} />
      <div className="card flush">
        <Table rows={data} onRow={can('products.manage') && tab !== 'brands' ? setEdit : undefined} columns={[
          ...(tab === 'units' ? [{ key: 'code', label: t('code'), render: (r: any) => <span className="mono">{r.code}</span> }] : []),
          { key: 'name', label: t('name'), render: (r: any) => localName(lang, r) },
          { key: 'nameAr', label: t('nameAr') },
          ...(tab !== 'brands' ? [{ key: 'nameBn', label: t('nameBn') }] : []),
          ...(tab === 'categories' ? [{ key: 'parent', label: t('cat.parent'), render: (r: any) => cats?.find((c) => c.id === r.parentId)?.name ?? '' }, { key: 'products', label: t('nav.products'), num: true }] : []),
          ...(tab === 'units' ? [{ key: 'allowsFraction', label: t('cat.fraction'), render: (r: any) => (r.allowsFraction ? t('yes') : t('no')) }] : []),
        ]} />
      </div>
      {edit && <EditModal kind={tab} item={edit} cats={cats ?? []} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void reload(); }} />}
    </div>
  );
}

function EditModal({ kind, item, cats, onClose, onSaved }: { kind: Kind; item: any; cats: any[]; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const toast = useToast();
  const [f, setF] = useState({ code: item.code ?? '', name: item.name ?? '', nameAr: item.nameAr ?? '', nameBn: item.nameBn ?? '', parentId: item.parentId ? String(item.parentId) : '', allowsFraction: !!item.allowsFraction });
  const [err, setErr] = useState('');
  const save = async () => {
    try {
      const body = { ...f, nameAr: f.nameAr || null, nameBn: f.nameBn || null, parentId: f.parentId || null };
      if (item.id) await api.put(`/${kind}/${item.id}`, body); else await api.post('/' + kind, body);
      toast(t('saved')); onSaved();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={item.id ? t('edit') : t('add')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        {kind === 'units' && <Field label={t('code')}><Input className="mono" value={f.code} disabled={!!item.id} onChange={(e) => setF({ ...f, code: e.target.value })} /></Field>}
        <Field label={t('nameEn')}><Input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} autoFocus /></Field>
        <Field label={t('nameAr')}><Input dir="rtl" value={f.nameAr} onChange={(e) => setF({ ...f, nameAr: e.target.value })} /></Field>
        {kind !== 'brands' && <Field label={t('nameBn')}><Input value={f.nameBn} onChange={(e) => setF({ ...f, nameBn: e.target.value })} /></Field>}
        {kind === 'categories' && <Field label={t('cat.parent')}><Select value={f.parentId} onChange={(e) => setF({ ...f, parentId: e.target.value })}><option value="">—</option>{cats.filter((c) => c.id !== item.id).map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}</Select></Field>}
        {kind === 'units' && <Check label={t('cat.fraction')} checked={f.allowsFraction} onChange={(v) => setF({ ...f, allowsFraction: v })} />}
      </div>
    </Modal>
  );
}
