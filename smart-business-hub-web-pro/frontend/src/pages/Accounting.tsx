import { useEffect, useState } from 'react';
import { Plus, Trash2, Printer, Undo2 } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { money, date, todayIso, monthStartIso, dateTime } from '../lib/format';
import { d, add, sub, toFixed } from '../lib/dec';
import { Alert, Check, Field, Input, Modal, Pager, Select, Table, useToast, usePrint } from '../components/ui';
import { PageHead } from '../components/Layout';
import { DateRange, PartyPaymentModal, useCashAccounts } from '../components/Finance';
import { CustomerPicker, SupplierPicker } from '../components/Pickers';
import { PaymentReceiptDoc } from '../components/Docs';

const accTypes = ['asset', 'liability', 'equity', 'income', 'expense'];

export function Accounts() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const { data, reload } = useApi<any[]>('/accounts');
  const [edit, setEdit] = useState<any | null>(null);
  const [ledger, setLedger] = useState<any | null>(null);
  return (
    <div className="stack">
      <PageHead title={t('acc.chart')}>{can('accounting.accounts') && <button className="btn primary" onClick={() => setEdit({ type: 'expense', active: true })}><Plus size={16} />{t('acc.newAccount')}</button>}</PageHead>
      <div className="card flush">
        <Table rows={data} onRow={setLedger} columns={[
          { key: 'code', label: t('code'), render: (a: any) => <span className="mono">{a.code}</span> },
          { key: 'name', label: t('name'), render: (a: any) => <>{lang === 'ar' && a.nameAr ? a.nameAr : a.name}{a.isCashOrBank && <span className="badge info" style={{ marginInlineStart: 6 }}>{t('acc.cashOrBank')}</span>}{!a.active && <span className="badge"> {t('inactive')}</span>}</> },
          { key: 'type', label: t('type'), render: (a: any) => t(('acc.' + a.type) as MessageKey) },
          { key: 'balance', label: t('balance'), num: true, render: (a: any) => money(a.balance, '') },
          { key: 'e', label: '', render: (a: any) => can('accounting.accounts') && <button className="btn sm" onClick={(e) => { e.stopPropagation(); setEdit(a); }}>{t('edit')}</button> },
        ]} />
      </div>
      {edit && <AccountForm item={edit} accounts={data ?? []} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void reload(); }} />}
      {ledger && <LedgerModal account={ledger} onClose={() => setLedger(null)} />}
    </div>
  );
}

function AccountForm({ item, accounts, onClose, onSaved }: { item: any; accounts: any[]; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const [f, setF] = useState({ code: item.code ?? '', name: item.name ?? '', nameAr: item.nameAr ?? '', type: item.type, isCashOrBank: !!item.isCashOrBank, parentId: item.parentId ? String(item.parentId) : '', active: item.active ?? true });
  const [err, setErr] = useState('');
  const save = async () => {
    try { const b = { ...f, nameAr: f.nameAr || null, parentId: f.parentId || null }; if (item.id) await api.put('/accounts/' + item.id, b); else await api.post('/accounts', b); onSaved(); }
    catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={item.id ? t('edit') : t('acc.newAccount')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        {item.isSystem && <Alert kind="info">{item.systemRole}</Alert>}
        <div className="grid2">
          <Field label={t('code')}><Input className="mono" value={f.code} disabled={item.isSystem} onChange={(e) => setF({ ...f, code: e.target.value })} /></Field>
          <Field label={t('type')}><Select value={f.type} disabled={item.isSystem} onChange={(e) => setF({ ...f, type: e.target.value })}>{accTypes.map((x) => <option key={x} value={x}>{t(('acc.' + x) as MessageKey)}</option>)}</Select></Field>
          <Field label={t('nameEn')}><Input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
          <Field label={t('nameAr')}><Input dir="rtl" value={f.nameAr} onChange={(e) => setF({ ...f, nameAr: e.target.value })} /></Field>
          <Field label={t('cat.parent')}><Select value={f.parentId} onChange={(e) => setF({ ...f, parentId: e.target.value })}><option value="">—</option>{accounts.filter((a) => a.id !== item.id && a.type === f.type).map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
        </div>
        {f.type === 'asset' && !item.systemRole && <Check label={t('acc.cashOrBank')} checked={f.isCashOrBank} onChange={(v) => setF({ ...f, isCashOrBank: v })} />}
        <Check label={t('active')} checked={f.active} onChange={(v) => setF({ ...f, active: v })} disabled={!!item.systemRole} />
      </div>
    </Modal>
  );
}

function LedgerModal({ account, onClose }: { account: any; onClose: () => void }) {
  const { t, lang } = useI18n();
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const { data } = useApi<any>(`/ledger/${account.id}` + qs({ from, to }));
  return (
    <Modal size="wide" title={`${t('acc.ledger')}: ${account.code} ${account.name}`} onClose={onClose}>
      <div className="stack">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        {data && <Table rows={[{ id: 'o', date: data.from, number: '', description: t('acc.opening'), debit: 0, credit: 0, balance: data.opening }, ...data.rows.map((r: any, i: number) => ({ ...r, id: i }))]} columns={[
          { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'number', label: t('number') }, { key: 'description', label: t('description'), render: (r: any) => <>{r.description}{r.memo && <div className="small muted">{r.memo}</div>}</> },
          { key: 'debit', label: t('debit'), num: true, render: (r: any) => (Number(r.debit) ? money(r.debit, '') : '') },
          { key: 'credit', label: t('credit'), num: true, render: (r: any) => (Number(r.credit) ? money(r.credit, '') : '') },
          { key: 'balance', label: t('balance'), num: true, render: (r: any) => money(r.balance, '') },
        ]} foot={<tr><td colSpan={5}>{t('acc.closing')}</td><td className="num">{money(data.closing, '')}</td></tr>} />}
      </div>
    </Modal>
  );
}

export function Journals() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const [q, setQ] = useState('');
  const [source, setSource] = useState('');
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data, reload } = useApi<Page<any>>('/journals' + qs({ from, to, q: dq, source, page }));
  const [open, setOpen] = useState<number | null>(null);
  const [creating, setCreating] = useState(false);
  useEffect(() => setPage(1), [from, to, dq, source]);
  return (
    <div className="stack">
      <PageHead title={t('nav.journals')}>{can('accounting.journal') && <button className="btn primary" onClick={() => setCreating(true)}><Plus size={16} />{t('acc.newJournal')}</button>}</PageHead>
      <div className="card spread">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        <div className="row">
          <Input style={{ width: 200 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
          <Select style={{ width: 160 }} value={source} onChange={(e) => setSource(e.target.value)}><option value="">{t('acc.source')}: {t('all')}</option>
            {['sale', 'sale_return', 'purchase', 'purchase_return', 'payment', 'expense', 'stock_adjustment', 'stock_count', 'cash_closing', 'manual'].map((s) => <option key={s} value={s}>{s}</option>)}</Select>
        </div>
      </div>
      <div className="card flush">
        <Table rows={data?.items} onRow={(r: any) => setOpen(r.id)} columns={[
          { key: 'number', label: t('number'), render: (r: any) => <><span className="mono">{r.number}</span>{r.reversed && <span className="badge err" style={{ marginInlineStart: 6 }}>{t('acc.reverse')}</span>}</> },
          { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'description', label: t('description') },
          { key: 'sourceType', label: t('acc.source'), render: (r: any) => <span className="badge">{r.sourceType}</span> },
          { key: 'total', label: t('amount'), num: true, render: (r: any) => money(r.total, '') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {open && <JournalView id={open} onClose={() => setOpen(null)} onChanged={() => void reload()} />}
      {creating && <JournalEditor onClose={() => setCreating(false)} onSaved={() => { setCreating(false); void reload(); }} />}
    </div>
  );
}

function JournalView({ id, onClose, onChanged }: { id: number; onClose: () => void; onChanged: () => void }) {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const { data, reload } = useApi<any>('/journals/' + id);
  const [reason, setReason] = useState('');
  const [rev, setRev] = useState(false);
  if (!data) return null;
  const e = data.entry;
  const reverse = async () => {
    try { const r = await api.post<{ number: string }>(`/journals/${id}/reverse`, { reason }); toast(`${t('saved')} ${r.number}`); setRev(false); void reload(); onChanged(); } catch (x) { toast(errMsg(x), true); }
  };
  return (
    <Modal size="mid" title={e.number} onClose={onClose} footer={!e.reversed && e.sourceType === 'manual' && can('accounting.journal') && <button className="btn danger" onClick={() => setRev(true)}><Undo2 size={16} />{t('acc.reverse')}</button>}>
      <p>{date(e.date, lang)} · {e.description} <span className="badge">{e.sourceType}</span></p>
      <Table rows={data.lines} columns={[
        { key: 'account', label: t('account'), render: (l: any) => <>{l.account}{(l.customer || l.supplier || l.memo) && <div className="small muted">{[l.customer, l.supplier, l.memo].filter(Boolean).join(' · ')}</div>}</> },
        { key: 'debit', label: t('debit'), num: true, render: (l: any) => (Number(l.debit) ? money(l.debit, '') : '') },
        { key: 'credit', label: t('credit'), num: true, render: (l: any) => (Number(l.credit) ? money(l.credit, '') : '') },
      ]} />
      {rev && <div className="row" style={{ marginTop: 12 }}><Input style={{ flex: 1 }} placeholder={t('reason')} value={reason} onChange={(x) => setReason(x.target.value)} autoFocus /><button className="btn danger" disabled={!reason.trim()} onClick={() => void reverse()}>{t('confirm')}</button></div>}
      <p className="small muted">{dateTime(e.createdAt, lang)}</p>
    </Modal>
  );
}

function JournalEditor({ onClose, onSaved }: { onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const toast = useToast();
  const { data: accounts } = useApi<any[]>('/accounts');
  const [dateV, setDate] = useState(todayIso());
  const [desc, setDesc] = useState('');
  const [lines, setLines] = useState([{ accountId: '', debit: '', credit: '', memo: '', customer: null as any, supplier: null as any }, { accountId: '', debit: '', credit: '', memo: '', customer: null as any, supplier: null as any }]);
  const [err, setErr] = useState('');
  const dr = lines.reduce((s, l) => add(s, d(l.debit)), 0n), cr = lines.reduce((s, l) => add(s, d(l.credit)), 0n);
  const balanced = dr === cr && dr > 0n;
  const role = (id: string) => accounts?.find((a) => String(a.id) === id)?.systemRole;
  const set = (i: number, p: any) => setLines(lines.map((x, j) => (j === i ? { ...x, ...p } : x)));
  const save = async () => {
    try {
      await api.post('/journals', { date: dateV, description: desc, lines: lines.filter((l) => l.accountId).map((l) => ({ accountId: l.accountId, debit: l.debit || '0', credit: l.credit || '0', memo: l.memo || null, customerId: l.customer?.id ?? null, supplierId: l.supplier?.id ?? null })) });
      toast(t('saved')); onSaved();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal size="wide" title={t('acc.newJournal')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" disabled={!balanced || !desc.trim()} onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid2"><Field label={t('date')}><Input type="date" value={dateV} onChange={(e) => setDate(e.target.value)} /></Field><Field label={t('description')}><Input value={desc} onChange={(e) => setDesc(e.target.value)} /></Field></div>
        <div className="table-wrap"><table className="tbl">
          <thead><tr><th>{t('account')}</th><th>{t('customer')} / {t('supplier')}</th><th>{t('debit')}</th><th>{t('credit')}</th><th>{t('notes')}</th><th /></tr></thead>
          <tbody>{lines.map((l, i) => (
            <tr key={i}>
              <td><Select value={l.accountId} onChange={(e) => set(i, { accountId: e.target.value, customer: null, supplier: null })}><option value="">—</option>{accounts?.filter((a) => a.active).map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></td>
              <td style={{ minWidth: 200 }}>{role(l.accountId) === 'receivable' ? <CustomerPicker value={l.customer} onChange={(c) => set(i, { customer: c })} /> : role(l.accountId) === 'payable' ? <SupplierPicker value={l.supplier} onChange={(c) => set(i, { supplier: c })} /> : null}</td>
              <td><Input style={{ width: 110 }} inputMode="decimal" value={l.debit} onChange={(e) => set(i, { debit: e.target.value.replace(',', '.'), credit: '' })} /></td>
              <td><Input style={{ width: 110 }} inputMode="decimal" value={l.credit} onChange={(e) => set(i, { credit: e.target.value.replace(',', '.'), debit: '' })} /></td>
              <td><Input value={l.memo} onChange={(e) => set(i, { memo: e.target.value })} /></td>
              <td>{lines.length > 2 && <button className="icon-btn" onClick={() => setLines(lines.filter((_, j) => j !== i))} aria-label={t('delete')}><Trash2 size={16} /></button>}</td>
            </tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={2}><span className={'badge ' + (balanced ? 'ok' : 'err')}>{balanced ? t('acc.balanced') : t('acc.unbalanced') + ' ' + toFixed(sub(dr, cr))}</span></td><td className="num">{toFixed(dr)}</td><td className="num">{toFixed(cr)}</td><td colSpan={2} /></tr></tfoot>
        </table></div>
        <div><button className="btn" onClick={() => setLines([...lines, { accountId: '', debit: '', credit: '', memo: '', customer: null, supplier: null }])}><Plus size={14} />{t('acc.addLine')}</button></div>
      </div>
    </Modal>
  );
}

export function Payments() {
  const { t, lang } = useI18n();
  const print = usePrint();
  const [type, setType] = useState('');
  const [page, setPage] = useState(1);
  const { data, reload } = useApi<Page<any>>('/payments' + qs({ partyType: type, page }));
  const [dlg, setDlg] = useState<'customer' | 'supplier' | null>(null);
  const printReceipt = async (id: number) => print(<PaymentReceiptDoc data={await api.get('/payments/' + id)} lang={lang} />);
  return (
    <div className="stack">
      <PageHead title={t('nav.payments')}>
        <button className="btn primary" onClick={() => setDlg('customer')}><Plus size={16} />{t('pay.receive')}</button>
        <button className="btn" onClick={() => setDlg('supplier')}><Plus size={16} />{t('pay.pay')}</button>
      </PageHead>
      <div className="card row"><Select style={{ width: 200 }} value={type} onChange={(e) => { setType(e.target.value); setPage(1); }}><option value="">{t('all')}</option><option value="customer">{t('nav.customers')}</option><option value="supplier">{t('nav.suppliers')}</option></Select></div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'number', label: t('number'), render: (r: any) => <span className="mono">{r.number}</span> }, { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) },
          { key: 'partyType', label: t('type'), render: (r: any) => t(r.partyType as MessageKey) }, { key: 'party', label: t('name') }, { key: 'account', label: t('account') },
          { key: 'reference', label: t('reference') }, { key: 'amount', label: t('amount'), num: true, render: (r: any) => <b>{money(r.amount, '')}</b> },
          { key: 'p', label: '', render: (r: any) => <button className="btn sm" onClick={() => void printReceipt(r.id)}><Printer size={14} /></button> },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {dlg && <PartyPaymentModal partyType={dlg} onClose={() => setDlg(null)} onSaved={(r) => { setDlg(null); void reload(); void printReceipt(r.id); }} />}
    </div>
  );
}

export function Expenses() {
  const { t, lang } = useI18n();
  const { me } = useAuth();
  const toast = useToast();
  const [from, setFrom] = useState(monthStartIso());
  const [to, setTo] = useState(todayIso());
  const [page, setPage] = useState(1);
  const { data, reload } = useApi<Page<any>>('/expenses' + qs({ from, to, page }));
  const { data: accounts } = useApi<any[]>('/accounts');
  const cash = useCashAccounts();
  const [open, setOpen] = useState(false);
  const [f, setF] = useState({ expenseAccountId: '', paidFromAccountId: '', amount: '', vatAmount: '0', description: '', date: todayIso(), supplier: null as any });
  const [err, setErr] = useState('');
  const vatFromGross = () => {
    const rate = d(me?.company.defaultVatRate ?? 15);
    const gross = d(f.amount);
    // VAT included in the gross amount: gross × rate / (100 + rate)
    const v = (gross * rate) / (d(100) + rate);
    setF({ ...f, vatAmount: toFixed(v) });
  };
  const save = async () => {
    try {
      await api.post('/expenses', { expenseAccountId: f.expenseAccountId, paidFromAccountId: f.paidFromAccountId || cash[0]?.id, amount: f.amount, vatAmount: f.vatAmount || '0', description: f.description, date: f.date, supplierId: f.supplier?.id ?? null });
      toast(t('saved')); setOpen(false); void reload();
    } catch (e) { setErr(errMsg(e)); }
  };
  return (
    <div className="stack">
      <PageHead title={t('nav.expenses')}><button className="btn primary" onClick={() => { setErr(''); setOpen(true); }}><Plus size={16} />{t('exp.new')}</button></PageHead>
      <div className="card"><DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} /></div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'number', label: t('number') }, { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'account', label: t('exp.account') },
          { key: 'description', label: t('description') }, { key: 'paidFrom', label: t('exp.paidFrom') },
          { key: 'vatAmount', label: t('vat'), num: true, render: (r: any) => money(r.vatAmount, '') }, { key: 'amount', label: t('amount'), num: true, render: (r: any) => <b>{money(r.amount, '')}</b> },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
      {open && (
        <Modal title={t('exp.new')} onClose={() => setOpen(false)} footer={<><button className="btn" onClick={() => setOpen(false)}>{t('cancel')}</button><button className="btn primary" disabled={!f.expenseAccountId || !f.amount || !f.description} onClick={() => void save()}>{t('save')}</button></>}>
          <div className="stack">
            {err && <Alert kind="err">{err}</Alert>}
            <Field label={t('exp.account')}><Select value={f.expenseAccountId} onChange={(e) => setF({ ...f, expenseAccountId: e.target.value })}><option value="">—</option>{accounts?.filter((a) => a.type === 'expense' && a.active && !a.systemRole).map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
            <Field label={t('description')}><Input value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></Field>
            <div className="grid2">
              <Field label={t('amount') + ' (' + t('print.totalInclVat') + ')'}><Input inputMode="decimal" value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value.replace(',', '.') })} /></Field>
              <Field label={t('vat')}><div className="row" style={{ flexWrap: 'nowrap' }}><Input inputMode="decimal" value={f.vatAmount} onChange={(e) => setF({ ...f, vatAmount: e.target.value.replace(',', '.') })} /><button className="btn sm" type="button" onClick={vatFromGross}>{me?.company.defaultVatRate}%</button></div></Field>
              <Field label={t('exp.paidFrom')}><Select value={f.paidFromAccountId} onChange={(e) => setF({ ...f, paidFromAccountId: e.target.value })}>{cash.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
              <Field label={t('date')}><Input type="date" value={f.date} onChange={(e) => setF({ ...f, date: e.target.value })} /></Field>
            </div>
            <Field label={t('supplier') + ' (' + t('optional') + ')'}><SupplierPicker value={f.supplier} onChange={(s) => setF({ ...f, supplier: s })} /></Field>
          </div>
        </Modal>
      )}
    </div>
  );
}

export function CashClosing() {
  const { t, lang } = useI18n();
  const toast = useToast();
  const cash = useCashAccounts();
  const [acc, setAcc] = useState('');
  const [dateV, setDate] = useState(todayIso());
  const [counted, setCounted] = useState('');
  const [notes, setNotes] = useState('');
  const accountId = acc || String(cash.find((a) => a.systemRole === 'cash')?.id ?? cash[0]?.id ?? '');
  const { data: prev, reload: rp } = useApi<any>(accountId ? '/cash-closing/preview' + qs({ cashAccountId: accountId, date: dateV }) : null);
  const { data: hist, reload } = useApi<any[]>('/cash-closing');
  const diff = prev && counted !== '' ? sub(d(counted), d(prev.expected)) : null;
  const close = async () => {
    try { await api.post('/cash-closing', { cashAccountId: accountId, countedBalance: counted, date: dateV, notes: notes || null }); toast(t('saved')); setCounted(''); setNotes(''); void reload(); void rp(); }
    catch (e) { toast(errMsg(e), true); }
  };
  return (
    <div className="stack">
      <PageHead title={t('nav.cashClosing')} />
      <div className="grid2">
        <div className="card stack">
          <div className="grid2">
            <Field label={t('account')}><Select value={accountId} onChange={(e) => setAcc(e.target.value)}>{cash.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
            <Field label={t('date')}><Input type="date" value={dateV} max={todayIso()} onChange={(e) => setDate(e.target.value)} /></Field>
          </div>
          {prev && <>
            {prev.alreadyClosed && <Alert kind="warn">{t('cc.alreadyClosed')}</Alert>}
            <div className="totals card" style={{ padding: 10 }}>
              <span>{t('acc.opening')}</span><span className="num">{money(prev.opening)}</span>
              <span>{t('cc.cashIn')}</span><span className="num">{money(prev.cashIn)}</span>
              <span>{t('cc.cashOut')}</span><span className="num">{money(prev.cashOut)}</span>
              <span className="grand">{t('cc.expected')}</span><span className="grand num">{money(prev.expected)}</span>
            </div>
            <Field label={t('cc.counted')}><Input inputMode="decimal" value={counted} onChange={(e) => setCounted(e.target.value.replace(',', '.'))} disabled={prev.alreadyClosed} /></Field>
            {diff !== null && <div className={'alert ' + (diff === 0n ? 'ok' : 'warn')}>{t('inv.difference')}: <b>{money(toFixed(diff))}</b></div>}
            <Field label={t('notes')}><Input value={notes} onChange={(e) => setNotes(e.target.value)} disabled={prev.alreadyClosed} /></Field>
            <button className="btn primary" disabled={prev.alreadyClosed || counted === ''} onClick={() => void close()}>{t('cc.close')}</button>
          </>}
        </div>
        <div className="card flush">
          <Table rows={hist} columns={[
            { key: 'date', label: t('date'), render: (r: any) => date(r.date, lang) }, { key: 'expectedBalance', label: t('cc.expected'), num: true, render: (r: any) => money(r.expectedBalance, '') },
            { key: 'countedBalance', label: t('cc.counted'), num: true, render: (r: any) => money(r.countedBalance, '') },
            { key: 'difference', label: t('inv.difference'), num: true, render: (r: any) => <span className={'badge ' + (Number(r.difference) === 0 ? 'ok' : 'warn')}>{money(r.difference, '')}</span> },
          ]} />
        </div>
      </div>
    </div>
  );
}
