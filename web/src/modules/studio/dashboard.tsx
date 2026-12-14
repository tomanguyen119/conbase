import { ArrowUpLeft, ExternalLink, Filter, Layers, Lock, X } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, Field, Select, cx } from '../../design-system';
import { ResultView } from '../analytics/ResultView';
import { SemanticTable } from './components';
import { InsightView } from './insight';
import { formatMeasure, toChartResult, unitLabel } from './format';
import { levelName, widgetPicks } from './dashboardState';
import type { AppliedSelection, DashboardPick, ModelDimension, WidgetRun } from '../../types/studio';

const spanClass: Record<number, string> = { 3: 'lg:col-span-3', 4: 'lg:col-span-4', 6: 'lg:col-span-6', 8: 'lg:col-span-8', 12: 'lg:col-span-12' };

function Kpis({ w }: { w: WidgetRun }) {
  const r = w.result!;
  const row = r.rows[0] ?? [];
  return (
    <dl className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-3" data-testid={`kpi-${w.id}`}>
      {r.columns.map((c, i) => c.kind === 'MEASURE' && (
        <div key={c.key} className="min-w-0 rounded-lg border border-line p-3">
          <dt className="text-xs text-ink-muted">{c.label}</dt>
          <dd className={cx('mt-1 break-words text-xl font-semibold tabular-nums', row[i] == null ? 'text-ink-muted' : 'text-ink')}>{formatMeasure(row[i] ?? null, c.unit, c.decimals)}</dd>
          <dd className="text-xs text-ink-muted">{unitLabel[c.unit ?? ''] ?? ''}</dd>
        </div>
      ))}
    </dl>
  );
}

export interface WidgetActions {
  picked: number | null;
  onPick: (row: number | null) => void;
  onCrossFilter: (pick: DashboardPick) => void;
  onClearSelection: () => void;
  onDrill: (pick: DashboardPick) => void;
  onUp: () => void;
  onDrillThrough: (pick: DashboardPick) => void;
}

/**
 * One widget of a run dashboard. Interactions only add filters on dimension keys: pick a value (click a bar / slice / point, or the select
 * below – keyboard users get the same actions), then filter the other widgets, drill one level down, or open the linked report.
 */
export function WidgetView({ w, dims, selection, actions }: { w: WidgetRun; dims: ModelDimension[]; selection?: AppliedSelection; actions?: WidgetActions }) {
  const picks = w.result ? widgetPicks(w.result) : [];
  const interactive = !!actions && !w.denied && !w.error && picks.length > 0 && (w.crossFilter || !!w.next || !!w.drillThrough);
  const picked = actions?.picked ?? null;
  const pick = picked != null ? picks[picked] : undefined;
  const chart = w.result && !['KPI', 'TABLE', 'INSIGHT'].includes(w.type) ? toChartResult(w.result) : null;
  const values = chart ? chart.result.columns.slice(1).map((_, i) => i + 1) : [];

  return (
    <Card className={cx('min-w-0', spanClass[w.span] ?? 'lg:col-span-6')}>
      <CardHeader title={w.title ?? 'Widget'} />
      <CardBody>
        <section aria-label={w.title ?? w.id} data-testid={`widget-${w.id}`} className="space-y-2">
          {w.trail.length > 0 && (
            <nav aria-label="Đường đi sâu" className="flex flex-wrap items-center gap-2 text-xs text-ink-muted">
              {w.trail.map((t, i) => <span key={i} className="rounded bg-slate-100 px-2 py-0.5">{levelName({ dimension: t.dimension, bucket: t.bucket }, dims)}: {t.label ?? t.key ?? '(trống)'}</span>)}
              <span>› {levelName(w.dimension, dims)}</span>
              {actions && <Button size="sm" variant="ghost" icon={<ArrowUpLeft className="h-3.5 w-3.5" />} onClick={actions.onUp}>Lên một mức</Button>}
            </nav>
          )}
          {w.denied ? (
            <Alert tone="warning"><span className="inline-flex items-center gap-2"><Lock className="h-4 w-4" aria-hidden />Không có quyền: {w.error}</span></Alert>
          ) : w.error ? (
            <Alert tone="danger">{w.error}</Alert>
          ) : w.type === 'INSIGHT' ? (
            w.insight ? <InsightView r={w.insight} compact /> : <EmptyState title="Không có kết quả" description="Phân tích chưa trả về kết quả." />
          ) : w.result && (
            <>
              {w.result.warnings.map(x => <p key={x} className="rounded-md bg-amber-50 px-3 py-2 text-xs text-amber-900">{x}</p>)}
              {w.type === 'KPI' && <Kpis w={w} />}
              {w.type === 'TABLE' && (w.result.rows.length === 0
                ? <EmptyState title="Không có dữ liệu" description="Không có dòng nào khớp điều kiện trong phạm vi quyền của bạn." />
                : <SemanticTable r={w.result} testId={`table-${w.id}`} caption={w.title ?? 'Bảng'} />)}
              {chart && <ResultView result={chart.result} height={240} picked={interactive ? picked : null} onPick={interactive ? i => actions!.onPick(i) : undefined}
                visual={{ type: w.type, labelColumn: 0, valueColumns: w.type === 'PIE' || w.type === 'DONUT' ? values.slice(0, 1) : values }} />}
              {!chart && !['KPI', 'TABLE'].includes(w.type) && <SemanticTable r={w.result} caption={w.title ?? 'Biểu đồ'} />}
            </>
          )}
          {w.notes.map(n => <p key={n} className="text-xs text-ink-muted" data-testid="widget-note">ⓘ {n}</p>)}
          {selection && actions && (
            <p className="flex flex-wrap items-center gap-2 text-sm">
              <Filter className="h-4 w-4 text-primary" aria-hidden />Đang lọc các widget khác: <strong>{selection.label ?? selection.key ?? '(trống)'}</strong>
              <Button size="sm" variant="ghost" icon={<X className="h-3.5 w-3.5" />} onClick={actions.onClearSelection}>Bỏ lọc</Button>
            </p>
          )}
          {interactive && (
            <div className="flex flex-wrap items-end gap-2 border-t border-line pt-2">
              <Field label={`Chọn giá trị – ${w.title ?? w.id}`} className="min-w-0 flex-1 basis-48">
                <Select value={picked ?? ''} onChange={e => actions!.onPick(e.target.value === '' ? null : Number(e.target.value))}>
                  <option value="">— Chọn —</option>
                  {picks.map((p, i) => <option key={i} value={i}>{p.label}</option>)}
                </Select>
              </Field>
              {w.crossFilter && <Button size="sm" variant="secondary" disabled={!pick} icon={<Filter className="h-4 w-4" />} onClick={() => pick && actions!.onCrossFilter(pick)}>Lọc các widget khác</Button>}
              {w.next && <Button size="sm" variant="secondary" disabled={!pick} icon={<Layers className="h-4 w-4" />} onClick={() => pick && actions!.onDrill(pick)}>Đi sâu: {levelName(w.next, dims)}</Button>}
              {w.drillThrough && <Button size="sm" variant="secondary" disabled={!pick || pick.key == null} icon={<ExternalLink className="h-4 w-4" />}
                onClick={() => pick && actions!.onDrillThrough(pick)}>Mở “{w.drillThrough.reportName}”</Button>}
            </div>
          )}
        </section>
      </CardBody>
    </Card>
  );
}
