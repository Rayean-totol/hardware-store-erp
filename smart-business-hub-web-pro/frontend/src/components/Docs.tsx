import { useEffect, useState } from 'react';
import QRCode from 'qrcode';
import { translate, type Lang } from '../i18n';
import type { MessageKey } from '../i18n/en';
import { money, num, date, dateTime, hijri } from '../lib/format';

/** Bilingual label (English / Arabic), as usual on Saudi tax documents. */
const bi = (k: MessageKey) => <>{translate('en', k)}<br /><span dir="rtl">{translate('ar', k)}</span></>;
const biInline = (k: MessageKey) => `${translate('en', k)} / ${translate('ar', k)}`;

export function QrImage({ text, className }: { text: string; className?: string }) {
  const [src, setSrc] = useState('');
  useEffect(() => { QRCode.toDataURL(text, { margin: 1, width: 240, errorCorrectionLevel: 'M' }).then(setSrc).catch(() => setSrc('')); }, [text]);
  return src ? <img src={src} className={className ?? 'qr'} alt="QR" /> : null;
}

export type Paper = 'a4' | '80' | '58';

function CompanyHead({ c, title, number, when, lang }: { c: any; title: MessageKey; number: string; when: string; lang: Lang }) {
  return (
    <div className="head">
      <div>
        {c.logoPath && <img src="/api/settings/logo" alt="" style={{ maxHeight: 50, maxWidth: 160 }} />}
        <h1>{c.name}</h1>
        {c.nameAr && <div dir="rtl" style={{ fontWeight: 600 }}>{c.nameAr}</div>}
        <div>{c.address}{c.addressAr ? ' · ' + c.addressAr : ''}</div>
        <div>{c.phone} {c.email}</div>
        {c.vatNumber && <div>{biInline('vatNumber')}: <b>{c.vatNumber}</b></div>}
        {c.crNumber && <div>{biInline('crNumber')}: {c.crNumber}</div>}
      </div>
      <div style={{ textAlign: 'end' }}>
        <h1>{translate('en', title)}</h1>
        <div dir="rtl" style={{ fontWeight: 700, fontSize: 16 }}>{translate('ar', title)}</div>
        <div><b>{number}</b></div>
        <div>{dateTime(when, lang)}</div>
        <div>{hijri(when, lang)}</div>
      </div>
    </div>
  );
}

/** Sales invoice / credit note in A4 or thermal receipt form. `data` is the GET /sales/{id} response. */
export function InvoiceDoc({ data, paper, lang }: { data: any; paper: Paper; lang: Lang }) {
  const s = data.sale, c = data.company;
  const title: MessageKey = s.isReturn ? 'sales.creditNote' : s.invoiceKind === 'standard' ? 'sales.taxInvoice' : 'sales.simplifiedTaxInvoice';
  const cur = c.currency ?? 'SAR';
  if (paper !== 'a4') {
    return (
      <div className={'doc ' + (paper === '80' ? 'r80' : 'r58')}>
        <div className="center">
          {c.logoPath && <img src="/api/settings/logo" alt="" style={{ maxHeight: 40, maxWidth: '80%' }} />}
          <div style={{ fontWeight: 700, fontSize: 13 }}>{c.nameAr ?? c.name}</div>
          {c.nameAr && <div>{c.name}</div>}
          {c.address && <div>{c.address}</div>}
          {c.vatNumber && <div>VAT / الرقم الضريبي: {c.vatNumber}</div>}
          <div style={{ fontWeight: 700, marginTop: 4 }}>{translate('ar', title)}<br />{translate('en', title)}</div>
          <div>{s.number}</div>
          <div>{dateTime(s.issuedAt, lang)}</div>
          {s.original && <div>{translate('en', 'sales.original')}: {s.original.number}</div>}
          {s.customer && <div>{s.customer.name}{s.customer.vatNumber ? ' · ' + s.customer.vatNumber : ''}</div>}
          {s.orderType && <div style={{ fontWeight: 700 }}>{biInline(s.orderType === 'takeaway' ? 'cafe.takeaway' : 'cafe.dineIn')}</div>}
        </div>
        <table style={{ marginTop: 4 }}>
          <tbody>
            {s.lines.map((l: any) => (
              <tr key={l.id}><td>{l.description}{l.nameAr && <div dir="rtl">{l.nameAr}</div>}{l.optionsText && <div>{l.optionsText}</div>}{l.note && <div>* {l.note}</div>}<div>{num(l.quantity)} {l.unitCode} × {money(l.unitPrice, '')}{Number(l.discount) ? ` -${money(l.discount, '')}` : ''}</div></td>
                <td className="num" style={{ verticalAlign: 'bottom' }}>{money(l.lineTotal, '')}</td></tr>
            ))}
          </tbody>
        </table>
        <table style={{ marginTop: 4 }}>
          <tbody>
            <tr><td>{biInline('print.totalExVat')}</td><td className="num">{money(s.subtotal, '')}</td></tr>
            <tr><td>{biInline('print.totalVat')}</td><td className="num">{money(s.vatTotal, '')}</td></tr>
            <tr><td><b>{biInline('print.totalInclVat')}</b></td><td className="num"><b>{money(s.total, cur)}</b></td></tr>
            {s.payments.map((p: any, i: number) => <tr key={i}><td>{translate('en', ('pos.' + p.method) as MessageKey)}</td><td className="num">{money(p.amount, '')}</td></tr>)}
            {Number(s.changeAmount) > 0 && <tr><td>{biInline('pos.change')}</td><td className="num">{money(s.changeAmount, '')}</td></tr>}
          </tbody>
        </table>
        {s.notes && <div style={{ marginTop: 4 }}>{s.notes}</div>}
        {s.qrCode && <div className="center" style={{ marginTop: 6 }}><QrImage text={s.qrCode} /></div>}
        <div className="center" style={{ marginTop: 4 }}>{c.invoiceFooterAr && <div dir="rtl">{c.invoiceFooterAr}</div>}{c.invoiceFooter ?? translate('en', 'print.thanks')}</div>
        {s.cashier && <div className="center small">{s.cashier}</div>}
      </div>
    );
  }
  return (
    <div className="doc a4">
      <CompanyHead c={c} title={title} number={s.number} when={s.issuedAt} lang={lang} />
      {s.original && <p>{translate('en', 'sales.original')} / {translate('ar', 'sales.original')}: <b>{s.original.number}</b> ({date(s.original.issuedAt, lang)})</p>}
      <table style={{ marginBottom: 8 }}>
        <tbody>
          <tr><th style={{ width: '20%' }}>{bi('print.buyer')}</th><td>
            {s.customer ? <>
              <b>{s.customer.name}</b>{s.customer.nameAr && <span dir="rtl"> · {s.customer.nameAr}</span>}
              {s.customer.vatNumber && <div>{biInline('vatNumber')}: {s.customer.vatNumber}</div>}
              {s.customer.crNumber && <div>{biInline('crNumber')}: {s.customer.crNumber}</div>}
              {s.customer.address && <div>{s.customer.address}</div>}{s.customer.phone && <div>{s.customer.phone}</div>}
            </> : biInline('walkIn')}
            {s.project && <div>{biInline('pos.project')}: {s.project}</div>}
          </td></tr>
        </tbody>
      </table>
      <table>
        <thead><tr><th>#</th><th>{bi('description')}</th><th className="num">{bi('quantity')}</th><th>{bi('unit')}</th><th className="num">{bi('price')}</th><th className="num">{bi('discount')}</th><th className="num">{bi('print.totalExVat')}</th><th className="num">{bi('vat')}</th><th className="num">{bi('total')}</th></tr></thead>
        <tbody>
          {s.lines.map((l: any, i: number) => (
            <tr key={l.id}><td>{i + 1}</td><td>{l.description}{l.nameAr && <div dir="rtl">{l.nameAr}</div>}{l.optionsText && <div className="small">{l.optionsText}</div>}{l.note && <div className="small">* {l.note}</div>}<div className="small">{l.sku}</div></td>
              <td className="num">{num(l.quantity)}</td><td>{l.unitCode}</td><td className="num">{money(l.unitPrice, '')}</td><td className="num">{money(l.discount, '')}</td>
              <td className="num">{money(l.netAmount, '')}</td><td className="num">{money(l.vatAmount, '')}<div className="small">{num(l.vatRate)}%</div></td><td className="num">{money(l.lineTotal, '')}</td></tr>
          ))}
        </tbody>
      </table>
      <div className="head" style={{ marginTop: 10 }}>
        <div>{s.qrCode && <QrImage text={s.qrCode} />}<div className="small" style={{ maxWidth: 260 }}>{translate('en', 'print.qrNote')}</div></div>
        <table style={{ width: 320 }}>
          <tbody>
            <tr><td>{biInline('print.totalExVat')}</td><td className="num">{money(s.subtotal, cur)}</td></tr>
            {Number(s.discountTotal) > 0 && <tr><td>{biInline('discount')}</td><td className="num">{money(s.discountTotal, cur)}</td></tr>}
            <tr><td>{biInline('print.totalVat')}</td><td className="num">{money(s.vatTotal, cur)}</td></tr>
            <tr><td><b>{biInline('print.totalInclVat')}</b></td><td className="num"><b>{money(s.total, cur)}</b></td></tr>
            {s.payments.map((p: any, i: number) => <tr key={i}><td>{translate('en', ('pos.' + p.method) as MessageKey)} / {translate('ar', ('pos.' + p.method) as MessageKey)}</td><td className="num">{money(p.amount, cur)}</td></tr>)}
          </tbody>
        </table>
      </div>
      {s.notes && <p>{s.notes}</p>}
      <p className="center">{c.invoiceFooter}{c.invoiceFooterAr && <><br /><span dir="rtl">{c.invoiceFooterAr}</span></>}</p>
    </div>
  );
}

/** Kitchen order ticket: items, sizes, add-ons and notes in large print, no prices. `data` is GET /sales/{id}. */
export function KitchenTicketDoc({ data, lang }: { data: any; lang: Lang }) {
  const s = data.sale;
  return (
    <div className="doc r80 kitchen">
      <div className="center">
        <div style={{ fontWeight: 800, fontSize: 16 }}>{biInline('cafe.kitchenTicket')}</div>
        <div style={{ fontWeight: 800, fontSize: 20 }}>{s.number}</div>
        {s.orderType && <div style={{ fontWeight: 800, fontSize: 16 }}>{biInline(s.orderType === 'takeaway' ? 'cafe.takeaway' : 'cafe.dineIn')}</div>}
        <div>{dateTime(s.issuedAt, lang)}</div>
      </div>
      <table style={{ marginTop: 6, fontSize: 15 }}>
        <tbody>
          {s.lines.map((l: any) => (
            <tr key={l.id}>
              <td style={{ width: 36, fontWeight: 800, verticalAlign: 'top' }}>{num(l.quantity)}×</td>
              <td><b>{l.description}</b>{l.nameAr && <div dir="rtl">{l.nameAr}</div>}{l.optionsText && <div>{l.optionsText}</div>}{l.note && <div style={{ fontWeight: 700 }}>* {l.note}</div>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {s.notes && <div style={{ marginTop: 6, fontWeight: 700, fontSize: 14 }}>{s.notes}</div>}
      {s.cashier && <div className="center small" style={{ marginTop: 4 }}>{s.cashier}</div>}
    </div>
  );
}

/** Quotation / proforma / delivery note. `data` is GET /documents/{id}. */
export function SalesDocDoc({ data, lang }: { data: any; lang: Lang }) {
  const d = data.document, c = data.company, cur = c.currency ?? 'SAR';
  const title = ('doc.' + d.docType) as MessageKey;
  const delivery = d.docType === 'delivery_note';
  return (
    <div className="doc a4">
      <CompanyHead c={c} title={title} number={d.number} when={d.date} lang={lang} />
      <table style={{ marginBottom: 8 }}><tbody>
        <tr><th style={{ width: '20%' }}>{bi('customer')}</th><td>{d.customer ? <><b>{d.customer.name}</b>{d.customer.vatNumber && <div>{biInline('vatNumber')}: {d.customer.vatNumber}</div>}{d.customer.address && <div>{d.customer.address}</div>}{d.customer.phone && <div>{d.customer.phone}</div>}</> : biInline('walkIn')}
          {data.project && <div>{biInline('pos.project')}: {data.project}</div>}</td></tr>
        {d.validUntil && <tr><th>{bi('doc.validUntil')}</th><td>{date(d.validUntil, lang)}</td></tr>}
      </tbody></table>
      <table>
        <thead><tr><th>#</th><th>{bi('description')}</th><th className="num">{bi('quantity')}</th><th>{bi('unit')}</th>
          {!delivery && <><th className="num">{bi('price')}</th><th className="num">{bi('vat')}</th><th className="num">{bi('total')}</th></>}</tr></thead>
        <tbody>{d.lines.map((l: any, i: number) => (
          <tr key={l.id}><td>{i + 1}</td><td>{l.description}{data.lineNamesAr?.[l.productId] && <div dir="rtl">{data.lineNamesAr[l.productId]}</div>}</td><td className="num">{num(l.quantity)}</td><td>{l.unitCode}</td>
            {!delivery && <><td className="num">{money(l.unitPrice, '')}</td><td className="num">{money(l.vatAmount, '')}</td><td className="num">{money(l.lineTotal, '')}</td></>}</tr>
        ))}</tbody>
      </table>
      {!delivery && (
        <table style={{ width: 320, marginTop: 10, marginInlineStart: 'auto' }}><tbody>
          <tr><td>{biInline('print.totalExVat')}</td><td className="num">{money(d.subtotal, cur)}</td></tr>
          <tr><td>{biInline('print.totalVat')}</td><td className="num">{money(d.vatTotal, cur)}</td></tr>
          <tr><td><b>{biInline('print.totalInclVat')}</b></td><td className="num"><b>{money(d.total, cur)}</b></td></tr>
        </tbody></table>
      )}
      {d.notes && <p>{d.notes}</p>}
      {delivery && <div className="head" style={{ marginTop: 40 }}><div>____________________<br />{biInline('print.seller')}</div><div>____________________<br />{biInline('print.buyer')}</div></div>}
    </div>
  );
}

/** Party statement (customer or supplier). */
export function StatementDoc({ data, lang, t }: { data: any; lang: Lang; t: (k: MessageKey) => string }) {
  const c = data.company, p = data.party, cur = c.currency ?? 'SAR';
  return (
    <div className="doc a4">
      <div className="head"><div><h1>{c.name}</h1>{c.nameAr && <div dir="rtl">{c.nameAr}</div>}{c.vatNumber && <div>{t('vatNumber')}: {c.vatNumber}</div>}</div>
        <div style={{ textAlign: 'end' }}><h1>{t('cust.statement')}</h1><div>{date(data.from, lang)} – {date(data.to, lang)}</div></div></div>
      <p><b>{p.name}</b> ({p.code}){p.phone && ' · ' + p.phone}{p.vatNumber && ' · ' + t('vatNumber') + ' ' + p.vatNumber}</p>
      <table>
        <thead><tr><th>{t('date')}</th><th>{t('number')}</th><th>{t('description')}</th><th className="num">{t('debit')}</th><th className="num">{t('credit')}</th><th className="num">{t('balance')}</th></tr></thead>
        <tbody>
          <tr><td colSpan={5}>{t('cust.opening')}</td><td className="num">{money(data.opening, '')}</td></tr>
          {data.rows.map((r: any, i: number) => <tr key={i}><td>{date(r.date, lang)}</td><td>{r.number}</td><td>{r.description}</td><td className="num">{Number(r.debit) ? money(r.debit, '') : ''}</td><td className="num">{Number(r.credit) ? money(r.credit, '') : ''}</td><td className="num">{money(r.balance, '')}</td></tr>)}
          <tr><td colSpan={5}><b>{t('cust.closing')}</b></td><td className="num"><b>{money(data.closing, cur)}</b></td></tr>
        </tbody>
      </table>
    </div>
  );
}

export function PaymentReceiptDoc({ data, lang }: { data: any; lang: Lang }) {
  const p = data.payment, c = data.company, cur = c.currency ?? 'SAR';
  return (
    <div className="doc a4">
      <CompanyHead c={c} title="pay.receipt" number={p.number} when={p.date} lang={lang} />
      <table><tbody>
        <tr><th style={{ width: '25%' }}>{bi(p.partyType === 'customer' ? 'customer' : 'supplier')}</th><td>{data.party?.name}</td></tr>
        <tr><th>{bi('amount')}</th><td><b>{money(p.amount, cur)}</b></td></tr>
        <tr><th>{bi('account')}</th><td>{data.account}</td></tr>
        {p.reference && <tr><th>{bi('reference')}</th><td>{p.reference}</td></tr>}
        {p.notes && <tr><th>{bi('notes')}</th><td>{p.notes}</td></tr>}
      </tbody></table>
      <div className="head" style={{ marginTop: 50 }}><div>____________________<br />{biInline('print.seller')}</div><div>____________________<br />{biInline('print.buyer')}</div></div>
    </div>
  );
}

/** Generic printable report table (GET /reports/{name}). */
export function ReportDoc({ report, company }: { report: any; company: string }) {
  return (
    <div className="doc a4">
      <div className="head"><div><h1>{report.title}</h1><div>{report.subtitle}</div></div><div>{company}</div></div>
      <ReportTable report={report} />
    </div>
  );
}

export function ReportTable({ report }: { report: any }) {
  const fmt = (v: any, type: string) => v == null ? '' : type === 'money' ? money(v, '') : type === 'number' ? num(v) : type === 'date' ? date(String(v)) : String(v);
  const right = (type: string) => type === 'money' || type === 'number';
  return (
    <table className="tbl">
      <thead><tr>{report.columns.map((c: any) => <th key={c.key} className={right(c.type) ? 'num' : ''}>{c.label}</th>)}</tr></thead>
      <tbody>
        {report.rows.length === 0 && <tr><td colSpan={report.columns.length} className="empty">—</td></tr>}
        {report.rows.map((r: any, i: number) => <tr key={i}>{report.columns.map((c: any) => <td key={c.key} className={right(c.type) ? 'num' : ''}>{fmt(r[c.key], c.type)}</td>)}</tr>)}
      </tbody>
      {report.totals && <tfoot><tr>{report.columns.map((c: any, i: number) => <td key={c.key} className={right(c.type) ? 'num' : ''}>{report.totals[c.key] != null ? fmt(report.totals[c.key], c.type) : i === 0 ? 'Σ' : ''}</td>)}</tr></tfoot>}
    </table>
  );
}
