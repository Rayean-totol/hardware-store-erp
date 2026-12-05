import { useEffect, useRef, useState } from 'react';
import { X } from 'lucide-react';
import { api, type Page } from '../lib/api';
import { useDebounced } from '../lib/hooks';
import { useI18n, localName } from '../i18n';
import { money, num } from '../lib/format';

interface Opt { id: number; title: string; sub?: string; raw: any }

/** Generic type-ahead picker backed by an API search. */
export function SearchPicker({ value, onChange, fetcher, placeholder, autoFocus }: {
  value: Opt | null; onChange: (o: Opt | null) => void; fetcher: (q: string) => Promise<Opt[]>; placeholder?: string; autoFocus?: boolean;
}) {
  const { t } = useI18n();
  const [q, setQ] = useState('');
  const [opts, setOpts] = useState<Opt[]>([]);
  const [open, setOpen] = useState(false);
  const [hi, setHi] = useState(0);
  const dq = useDebounced(q, 200);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    let live = true;
    fetcher(dq.trim()).then((o) => { if (live) { setOpts(o); setHi(0); } }).catch(() => live && setOpts([]));
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [dq, open]);
  useEffect(() => {
    const h = (e: MouseEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);
  if (value) {
    return (
      <div className="input row" style={{ justifyContent: 'space-between', flexWrap: 'nowrap' }}>
        <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{value.title} {value.sub && <span className="muted small">{value.sub}</span>}</span>
        <button type="button" className="btn ghost sm" onClick={() => onChange(null)} aria-label={t('pos.clear')}><X size={14} /></button>
      </div>
    );
  }
  const pick = (o: Opt) => { onChange(o); setQ(''); setOpen(false); };
  return (
    <div ref={ref} style={{ position: 'relative' }}>
      <input className="input" value={q} placeholder={placeholder ?? t('search')} autoFocus={autoFocus}
        onChange={(e) => { setQ(e.target.value); setOpen(true); }} onFocus={() => setOpen(true)}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown') { e.preventDefault(); setHi(Math.min(hi + 1, opts.length - 1)); }
          else if (e.key === 'ArrowUp') { e.preventDefault(); setHi(Math.max(hi - 1, 0)); }
          else if (e.key === 'Enter' && opts[hi]) { e.preventDefault(); pick(opts[hi]); }
          else if (e.key === 'Escape') setOpen(false);
        }} />
      {open && opts.length > 0 && (
        <div className="dropdown" style={{ top: 40, insetInlineStart: 0, width: '100%' }}>
          {opts.map((o, i) => (
            <button type="button" key={o.id} className="item" style={i === hi ? { background: 'var(--surface-2)' } : undefined} onMouseDown={(e) => { e.preventDefault(); pick(o); }}>
              {o.title} {o.sub && <span className="muted small">· {o.sub}</span>}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

export function CustomerPicker({ value, onChange, autoFocus }: { value: any | null; onChange: (c: any | null) => void; autoFocus?: boolean }) {
  const { t } = useI18n();
  return (
    <SearchPicker autoFocus={autoFocus} placeholder={t('customer')}
      value={value ? { id: value.id, title: value.name, sub: value.phone ?? value.code, raw: value } : null}
      onChange={(o) => onChange(o?.raw ?? null)}
      fetcher={async (q) => (await api.get<Page<any>>('/customers?size=15&q=' + encodeURIComponent(q))).items.filter((c) => c.active)
        .map((c) => ({ id: c.id, title: c.name, sub: [c.phone, c.code, c.balance ? money(c.balance) : ''].filter(Boolean).join(' · '), raw: c }))} />
  );
}

export function SupplierPicker({ value, onChange }: { value: any | null; onChange: (c: any | null) => void }) {
  const { t } = useI18n();
  return (
    <SearchPicker placeholder={t('supplier')}
      value={value ? { id: value.id, title: value.name, sub: value.code, raw: value } : null}
      onChange={(o) => onChange(o?.raw ?? null)}
      fetcher={async (q) => (await api.get<Page<any>>('/suppliers?size=15&q=' + encodeURIComponent(q))).items.filter((c) => c.active)
        .map((c) => ({ id: c.id, title: c.name, sub: [c.phone, c.code].filter(Boolean).join(' · '), raw: c }))} />
  );
}

/** Product search (names in every language, Banglish, SKU, barcode). Returns the /products list item. */
export function ProductPicker({ onPick, placeholder, autoFocus }: { onPick: (p: any) => void; placeholder?: string; autoFocus?: boolean }) {
  const { t, lang } = useI18n();
  return (
    <SearchPicker autoFocus={autoFocus} placeholder={placeholder ?? t('pos.searchPlaceholder')} value={null}
      onChange={(o) => o && onPick(o.raw)}
      fetcher={async (q) => (await api.get<Page<any>>('/products?active=true&size=20&q=' + encodeURIComponent(q))).items
        .map((p) => ({ id: p.id, title: localName(lang, p), sub: [p.sku, p.size, money(p.sellingPrice, ''), num(p.stock) + ' ' + p.unit].filter(Boolean).join(' · '), raw: p }))} />
  );
}
