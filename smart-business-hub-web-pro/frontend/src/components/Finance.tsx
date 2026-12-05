import { useState } from 'react';
import { useI18n } from '../i18n';
import { api } from '../lib/api';
import { errMsg, useApi } from '../lib/hooks';
import { todayIso, addDays, monthStartIso, money } from '../lib/format';
import { Alert, Field, Input, Modal, Select, useToast } from './ui';
import { CustomerPicker, SupplierPicker } from './Pickers';

export function useCashAccounts() {
  const { data } = useApi<any[]>('/accounts');
  return (data ?? []).filter((a) => a.isCashOrBank && a.active);
}

/** Receive from a customer or pay a supplier. Posts a balanced journal on the server. */
export function PartyPaymentModal({ partyType, party, onClose, onSaved }: { partyType: 'customer' | 'supplier'; party?: any; onClose: () => void; onSaved: (r: { id: number; number: string }) => void }) {
  const { t } = useI18n();
  const toast = useToast();
  const accounts = useCashAccounts();
  const [p, setP] = useState<any | null>(party ?? null);
  const [amount, setAmount] = useState('');
  const [accountId, setAccountId] = useState('');
  const [date, setDate] = useState(todayIso());
  const [reference, setRef] = useState('');
  const [notes, setNotes] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!p) return;
    setBusy(true); setErr('');
    try {
      const r = await api.post<{ id: number; number: string }>('/payments', { partyType, partyId: p.id, amount, accountId: accountId || accounts[0]?.id, date, reference: reference || null, notes: notes || null });
      toast(`${t('saved')} ${r.number}`); onSaved(r);
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal title={partyType === 'customer' ? t('pay.receive') : t('pay.pay')} onClose={onClose}
      footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" disabled={busy || !p || !amount} onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        {!party && <Field label={t(partyType)}>{partyType === 'customer' ? <CustomerPicker value={p} onChange={setP} autoFocus /> : <SupplierPicker value={p} onChange={setP} />}</Field>}
        {p && p.balance != null && <div className="muted">{t('balance')}: <b>{money(p.balance)}</b></div>}
        <div className="grid2">
          <Field label={t('amount')}><Input inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value.replace(',', '.'))} autoFocus={!!party} /></Field>
          <Field label={t('date')}><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field label={t('account')}><Select value={accountId} onChange={(e) => setAccountId(e.target.value)}>{accounts.map((a) => <option key={a.id} value={a.id}>{a.code} {a.name}</option>)}</Select></Field>
          <Field label={t('reference')}><Input value={reference} onChange={(e) => setRef(e.target.value)} /></Field>
        </div>
        <Field label={t('notes')}><Input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

export function DateRange({ from, to, onChange }: { from: string; to: string; onChange: (from: string, to: string) => void }) {
  const { t } = useI18n();
  const today = todayIso();
  return (
    <div className="row">
      <Field label={t('from')}><Input type="date" value={from} onChange={(e) => onChange(e.target.value, to)} /></Field>
      <Field label={t('to')}><Input type="date" value={to} onChange={(e) => onChange(from, e.target.value)} /></Field>
      <div className="row" style={{ alignSelf: 'end' }}>
        <button className="btn sm" onClick={() => onChange(today, today)}>{t('today')}</button>
        <button className="btn sm" onClick={() => onChange(monthStartIso(), today)}>{t('thisMonth')}</button>
        <button className="btn sm" onClick={() => onChange(addDays(today, -89), today)}>{t('last90')}</button>
        <button className="btn sm" onClick={() => onChange(today.slice(0, 4) + '-01-01', today)}>{t('thisYear')}</button>
      </div>
    </div>
  );
}
