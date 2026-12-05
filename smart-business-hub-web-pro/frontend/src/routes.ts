import { lazy, type ComponentType, type LazyExoticComponent } from 'react';

type R = { path: string; perm?: string; el: LazyExoticComponent<ComponentType<any>> };
const named = <M,>(f: () => Promise<M>, k: keyof M) => lazy(async () => ({ default: (await f())[k] as unknown as ComponentType<any> }));
const parties = () => import('./pages/Parties');
const inv = () => import('./pages/Inventory');
const acc = () => import('./pages/Accounting');
const admin = () => import('./pages/Admin');

// Pages are split into separate chunks so the POS loads quickly on phones and tablets.
export const pageRoutes: R[] = [
  { path: '/pos', perm: 'pos.sell', el: lazy(() => import('./pages/Pos')) },
  { path: '/sales', perm: 'sales.view', el: lazy(() => import('./pages/Sales')) },
  { path: '/documents', perm: 'sales.view', el: lazy(() => import('./pages/Documents')) },
  { path: '/products', perm: 'products.view', el: lazy(() => import('./pages/Products')) },
  { path: '/catalog', perm: 'products.view', el: lazy(() => import('./pages/Catalog')) },
  { path: '/import', perm: 'products.import', el: lazy(() => import('./pages/Import')) },
  { path: '/library', perm: 'products.view', el: lazy(() => import('./pages/Library')) },
  { path: '/customers', perm: 'customers.view', el: named(parties, 'Customers') },
  { path: '/suppliers', perm: 'suppliers.view', el: named(parties, 'Suppliers') },
  { path: '/purchases', perm: 'purchases.view', el: lazy(() => import('./pages/Purchases')) },
  { path: '/inventory', perm: 'inventory.view', el: lazy(inv) },
  { path: '/counts', perm: 'inventory.view', el: named(inv, 'Counts') },
  { path: '/labels', perm: 'products.view', el: named(inv, 'Labels') },
  { path: '/accounts', perm: 'accounting.view', el: named(acc, 'Accounts') },
  { path: '/journals', perm: 'accounting.view', el: named(acc, 'Journals') },
  { path: '/payments', perm: 'payments.manage', el: named(acc, 'Payments') },
  { path: '/expenses', perm: 'expenses.manage', el: named(acc, 'Expenses') },
  { path: '/cash-closing', perm: 'cash.closing', el: named(acc, 'CashClosing') },
  { path: '/reports', perm: 'reports.view', el: lazy(() => import('./pages/Reports')) },
  { path: '/users', perm: 'users.manage', el: named(admin, 'Users') },
  { path: '/audit', perm: 'audit.view', el: named(admin, 'Audit') },
  { path: '/settings', perm: 'settings.manage', el: named(admin, 'Settings') },
  { path: '/license', el: named(admin, 'License') },
  { path: '/backup', perm: 'backup.manage', el: named(admin, 'Backup') },
  { path: '/locker', perm: 'locker.access', el: named(admin, 'Locker') },
  { path: '/server', perm: 'server.manage', el: named(admin, 'Server') },
  { path: '/profile', el: named(admin, 'Profile') },
];
