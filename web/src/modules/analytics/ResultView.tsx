import { useState } from 'react';
import { Area, AreaChart, Bar, BarChart, CartesianGrid, Cell as PieCell, Legend, Line, LineChart, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { BarChart3, Table2 } from 'lucide-react';
import { Alert, EmptyState, ProgressBar, cx } from '../../design-system';
import type { QueryResult, ReportVisual } from '../../types/analytics';
import { fmtCompactMoney, fmtNumber } from '../../utils/format';
import { SERIES, chartColumns, formatCell, toNumber } from './spec';

/**
 * Categorical slots in fixed order (validated: adjacent CVD ΔE ≥ 11.8, normal-vision ΔE ≥ 20.5 on white). Slots 2–5 sit below 3:1 contrast,
 * so every chart offers the table view and names series in a legend. A series never takes a colour by rank: slot = column order.
 */
const MAX_SLICES = 8;
const axis = { fontSize: 12, fill: '#64748B' };

export function ResultTable({ result, dense }: { result: QueryResult; dense?: boolean }) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">Kết quả truy vấn</caption>
        <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted">
          <tr>{result.columns.map(c => <th key={c.key} scope="col" className={cx('whitespace-nowrap px-3', dense ? 'py-2' : 'py-2.5', typeof result.rows[0]?.[result.columns.indexOf(c)] === 'number' && 'text-right')}>{c.label}</th>)}</tr>
        </thead>
        <tbody className="divide-y divide-line">
          {result.rows.map((r, i) => (
            <tr key={i}>{r.map((v, j) => <td key={j} className={cx('px-3', dense ? 'py-1.5' : 'py-2', typeof v === 'number' && 'text-right tabular-nums')}>{formatCell(v, result.columns[j])}</td>)}</tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Draws a query result as the chosen visual. Charts always have a table view (labels may be below 3:1 contrast otherwise). */
/** onPick: a click on a bar / slice / point reports the row index (the caller offers keyboard-accessible alternatives). */
export function ResultView({ result, visual, height = 288, compact, onPick, picked }: {
  result: QueryResult; visual: ReportVisual | null | undefined; height?: number; compact?: boolean; onPick?: (row: number) => void; picked?: number | null;
}) {
  const type = visual?.type ?? 'TABLE';
  const [asTable, setAsTable] = useState(false);
  if (result.rows.length === 0) return <EmptyState title="Không có dữ liệu" description="Không có dòng nào khớp điều kiện trong phạm vi quyền của bạn." />;

  const truncated = result.truncated && <Alert tone="warning" className="mb-2">Chỉ hiển thị {fmtNumber(result.limit)} dòng đầu – hãy lọc hoặc nhóm dữ liệu để xem đầy đủ.</Alert>;
  if (type === 'TABLE') return <>{truncated}<ResultTable result={result} dense={compact} /></>;

  const { label, values } = chartColumns(result, visual);
  if (type === 'KPI' || type === 'PROGRESS') {
    const col = values[0] ?? 0;
    const value = toNumber(result.rows[0]?.[col] ?? null);
    const c = result.columns[col];
    const target = visual?.target ?? null;
    const money = c?.dataType === 'MONEY';
    return (
      <div className="flex h-full flex-col justify-center">
        <p className="text-3xl font-semibold tabular-nums text-ink" title={fmtNumber(value)}>{money ? fmtCompactMoney(value) : fmtNumber(value)}</p>
        <p className="mt-1 text-sm text-ink-muted">{c?.label}</p>
        {type === 'PROGRESS' && target != null && target > 0 && (
          <div className="mt-3">
            <ProgressBar value={Math.min(100, (value / target) * 100)} tone={value >= target ? 'success' : 'primary'} />
            <p className="mt-1 text-xs text-ink-muted">{fmtNumber(Math.round((value / target) * 1000) / 10)}% mục tiêu {money ? fmtCompactMoney(target) : fmtNumber(target)}</p>
          </div>
        )}
      </div>
    );
  }

  if (label == null || values.length === 0)
    return <>{truncated}<Alert tone="info" className="mb-2">Biểu đồ cần một cột nhãn và ít nhất một cột số – đang hiển thị dạng bảng.</Alert><ResultTable result={result} dense={compact} /></>;

  const series = values.slice(0, SERIES.length).map((i, k) => ({ key: `v${i}`, name: result.columns[i].label, color: SERIES[k] }));
  const data = result.rows.map((r, rowIndex) => {
    const o: Record<string, string | number> = { name: formatCell(r[label], result.columns[label]), _i: rowIndex };
    for (const i of values) o[`v${i}`] = toNumber(r[i]);
    return o;
  });
  const summary = `${result.columns[values[0]].label} theo ${result.columns[label].label}: ` + data.slice(0, 12).map(d => `${d.name} ${fmtNumber(d[series[0].key] as number)}`).join(', ');
  const tooltip = <Tooltip formatter={(v: number) => fmtNumber(v)} cursor={{ fill: '#F1F5F9' }} contentStyle={{ borderRadius: 8, borderColor: '#E2E8F0', fontSize: 13 }} />;
  const legend = series.length > 1 ? <Legend wrapperStyle={{ fontSize: 12, color: '#334155' }} iconType="circle" iconSize={8} /> : null;
  const tick = (v: number) => (Math.abs(v) >= 1e6 ? fmtCompactMoney(v).replace(/\s?₫$/, '') : fmtNumber(v));

  let chart: JSX.Element;
  if (type === 'PIE' || type === 'DONUT') {
    const s = series[0];
    const sorted = [...data].sort((a, b) => (b[s.key] as number) - (a[s.key] as number));
    const slices = sorted.length > MAX_SLICES
      ? [...sorted.slice(0, MAX_SLICES - 1), { name: 'Khác', [s.key]: sorted.slice(MAX_SLICES - 1).reduce((t, d) => t + (d[s.key] as number), 0) }]
      : sorted;
    chart = (
      <PieChart>
        <Pie data={slices} dataKey={s.key} nameKey="name" innerRadius={type === 'DONUT' ? '55%' : 0} outerRadius="85%" stroke="#fff" strokeWidth={2} isAnimationActive={false}
          onClick={onPick ? (d: { payload?: { _i?: number } }) => { if (d?.payload?._i != null) onPick(d.payload._i); } : undefined} cursor={onPick ? 'pointer' : undefined}>
          {slices.map((d, i) => <PieCell key={String(d.name)} fill={SERIES[i]} fillOpacity={picked != null && (d as { _i?: number })._i !== picked ? 0.35 : 1} />)}
        </Pie>
        {tooltip}
        <Legend wrapperStyle={{ fontSize: 12, color: '#334155' }} iconType="circle" iconSize={8} />
      </PieChart>
    );
  } else if (type === 'LINE' || type === 'AREA') {
    const C = type === 'LINE' ? LineChart : AreaChart;
    chart = (
      <C data={data} margin={{ top: 8, right: 12, left: 4, bottom: 0 }} style={onPick ? { cursor: 'pointer' } : undefined}
        onClick={onPick ? (st: { activeTooltipIndex?: number } | null) => { if (st?.activeTooltipIndex != null) onPick(st.activeTooltipIndex); } : undefined}>
        <CartesianGrid stroke="#E2E8F0" vertical={false} />
        <XAxis dataKey="name" tick={axis} axisLine={false} tickLine={false} minTickGap={12} />
        <YAxis tick={axis} axisLine={false} tickLine={false} tickFormatter={tick} width={64} />
        {tooltip}{legend}
        {series.map(s => type === 'LINE'
          ? <Line key={s.key} type="monotone" dataKey={s.key} name={s.name} stroke={s.color} strokeWidth={2} dot={false} activeDot={{ r: 4, stroke: '#fff', strokeWidth: 2 }} isAnimationActive={false} />
          : <Area key={s.key} type="monotone" dataKey={s.key} name={s.name} stroke={s.color} strokeWidth={2} fill={s.color} fillOpacity={0.12} activeDot={{ r: 4, stroke: '#fff', strokeWidth: 2 }} isAnimationActive={false} />)}
      </C>
    );
  } else {
    chart = (
      <BarChart data={data} margin={{ top: 8, right: 12, left: 4, bottom: 0 }} barGap={2}>
        <CartesianGrid stroke="#E2E8F0" vertical={false} />
        <XAxis dataKey="name" tick={axis} axisLine={false} tickLine={false} minTickGap={8} />
        <YAxis tick={axis} axisLine={false} tickLine={false} tickFormatter={tick} width={64} />
        {tooltip}{legend}
        {series.map(s => (
          <Bar key={s.key} dataKey={s.key} name={s.name} fill={s.color} radius={[4, 4, 0, 0]} maxBarSize={40} isAnimationActive={false} cursor={onPick ? 'pointer' : undefined}
            onClick={onPick ? (d: { payload?: { _i?: number } }) => { if (d?.payload?._i != null) onPick(d.payload._i); } : undefined}>
            {picked != null && data.map((_, i) => <PieCell key={i} fill={s.color} fillOpacity={i === picked ? 1 : 0.35} />)}
          </Bar>
        ))}
      </BarChart>
    );
  }

  return (
    <div>
      {truncated}
      <div className="mb-1 flex justify-end">
        <button type="button" onClick={() => setAsTable(v => !v)} aria-pressed={asTable}
          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-ink-muted hover:bg-slate-100 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
          {asTable ? <><BarChart3 className="h-3.5 w-3.5" aria-hidden />Xem biểu đồ</> : <><Table2 className="h-3.5 w-3.5" aria-hidden />Xem dạng bảng</>}
        </button>
      </div>
      {asTable ? <ResultTable result={result} dense={compact} /> : (
        <div style={{ height }} role="img" aria-label={summary}>
          <ResponsiveContainer width="100%" height="100%">{chart}</ResponsiveContainer>
        </div>
      )}
    </div>
  );
}
