import { useEffect, useRef, useState, type ReactNode } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import {
  LayoutDashboard, ShoppingCart, Receipt, FileText, Package, Tags, Upload, Library, Users, Truck, ShoppingBag, Warehouse, ClipboardList,
  Barcode, BookOpen, ListTree, Wallet, HandCoins, Lock, BarChart3, ShieldCheck, History, Settings, KeyRound, DatabaseBackup, Server,
  Menu, Bell, Sun, Moon, LogOut, Search, PanelLeftClose, UserCircle, Coins,
} from 'lucide-react';
import { useI18n, languages, type Lang } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { useAuth } from '../lib/auth';
import { api } from '../lib/api';
import { applyTheme, initialTheme, type Theme } from '../lib/theme';
import { useDebounced } from '../lib/hooks';

interface NavItem { to: string; key: MessageKey; icon: typeof Package; perm?: string; mod?: string }
const groups: { key?: MessageKey; items: NavItem[] }[] = [
  { items: [{ to: '/', key: 'nav.dashboard', icon: LayoutDashboard, perm: 'dashboard.view' }] },
  { key: 'nav.groupSales', items: [
    { to: '/pos', key: 'nav.pos', icon: ShoppingCart, perm: 'pos.sell', mod: 'pos' },
    { to: '/sales', key: 'nav.sales', icon: Receipt, perm: 'sales.view', mod: 'sales' },
    { to: '/documents', key: 'nav.documents', icon: FileText, perm: 'sales.view', mod: 'quotations' },
    { to: '/customers', key: 'nav.customers', icon: Users, perm: 'customers.view', mod: 'customers' },
  ] },
  { key: 'nav.groupStock', items: [
    { to: '/products', key: 'nav.products', icon: Package, perm: 'products.view' },
    { to: '/catalog', key: 'nav.catalog', icon: Tags, perm: 'products.view' },
    { to: '/import', key: 'nav.import', icon: Upload, perm: 'products.import' },
    { to: '/library', key: 'nav.library', icon: Library, perm: 'products.view' },
    { to: '/purchases', key: 'nav.purchases', icon: ShoppingBag, perm: 'purchases.view', mod: 'purchases' },
    { to: '/suppliers', key: 'nav.suppliers', icon: Truck, perm: 'suppliers.view', mod: 'suppliers' },
    { to: '/inventory', key: 'nav.inventory', icon: Warehouse, perm: 'inventory.view', mod: 'inventory' },
    { to: '/counts', key: 'nav.counts', icon: ClipboardList, perm: 'inventory.view', mod: 'inventory' },
    { to: '/labels', key: 'nav.labels', icon: Barcode, perm: 'products.view' },
  ] },
  { key: 'nav.groupFinance', items: [
    { to: '/accounts', key: 'nav.accounts', icon: ListTree, perm: 'accounting.view', mod: 'accounting' },
    { to: '/journals', key: 'nav.journals', icon: BookOpen, perm: 'accounting.view', mod: 'accounting' },
    { to: '/payments', key: 'nav.payments', icon: HandCoins, perm: 'payments.manage', mod: 'accounting' },
    { to: '/expenses', key: 'nav.expenses', icon: Wallet, perm: 'expenses.manage', mod: 'accounting' },
    { to: '/cash-closing', key: 'nav.cashClosing', icon: Coins, perm: 'cash.closing', mod: 'accounting' },
    { to: '/reports', key: 'nav.reports', icon: BarChart3, perm: 'reports.view', mod: 'reports' },
  ] },
  { key: 'nav.groupAdmin', items: [
    { to: '/users', key: 'nav.users', icon: ShieldCheck, perm: 'users.manage' },
    { to: '/audit', key: 'nav.audit', icon: History, perm: 'audit.view' },
    { to: '/settings', key: 'nav.settings', icon: Settings, perm: 'settings.manage' },
    { to: '/license', key: 'nav.license', icon: KeyRound },
    { to: '/backup', key: 'nav.backup', icon: DatabaseBackup, perm: 'backup.manage' },
    { to: '/locker', key: 'nav.locker', icon: Lock, perm: 'locker.access', mod: 'locker' },
    { to: '/server', key: 'nav.server', icon: Server, perm: 'server.manage' },
  ] },
];

const licClass = (s: string) => (s === 'valid' ? 'ok' : s === 'gracePeriod' ? 'warn' : 'err');

export default function Layout() {
  const { t, lang, setLang } = useI18n();
  const { me, can, mod, logout } = useAuth();
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('sbh.collapsed') === '1');
  const [open, setOpen] = useState(false);
  const [theme, setTheme] = useState<Theme>(initialTheme);
  const loc = useLocation();
  useEffect(() => applyTheme(theme), [theme]);
  useEffect(() => setOpen(false), [loc.pathname]);
  useEffect(() => localStorage.setItem('sbh.collapsed', collapsed ? '1' : '0'), [collapsed]);
  if (!me) return null;

  const changeLang = (l: Lang) => { setLang(l); void api.put('/auth/language', { language: l }).catch(() => {}); };
  const visible = (i: NavItem) => (!i.perm || can(i.perm)) && (!i.mod || mod(i.mod));

  return (
    <div className="shell">
      {open && <div className="scrim" onClick={() => setOpen(false)} />}
      <aside className={'sidebar no-print ' + (collapsed ? 'collapsed ' : '') + (open ? 'open' : '')} aria-label={t('menu')}>
        <div className="brand">
          <img src={me.company.hasLogo ? '/api/settings/logo' : '/icon.svg'} alt="" />
          <span className="label" style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{lang === 'ar' && me.company.nameAr ? me.company.nameAr : me.company.name}</span>
        </div>
        <nav className="nav">
          {groups.map((g, gi) => {
            const items = g.items.filter(visible);
            if (!items.length) return null;
            return (
              <div key={gi}>
                {g.key && <div className="group-title">{t(g.key)}</div>}
                {items.map((i) => (
                  <NavLink key={i.to} to={i.to} end={i.to === '/'} title={t(i.key)}>
                    <i.icon size={18} style={{ flex: 'none' }} /><span className="label">{t(i.key)}</span>
                  </NavLink>
                ))}
              </div>
            );
          })}
        </nav>
        <div className="grow" />
        <div className="small muted label" style={{ padding: '10px 16px' }}>v{me.version}</div>
      </aside>
      <div className="main">
        <header className="topbar no-print">
          <button className="icon-btn mobile-only" onClick={() => setOpen(true)} aria-label={t('menu')}><Menu size={20} /></button>
          <button className="icon-btn desktop-only" onClick={() => setCollapsed(!collapsed)} aria-label={t('collapse')}><PanelLeftClose size={18} /></button>
          <GlobalSearch />
          <div className="grow" />
          <NavLink to="/license" className={'badge ' + licClass(me.license.status)} title={me.license.message}>
            <KeyRound size={12} />
            <span className="desktop-only">{t(('lic.s.' + me.license.status) as MessageKey)}</span>
            {me.license.remainingDays != null && <span>{t('dash.daysLeft', { n: me.license.remainingDays })}</span>}
          </NavLink>
          <Notifications />
          <select className="input" style={{ width: 'auto', minHeight: 32, padding: '2px 6px' }} value={lang} onChange={(e) => changeLang(e.target.value as Lang)} aria-label={t('lang')}>
            {languages.map((l) => <option key={l.code} value={l.code}>{l.label}</option>)}
          </select>
          <button className="icon-btn" onClick={() => setTheme(theme === 'dark' ? 'light' : 'dark')} aria-label={theme === 'dark' ? t('theme.light') : t('theme.dark')}>
            {theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}
          </button>
          <NavLink to="/profile" className="icon-btn" title={me.user.fullName} aria-label={t('nav.profile')}><UserCircle size={20} /></NavLink>
          <button className="icon-btn" onClick={() => void logout()} aria-label={t('auth.signOut')} title={t('auth.signOut')}><LogOut size={18} /></button>
        </header>
        {!me.license.allowsTransactions && (
          <div className="no-print" style={{ padding: '8px 16px 0' }}>
            <div className="alert warn"><KeyRound size={16} /><div>{t('lic.blocked')} <NavLink to="/license">{t('lic.title')}</NavLink></div></div>
          </div>
        )}
        <main className="content"><Outlet /></main>
      </div>
    </div>
  );
}

function GlobalSearch() {
  const { t } = useI18n();
  const [q, setQ] = useState('');
  const [res, setRes] = useState<{ type: string; id: number; title: string; sub: string }[]>([]);
  const [show, setShow] = useState(false);
  const dq = useDebounced(q, 250);
  const nav = useNavigate();
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (dq.trim().length < 2) { setRes([]); return; }
    api.get<typeof res>('/search?q=' + encodeURIComponent(dq.trim())).then(setRes).catch(() => setRes([]));
  }, [dq]);
  useEffect(() => {
    const h = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setShow(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);
  const go = (r: { type: string; id: number }) => {
    setShow(false); setQ('');
    const path: Record<string, string> = { product: '/products?open=', customer: '/customers?open=', supplier: '/suppliers?open=', sale: '/sales?open=', purchase: '/purchases?open=' };
    nav(path[r.type] + r.id);
  };
  const typeLabel: Record<string, MessageKey> = { product: 'product', customer: 'customer', supplier: 'supplier', sale: 'invoice', purchase: 'nav.purchases' };
  return (
    <div ref={ref} style={{ position: 'relative', flex: '0 1 420px' }}>
      <div style={{ position: 'relative' }}>
        <Search size={16} style={{ position: 'absolute', insetInlineStart: 10, top: 10, color: 'var(--text-3)' }} />
        <input className="input" style={{ paddingInlineStart: 32 }} placeholder={t('globalSearch')} value={q} onChange={(e) => { setQ(e.target.value); setShow(true); }} onFocus={() => setShow(true)} aria-label={t('search')} />
      </div>
      {show && res.length > 0 && (
        <div className="dropdown" style={{ insetInlineStart: 0, insetInlineEnd: 'auto', width: '100%' }}>
          {res.map((r) => (
            <button key={r.type + r.id} className="item" onClick={() => go(r)}>
              <span className="badge" style={{ marginInlineEnd: 8 }}>{t(typeLabel[r.type] ?? 'details')}</span>{r.title} <span className="muted small">{r.sub}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

function Notifications() {
  const { t } = useI18n();
  const [items, setItems] = useState<{ level: string; key: string; text: string; link: string }[]>([]);
  const [open, setOpen] = useState(false);
  const nav = useNavigate();
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const load = () => api.get<typeof items>('/notifications').then(setItems).catch(() => {});
    void load();
    const h = setInterval(load, 120000);
    return () => clearInterval(h);
  }, []);
  useEffect(() => {
    const h = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);
  return (
    <div ref={ref} style={{ position: 'relative' }}>
      <button className="icon-btn" onClick={() => setOpen(!open)} aria-label={t('notifications')}>
        <Bell size={18} />{items.length > 0 && <span className="dot">{items.length}</span>}
      </button>
      {open && (
        <div className="dropdown">
          {items.length === 0 && <div className="empty">{t('noNotifications')}</div>}
          {items.map((i, n) => (
            <button key={n} className="item" onClick={() => { setOpen(false); nav(i.link); }}>
              <span className={'badge ' + (i.level === 'error' ? 'err' : 'warn')} style={{ marginInlineEnd: 8 }}>!</span>{i.text}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

export function PageHead({ title, children }: { title: ReactNode; children?: ReactNode }) {
  return <div className="page-head"><h1>{title}</h1><div className="row">{children}</div></div>;
}
