import { createContext, useCallback, useContext, useEffect, useState, type ReactNode, type InputHTMLAttributes, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react';
import { createPortal } from 'react-dom';
import { X, ChevronLeft, ChevronRight, AlertTriangle, CheckCircle2, Info } from 'lucide-react';
import { useI18n } from '../i18n';
import type { Page } from '../lib/api';

export function Modal({ title, onClose, children, footer, size }: { title: ReactNode; onClose: () => void; children: ReactNode; footer?: ReactNode; size?: 'wide' | 'mid' }) {
  const { t } = useI18n();
  useEffect(() => {
    const h = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  }, [onClose]);
  return createPortal(
    <div className="modal-back" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className={'modal ' + (size ?? '')} role="dialog" aria-modal="true" aria-label={typeof title === 'string' ? title : undefined}>
        <div className="modal-head"><h2 style={{ margin: 0 }}>{title}</h2><button className="icon-btn" onClick={onClose} aria-label={t('close')}><X size={18} /></button></div>
        <div className="modal-body">{children}</div>
        {footer && <div className="modal-foot">{footer}</div>}
      </div>
    </div>,
    document.body,
  );
}

export function Field({ label, children, hint }: { label: ReactNode; children: ReactNode; hint?: ReactNode }) {
  return <label className="field"><span>{label}</span>{children}{hint && <small className="muted">{hint}</small>}</label>;
}
export const Input = (p: InputHTMLAttributes<HTMLInputElement>) => <input {...p} className={'input ' + (p.className ?? '')} />;
export const Select = (p: SelectHTMLAttributes<HTMLSelectElement>) => <select {...p} className={'input ' + (p.className ?? '')} />;
export const TextArea = (p: TextareaHTMLAttributes<HTMLTextAreaElement>) => <textarea {...p} className={'input ' + (p.className ?? '')} />;
export function Check({ label, checked, onChange, disabled }: { label: ReactNode; checked: boolean; onChange: (v: boolean) => void; disabled?: boolean }) {
  return <label className="check"><input type="checkbox" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />{label}</label>;
}

export function Alert({ kind = 'info', children }: { kind?: 'info' | 'err' | 'warn' | 'ok'; children: ReactNode }) {
  const Icon = kind === 'ok' ? CheckCircle2 : kind === 'info' ? Info : AlertTriangle;
  return <div className={'alert ' + kind} role={kind === 'err' ? 'alert' : undefined}><Icon size={16} style={{ flex: 'none', marginTop: 2 }} /><div>{children}</div></div>;
}

export function Tabs<T extends string>({ value, onChange, items }: { value: T; onChange: (v: T) => void; items: { id: T; label: ReactNode }[] }) {
  return <div className="tabs" role="tablist">{items.map((i) => <button key={i.id} role="tab" aria-selected={value === i.id} className={value === i.id ? 'on' : ''} onClick={() => onChange(i.id)}>{i.label}</button>)}</div>;
}

export interface Column<T> { key: string; label: ReactNode; render?: (row: T) => ReactNode; num?: boolean; width?: number | string }
export function Table<T>({ columns, rows, onRow, empty, foot }: { columns: Column<T>[]; rows: T[] | null | undefined; onRow?: (r: T) => void; empty?: ReactNode; foot?: ReactNode }) {
  const { t } = useI18n();
  if (!rows) return <div className="empty">{t('loading')}</div>;
  return (
    <div className="table-wrap">
      <table className="tbl">
        <thead><tr>{columns.map((c) => <th key={c.key} className={c.num ? 'num' : ''} style={{ width: c.width }}>{c.label}</th>)}</tr></thead>
        <tbody>
          {rows.length === 0 && <tr><td colSpan={columns.length} className="empty">{empty ?? t('noData')}</td></tr>}
          {rows.map((r, i) => (
            <tr key={(r as any).id ?? i} className={onRow ? 'click' : ''} onClick={onRow ? () => onRow(r) : undefined}>
              {columns.map((c) => <td key={c.key} className={c.num ? 'num' : ''}>{c.render ? c.render(r) : String((r as any)[c.key] ?? '')}</td>)}
            </tr>
          ))}
        </tbody>
        {foot && <tfoot>{foot}</tfoot>}
      </table>
    </div>
  );
}

export function Pager({ page, onPage }: { page: Page<unknown> | null; onPage: (n: number) => void }) {
  const { t, dir } = useI18n();
  if (!page || page.total <= page.pageSize) return page ? <div className="pager muted small">{page.total}</div> : null;
  const pages = Math.ceil(page.total / page.pageSize);
  const Prev = dir === 'rtl' ? ChevronRight : ChevronLeft;
  const Next = dir === 'rtl' ? ChevronLeft : ChevronRight;
  return (
    <div className="pager">
      <span className="muted small">{t('page')} {page.pageNo} {t('of')} {pages} · {page.total}</span>
      <button className="btn sm" disabled={page.pageNo <= 1} onClick={() => onPage(page.pageNo - 1)} aria-label={t('previous')}><Prev size={16} /></button>
      <button className="btn sm" disabled={page.pageNo >= pages} onClick={() => onPage(page.pageNo + 1)} aria-label={t('next')}><Next size={16} /></button>
    </div>
  );
}

export function Empty({ children }: { children?: ReactNode }) {
  const { t } = useI18n();
  return <div className="empty">{children ?? t('noData')}</div>;
}

// ---------------------------------------------------------------- toasts
interface Toast { id: number; text: string; err?: boolean }
const ToastCtx = createContext<(text: string, err?: boolean) => void>(() => {});
export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<Toast[]>([]);
  const push = useCallback((text: string, err?: boolean) => {
    const id = Date.now() + Math.random();
    setItems((x) => [...x, { id, text, err }]);
    setTimeout(() => setItems((x) => x.filter((i) => i.id !== id)), err ? 7000 : 3500);
  }, []);
  return (
    <ToastCtx.Provider value={push}>
      {children}
      <div className="toasts" aria-live="polite">{items.map((i) => <div key={i.id} className={'toast ' + (i.err ? 'err' : '')}>{i.text}</div>)}</div>
    </ToastCtx.Provider>
  );
}
export const useToast = () => useContext(ToastCtx);

// ---------------------------------------------------------------- printing
type PaperSize = 'a4' | '80' | '58' | 'label';
const PrintCtx = createContext<(node: ReactNode, paper?: PaperSize) => void>(() => {});
/** Renders a document into #print-root and opens the browser print dialog (which also offers "Save as PDF"). */
export function PrintProvider({ children }: { children: ReactNode }) {
  const [node, setNode] = useState<ReactNode>(null);
  const [paper, setPaper] = useState<PaperSize>('a4');
  const root = document.getElementById('print-root');
  useEffect(() => {
    if (!node) return;
    const style = document.createElement('style');
    style.textContent = paper === 'a4' ? '@page { size: A4; margin: 8mm; }'
      : paper === 'label' ? '@page { size: A4; margin: 6mm; }'
      : `@page { size: ${paper}mm auto; margin: 0; }`;
    document.head.appendChild(style);
    document.body.classList.add('printing-doc');
    const done = () => { document.body.classList.remove('printing-doc'); style.remove(); setNode(null); };
    window.addEventListener('afterprint', done, { once: true });
    // Give QR/barcode canvases and images a moment to render before printing.
    const h = setTimeout(() => window.print(), 350);
    return () => { clearTimeout(h); window.removeEventListener('afterprint', done); };
  }, [node, paper]);
  const print = useCallback((n: ReactNode, p: PaperSize = 'a4') => { setPaper(p); setNode(n); }, []);
  return <PrintCtx.Provider value={print}>{children}{node && root ? createPortal(node, root) : null}</PrintCtx.Provider>;
}
export const usePrint = () => useContext(PrintCtx);

export function Confirm({ text, onYes, onClose, danger }: { text: ReactNode; onYes: () => void; onClose: () => void; danger?: boolean }) {
  const { t } = useI18n();
  return (
    <Modal title={t('confirm')} onClose={onClose} footer={<><button className="btn" onClick={onClose}>{t('cancel')}</button><button className={'btn ' + (danger ? 'danger' : 'primary')} onClick={() => { onYes(); onClose(); }}>{t('confirm')}</button></>}>
      {text}
    </Modal>
  );
}
