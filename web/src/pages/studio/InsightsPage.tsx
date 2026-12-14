import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Play, Plus, ShieldCheck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, Input, PageLoader, Select, Tabs } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCan } from '../../hooks/usePermission';
import { FilterRow } from '../../modules/studio/components';
import { InsightView } from '../../modules/studio/insight';
import { insightKindLabel } from '../../modules/studio/insightLabels';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { P } from '../../types/permissions';
import type { InsightKind, InsightRequest, ModelMeasure, SemanticFilter } from '../../types/studio';
import { fmtDateTime } from '../../utils/format';

/** The project-health set the server uses when no measure is picked for cross-module analysis (kept in step with InsightRules.HealthMeasures). */
const HEALTH = ['BUDGET_APPROVED', 'COST_COMMITTED', 'COST_ACTUAL', 'REVENUE_RECOGNIZED', 'RECEIVABLE_OPEN', 'RECEIVABLE_OVERDUE', 'PAYABLE_OVERDUE',
  'FIELD_ISSUE_OVERDUE', 'WBS_OVERDUE_ITEMS', 'INCIDENT_COUNT'];
const KINDS: InsightKind[] = ['FORECAST', 'ANOMALY', 'VARIANCE', 'CROSS_MODULE'];
const kindHelp: Record<InsightKind, string> = {
  FORECAST: 'Dự báo theo xu hướng các tháng đã qua (hồi quy tuyến tính, khoảng tin cậy 80%/95%). Số dự báo luôn được ghi rõ là dự báo.',
  ANOMALY: 'Tìm giá trị khác thường so với trung vị (độ lệch tuyệt đối trung vị). Ví dụ: đơn giá mua của nhà cung cấp so với các nhà cung cấp khác cùng vật tư.',
  VARIANCE: 'So sánh hai kỳ và chỉ ra đối tượng nào đóng góp nhiều nhất vào phần tăng/giảm – trả lời “vì sao chi phí tăng?”.',
  CROSS_MODULE: 'Ghép chỉ số từ ngân sách, chi phí, doanh thu, công nợ, hiện trường, tiến độ, an toàn; áp quy tắc cảnh báo và đưa khuyến nghị kèm căn cứ.',
};
const month = (offset: number) => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() + offset); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`; };

export default function InsightsPage() {
  const qc = useQueryClient();
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const history = useQuery({ queryKey: ['studio-insight-history'], queryFn: studioApi.insightHistory });
  const canAi = useCan(P.ai.use);
  const [kind, setKind] = useState<InsightKind>('FORECAST');
  const [measure, setMeasure] = useState('COST_ACTUAL');
  const [dimension, setDimension] = useState('');
  const [groupBy, setGroupBy] = useState('');
  const [months, setMonths] = useState(12);
  const [horizon, setHorizon] = useState(3);
  const [periodA, setPeriodA] = useState(month(-2));
  const [periodB, setPeriodB] = useState(month(-1));
  const [periodMonths, setPeriodMonths] = useState(1);
  const [crossMeasures, setCrossMeasures] = useState<string[]>([]);
  const [filters, setFilters] = useState<SemanticFilter[]>([]);
  const [explain, setExplain] = useState(false);
  const run = useMutation({ mutationFn: studioApi.analyzeInsight, onSuccess: () => qc.invalidateQueries({ queryKey: ['studio-insight-history'] }) });

  const measures = useMemo(() => (model.data?.measures ?? []).filter(m => m.status === 'ACTIVE' && m.accessible), [model.data]);
  const dims = useMemo(() => (model.data?.dimensions ?? []).filter(d => d.isActive), [model.data]);
  if (model.isLoading) return <PageLoader />;
  if (model.error) return <ErrorState error={model.error} onRetry={() => model.refetch()} />;

  const m: ModelMeasure | undefined = measures.find(x => x.measureCode === measure);
  const attrDims = dims.filter(d => d.dimensionType === 'ATTRIBUTE' && (kind === 'CROSS_MODULE' || !m || m.dimensions.includes(d.dimensionCode)));
  const dimChoices = kind === 'ANOMALY' ? dims.filter(d => !m || m.dimensions.includes(d.dimensionCode)) : attrDims;
  const filterDims = kind === 'CROSS_MODULE' ? dims : attrDims;
  const effDimension = kind === 'ANOMALY' ? dimension || 'TIME' : kind === 'VARIANCE' ? dimension || attrDims[0]?.dimensionCode || '' : kind === 'CROSS_MODULE' ? dimension || 'PROJECT' : null;

  const request = (): InsightRequest => ({
    kind, explain: explain && canAi, filters,
    measure: kind === 'CROSS_MODULE' ? null : measure,
    dimension: effDimension,
    groupBy: kind === 'ANOMALY' && effDimension !== 'TIME' && groupBy ? groupBy : null,
    months: kind === 'FORECAST' || (kind === 'ANOMALY' && effDimension === 'TIME') ? months : null,
    horizon: kind === 'FORECAST' ? horizon : null,
    periodA: kind === 'VARIANCE' ? periodA : null, periodB: kind === 'VARIANCE' ? periodB : null, periodMonths: kind === 'VARIANCE' ? periodMonths : null,
    measures: kind === 'CROSS_MODULE' && crossMeasures.length > 0 ? crossMeasures : null,
  });
  const error = run.error instanceof HttpError ? run.error.message : run.error ? 'Không phân tích được.' : null;
  const r = run.data;
  const toggleCross = (code: string, on: boolean) => setCrossMeasures(s => (on ? [...s, code].slice(0, 12) : s.filter(c => c !== code)));

  return (
    <>
      <PageHeader title="Phân tích nâng cao" subtitle="Dự báo, phát hiện bất thường, phân tích biến động và cảnh báo liên phân hệ – tính từ chỉ số đã định nghĩa, với đúng quyền của bạn."
        actions={<Link to="/studio/dashboards" className="text-sm font-medium text-primary hover:underline">Bảng điều hành CEO/CFO</Link>} />
      <Card>
        <Tabs idPrefix="insight" items={KINDS.map(k => ({ key: k, label: insightKindLabel[k] }))} value={kind} onChange={k => {
          setKind(k as InsightKind); setDimension(''); setGroupBy(''); run.reset();
          // only cross-module analysis takes a time filter: the others use their own time window
          if (k !== 'CROSS_MODULE') setFilters(fs => fs.filter(f => dims.find(d => d.dimensionCode === f.dimension)?.dimensionType !== 'TIME'));
        }} />
        <CardBody>
          <form id={`insight-panel-${kind}`} role="tabpanel" aria-labelledby={`insight-${kind}`} className="space-y-3" onSubmit={e => { e.preventDefault(); run.mutate(request()); }}>
            <p className="text-sm text-ink-muted">{kindHelp[kind]}</p>
            <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
              {kind !== 'CROSS_MODULE' && (
                <Field label="Chỉ số">
                  <Select value={measure} onChange={e => setMeasure(e.target.value)}>
                    {measures.map(x => <option key={x.measureCode} value={x.measureCode}>{x.displayName}</option>)}
                  </Select>
                </Field>
              )}
              {kind !== 'FORECAST' && (
                <Field label={kind === 'ANOMALY' ? 'Xét theo' : kind === 'VARIANCE' ? 'Phân rã theo' : 'Theo đối tượng'}>
                  <Select value={effDimension ?? ''} onChange={e => setDimension(e.target.value)}>
                    {dimChoices.map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.dimensionCode === 'TIME' ? 'Thời gian (tháng)' : d.displayName}</option>)}
                  </Select>
                </Field>
              )}
              {kind === 'ANOMALY' && effDimension !== 'TIME' && (
                <Field label="So sánh trong cùng" hint="Ví dụ: so giá nhà cung cấp trong cùng vật tư">
                  <Select value={groupBy} onChange={e => setGroupBy(e.target.value)}>
                    <option value="">— Toàn bộ —</option>
                    {attrDims.filter(d => d.dimensionCode !== effDimension).map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}
                  </Select>
                </Field>
              )}
              {(kind === 'FORECAST' || (kind === 'ANOMALY' && effDimension === 'TIME')) && (
                <Field label="Số tháng lịch sử"><Input type="number" min={6} max={36} value={months} onChange={e => setMonths(Number(e.target.value))} /></Field>
              )}
              {kind === 'FORECAST' && <Field label="Dự báo bao nhiêu tháng"><Input type="number" min={1} max={12} value={horizon} onChange={e => setHorizon(Number(e.target.value))} /></Field>}
              {kind === 'VARIANCE' && (
                <>
                  <Field label="Kỳ gốc (từ tháng)"><Input type="month" value={periodA} onChange={e => setPeriodA(e.target.value)} /></Field>
                  <Field label="Kỳ so sánh (từ tháng)"><Input type="month" value={periodB} onChange={e => setPeriodB(e.target.value)} /></Field>
                  <Field label="Độ dài mỗi kỳ (tháng)"><Input type="number" min={1} max={12} value={periodMonths} onChange={e => setPeriodMonths(Number(e.target.value))} /></Field>
                </>
              )}
            </div>
            {kind === 'CROSS_MODULE' && (
              <fieldset className="rounded-lg border border-line p-3">
                <legend className="px-1 text-sm font-medium text-ink">Chỉ số liên phân hệ <span className="font-normal text-ink-muted">(để trống = bộ sức khỏe dự án mặc định)</span></legend>
                <div className="grid gap-x-4 sm:grid-cols-2 lg:grid-cols-3">
                  {measures.filter(x => !x.dimensions.length || x.dimensions.includes(effDimension ?? 'PROJECT')).map(x => (
                    <Checkbox key={x.measureCode} label={`${x.displayName}${HEALTH.includes(x.measureCode) ? ' ★' : ''}`} checked={crossMeasures.includes(x.measureCode)} onChange={on => toggleCross(x.measureCode, on)} />
                  ))}
                </div>
              </fieldset>
            )}
            <div>
              <ul className="space-y-2">
                {filters.map((f, i) => (
                  <FilterRow key={i} index={i} f={f} dims={filterDims} onChange={nf => setFilters(fs => fs.map((x, j) => (j === i ? nf : x)))} onRemove={() => setFilters(fs => fs.filter((_, j) => j !== i))} />
                ))}
              </ul>
              {filters.length < 10 && filterDims.length > 0 && (
                <Button type="button" size="sm" variant="ghost" icon={<Plus className="h-4 w-4" />} onClick={() => setFilters(fs => [...fs, { dimension: filterDims.find(d => d.dimensionCode === 'PROJECT')?.dimensionCode ?? filterDims[0].dimensionCode, op: 'EQ' }])}>
                  Thêm điều kiện lọc
                </Button>
              )}
            </div>
            <div className="flex flex-wrap items-center gap-3">
              <Checkbox label="Giải thích bằng AI (chỉ diễn đạt lại dữ kiện đã tính)" checked={explain && canAi} disabled={!canAi} onChange={setExplain} />
              {!canAi && <span className="text-xs text-ink-muted">Cần quyền trợ lý AI.</span>}
              <Button type="submit" icon={<Play className="h-4 w-4" />} loading={run.isPending} className="ml-auto">Phân tích</Button>
            </div>
            <p className="flex items-center gap-2 text-xs text-ink-muted"><ShieldCheck className="h-4 w-4" aria-hidden />Chỉ đọc dữ liệu qua truy vấn đã kiểm soát; quyền được kiểm tra ở mỗi lần chạy; hệ thống không tự thực hiện khuyến nghị.</p>
          </form>
        </CardBody>
      </Card>

      {error && <Alert tone="danger" className="mt-4">{error}</Alert>}
      {r && (
        <Card className="mt-4">
          <CardHeader title="Kết quả" subtitle={r.summary} />
          <CardBody><InsightView r={r} /></CardBody>
        </Card>
      )}

      <Card className="mt-4">
        <CardHeader title="Lịch sử phân tích của bạn" />
        <CardBody>
          {history.data && history.data.length > 0 ? (
            <ul className="divide-y divide-line text-sm" data-testid="insight-history">
              {history.data.slice(0, 10).map(h => (
                <li key={h.id} className="space-y-1 py-2">
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge>{insightKindLabel[h.kind]}</Badge>
                    {h.status === 'INSUFFICIENT' && <Badge tone="warning">Thiếu dữ liệu</Badge>}
                    <span className="text-xs text-ink-muted">{h.measureCode ? `${h.measureCode} · ` : ''}{fmtDateTime(h.createdAt)}</span>
                  </div>
                  <p className="line-clamp-2 text-ink" title={h.summary ?? undefined}>{h.summary}</p>
                </li>))}
            </ul>
          ) : <p className="text-sm text-ink-muted">Chưa có lần phân tích nào.</p>}
        </CardBody>
      </Card>
    </>
  );
}
