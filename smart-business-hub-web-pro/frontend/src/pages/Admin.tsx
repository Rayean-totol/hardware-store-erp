import { useEffect, useState } from 'react';
import { Plus, Upload, Copy, Download, Trash2, DatabaseBackup, ShieldCheck, RefreshCw } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { api, download, qs, type Page } from '../lib/api';
import { useAuth } from '../lib/auth';
import { errMsg, useApi, useDebounced } from '../lib/hooks';
import { dateTime, date, bytes, todayIso, addDays } from '../lib/format';
import { Alert, Check, Confirm, Field, Input, Modal, Pager, Select, Table, Tabs, TextArea, useToast } from '../components/ui';
import { PageHead } from '../components/Layout';
import { QrImage } from '../components/Docs';
import { DateRange } from '../components/Finance';
import { ChangePasswordForm } from './Auth';

// ---------------------------------------------------------------- users, roles, devices, sessions
export function Users() {
  const { t, lang } = useI18n();
  const { can } = useAuth();
  const toast = useToast();
  const [tab, setTab] = useState<'users' | 'roles' | 'devices' | 'sessions' | 'logins'>('users');
  const users = useApi<any[]>(tab === 'users' ? '/users' : null);
  const roles = useApi<any[]>('/roles');
  const devices = useApi<any[]>(tab === 'devices' ? '/devices' : null);
  const sessions = useApi<any[]>(tab === 'sessions' ? '/sessions' : null);
  const [lp, setLp] = useState(1);
  const logins = useApi<Page<any>>(tab === 'logins' && can('audit.view') ? '/login-history' + qs({ page: lp }) : null);
  const [editUser, setEditUser] = useState<any | null>(null);
  const [editRole, setEditRole] = useState<any | null>(null);
  const act = (p: Promise<unknown>, reload: () => void) => p.then(() => { toast(t('saved')); reload(); }).catch((e) => toast(errMsg(e), true));
  return (
    <div className="stack">
      <PageHead title={t('nav.users')}>
        {tab === 'users' && <button className="btn primary" onClick={() => setEditUser({ active: true })}><Plus size={16} />{t('users.new')}</button>}
        {tab === 'roles' && can('roles.manage') && <button className="btn primary" onClick={() => setEditRole({ permissions: [] })}><Plus size={16} />{t('users.newRole')}</button>}
      </PageHead>
      <Tabs value={tab} onChange={setTab} items={[
        { id: 'users', label: t('nav.users') }, { id: 'roles', label: t('users.roles') }, { id: 'devices', label: t('users.devices') }, { id: 'sessions', label: t('users.sessions') },
        ...(can('audit.view') ? [{ id: 'logins' as const, label: t('users.loginHistory') }] : []),
      ]} />
      <div className="card flush">
        {tab === 'users' && <Table rows={users.data} onRow={setEditUser} columns={[
          { key: 'username', label: t('auth.username'), render: (u: any) => <span className="mono">{u.username}</span> }, { key: 'fullName', label: t('name') }, { key: 'role', label: t('role') },
          { key: 'status', label: t('status'), render: (u: any) => <>{u.active ? <span className="badge ok">{t('active')}</span> : <span className="badge">{t('inactive')}</span>}{u.locked && <span className="badge err" style={{ marginInlineStart: 4 }}>🔒</span>}</> },
          { key: 'lastLoginAt', label: t('users.lastLogin'), render: (u: any) => dateTime(u.lastLoginAt, lang) },
          { key: 'x', label: '', render: (u: any) => u.locked && <button className="btn sm" onClick={(e) => { e.stopPropagation(); void act(api.post(`/users/${u.id}/unlock`), users.reload); }}>{t('users.unlock')}</button> },
        ]} />}
        {tab === 'roles' && <Table rows={roles.data} onRow={can('roles.manage') ? setEditRole : undefined} columns={[
          { key: 'name', label: t('name'), render: (r: any) => <>{r.name}{r.isSystem && <span className="badge" style={{ marginInlineStart: 6 }}>system</span>}</> },
          { key: 'description', label: t('description') }, { key: 'permissions', label: t('users.permissions'), num: true, render: (r: any) => r.permissions.length }, { key: 'users', label: t('nav.users'), num: true },
        ]} />}
        {tab === 'devices' && <Table rows={devices.data} columns={[
          { key: 'name', label: t('lic.deviceName'), render: (d: any) => <>{d.name ?? d.userAgent?.slice(0, 40)}<div className="small muted mono">{d.deviceId?.slice(0, 12)}</div></> },
          { key: 'lastIp', label: t('audit.ip'), render: (d: any) => d.lastIp ?? d.ipAddress }, { key: 'lastSeenAt', label: t('users.lastLogin'), render: (d: any) => dateTime(d.lastSeenAt, lang) },
          { key: 'b', label: t('status'), render: (d: any) => <button className={'btn sm ' + (d.blocked ? '' : 'danger')} onClick={() => void act(api.post(`/devices/${d.id}/block?blocked=${!d.blocked}`), devices.reload)}>{d.blocked ? t('users.unblock') : t('users.block')}</button> },
        ]} />}
        {tab === 'sessions' && <Table rows={sessions.data} columns={[
          { key: 'username', label: t('auth.username') }, { key: 'ipAddress', label: t('audit.ip') }, { key: 'userAgent', label: 'Browser', render: (s: any) => <span className="small">{s.userAgent?.slice(0, 80)}</span> },
          { key: 'lastSeenAt', label: t('users.lastLogin'), render: (s: any) => dateTime(s.lastSeenAt, lang) },
          { key: 'x', label: '', render: (s: any) => <button className="btn sm danger" onClick={() => void act(api.del('/sessions/' + s.id), sessions.reload)}>{t('users.revoke')}</button> },
        ]} />}
        {tab === 'logins' && <><Table rows={logins.data?.items} columns={[
          { key: 'createdAt', label: t('date'), render: (r: any) => dateTime(r.createdAt, lang) }, { key: 'username', label: t('auth.username') },
          { key: 'success', label: t('status'), render: (r: any) => (r.success ? <span className="badge ok">{t('audit.success')}</span> : <span className="badge err">{t('audit.failed')}</span>) },
          { key: 'reason', label: t('reason') }, { key: 'ipAddress', label: t('audit.ip') },
        ]} /><Pager page={logins.data} onPage={setLp} /></>}
      </div>
      {editUser && <UserForm item={editUser} roles={roles.data ?? []} onClose={() => setEditUser(null)} onSaved={() => { setEditUser(null); void users.reload(); }} />}
      {editRole && <RoleForm item={editRole} onClose={() => setEditRole(null)} onSaved={() => { setEditRole(null); void roles.reload(); }} />}
    </div>
  );
}

function UserForm({ item, roles, onClose, onSaved }: { item: any; roles: any[]; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const { data: branches } = useApi<any[]>('/branches');
  const [f, setF] = useState({ username: item.username ?? '', fullName: item.fullName ?? '', phone: item.phone ?? '', roleId: item.roleId ? String(item.roleId) : String(roles.find((r) => r.name === 'Cashier')?.id ?? ''),
    branchId: item.branchId ? String(item.branchId) : '', active: item.active ?? true, password: '', mustChangePassword: item.id ? !!item.mustChangePassword : true });
  const [err, setErr] = useState('');
  const save = async () => {
    try { const b = { ...f, branchId: f.branchId || null, password: f.password || null }; if (item.id) await api.put('/users/' + item.id, b); else await api.post('/users', b); onSaved(); }
    catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal title={item.id ? item.username : t('users.new')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className="btn primary" onClick={() => void save()}>{t('save')}</button></>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid2">
          <Field label={t('auth.username')}><Input autoCapitalize="none" value={f.username} onChange={(e) => setF({ ...f, username: e.target.value })} /></Field>
          <Field label={t('name')}><Input value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
          <Field label={t('phone')}><Input value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
          <Field label={t('role')}><Select value={f.roleId} onChange={(e) => setF({ ...f, roleId: e.target.value })}>{roles.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}</Select></Field>
          <Field label={t('branch')}><Select value={f.branchId} onChange={(e) => setF({ ...f, branchId: e.target.value })}><option value="">—</option>{branches?.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</Select></Field>
          <Field label={item.id ? t('auth.newPassword') + ' (' + t('optional') + ')' : t('password')} hint={t('auth.passwordRule')}><Input type="password" autoComplete="new-password" value={f.password} onChange={(e) => setF({ ...f, password: e.target.value })} /></Field>
        </div>
        <Check label={t('users.mustChange')} checked={f.mustChangePassword} onChange={(v) => setF({ ...f, mustChangePassword: v })} />
        <Check label={t('active')} checked={f.active} onChange={(v) => setF({ ...f, active: v })} />
      </div>
    </Modal>
  );
}

function RoleForm({ item, onClose, onSaved }: { item: any; onClose: () => void; onSaved: () => void }) {
  const { t } = useI18n();
  const { data: perms } = useApi<{ code: string; group: string }[]>('/permissions');
  const [name, setName] = useState(item.name ?? '');
  const [desc, setDesc] = useState(item.description ?? '');
  const [sel, setSel] = useState<Set<string>>(new Set(item.permissions));
  const [err, setErr] = useState('');
  const owner = item.name === 'Owner';
  const groups = [...new Set((perms ?? []).map((p) => p.group))];
  const save = async () => {
    try { const b = { name, description: desc || null, permissions: [...sel] }; if (item.id) await api.put('/roles/' + item.id, b); else await api.post('/roles', b); onSaved(); }
    catch (e) { setErr(errMsg(e)); }
  };
  return (
    <Modal size="mid" title={item.id ? item.name : t('users.newRole')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button>{!owner && <button className="btn primary" onClick={() => void save()}>{t('save')}</button>}</>}>
      <div className="stack">
        {err && <Alert kind="err">{err}</Alert>}
        <div className="grid2"><Field label={t('name')}><Input value={name} disabled={item.isSystem} onChange={(e) => setName(e.target.value)} /></Field><Field label={t('description')}><Input value={desc} onChange={(e) => setDesc(e.target.value)} /></Field></div>
        {groups.map((g) => (
          <div key={g}><h3>{g}</h3><div className="grid3">
            {perms!.filter((p) => p.group === g).map((p) => <Check key={p.code} label={<span className="mono small">{p.code}</span>} checked={sel.has(p.code)} disabled={owner}
              onChange={(v) => { const n = new Set(sel); if (v) n.add(p.code); else n.delete(p.code); setSel(n); }} />)}
          </div></div>
        ))}
      </div>
    </Modal>
  );
}

export function Audit() {
  const { t, lang } = useI18n();
  const [q, setQ] = useState('');
  const [action, setAction] = useState('');
  const [from, setFrom] = useState(addDays(todayIso(), -6));
  const [to, setTo] = useState(todayIso());
  const [page, setPage] = useState(1);
  const dq = useDebounced(q);
  const { data } = useApi<Page<any>>('/audit' + qs({ q: dq, action, from, to, page }));
  useEffect(() => setPage(1), [dq, action, from, to]);
  return (
    <div className="stack">
      <PageHead title={t('nav.audit')} />
      <div className="card spread">
        <DateRange from={from} to={to} onChange={(a, b) => { setFrom(a); setTo(b); }} />
        <div className="row"><Input style={{ width: 200 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} /><Input style={{ width: 160 }} placeholder={t('audit.action')} value={action} onChange={(e) => setAction(e.target.value)} /></div>
      </div>
      <div className="card flush">
        <Table rows={data?.items} columns={[
          { key: 'createdAt', label: t('date'), render: (r: any) => dateTime(r.createdAt, lang) }, { key: 'username', label: t('user') },
          { key: 'action', label: t('audit.action'), render: (r: any) => <span className="badge">{r.action}</span> },
          { key: 'entity', label: t('audit.entity'), render: (r: any) => `${r.entityType}${r.entityId ? ' #' + r.entityId : ''}` },
          { key: 'details', label: t('details'), render: (r: any) => <span className="small mono" style={{ wordBreak: 'break-all' }}>{r.details?.slice(0, 200)}</span> },
          { key: 'ipAddress', label: t('audit.ip') },
        ]} />
        <Pager page={data} onPage={setPage} />
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- settings
const modules = ['pos', 'sales', 'quotations', 'purchases', 'inventory', 'accounting', 'reports', 'customers', 'suppliers', 'locker', 'multi_branch', 'hardware', 'batches_expiry'];
const businessTypes = ['supermarket', 'grocery', 'hardware', 'building_materials', 'electrical', 'plumbing', 'cafeteria', 'bakery', 'wholesale', 'retail', 'general_trading'];

export function Settings() {
  const { t } = useI18n();
  const { refresh } = useAuth();
  const toast = useToast();
  const [tab, setTab] = useState<'company' | 'modules' | 'numbering' | 'branches' | 'devices'>('company');
  const { data, reload } = useApi<any>('/settings');
  const [f, setF] = useState<any>(null);
  const [logo, setLogo] = useState<File | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { if (data) setF({ ...data }); }, [data]);
  const save = async () => {
    setErr('');
    try {
      await api.put('/settings', { ...f, vatNumber: f.vatNumber || null, crNumber: f.crNumber || null });
      if (logo) { const fd = new FormData(); fd.append('file', logo); await api.upload('/settings/logo', fd); setLogo(null); }
      toast(t('saved')); void reload(); void refresh();
    } catch (e) { setErr(errMsg(e)); }
  };
  if (!f) return null;
  const set = (k: string) => (e: React.ChangeEvent<any>) => setF({ ...f, [k]: e.target.value });
  return (
    <div className="stack">
      <PageHead title={t('nav.settings')}>{(tab === 'company' || tab === 'modules') && <button className="btn primary" onClick={() => void save()}>{t('save')}</button>}</PageHead>
      <Tabs value={tab} onChange={setTab} items={[{ id: 'company', label: t('set.company') }, { id: 'modules', label: t('set.modules') }, { id: 'numbering', label: t('set.numbering') }, { id: 'branches', label: t('set.branches') + ' / ' + t('set.warehouses') }, { id: 'devices', label: t('print.size') }]} />
      {err && <Alert kind="err">{err}</Alert>}
      {tab === 'company' && (
        <div className="card grid2">
          <Field label={t('setup.company')}><Input value={f.name} onChange={set('name')} /></Field>
          <Field label={t('nameAr')}><Input dir="rtl" value={f.nameAr ?? ''} onChange={set('nameAr')} /></Field>
          <Field label={t('vatNumber')}><Input inputMode="numeric" maxLength={15} value={f.vatNumber ?? ''} onChange={set('vatNumber')} /></Field>
          <Field label={t('crNumber')}><Input value={f.crNumber ?? ''} onChange={set('crNumber')} /></Field>
          <Field label={t('address')}><Input value={f.address ?? ''} onChange={set('address')} /></Field>
          <Field label={t('address') + ' (AR)'}><Input dir="rtl" value={f.addressAr ?? ''} onChange={set('addressAr')} /></Field>
          <Field label={t('phone')}><Input value={f.phone ?? ''} onChange={set('phone')} /></Field>
          <Field label={t('email')}><Input value={f.email ?? ''} onChange={set('email')} /></Field>
          <Field label={t('set.defaultVat')}><Input inputMode="decimal" value={f.defaultVatRate} onChange={set('defaultVatRate')} /></Field>
          <Field label={t('set.timezone')}><Input value={f.timeZone + ' · ' + f.currency} disabled /></Field>
          <Field label={t('set.footer')}><Input value={f.invoiceFooter ?? ''} onChange={set('invoiceFooter')} /></Field>
          <Field label={t('set.footerAr')}><Input dir="rtl" value={f.invoiceFooterAr ?? ''} onChange={set('invoiceFooterAr')} /></Field>
          <Field label={t('set.support')}><Input value={f.supportContact ?? ''} onChange={set('supportContact')} /></Field>
          <Field label={t('set.logo')}><input className="input" type="file" accept=".png,.jpg,.jpeg,.webp" onChange={(e) => setLogo(e.target.files?.[0] ?? null)} /></Field>
          <Field label={t('set.backupTime')}><Input type="time" value={f.backupTime} onChange={set('backupTime')} /></Field>
          <Field label={t('set.keep')}><Input type="number" min={3} max={365} value={f.backupKeepCount} onChange={set('backupKeepCount')} /></Field>
          <Check label={t('setup.pricesIncludeVat')} checked={f.pricesIncludeVat} onChange={(v) => setF({ ...f, pricesIncludeVat: v })} />
          <Check label={t('set.negativeStock')} checked={f.allowNegativeStock} onChange={(v) => setF({ ...f, allowNegativeStock: v })} />
          <Check label={t('set.backupEnabled')} checked={f.scheduledBackupEnabled} onChange={(v) => setF({ ...f, scheduledBackupEnabled: v })} />
          <Field label={t('set.posMode')}>
            <Select value={f.posMode ?? 'retail'} onChange={set('posMode')}>
              <option value="retail">{t('set.posRetail')}</option>
              <option value="cafeteria">{t('set.posCafeteria')}</option>
            </Select>
          </Field>
          <Check label={t('set.kitchenAuto')} checked={!!f.kitchenTicketAuto} onChange={(v) => setF({ ...f, kitchenTicketAuto: v })} />
        </div>
      )}
      {tab === 'modules' && (
        <div className="card stack">
          <Field label={t('setup.businessType')}><Select style={{ maxWidth: 300 }} value={f.businessType} onChange={set('businessType')}>{businessTypes.map((b) => <option key={b} value={b}>{t(('bt.' + b) as MessageKey)}</option>)}</Select></Field>
          <div className="grid3">{modules.map((m) => <Check key={m} label={t(('mod.' + m) as MessageKey)} checked={f.enabledModules.includes(m)}
            onChange={(v) => setF({ ...f, enabledModules: v ? [...f.enabledModules, m] : f.enabledModules.filter((x: string) => x !== m) })} />)}</div>
        </div>
      )}
      {tab === 'numbering' && <Numbering />}
      {tab === 'branches' && <Branches />}
      {tab === 'devices' && <PrintSettings />}
    </div>
  );
}

function PrintSettings() {
  const { t } = useI18n();
  const [paper, setPaper] = useState(localStorage.getItem('sbh.receipt') ?? '80');
  return (
    <div className="card stack" style={{ maxWidth: 480 }}>
      <Field label={t('pos.printReceipt')} hint="This device only">
        <Select value={paper} onChange={(e) => { setPaper(e.target.value); localStorage.setItem('sbh.receipt', e.target.value); }}>
          <option value="80">{t('print.80')}</option><option value="58">{t('print.58')}</option><option value="a4">{t('print.a4')}</option>
        </Select>
      </Field>
    </div>
  );
}

function Numbering() {
  const { t } = useI18n();
  const toast = useToast();
  const { data, reload } = useApi<any[]>('/sequences');
  const [rows, setRows] = useState<any[]>([]);
  useEffect(() => { if (data) setRows(data.map((r) => ({ ...r }))); }, [data]);
  const save = async (r: any) => { try { await api.put('/sequences/' + r.docType, { prefix: r.prefix, nextNumber: r.nextNumber, padding: r.padding }); toast(t('saved')); void reload(); } catch (e) { toast(errMsg(e), true); } };
  return (
    <div className="card flush"><Table rows={rows.map((r, i) => ({ ...r, id: i }))} columns={[
      { key: 'docType', label: t('type'), render: (r: any) => <span className="mono">{r.docType}</span> },
      { key: 'prefix', label: t('set.prefix'), render: (r: any) => <Input style={{ width: 100 }} value={r.prefix} onChange={(e) => setRows(rows.map((x, j) => (j === r.id ? { ...x, prefix: e.target.value } : x)))} /> },
      { key: 'nextNumber', label: t('set.nextNumber'), render: (r: any) => <Input style={{ width: 110 }} type="number" min={1} value={r.nextNumber} onChange={(e) => setRows(rows.map((x, j) => (j === r.id ? { ...x, nextNumber: e.target.value } : x)))} /> },
      { key: 'padding', label: t('set.padding'), render: (r: any) => <Input style={{ width: 70 }} type="number" min={1} max={12} value={r.padding} onChange={(e) => setRows(rows.map((x, j) => (j === r.id ? { ...x, padding: e.target.value } : x)))} /> },
      { key: 'ex', label: '', render: (r: any) => <span className="mono muted">{r.prefix}{String(r.nextNumber).padStart(Number(r.padding) || 1, '0')}</span> },
      { key: 's', label: '', render: (r: any) => <button className="btn sm" onClick={() => void save(r)}>{t('save')}</button> },
    ]} /></div>
  );
}

function Branches() {
  const { t } = useI18n();
  const toast = useToast();
  const b = useApi<any[]>('/branches');
  const w = useApi<any[]>('/warehouses');
  const [eb, setEb] = useState<any | null>(null);
  const [ew, setEw] = useState<any | null>(null);
  const saveB = async () => { try { const body = { ...eb, nameAr: eb.nameAr || null }; if (eb.id) await api.put('/branches/' + eb.id, body); else await api.post('/branches', body); setEb(null); void b.reload(); void w.reload(); } catch (e) { toast(errMsg(e), true); } };
  const saveW = async () => { try { if (ew.id) await api.put('/warehouses/' + ew.id, ew); else await api.post('/warehouses', ew); setEw(null); void w.reload(); } catch (e) { toast(errMsg(e), true); } };
  return (
    <div className="grid2">
      <div className="card flush">
        <div className="spread" style={{ padding: 12 }}><h3 style={{ margin: 0 }}>{t('set.branches')}</h3><button className="btn sm" onClick={() => setEb({ code: '', name: '', active: true })}><Plus size={14} />{t('add')}</button></div>
        <Table rows={b.data} onRow={(r: any) => setEb({ ...r })} columns={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'active', label: t('status'), render: (r: any) => (r.active ? t('active') : t('inactive')) }]} />
      </div>
      <div className="card flush">
        <div className="spread" style={{ padding: 12 }}><h3 style={{ margin: 0 }}>{t('set.warehouses')}</h3><button className="btn sm" onClick={() => setEw({ branchId: b.data?.[0]?.id, code: '', name: '', active: true })}><Plus size={14} />{t('add')}</button></div>
        <Table rows={w.data} onRow={(r: any) => setEw({ ...r })} columns={[{ key: 'code', label: t('code') }, { key: 'name', label: t('name') }, { key: 'branch', label: t('branch') }, { key: 'active', label: t('status'), render: (r: any) => (r.active ? t('active') : t('inactive')) }]} />
      </div>
      {eb && <Modal title={t('branch')} onClose={() => setEb(null)} footer={<button className="btn primary" onClick={() => void saveB()}>{t('save')}</button>}>
        <div className="stack">
          <Field label={t('code')}><Input value={eb.code} onChange={(e) => setEb({ ...eb, code: e.target.value })} /></Field>
          <Field label={t('name')}><Input value={eb.name} onChange={(e) => setEb({ ...eb, name: e.target.value })} /></Field>
          <Field label={t('nameAr')}><Input dir="rtl" value={eb.nameAr ?? ''} onChange={(e) => setEb({ ...eb, nameAr: e.target.value })} /></Field>
          <Field label={t('address')}><Input value={eb.address ?? ''} onChange={(e) => setEb({ ...eb, address: e.target.value })} /></Field>
          <Field label={t('phone')}><Input value={eb.phone ?? ''} onChange={(e) => setEb({ ...eb, phone: e.target.value })} /></Field>
          <Check label={t('active')} checked={eb.active} onChange={(v) => setEb({ ...eb, active: v })} />
        </div></Modal>}
      {ew && <Modal title={t('warehouse')} onClose={() => setEw(null)} footer={<button className="btn primary" onClick={() => void saveW()}>{t('save')}</button>}>
        <div className="stack">
          <Field label={t('branch')}><Select value={ew.branchId} disabled={!!ew.id} onChange={(e) => setEw({ ...ew, branchId: Number(e.target.value) })}>{b.data?.map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
          <Field label={t('code')}><Input value={ew.code} onChange={(e) => setEw({ ...ew, code: e.target.value })} /></Field>
          <Field label={t('name')}><Input value={ew.name} onChange={(e) => setEw({ ...ew, name: e.target.value })} /></Field>
          <Check label={t('active')} checked={ew.active} onChange={(v) => setEw({ ...ew, active: v })} />
        </div></Modal>}
    </div>
  );
}

// ---------------------------------------------------------------- license
export function License() {
  const { t, lang } = useI18n();
  const { can, refresh } = useAuth();
  const toast = useToast();
  const { data: s, reload } = useApi<any>('/license');
  const [file, setFile] = useState<File | null>(null);
  const [text, setText] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  if (!s) return null;
  const activate = async () => {
    setBusy(true); setErr('');
    try {
      if (file) { const fd = new FormData(); fd.append('file', file); await api.upload('/license/activate', fd); }
      else await api.post('/license/activate', { license: text.trim() });
      toast(t('saved')); setFile(null); setText(''); void reload(); void refresh();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const cls = s.status === 'valid' ? 'ok' : s.status === 'gracePeriod' ? 'warn' : 'err';
  const lim = (v: number | null) => (v == null ? t('lic.unlimited') : v);
  return (
    <div className="stack">
      <PageHead title={t('nav.license')} />
      <div className="grid2">
        <div className="card stack">
          <div className="spread"><h2 style={{ margin: 0 }}>{t('lic.status')}</h2><span className={'badge ' + cls}>{t(('lic.s.' + s.status) as MessageKey)}</span></div>
          <Alert kind={cls === 'ok' ? 'ok' : cls === 'warn' ? 'warn' : 'err'}>{s.message}</Alert>
          <table className="tbl"><tbody>
            <tr><th>Software</th><td>{s.softwareName}</td></tr>
            <tr><th>Product ID</th><td className="mono">{s.productId}</td></tr>
            <tr><th>{t('lic.installationId')}</th><td><span className="mono" style={{ fontSize: 16, fontWeight: 700 }}>{s.installationId}</span> <button className="btn sm" onClick={() => void navigator.clipboard?.writeText(s.installationId).then(() => toast(t('copied')))}><Copy size={14} />{t('copy')}</button></td></tr>
            <tr><th>{t('lic.deviceName')}</th><td>{s.deviceName}</td></tr>
            {s.licenseId && <tr><th>License ID</th><td className="mono">{s.licenseId}</td></tr>}
            {s.customerName && <tr><th>{t('lic.customer')}</th><td>{s.customerName}{s.customerCompany && ' · ' + s.customerCompany}</td></tr>}
            {s.licenseType && <tr><th>{t('lic.type')}</th><td>{s.licenseType}</td></tr>}
            {s.activatedAt && <tr><th>{t('lic.activated')}</th><td>{dateTime(s.activatedAt, lang)}</td></tr>}
            {s.licenseId && <tr><th>{t('lic.expiry')}</th><td>{s.expiresAt ? date(s.expiresAt, lang) : t('lic.noExpiry')}</td></tr>}
            {s.remainingDays != null && <tr><th>{t('lic.remaining')}</th><td><b>{s.remainingDays}</b></td></tr>}
            {s.licenseId && <tr><th>{t('lic.modules')}</th><td>{s.modules.length ? s.modules.join(', ') : '—'}</td></tr>}
            {s.licenseId && <tr><th>{t('lic.limits')}</th><td>{t('lic.users')}: {lim(s.maxUsers)} · {t('lic.devices')}: {lim(s.maxDevices)} · {t('lic.branches')}: {lim(s.maxBranches)}</td></tr>}
            {s.supportContact && <tr><th>{t('lic.support')}</th><td>{s.supportContact}</td></tr>}
          </tbody></table>
          {s.publicKeyInstalled ? <p className="muted small">{s.formatNote}</p> : <Alert kind="err">{s.formatNote}</Alert>}
        </div>
        <div className="card stack">
          <h2 style={{ margin: 0 }}>{s.licenseId ? t('lic.renew') : t('lic.title')}</h2>
          <p className="muted">{t('lic.steps')}</p>
          <p className="muted small">{t('lic.renewHint')}</p>
          {can('license.manage') ? <>
            {err && <Alert kind="err">{err}</Alert>}
            <Field label={t('lic.import')}><input className="input" type="file" accept=".slmlic" onChange={(e) => setFile(e.target.files?.[0] ?? null)} /></Field>
            {!file && <Field label=".slmlic (text)"><TextArea className="mono" rows={5} value={text} onChange={(e) => setText(e.target.value)} /></Field>}
            <button className="btn primary" disabled={busy || (!file && !text.trim())} onClick={() => void activate()}><ShieldCheck size={16} />{t('lic.activate')}</button>
          </> : <Alert kind="info">license.manage</Alert>}
        </div>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------- backups
export function Backup() {
  const { t, lang } = useI18n();
  const { logout } = useAuth();
  const toast = useToast();
  const { data, reload } = useApi<any[]>('/backups');
  const [busy, setBusy] = useState(false);
  const [restore, setRestore] = useState<{ backupId?: number; upload?: string; label: string } | null>(null);
  const [confirm, setConfirm] = useState('');
  const [val, setVal] = useState<any>(null);
  const [err, setErr] = useState('');
  const create = async () => { setBusy(true); try { await api.post('/backups'); toast(t('saved')); void reload(); } catch (e) { toast(errMsg(e), true); } finally { setBusy(false); } };
  const validate = async (f: File) => {
    setBusy(true); setVal(null); setErr('');
    try { const fd = new FormData(); fd.append('file', f); setVal(await api.upload('/backups/validate', fd)); } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  const doRestore = async () => {
    setBusy(true); setErr('');
    try { await api.post('/backups/restore', { backupId: restore?.backupId ?? null, upload: restore?.upload ?? null, confirm }); toast(t('bk.restored')); setRestore(null); await logout(); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <div className="stack">
      <PageHead title={t('nav.backup')}><button className="btn primary" disabled={busy} onClick={() => void create()}><DatabaseBackup size={16} />{t('bk.create')}</button></PageHead>
      {data?.[0] && <p className="muted small">{t('bk.folder')}: <span className="mono">{data[0].folder}</span></p>}
      <div className="card stack">
        <h3>{t('bk.validate')}</h3>
        <input className="input" type="file" accept=".zip" onChange={(e) => e.target.files?.[0] && void validate(e.target.files[0])} />
        {err && <Alert kind="err">{err}</Alert>}
        {val && (val.valid
          ? <Alert kind="ok">{t('bk.valid')} {dateTime(val.created, lang)} · v{val.appVersion} · {val.tables} tables · {val.rows} rows · {val.files} files <button className="btn sm danger" onClick={() => setRestore({ upload: val.upload, label: val.upload })}>{t('bk.restore')}</button></Alert>
          : <Alert kind="err">{t('bk.invalid')} {val.problems.join('; ')}</Alert>)}
      </div>
      <div className="card flush">
        <Table rows={data} columns={[
          { key: 'createdAt', label: t('date'), render: (r: any) => dateTime(r.createdAt, lang) }, { key: 'fileName', label: t('name'), render: (r: any) => <span className="mono small">{r.fileName}</span> },
          { key: 'kind', label: t('bk.kind'), render: (r: any) => <span className="badge">{r.kind}</span> },
          { key: 'status', label: t('status'), render: (r: any) => <span className={'badge ' + (r.status === 'ok' ? 'ok' : 'err')} title={r.message}>{r.status}</span> },
          { key: 'sizeBytes', label: t('bk.size'), num: true, render: (r: any) => bytes(r.sizeBytes) },
          { key: 'a', label: '', render: (r: any) => r.exists && r.status === 'ok' && <div className="row" style={{ flexWrap: 'nowrap' }}>
            <button className="btn sm" onClick={() => void download(`/backups/${r.id}/download`, r.fileName)}><Download size={14} /></button>
            <button className="btn sm danger" onClick={() => setRestore({ backupId: r.id, label: r.fileName })}>{t('bk.restore')}</button></div> },
        ]} />
      </div>
      {restore && (
        <Modal title={t('bk.restore')} onClose={() => setRestore(null)} footer={<><button className="btn" onClick={() => setRestore(null)}>{t('cancel')}</button><button className="btn danger" disabled={busy || confirm !== 'RESTORE'} onClick={() => void doRestore()}>{t('bk.restore')}</button></>}>
          <div className="stack">
            <p className="mono small">{restore.label}</p>
            <Alert kind="warn">{t('bk.restoreNote')}</Alert>
            {err && <Alert kind="err">{err}</Alert>}
            <Field label={t('bk.confirmText')}><Input value={confirm} onChange={(e) => setConfirm(e.target.value)} autoFocus /></Field>
          </div>
        </Modal>
      )}
    </div>
  );
}

// ---------------------------------------------------------------- private locker
const lockerCats = ['registration', 'vat', 'commercial', 'contracts', 'other'];
export function Locker() {
  const { t, lang } = useI18n();
  const toast = useToast();
  const [q, setQ] = useState('');
  const [cat, setCat] = useState('');
  const dq = useDebounced(q);
  const { data, reload } = useApi<any[]>('/locker' + qs({ q: dq, category: cat }));
  const [up, setUp] = useState(false);
  const [f, setF] = useState({ title: '', category: 'other', tags: '', notes: '' });
  const [file, setFile] = useState<File | null>(null);
  const [del, setDel] = useState<any | null>(null);
  const upload = async () => {
    if (!file) return;
    try { const fd = new FormData(); fd.append('file', file); Object.entries(f).forEach(([k, v]) => fd.append(k, v)); await api.upload('/locker', fd); toast(t('saved')); setUp(false); setFile(null); void reload(); }
    catch (e) { toast(errMsg(e), true); }
  };
  return (
    <div className="stack">
      <PageHead title={t('lock.title')}><button className="btn primary" onClick={() => setUp(true)}><Upload size={16} />{t('upload')}</button></PageHead>
      <Alert kind="info">{t('lock.note')}</Alert>
      <div className="card row">
        <Input style={{ width: 260 }} placeholder={t('search')} value={q} onChange={(e) => setQ(e.target.value)} />
        <Select style={{ width: 220 }} value={cat} onChange={(e) => setCat(e.target.value)}><option value="">{t('all')}</option>{lockerCats.map((c) => <option key={c} value={c}>{t(('lock.c.' + c) as MessageKey)}</option>)}</Select>
      </div>
      <div className="card flush">
        <Table rows={data} columns={[
          { key: 'title', label: t('lock.titleField'), render: (r: any) => <>{r.title}<div className="small muted">{r.fileName}</div></> },
          { key: 'category', label: t('lock.category'), render: (r: any) => t(('lock.c.' + r.category) as MessageKey) }, { key: 'tags', label: t('lock.tags') },
          { key: 'sizeBytes', label: t('bk.size'), num: true, render: (r: any) => bytes(r.sizeBytes) }, { key: 'createdAt', label: t('date'), render: (r: any) => date(r.createdAt, lang) },
          { key: 'a', label: '', render: (r: any) => <div className="row" style={{ flexWrap: 'nowrap' }}>
            <button className="btn sm" onClick={() => void download(`/locker/${r.id}/download`, r.fileName)}><Download size={14} /></button>
            <button className="btn sm danger" onClick={() => setDel(r)}><Trash2 size={14} /></button></div> },
        ]} />
      </div>
      {up && (
        <Modal title={t('upload')} onClose={() => setUp(false)} footer={<button className="btn primary" disabled={!file} onClick={() => void upload()}>{t('upload')}</button>}>
          <div className="stack">
            <input className="input" type="file" accept=".pdf,.jpg,.jpeg,.png,.webp,.docx,.xlsx" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
            <Field label={t('lock.titleField')}><Input value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
            <Field label={t('lock.category')}><Select value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}>{lockerCats.map((c) => <option key={c} value={c}>{t(('lock.c.' + c) as MessageKey)}</option>)}</Select></Field>
            <Field label={t('lock.tags')}><Input value={f.tags} onChange={(e) => setF({ ...f, tags: e.target.value })} /></Field>
            <Field label={t('notes')}><Input value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
          </div>
        </Modal>
      )}
      {del && <Confirm danger text={t('confirmDelete') + ' ' + del.title} onClose={() => setDel(null)} onYes={() => api.del('/locker/' + del.id).then(() => reload()).catch((e) => toast(errMsg(e), true))} />}
    </div>
  );
}

// ---------------------------------------------------------------- server status
export function Server() {
  const { t, lang } = useI18n();
  const toast = useToast();
  const { data: s, reload } = useApi<any>('/server/info');
  if (!s) return null;
  const copy = (v: string) => void navigator.clipboard?.writeText(v).then(() => toast(t('copied')));
  return (
    <div className="stack">
      <PageHead title={t('srv.title')}><button className="btn" onClick={() => void reload()}><RefreshCw size={16} />{t('refresh')}</button></PageHead>
      <Alert kind="info">{t('srv.manageNote')}</Alert>
      <div className="grid2">
        <div className="card stack">
          <table className="tbl"><tbody>
            <tr><th>{t('srv.version')}</th><td>{s.version}</td></tr>
            <tr><th>Machine</th><td>{s.machine} · {s.os}</td></tr>
            <tr><th>{t('srv.local')}</th><td><a href={s.localUrl}>{s.localUrl}</a></td></tr>
            <tr><th>{t('srv.db')}</th><td>{s.database.name} · <span className={'badge ' + (s.database.connected ? 'ok' : 'err')}>{s.database.connected ? t('srv.connected') : '✗'}</span></td></tr>
            <tr><th>{t('srv.data')}</th><td className="mono small">{s.dataFolder}</td></tr>
            <tr><th>{t('bk.folder')}</th><td className="mono small">{s.backupFolder}</td></tr>
            <tr><th>{t('srv.lastBackup')}</th><td>{s.lastBackup ? `${dateTime(s.lastBackup.createdAt, lang)} (${s.lastBackup.kind})` : '—'}</td></tr>
            <tr><th>Started</th><td>{dateTime(s.startedAt, lang)}</td></tr>
          </tbody></table>
        </div>
        <div className="card stack">
          <h3>{t('srv.lan')}</h3>
          {!s.lanEnabled ? <Alert kind="warn">{t('srv.lanOff')}</Alert> : s.lanUrls.length === 0 ? <Alert kind="warn">No network address found.</Alert> : s.lanUrls.map((u: string) => (
            <div key={u} className="row"><QrImage text={u} className="" /><div className="stack"><span className="mono">{u}</span><button className="btn sm" onClick={() => copy(u)}><Copy size={14} />{t('copy')}</button><span className="small muted">{t('srv.scan')}</span></div></div>
          ))}
        </div>
      </div>
      <div className="card"><h3>{t('srv.logs')}</h3><pre className="mono small" style={{ whiteSpace: 'pre-wrap', maxHeight: 360, overflow: 'auto', margin: 0 }}>{s.logTail.join('\n')}</pre></div>
    </div>
  );
}

// ---------------------------------------------------------------- profile
export function Profile() {
  const { t, lang } = useI18n();
  const { me } = useAuth();
  const toast = useToast();
  const { data: sessions } = useApi<any[]>('/auth/sessions');
  return (
    <div className="stack">
      <PageHead title={t('nav.profile')} />
      <div className="grid2">
        <div className="card stack">
          <div><b>{me?.user.fullName}</b> <span className="muted">@{me?.user.username} · {me?.user.role}</span></div>
          <ChangePasswordForm onDone={() => toast(t('saved'))} />
        </div>
        <div className="card flush">
          <div style={{ padding: '12px 14px 0' }}><h3>{t('auth.sessions')}</h3></div>
          <Table rows={sessions} columns={[
            { key: 'ipAddress', label: t('audit.ip'), render: (s: any) => <>{s.ipAddress}{s.current && <span className="badge ok" style={{ marginInlineStart: 6 }}>✓</span>}</> },
            { key: 'userAgent', label: 'Browser', render: (s: any) => <span className="small">{s.userAgent?.slice(0, 60)}</span> },
            { key: 'lastSeenAt', label: t('users.lastLogin'), render: (s: any) => dateTime(s.lastSeenAt, lang) },
          ]} />
        </div>
      </div>
    </div>
  );
}
