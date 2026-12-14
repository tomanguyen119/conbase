import { Lock } from 'lucide-react';
import { Alert, Card, CardBody, CardHeader, EmptyState, Field, Input, cx } from '../../design-system';
import { ResultView } from '../analytics/ResultView';
import { SemanticTable } from './components';
import { formatDimension, formatMeasure, paramOpLabel, toChartResult, unitLabel } from './format';
import type { MatrixResult, ModelDimension, ParamValue, ReportParameter, SectionRun } from '../../types/studio';

function Kpis({ s }: { s: SectionRun }) {
  const r = s.result!;
  const row = r.rows[0] ?? [];
  return (
    <dl className="grid grid-cols-[repeat(auto-fill,minmax(12rem,1fr))] gap-3" data-testid={`kpi-${s.id}`}>
      {r.columns.map((c, i) => c.kind === 'MEASURE' && (
        <div key={c.key} className="min-w-0 rounded-lg border border-line p-3">
          <dt className="text-xs text-ink-muted">{c.label}</dt>
          <dd className={cx('mt-1 break-words text-xl font-semibold tabular-nums sm:text-2xl', row[i] == null ? 'text-ink-muted' : 'text-ink')}>{formatMeasure(row[i] ?? null, c.unit, c.decimals)}</dd>
          <dd className="text-xs text-ink-muted">{unitLabel[c.unit ?? ''] ?? ''}</dd>
        </div>
      ))}
    </dl>
  );
}

/** Pivot table: totals per row, per column and overall all come from the server (ratios of totals), never by adding cells here. */
export function MatrixTable({ m, testId }: { m: MatrixResult; testId?: string }) {
  const many = m.measures.length > 1;
  const keyText = (k: MatrixResult['columnKeys'][number]) => k.label ?? formatDimension(k.key, m.column);
  const cell = (vals: (string | number | boolean | null)[] | null | undefined, j: number, key: string) => {
    const c = m.measures[j]!;
    const v = vals?.[j] ?? null;
    return <td key={key} className={cx('px-3 py-2 text-right tabular-nums', v == null && 'text-ink-muted')}>{vals ? formatMeasure(v, c.unit, c.decimals) : ''}</td>;
  };
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid={testId}>
        <caption className="sr-only">Ma trận theo {m.column.label}</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted">
          <tr>
            {m.rowColumns.map(c => <th key={c.key} scope="col" rowSpan={many ? 2 : 1} className="whitespace-nowrap px-3 py-2 text-left align-bottom">{c.label}</th>)}
            {m.columnKeys.map((k, i) => <th key={i} scope="colgroup" colSpan={m.measures.length} className="whitespace-nowrap px-3 py-2 text-right">{keyText(k)}</th>)}
            <th scope="colgroup" colSpan={m.measures.length} className="whitespace-nowrap px-3 py-2 text-right">Tổng</th>
          </tr>
          {many && (
            <tr>{[...m.columnKeys, null].flatMap((_, i) => m.measures.map(c => <th key={`${i}-${c.key}`} scope="col" className="whitespace-nowrap px-3 py-1 text-right font-normal normal-case">{c.label}</th>))}</tr>
          )}
        </thead>
        <tbody className="divide-y divide-line">
          {m.rows.map((r, i) => (
            <tr key={i}>
              {r.headers.map((h, j) => <th key={j} scope="row" className={cx('px-3 py-2 text-left font-normal', h == null && 'text-ink-muted')}>{formatDimension(h, m.rowColumns[j]!)}</th>)}
              {r.cells.flatMap((vals, k) => m.measures.map((_, j) => cell(vals, j, `${k}-${j}`)))}
              {m.measures.map((_, j) => cell(r.total, j, `t-${j}`))}
            </tr>
          ))}
        </tbody>
        {m.rowColumns.length > 0 && (
          <tfoot className="border-t-2 border-line bg-slate-50 font-semibold">
            <tr>
              <th scope="row" colSpan={m.rowColumns.length} className="px-3 py-2 text-left">Tổng cộng</th>
              {m.columnTotals.flatMap((vals, k) => m.measures.map((_, j) => cell(vals, j, `${k}-${j}`)))}
              {m.measures.map((_, j) => cell(m.grandTotal, j, `g-${j}`))}
            </tr>
          </tfoot>
        )}
      </table>
    </div>
  );
}

function Body({ s }: { s: SectionRun }) {
  if (s.type === 'TEXT') return <p className="whitespace-pre-wrap text-sm text-ink">{s.text}</p>;
  if (s.denied) return <Alert tone="warning"><span className="inline-flex items-center gap-2"><Lock className="h-4 w-4" aria-hidden />Không có quyền: {s.error}</span></Alert>;
  if (s.error) return <Alert tone="danger">{s.error}</Alert>;
  const warnings = s.result?.warnings ?? s.matrix?.warnings ?? [];
  return (
    <div className="space-y-2">
      {warnings.map(w => <p key={w} className="rounded-md bg-amber-50 px-3 py-2 text-xs text-amber-900">{w}</p>)}
      {s.type === 'KPI' && s.result && <Kpis s={s} />}
      {s.type === 'TABLE' && s.result && (s.result.rows.length === 0
        ? <EmptyState title="Không có dữ liệu" description="Không có dòng nào khớp điều kiện trong phạm vi quyền của bạn." />
        : <SemanticTable r={s.result} testId={`table-${s.id}`} caption={s.title ?? 'Bảng'} />)}
      {s.type === 'MATRIX' && s.matrix && <MatrixTable m={s.matrix} testId={`matrix-${s.id}`} />}
      {s.type === 'CHART' && s.result && <ChartBody s={s} />}
    </div>
  );
}

function ChartBody({ s }: { s: SectionRun }) {
  const chart = toChartResult(s.result!);
  if (!chart) return <SemanticTable r={s.result!} />;
  const values = chart.result.columns.slice(1).map((_, i) => i + 1);
  return <ResultView result={chart.result} visual={{ type: s.chart ?? 'BAR', labelColumn: 0, valueColumns: s.chart === 'PIE' || s.chart === 'DONUT' ? values.slice(0, 1) : values }} height={260} />;
}

/** One section of a run report. Denied sections say so – they never show partial numbers. */
export function SectionView({ s, selected, onSelect }: { s: SectionRun; selected?: boolean; onSelect?: () => void }) {
  return (
    <Card className={cx('min-w-0', s.width === 'HALF' ? 'lg:col-span-1' : 'lg:col-span-2', selected && 'ring-2 ring-primary')}>
      {(s.title || onSelect) && (
        <CardHeader title={onSelect ? <button type="button" className="text-left hover:underline" onClick={onSelect}>{s.title || 'Phần chưa đặt tên'}</button> : s.title} />
      )}
      <CardBody><section aria-label={s.title ?? s.type} data-testid={`section-${s.id}`}><Body s={s} /></section></CardBody>
    </Card>
  );
}

/** Reader inputs for a report's parameters. The operator is fixed by the author; only values are entered here. */
export function ParameterInputs({ params, dims, values, onChange }: {
  params: ReportParameter[]; dims: ModelDimension[]; values: Record<string, ParamValue>; onChange: (v: Record<string, ParamValue>) => void;
}) {
  const set = (code: string, v: ParamValue) => onChange({ ...values, [code]: v });
  return (
    <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
      {params.map(p => {
        const v = values[p.code] ?? {};
        const time = dims.find(d => d.dimensionCode === p.dimension)?.dimensionType === 'TIME';
        const label = `${p.label}${p.required ? '' : ' (không bắt buộc)'}`;
        if (p.op === 'THIS_MONTH' || p.op === 'THIS_YEAR') return <p key={p.code} className="self-end text-sm text-ink-muted">{p.label}: {paramOpLabel[p.op]}</p>;
        if (p.op === 'BETWEEN')
          return (
            <div key={p.code} className="grid grid-cols-2 gap-2">
              <Field label={`${p.label} – từ`} required={p.required}><Input type="date" value={v.value ?? ''} onChange={e => set(p.code, { ...v, value: e.target.value })} /></Field>
              <Field label="đến" required={p.required}><Input type="date" value={v.value2 ?? ''} onChange={e => set(p.code, { ...v, value2: e.target.value })} /></Field>
            </div>
          );
        if (p.op === 'IN')
          return (
            <Field key={p.code} label={label} hint="Nhiều giá trị: phân tách bằng dấu phẩy" required={p.required}>
              <Input value={(v.values ?? []).join(', ')} onChange={e => set(p.code, { values: e.target.value.split(',').map(x => x.trim()).filter(Boolean) })} />
            </Field>
          );
        return (
          <Field key={p.code} label={p.op === 'LAST_DAYS' ? `${p.label} (số ngày)` : label} required={p.required}>
            <Input type={time && p.op !== 'LAST_DAYS' ? 'date' : 'text'} inputMode={p.op === 'LAST_DAYS' ? 'numeric' : undefined} value={v.value ?? ''}
              onChange={e => set(p.code, { value: e.target.value })} />
          </Field>
        );
      })}
    </div>
  );
}
