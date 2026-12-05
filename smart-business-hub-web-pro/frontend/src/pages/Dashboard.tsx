import { Link } from 'react-router-dom';
import { ShoppingCart, PackagePlus, UserPlus, ShoppingBag, FileText, BarChart3 } from 'lucide-react';
import { useI18n } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { useApi } from '../lib/hooks';
import { useAuth } from '../lib/auth';
import { money, num, date, dateTime, hijri } from '../lib/format';
import { BarChart } from '../components/BarChart';
import { PageHead } from '../components/Layout';
import { Alert } from '../components/ui';

interface Dash {
  today: string; todaySales: number; todayInvoices: number; todayGrossProfit: number; todayPurchases: number; todayExpenses: number;
  monthNetProfit: number; cashBalance: number; bankBalance: number; receivable: number; payable: number; inventoryValue: number;
  lowStock: { id: number; sku: string; nameEn: string; minStock: number; stock: number }[];
  expiring: { productId: number; name: string; batchNo: string; expiryDate: string; quantity: number }[];
  chart: { date: string; total: number }[]; monthly: { month: string; net: number }[];
  recent: { id: number; number: string; issuedAt: string; isReturn: boolean; total: number; customer: string | null }[];
  license: { status: string; remainingDays: number | null; expiresAt: string | null; licenseType: string | null; allowsTransactions: boolean; message: string };
}

export default function Dashboard() {
  const { t, lang } = useI18n();
  const { me, can } = useAuth();
  const { data: d, error } = useApi<Dash>(can('dashboard.view') ? '/dashboard' : null);
  const cur = me?.company.currency ?? 'SAR';
  const kpi = (label: MessageKey, v: number, sub?: string, link?: string) => {
    const body = <div className="card kpi"><div className="label">{t(label)}</div><div className="value">{money(v, '')}</div><div className="sub">{sub ?? cur}</div></div>;
    return link ? <Link to={link} style={{ color: 'inherit' }}>{body}</Link> : body;
  };
  const quick = [
    { to: '/pos', key: 'nav.pos' as MessageKey, icon: ShoppingCart, perm: 'pos.sell' },
    { to: '/products?new=1', key: 'prod.new' as MessageKey, icon: PackagePlus, perm: 'products.manage' },
    { to: '/customers?new=1', key: 'cust.new' as MessageKey, icon: UserPlus, perm: 'customers.manage' },
    { to: '/purchases?new=1', key: 'pur.new' as MessageKey, icon: ShoppingBag, perm: 'purchases.manage' },
    { to: '/documents?new=quotation', key: 'doc.quotation' as MessageKey, icon: FileText, perm: 'quotations.manage' },
    { to: '/reports', key: 'nav.reports' as MessageKey, icon: BarChart3, perm: 'reports.view' },
  ].filter((q) => can(q.perm));

  return (
    <div className="stack">
      <PageHead title={t('nav.dashboard')}>
        {d && <span className="muted">{date(d.today, lang)} · {hijri(d.today, lang)}</span>}
      </PageHead>
      {error && <Alert kind="err">{error}</Alert>}
      {quick.length > 0 && (
        <div className="row">{quick.map((q) => <Link key={q.to} className="btn" to={q.to}><q.icon size={16} />{t(q.key)}</Link>)}</div>
      )}
      {d && (
        <>
          <div className="grid4">
            {kpi('dash.todaySales', d.todaySales, t('dash.invoices', { n: d.todayInvoices }), '/sales')}
            {kpi('dash.grossProfit', d.todayGrossProfit)}
            {kpi('dash.todayPurchases', d.todayPurchases, undefined, '/purchases')}
            {kpi('dash.expenses', d.todayExpenses, undefined, '/expenses')}
            {kpi('dash.cash', d.cashBalance)}
            {kpi('dash.bank', d.bankBalance)}
            {kpi('dash.receivable', d.receivable, undefined, '/reports?name=customers')}
            {kpi('dash.payable', d.payable, undefined, '/reports?name=suppliers')}
            {kpi('dash.inventory', d.inventoryValue, undefined, '/inventory')}
            {kpi('dash.netProfit', d.monthNetProfit, undefined, '/reports?name=profit-loss')}
            <Link to="/license" style={{ color: 'inherit' }}>
              <div className="card kpi">
                <div className="label">{t('dash.license')}</div>
                <div className="value" style={{ fontSize: 18 }}>
                  <span className={'badge ' + (d.license.status === 'valid' ? 'ok' : d.license.status === 'gracePeriod' ? 'warn' : 'err')}>{t(('lic.s.' + d.license.status) as MessageKey)}</span>
                </div>
                <div className="sub">{d.license.remainingDays != null ? t('dash.daysLeft', { n: d.license.remainingDays }) : d.license.expiresAt ? '' : d.license.allowsTransactions ? t('lic.noExpiry') : ''}</div>
              </div>
            </Link>
          </div>
          <div className="grid2">
            <BarChart title={t('dash.chart30')} currency={cur} data={d.chart.map((c) => ({ label: c.date.slice(8), full: date(c.date, lang), value: c.total }))} />
            <BarChart title={t('dash.chart12')} currency={cur} data={d.monthly.map((m) => ({ label: m.month.slice(5), full: m.month, value: m.net }))} />
          </div>
          <div className="grid3">
            <div className="card flush">
              <div style={{ padding: '12px 14px 0' }}><h3>{t('dash.recent')}</h3></div>
              <table className="tbl"><tbody>
                {d.recent.length === 0 && <tr><td className="empty">{t('noData')}</td></tr>}
                {d.recent.map((s) => (
                  <tr key={s.id}><td><Link to={'/sales?open=' + s.id}>{s.number}</Link> {s.isReturn && <span className="badge err">{t('returnWord')}</span>}<div className="small muted">{dateTime(s.issuedAt, lang)} · {s.customer ?? t('walkIn')}</div></td><td className="num">{money(s.isReturn ? -s.total : s.total, '')}</td></tr>
                ))}
              </tbody></table>
            </div>
            <div className="card flush">
              <div style={{ padding: '12px 14px 0' }}><h3>{t('dash.lowStock')}</h3></div>
              <table className="tbl"><tbody>
                {d.lowStock.length === 0 && <tr><td className="empty">{t('noData')}</td></tr>}
                {d.lowStock.map((p) => <tr key={p.id}><td>{p.nameEn}<div className="small muted">{p.sku}</div></td><td className="num"><span className="badge warn">{num(p.stock)} / {num(p.minStock)}</span></td></tr>)}
              </tbody></table>
            </div>
            <div className="card flush">
              <div style={{ padding: '12px 14px 0' }}><h3>{t('dash.expiring')}</h3></div>
              <table className="tbl"><tbody>
                {d.expiring.length === 0 && <tr><td className="empty">{t('noData')}</td></tr>}
                {d.expiring.map((p, i) => <tr key={i}><td>{p.name}<div className="small muted">{p.batchNo}</div></td><td className="num">{date(p.expiryDate, lang)}<div className="small muted">{num(p.quantity)}</div></td></tr>)}
              </tbody></table>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
