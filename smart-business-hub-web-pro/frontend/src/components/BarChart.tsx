import { useMemo, useRef, useState } from 'react';
import { useI18n } from '../i18n';
import { money } from '../lib/format';

export interface Point { label: string; full: string; value: number }

/** Single-series column chart: thin bars, rounded data-end, recessive axes, hover tooltip and a table view. */
export function BarChart({ data, title, currency = 'SAR' }: { data: Point[]; title: string; currency?: string }) {
  const { t, dir } = useI18n();
  const [hover, setHover] = useState<number | null>(null);
  const [table, setTable] = useState(false);
  const wrap = useRef<HTMLDivElement>(null);
  const W = 640, H = 220, padL = 52, padR = 8, padT = 10, padB = 24;
  const pts = dir === 'rtl' ? [...data].reverse() : data;
  const { max, min, ticks } = useMemo(() => {
    const vals = data.map((d) => d.value);
    let mx = Math.max(0, ...vals), mn = Math.min(0, ...vals);
    if (mx === mn) mx = mn + 1;
    const raw = (mx - mn) / 4, mag = 10 ** Math.floor(Math.log10(raw)), step = [1, 2, 2.5, 5, 10].map((m) => m * mag).find((s) => s >= raw) ?? raw;
    mx = Math.ceil(mx / step) * step; mn = Math.floor(mn / step) * step;
    const tk: number[] = []; for (let v = mn; v <= mx + step / 2; v += step) tk.push(v);
    return { max: mx, min: mn, ticks: tk };
  }, [data]);
  const y = (v: number) => padT + ((max - v) / (max - min)) * (H - padT - padB);
  const slot = (W - padL - padR) / Math.max(pts.length, 1);
  const bw = Math.max(2, Math.min(18, slot * 0.6));
  const r = Math.min(4, bw / 2);
  const zero = y(0);
  const short = (v: number) => (Math.abs(v) >= 1000 ? (v / 1000).toLocaleString('en-US', { maximumFractionDigits: 1 }) + 'k' : v.toLocaleString('en-US'));
  const every = Math.ceil(pts.length / 8);
  const hp = hover != null ? pts[hover] : null;

  return (
    <div className="card chart">
      <div className="spread" style={{ marginBottom: 8 }}>
        <h3 style={{ margin: 0 }}>{title}</h3>
        <button className="btn sm ghost" onClick={() => setTable(!table)}>{table ? t('dash.chartView') : t('dash.tableView')}</button>
      </div>
      {table ? (
        <div className="table-wrap" style={{ maxHeight: 240, overflowY: 'auto' }}>
          <table className="tbl"><thead><tr><th>{t('date')}</th><th className="num">{t('amount')}</th></tr></thead>
            <tbody>{data.map((d) => <tr key={d.full}><td>{d.full}</td><td className="num">{money(d.value, currency)}</td></tr>)}</tbody></table>
        </div>
      ) : (
        <div ref={wrap} style={{ position: 'relative' }} onMouseLeave={() => setHover(null)}>
          <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={title}>
            <g className="axis">
              {ticks.map((v) => (
                <g key={v}><line className="gridline" x1={padL} x2={W - padR} y1={y(v)} y2={y(v)} />
                  <text x={padL - 6} y={y(v) + 3} textAnchor="end">{short(v)}</text></g>
              ))}
              {pts.map((p, i) => (i % every === 0 ? <text key={i} x={padL + slot * i + slot / 2} y={H - 6} textAnchor="middle">{p.label}</text> : null))}
            </g>
            {pts.map((p, i) => {
              const x = padL + slot * i + (slot - bw) / 2;
              const top = Math.min(y(p.value), zero), h = Math.abs(y(p.value) - zero);
              if (h < 0.5) return null;
              const up = p.value >= 0;
              // Rounded on the data end only; square on the baseline.
              const d = up
                ? `M${x},${zero} V${top + r} Q${x},${top} ${x + r},${top} H${x + bw - r} Q${x + bw},${top} ${x + bw},${top + r} V${zero} Z`
                : `M${x},${zero} V${top + h - r} Q${x},${top + h} ${x + r},${top + h} H${x + bw - r} Q${x + bw},${top + h} ${x + bw},${top + h - r} V${zero} Z`;
              return <path key={i} d={d} className={'bar ' + (hover === i ? 'hover' : '')} />;
            })}
            {pts.map((_, i) => (
              <rect key={i} x={padL + slot * i} y={padT} width={slot} height={H - padT - padB} fill="transparent" onMouseEnter={() => setHover(i)} onTouchStart={() => setHover(i)} />
            ))}
          </svg>
          {hp && hover != null && (
            <div className="chart-tip" style={{ left: `${((padL + slot * hover + slot / 2) / W) * 100}%`, top: 0, transform: 'translateX(-50%)' }}>
              <div className="muted">{hp.full}</div><strong>{money(hp.value, currency)}</strong>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
