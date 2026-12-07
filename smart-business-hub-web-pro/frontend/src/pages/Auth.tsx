import { useEffect, useState } from 'react';
import { useI18n, languages, type Lang } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg } from '../lib/hooks';
import { Alert, Field, Input, Select, Check } from '../components/ui';

function LangSwitch() {
  const { lang, setLang } = useI18n();
  return (
    <div className="row end" style={{ marginBottom: 12 }}>
      {languages.map((l) => <button key={l.code} className={'chip ' + (lang === l.code ? 'on' : '')} onClick={() => setLang(l.code as Lang)}>{l.label}</button>)}
    </div>
  );
}

export function Login() {
  const { t } = useI18n();
  const { refresh } = useAuth();
  const [username, setU] = useState('');
  const [password, setP] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault(); setBusy(true); setErr('');
    try { await api.post('/auth/login', { username, password }); await refresh(); }
    catch (x) { setErr(errMsg(x)); } finally { setBusy(false); }
  };
  return (
    <div className="auth-page">
      <div className="auth-card">
        <LangSwitch />
        <form className="card stack" onSubmit={submit}>
          <div className="row"><img src="/icon.svg" width={36} height={36} alt="" /><div><h1>{t('appName')}</h1><div className="muted">{t('auth.title')}</div></div></div>
          {err && <Alert kind="err">{err}</Alert>}
          <Field label={t('auth.username')}><Input autoComplete="username" autoCapitalize="none" value={username} onChange={(e) => setU(e.target.value)} required autoFocus /></Field>
          <Field label={t('password')}><Input type="password" autoComplete="current-password" value={password} onChange={(e) => setP(e.target.value)} required /></Field>
          <button className="btn primary lg" disabled={busy}>{t('auth.signIn')}</button>
        </form>
      </div>
    </div>
  );
}

const businessTypes = ['supermarket', 'grocery', 'hardware', 'building_materials', 'electrical', 'plumbing', 'cafeteria', 'bakery', 'wholesale', 'retail', 'general_trading'];

export function Setup({ onDone }: { onDone: () => void }) {
  const { t } = useI18n();
  const [f, setF] = useState({ companyName: '', companyNameAr: '', vatNumber: '', crNumber: '', phone: '', address: '', businessType: 'hardware', branchName: '',
    ownerUsername: '', ownerFullName: '', ownerPassword: '', confirm: '', defaultVatRate: '15', pricesIncludeVat: true });
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const set = (k: keyof typeof f) => (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setF({ ...f, [k]: e.target.value });
  const submit = async (e: React.FormEvent) => {
    e.preventDefault(); setErr('');
    if (f.ownerPassword !== f.confirm) { setErr(t('auth.newPassword') + ' ≠'); return; }
    setBusy(true);
    try {
      const { confirm: _c, ...body } = f;
      await api.post('/setup', { ...body, vatNumber: f.vatNumber || null, crNumber: f.crNumber || null, companyNameAr: f.companyNameAr || null, defaultVatRate: f.defaultVatRate });
      onDone();
    } catch (x) { setErr(errMsg(x)); } finally { setBusy(false); }
  };
  return (
    <div className="auth-page">
      <div className="auth-card wide">
        <LangSwitch />
        <form className="card stack" onSubmit={submit}>
          <div><h1>{t('setup.title')}</h1><p className="muted">{t('setup.intro')}</p></div>
          {err && <Alert kind="err">{err}</Alert>}
          <div className="grid2">
            <Field label={t('setup.company')}><Input value={f.companyName} onChange={set('companyName')} required /></Field>
            <Field label={t('nameAr')}><Input dir="rtl" value={f.companyNameAr} onChange={set('companyNameAr')} /></Field>
            <Field label={t('vatNumber')} hint="3xxxxxxxxxxxxx3"><Input inputMode="numeric" maxLength={15} value={f.vatNumber} onChange={set('vatNumber')} /></Field>
            <Field label={t('crNumber')}><Input value={f.crNumber} onChange={set('crNumber')} /></Field>
            <Field label={t('phone')}><Input value={f.phone} onChange={set('phone')} /></Field>
            <Field label={t('address')}><Input value={f.address} onChange={set('address')} /></Field>
            <Field label={t('setup.businessType')}>
              <Select value={f.businessType} onChange={set('businessType')}>{businessTypes.map((b) => <option key={b} value={b}>{t(('bt.' + b) as MessageKey)}</option>)}</Select>
            </Field>
            <Field label={t('setup.branch')}><Input value={f.branchName} onChange={set('branchName')} required /></Field>
            <Field label={t('set.defaultVat')}><Input type="number" min={0} max={100} step="0.01" value={f.defaultVatRate} onChange={set('defaultVatRate')} /></Field>
            <div style={{ alignSelf: 'end' }}><Check label={t('setup.pricesIncludeVat')} checked={f.pricesIncludeVat} onChange={(v) => setF({ ...f, pricesIncludeVat: v })} /></div>
          </div>
          <h2 style={{ marginTop: 8 }}>{t('setup.owner')}</h2>
          <div className="grid2">
            <Field label={t('setup.fullName')}><Input value={f.ownerFullName} onChange={set('ownerFullName')} required /></Field>
            <Field label={t('auth.username')}><Input autoCapitalize="none" value={f.ownerUsername} onChange={set('ownerUsername')} required minLength={3} /></Field>
            <Field label={t('password')} hint={t('auth.passwordRule')}><Input type="password" autoComplete="new-password" value={f.ownerPassword} onChange={set('ownerPassword')} required minLength={8} /></Field>
            <Field label={t('confirm')}><Input type="password" autoComplete="new-password" value={f.confirm} onChange={set('confirm')} required /></Field>
          </div>
          <button className="btn primary lg" disabled={busy}>{t('setup.finish')}</button>
        </form>
      </div>
    </div>
  );
}

export function ForcePasswordChange() {
  const { refresh } = useAuth();
  return <div className="auth-page"><div className="auth-card"><div className="card"><ChangePasswordForm onDone={refresh} /></div></div></div>;
}

export function ChangePasswordForm({ onDone }: { onDone?: () => void }) {
  const { t } = useI18n();
  const [cur, setCur] = useState('');
  const [nw, setNw] = useState('');
  const [conf, setConf] = useState('');
  const [msg, setMsg] = useState<{ kind: 'ok' | 'err'; text: string } | null>(null);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (nw !== conf) { setMsg({ kind: 'err', text: t('auth.passwordRule') }); return; }
    try {
      await api.post('/auth/change-password', { currentPassword: cur, newPassword: nw });
      setMsg({ kind: 'ok', text: t('saved') }); setCur(''); setNw(''); setConf('');
      onDone?.();
    } catch (x) { setMsg({ kind: 'err', text: errMsg(x) }); }
  };
  return (
    <form className="stack" onSubmit={submit}>
      <h2>{t('auth.changePassword')}</h2>
      {msg && <Alert kind={msg.kind}>{msg.text}</Alert>}
      <Field label={t('auth.currentPassword')}><Input type="password" autoComplete="current-password" value={cur} onChange={(e) => setCur(e.target.value)} required /></Field>
      <Field label={t('auth.newPassword')} hint={t('auth.passwordRule')}><Input type="password" autoComplete="new-password" value={nw} onChange={(e) => setNw(e.target.value)} required minLength={8} /></Field>
      <Field label={t('confirm')}><Input type="password" autoComplete="new-password" value={conf} onChange={(e) => setConf(e.target.value)} required /></Field>
      <button className="btn primary">{t('save')}</button>
    </form>
  );
}

export function useSetupStatus() {
  const [s, setS] = useState<{ needsSetup: boolean } | null>(null);
  const [err, setErr] = useState('');
  const load = () => api.get<{ needsSetup: boolean }>('/setup/status').then((x) => { setS(x); setErr(''); }).catch((e) => setErr(errMsg(e)));
  useEffect(() => { void load(); }, []);
  return { status: s, err, reload: load };
}
