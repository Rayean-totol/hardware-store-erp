import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Plus, Printer, MessageCircle, HandCoins } from 'lucide-react';
import { useI18n } from '../i18n';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, date, todayIso, addDays, whatsappLink } from '../lib/format';
import { Alert, Check, Field, Input, Modal, Pager, Select, Table, Tabs, TextArea, useToast, usePrint } from '../components/ui';
import { PageHead } from '../components/Layout';
import { DateRange, PartyPaymentModal } from '../components/Finance';
import { StatementDoc } from '../components/Docs';
import { ProductPicker } from '../components/Pickers';

type Kind = 'customer' | 'supplier';

export function Customers() { return <PartyList kind="customer" />; }
export function Suppliers() { return <PartyList kind="supplier" />; }

function PartyList({ kind }: { kind: Kind }) {
  const { t } = useI18n();
  const { can } = useAuth();
  const [sp, setSp] = useSearchParams();
  const [q, setQ] = useState('');
  const [contractors, setContractors] = useState(false);
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const base = kind === 'customer' ? '/customers' : '/suppliers';
  const { data, reload } = useApi<Page<any>>(base + qs({ q: dq, contractors: contractors || undefined, page }));
  const openId = sp.get('open') ? Number(sp.get('open')) : null;
  const isNew = sp.get('new') === '1';
  const [edit, setEdit] = useState<any | null>(null);
  useEffect(() => { if (isNew) setEdit({}); }, [isNew]);
  useEffect(() => setPage(1), [dq, contractors]);
  const close = () => { sp.delete('open'); sp.delete('new'); setSp(sp, { replace: true }); };
  return (
    <div className="stack">
      <PageHead title={t(kind === 'customer' ? 'nav.customers' : 'nav.suppliers')}>
        {can(kind + 's.manage') && <button className="btn primary" onClick={() => setEdit({})}><Plus size={16} />{t(kind === 'customer' ? 'cust.new' : 'sup.new')}</button>}
      </PageHead>
      <div className="card row">
        <Input style={{ maxWidth: 360 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
        {kind === 'customer' && <Check label={t('cust.contractor')} checked={contractors} onChange={setContractors} />}
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setSp({ open: String(r.id) })} columns={[
          { key: 'code', label: t('code'), render: (r: any) => <span className="mono">{r.code}</span> },
          { key: 'name', label: t('name'), render: (r: any) => <>{r.name}{r.isContractor && <span className="badge info" style={{ marginInlineStart: 6 }}>{t('cust.contractor')}</span>}{!r.active && <span className="badge"> {t('inactive')}</span>}<div className="small muted">{r.nameAr}</div></> },
          { key: 'phone', label: t('phone') }, { key: 'vatNumber', label: t('vatNumber') },
          ...(kind === 'customer' ? [{ key: 'creditLimit', label: t('cust.creditLimit'), num: true, render: (r: any) => money(r.creditLimit, '') }] : []),
          { key: 'balance', label: t('balance'), num: true, render: (r: any) => <b>{money(r.balance, '')}</b> },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {edit && <PartyForm kind={kind} item={edit} onClose={() => { setEdit(null); close(); }} onSaved={() => { setEdit(null); close(); void reload(); }} />}
      {openId && <PartyDetail kind={kind} id={openId} onClose={close} onEdit={(x) => { close(); setEdit(x); }} onChanged={() => void reload()} />}
    </div>
  );
}

function PartyForm({ kind, item, onClose, onSaved }: { kind: Kind; item: any; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const toast = useToast();
  const [f, setF] = useState({ name: item.name ?? '', nameAr: item.nameAr ?? '', phone: item.phone ?? '', email: item.email ?? '', address: item.address ?? '', vatNumber: item.vatNumber ?? '',
    crNumber: item.crNumber ?? '', creditLimit: String(item.creditLimit ?? 0), isContractor: !!item.isContractor, priceLevel: item.priceLevel ?? 'retail', active: item.active ?? true, notes: item.notes ?? '' });
  const [err, setErr] = useState('');
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<any>) => setF({ ...f, [k]: e.target.value });
  const save = async () => {
    try {
      const body = { ...f, nameAr: f.nameAr || null, vatNumber: f.vatNumber || null, crNumber: f.crNumber || null, email: f.email || null };
      const base = kind === 'customer' ? '/customers' : '/suppliers';
      if (item.id) await api.put(`${base}/${item.id}`, body); else await api.post(base, body);
      toast(t('saved')); onSaved();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal size="mid" title={item.id ? t('edit') : t(kind === 'customer' ? 'cust.new' : 'sup.new')} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('save')}</button></>}>
      {err && <Alert kind="err">{err}</Alert>}
      <div className="grid2" style={{ marginTop: 8 }}>
        <Field label={t('name')}><Input value={f.name} onChange={set('name')} autoFocus /></Field>
        <Field label={t('nameAr')}><Input dir="rtl" value={f.nameAr} onChange={set('nameAr')} /></Field>
        <Field label={t('phone')}><Input inputMode="tel" value={f.phone} onChange={set('phone')} /></Field>
        <Field label={t('email')}><Input type="email" value={f.email} onChange={set('email')} /></Field>
        <Field label={t('vatNumber')}><Input inputMode="numeric" maxLength={15} value={f.vatNumber} onChange={set('vatNumber')} /></Field>
        {kind === 'customer' && <Field label={t('crNumber')}><Input value={f.crNumber} onChange={set('crNumber')} /></Field>}
        <Field label={t('address')}><Input value={f.address} onChange={set('address')} /></Field>
        {kind === 'customer' && <>
          <Field label={t('cust.creditLimit')}><Input inputMode="decimal" value={f.creditLimit} onChange={set('creditLimit')} /></Field>
          <Field label={t('cust.priceLevel')}><Select value={f.priceLevel} onChange={set('priceLevel')}><option value="retail">{t('retail')}</option><option value="wholesale">{t('wholesale')}</option></Select></Field>
          <div style={{ alignSelf: 'end' }}><Check label={t('cust.contractor')} checked={f.isContractor} onChange={(v) => setF({ ...f, isContractor: v })} /></div>
        </>}
        <div style={{ alignSelf: 'end' }}><Check label={t('active')} checked={f.active} onChange={(v) => setF({ ...f, active: v })} /></div>
      </div>
      <Field label={t('notes')}><TextArea value={f.notes} onChange={set('notes')} /></Field>
    </Modal>
  );
}

function PartyDetail({ kind, id, onClose, onEdit, onChanged }: { kind: Kind; id: number; onClose: () => void; onEdit: (x: any) => void; onChanged: () => void }) {
  const { t, lang } = useI18n();
  const { can, mod } = useAuth();
  const print = usePrint();
  const base = kind === 'customer' ? '/customers' : '/suppliers';
  const { data, reload } = useApi<any>(`${base}/${id}`);
  const [tab, setTab] = useState<'statement' | 'sales' | 'projects' | 'prices'>('statement');
  const [from, setFrom] = useState(addDays(todayIso(), -89));
  const [to, setTo] = useState(todayIso());
  const { data: st } = useApi<any>(`${base}/${id}/statement` + qs({ from, to }));
  const { data: sales } = useApi<any[]>(kind === 'customer' && tab === 'sales' ? `/customers/${id}/sales` : null);
  const [pay, setPay] = useState(false);
  const party = data ? (kind === 'customer' ? data.customer : data.supplier) : null;
  if (!data || !party) return null;
  const waText = st ? `${st.company.name}\n${t('cust.statement')} ${date(st.from, lang)} – ${date(st.to, lang)}\n${party.name}\n${t('cust.closing')}: ${money(st.closing, st.company.currency)}` : '';
  return (
    <Modal size="wide" title={`${party.name} (${party.code})`} onClose={onClose} footer={<>
      {can(kind + 's.manage') && <button className="btn" onClick={() => onEdit(party)}>{t('edit')}</button>}
      {can('payments.manage') && mod('accounting') && <button className="btn primary" onClick={() => setPay(true)}><HandCoins size={16} />{t(kind === 'customer' ? 'cust.receive' : 'sup.pay')}</button>}
    </>}>
      <div className="grid4" style={{ marginBottom: 12 }}>
        <div className="card kpi"><div className="label">{t('balance')}</div><div className="value">{money(data.balance, '')}</div></div>
        {kind === 'customer' && <div className="card kpi"><div className="label">{t('cust.creditLimit')}</div><div className="value">{money(party.creditLimit, '')}</div></div>}
        <div className="card kpi"><div className="label">{t('phone')}</div><div className="value" style={{ fontSize: 16 }}>{party.phone || '—'}</div></div>
        <div className="card kpi"><div className="label">{t('vatNumber')}</div><div className="value" style={{ fontSize: 16 }}>{party.vatNumber || '—'}</div></div>
      </div>
      <Tabs value={tab} onChange={setTab} items={[
        { id: 'statement', label: t('cust.statement') },
        ...(kind === 'customer' ? [{ id: 'sales' as const, label: t('cust.history') }, ...(party.isContractor ? [{ id: 'projects' as const, label: t('cust.projects') }] : []), { id: 'prices' as const, label: t('cust.prices') }] : []),
      ]} />
      {tab === 'statement' && (
        <div className="stack">
          <div className="spread">
            <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
            {st && <div className="row">
              <button className="btn" onClick={() => print(<StatementDoc data={st} lang={lang} t={t} />)}><Printer size={16} />{t('print')} / PDF</button>
              {party.phone && <a className="btn" href={whatsappLink(party.phone, waText)} target="_blank" rel="noreferrer"><MessageCircle size={16} />{t('whatsapp')}</a>}
            </div>}
          </div>
          {st && <Table rows={[{ id: 'o', date: st.from, number: '', description: t('cust.opening'), debit: 0, credit: 0, balance: st.opening }, ...st.rows.map((r: any, i: number) => ({ ...r, id: i }))]} columns={[
            { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'number', label: t('number') }, { key: 'description', label: t('description') },
            { key: 'debit', label: t('debit'), num: true, render: (r: any) => (Number(r.debit) ? money(r.debit, '') : '') },
            { key: 'credit', label: t('credit'), num: true, render: (r: any) => (Number(r.credit) ? money(r.credit, '') : '') },
            { key: 'balance', label: t('balance'), num: true, render: (r: any) => money(r.balance, '') },
          ]} foot={<tr><td colSpan={5}>{t('cust.closing')}</td><td className="num">{money(st.closing, '')}</td></tr>} />}
        </div>
      )}
      {tab === 'sales' && <Table rows={sales} columns={[
        { key: 'number', label: t('number'), render: (r: any) => <a href={'/sales?open=' + r.id}>{r.number}</a> }, { key: 'issuedAt', label: t('date'), render: (r: any) => date(r.issuedAt, lang) },
        { key: 'isReturn', label: t('type'), render: (r: any) => (r.isReturn ? <span className="badge err">{t('returnWord')}</span> : t('invoice')) },
        { key: 'total', label: t('total'), num: true, render: (r: any) => money(r.total, '') }, { key: 'paidAmount', label: t('paid'), num: true, render: (r: any) => money(r.paidAmount, '') },
      ]} />}
      {tab === 'projects' && <Projects customerId={id} projects={data.projects} onChanged={reload} />}
      {tab === 'prices' && <CustomerPrices customerId={id} prices={data.prices} onChanged={reload} />}
      {pay && <PartyPaymentModal partyType={kind} party={{ ...party, balance: data.balance }} onClose={() => setPay(false)} onSaved={() => { setPay(false); void reload(); onChanged(); }} />}
    </Modal>
  );
}

function Projects({ customerId, projects, onChanged }: { customerId: number; projects: any[]; onChanged: () => void }) {
  const { t } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const [name, setName] = useState('');
  const [site, setSite] = useState('');
  const add = async () => {
    try { await api.post(`/customers/${customerId}/projects`, { name, siteAddress: site || null, active: true }); setName(''); setSite(''); onChanged(); } catch (e) { toast(errMsg(e), true); }
  };
  const toggle = async (p: any) => { await api.put(`/customers/${customerId}/projects/${p.id}`, { name: p.name, siteAddress: p.siteAddress, active: !p.active }); onChanged(); };
  return (
    <div className="stack">
      {can('customers.manage') && <div className="row"><Input style={{ maxWidth: 240 }} placeholder={t('name')} value={name} onChange={(e) => setName(e.target.value)} /><Input style={{ maxWidth: 320 }} placeholder={t('cust.site')} value={site} onChange={(e) => setSite(e.target.value)} /><button className="btn primary" disabled={!name} onClick={() => void add()}><Plus size={14} />{t('add')}</button></div>}
      <Table rows={projects} columns={[{ key: 'name', label: t('name') }, { key: 'siteAddress', label: t('cust.site') },
        { key: 'active', label: t('status'), render: (p: any) => <button className="btn sm" disabled={!can('customers.manage')} onClick={() => void toggle(p)}>{p.active ? t('active') : t('inactive')}</button> }]} />
    </div>
  );
}

function CustomerPrices({ customerId, prices, onChanged }: { customerId: number; prices: any[]; onChanged: () => void }) {
  const { t } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const [prod, setProd] = useState<any | null>(null);
  const [price, setPrice] = useState('');
  const save = async () => {
    try { await api.put(`/customers/${customerId}/prices`, { productId: prod.id, price }); setProd(null); setPrice(''); onChanged(); } catch (e) { toast(errMsg(e), true); }
  };
  return (
    <div className="stack">
      {can('products.prices') && (prod ? (
        <div className="row"><b>{prod.nameEn}</b><span className="muted">{money(prod.sellingPrice, '')}</span><Input style={{ maxWidth: 140 }} inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} autoFocus /><button className="btn primary" onClick={() => void save()}>{t('save')}</button><button className="btn" onClick={() => setProd(null)}>{t('cancel')}</button></div>
      ) : <ProductPicker onPick={setProd} />)}
      <Table rows={prices} columns={[{ key: 'sku', label: t('sku') }, { key: 'nameEn', label: t('product') },
        { key: 'regular', label: t('prod.sellingPrice'), num: true, render: (r: any) => money(r.regular, '') },
        { key: 'price', label: t('cust.prices'), num: true, render: (r: any) => <b>{money(r.price, '')}</b> },
        { key: 'x', label: '', render: (r: any) => can('products.prices') && <button className="btn sm danger" onClick={() => api.del(`/customers/${customerId}/prices/${r.productId}`).then(onChanged)}>{t('delete')}</button> }]} />
    </div>
  );
}
