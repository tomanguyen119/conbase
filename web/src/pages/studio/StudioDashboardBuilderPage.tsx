import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Calculator, Eye, Plus, Save, Search, Trash2, Sparkles } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, IconButton, Input, PageLoader, Select, cx, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { FilterRow } from '../../modules/studio/components';
import { CalculationDialog, ParameterRow } from '../../modules/studio/builderParts';
import { WidgetView } from '../../modules/studio/dashboard';
import { levelName } from '../../modules/studio/dashboardState';
import { bucketOptions, defaultParamValues } from '../../modules/studio/format';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import { AiGeneratorDialog } from '../../modules/studio/aiGenerator';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { InsightWidgetKind } from '../../types/studio';
import type { DashboardWidget, SemanticCalculation, SemanticDimensionRef, SemanticModelDto, StudioDashboardDefinition, WidgetRun, WidgetType } from '../../types/studio';

const widgetTypeLabel: Record<WidgetType, string> = { KPI: 'Thẻ KPI', BAR: 'Cột', LINE: 'Đường', AREA: 'Vùng', PIE: 'Tròn', DONUT: 'Vành khuyên', TABLE: 'Bảng', INSIGHT: 'Phân tích (AI Insight)' };
const spanLabel: Record<number, string> = { 3: '1/4', 4: '1/3', 6: '1/2', 8: '2/3', 12: 'Toàn chiều rộng' };
const spanClass: Record<number, string> = { 3: 'lg:col-span-3', 4: 'lg:col-span-4', 6: 'lg:col-span-6', 8: 'lg:col-span-8', 12: 'lg:col-span-12' };
const charts: WidgetType[] = ['BAR', 'LINE', 'AREA', 'PIE', 'DONUT'];

const newId = () => `w${Date.now().toString(36)}${Math.floor(Math.random() * 1000).toString(36)}`;
const blank = (type: WidgetType): DashboardWidget => ({
  id: newId(), type, title: widgetTypeLabel[type], measures: [], dimensions: [], filters: [], sort: [], limit: null, span: type === 'KPI' ? 12 : 6,
  crossFilter: type !== 'KPI' && type !== 'INSIGHT', drillPath: [], drillReportId: null, drillReportParameter: null,
  ...(type === 'INSIGHT' ? { span: 12, insight: { kind: 'FORECAST' as const, months: 12, horizon: 3 } } : {}),
});
const insightKindLabel: Record<InsightWidgetKind, string> = { FORECAST: 'Dự báo (1 chỉ số, theo tháng)', ANOMALY: 'Bất thường (1 chỉ số, 1 chiều)', RECOMMENDATIONS: 'Cảnh báo & khuyến nghị liên phân hệ' };
const emptyDef: StudioDashboardDefinition = { widgets: [blank('KPI')], filters: [], fixedFilters: [], calculations: [] };

/** Dashboard builder: settings (name, global filters) · data (measures, calculations, dimensions) · canvas (widgets on a 12-column grid) · widget properties. */
export default function StudioDashboardBuilderPage() {
  const { id } = useParams();
  const editId = id ? Number(id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const existing = useQuery({ queryKey: ['studio-dashboard', editId], queryFn: () => studioApi.dashboard(editId!), enabled: editId != null });
  const reports = useQuery({ queryKey: ['studio-reports', 'drill'], queryFn: () => studioApi.reports({ page: 1, pageSize: 100 }), staleTime: 60_000 });
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [isShared, setIsShared] = useState(false);
  const [note, setNote] = useState('');
  const [def, setDef] = useState<StudioDashboardDefinition>(emptyDef);
  const [sel, setSel] = useState<string>(emptyDef.widgets[0]!.id);
  const [search, setSearch] = useState('');
  const [calc, setCalc] = useState<{ open: boolean; initial: SemanticCalculation | null }>({ open: false, initial: null });
  const canAi = useCan(P.ai.use);
  const [params, setParams] = useSearchParams();
  const [aiOpen, setAiOpen] = useState(() => params.get('ai') === '1');
  const [preview, setPreview] = useState<Record<string, WidgetRun>>({});
  useCrumb(editId ? `/studio/dashboards/${editId}/edit` : '/studio/dashboards/new', editId ? 'Sửa dashboard' : 'Dashboard mới');

  useEffect(() => {
    const d = existing.data;
    if (!d) return;
    setName(d.dashboardName); setDescription(d.description ?? ''); setIsShared(d.isShared);
    const x = { ...d.definition, filters: d.definition.filters ?? [], fixedFilters: d.definition.fixedFilters ?? [], calculations: d.definition.calculations ?? [] };
    setDef(x); setSel(x.widgets[0]?.id ?? '');
  }, [existing.data]);

  const widget = def.widgets.find(w => w.id === sel);
  const drillReport = useQuery({ queryKey: ['studio-report', widget?.drillReportId], queryFn: () => studioApi.report(widget!.drillReportId!), enabled: !!widget?.drillReportId });

  const run = useMutation({
    mutationFn: () => studioApi.previewDashboard(def, { filters: defaultParamValues(def.filters) }),
    onSuccess: r => setPreview(Object.fromEntries(r.widgets.map(w => [w.id, w]))),
  });
  const save = useMutation({
    mutationFn: () => {
      const input = { dashboardName: name.trim(), description: description.trim() || null, definition: def, isShared, changeNote: note.trim() || null };
      return editId ? studioApi.updateDashboard(editId, { ...input, rowVersion: existing.data!.rowVersion }) : studioApi.createDashboard(input);
    },
    onSuccess: d => {
      qc.setQueryData(['studio-dashboard', d.id], d);
      qc.invalidateQueries({ queryKey: ['studio-dashboards'] });
      toast.success(editId ? `Đã lưu phiên bản ${d.version}.` : 'Đã tạo dashboard.');
      nav(`/studio/dashboards/${d.id}`);
    },
  });

  const m = model.data;
  const measureName = useMemo(() => {
    const map = new Map<string, string>();
    for (const x of m?.measures ?? []) map.set(x.measureCode, x.displayName);
    for (const c of def.calculations) map.set(c.code, c.label);
    return map;
  }, [m, def.calculations]);

  if (model.isLoading || (editId && existing.isLoading)) return <PageLoader />;
  if (model.error || existing.error) return <ErrorState error={model.error ?? existing.error} onRetry={() => { model.refetch(); existing.refetch(); }} />;
  const sm = m as SemanticModelDto;
  const dims = sm.dimensions.filter(d => d.isActive);
  const setWidget = (w: DashboardWidget) => setDef(d => ({ ...d, widgets: d.widgets.map(x => (x.id === w.id ? w : x)) }));
  const move = (i: number, by: number) => setDef(d => {
    const list = [...d.widgets];
    const [x] = list.splice(i, 1);
    list.splice(i + by, 0, x!);
    return { ...d, widgets: list };
  });
  const addWidget = (t: WidgetType) => { const w = blank(t); setDef(d => ({ ...d, widgets: [...d.widgets, w] })); setSel(w.id); };
  const addMeasure = (code: string) => widget && !(widget.measures ?? []).includes(code) && setWidget({ ...widget, measures: [...(widget.measures ?? []), code] });
  const oneDim = widget && charts.includes(widget.type);
  const addDim = (code: string) => {
    if (!widget || widget.type === 'KPI' || (widget.dimensions ?? []).some(x => x.dimension === code)) return;
    const ref: SemanticDimensionRef = { dimension: code, bucket: code === 'TIME' ? 'MONTH' : null };
    setWidget({ ...widget, dimensions: oneDim ? [ref] : [...(widget.dimensions ?? []), ref], drillPath: oneDim ? widget.drillPath : [] });
  };
  const single = !!widget && widget.type !== 'KPI' && widget.type !== 'INSIGHT' && (widget.dimensions ?? []).length === 1;
  const levels = widget ? [...(widget.dimensions ?? []).slice(0, 1), ...(widget.drillPath ?? [])] : [];
  const reportParams = (drillReport.data?.definition.parameters ?? []).filter(p => ['EQ', 'IN'].includes(p.op) && levels.some(l => l.dimension === p.dimension)
    && dims.find(d => d.dimensionCode === p.dimension)?.dimensionType !== 'TIME');

  const q = search.trim().toLowerCase();
  const measures = sm.measures.filter(x => x.status === 'ACTIVE' && (!q || x.displayName.toLowerCase().includes(q) || x.measureCode.toLowerCase().includes(q)));
  const groups = new Map<string, typeof measures>();
  for (const x of measures) {
    const g = x.kind === 'FORMULA' ? 'Công thức KPI' : x.sourceName ?? 'Khác';
    groups.set(g, [...(groups.get(g) ?? []), x]);
  }
  const error = (e: unknown) => (e instanceof HttpError ? e.message : e ? 'Không thực hiện được.' : null);

  return (
    <>
      <PageHeader title={editId ? `Sửa dashboard: ${existing.data?.dashboardName ?? ''}` : 'Dashboard mới'}
        subtitle="Dựng dashboard trên mô hình dữ liệu: bộ lọc chung, lọc chéo giữa các widget, đi sâu theo cấp và mở báo cáo chi tiết. Người xem chỉ thấy số liệu trong quyền của họ."
        actions={<>
          {canAi && <Button variant="secondary" icon={<Sparkles className="h-4 w-4" />} onClick={() => setAiOpen(true)}>Tạo bằng AI</Button>}
          <Button variant="secondary" icon={<Eye className="h-4 w-4" />} loading={run.isPending} onClick={() => run.mutate()}>Xem trước</Button>
          <Button icon={<Save className="h-4 w-4" />} loading={save.isPending} disabled={!name.trim()} onClick={() => save.mutate()}>{editId ? 'Lưu phiên bản mới' : 'Lưu dashboard'}</Button>
        </>} />
      {(run.error || save.error) && <Alert tone="danger" className="mb-3">{error(save.error ?? run.error)}</Alert>}

      <Card className="mb-4">
        <CardHeader title="Thiết lập dashboard" subtitle="Tên, bộ lọc chung người xem chọn, và điều kiện cố định cho mọi widget." />
        <CardBody className="space-y-4">
          <div className="grid gap-3 md:grid-cols-[1fr_1.5fr_auto] md:items-end">
            <Field label="Tên dashboard" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
            <Field label="Mô tả"><Input value={description} maxLength={1000} onChange={e => setDescription(e.target.value)} /></Field>
            <div className="pb-2"><Checkbox label="Chia sẻ toàn công ty" checked={isShared} onChange={setIsShared} disabled={!!existing.data && !existing.data.isOwner} /></div>
          </div>
          {editId && <Field label="Lý do thay đổi" hint="Ghi vào lịch sử phiên bản"><Input value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>}
          <div>
            <div className="mb-2 flex items-center justify-between">
              <h3 className="text-sm font-semibold text-ink">Bộ lọc chung ({def.filters.length}/6)</h3>
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={def.filters.length >= 6}
                onClick={() => setDef(d => ({ ...d, filters: [...d.filters, { code: `F${Date.now().toString(36).toUpperCase()}`.slice(0, 30), label: 'Dự án', dimension: 'PROJECT', op: 'IN', required: false }] }))}>Thêm bộ lọc chung</Button>
            </div>
            {def.filters.length === 0 ? <p className="text-sm text-ink-muted">Không có bộ lọc chung. Bộ lọc chỉ áp dụng cho widget có chỉ số phân tích được theo chiều đó – widget còn lại ghi rõ là không áp dụng.</p> : (
              <ul className="space-y-2">
                {def.filters.map((p, i) => (
                  <ParameterRow key={p.code} p={p} index={i} dims={dims} noun="bộ lọc" allowRequired={false}
                    onChange={np => setDef(d => ({ ...d, filters: d.filters.map((x, k) => (k === i ? np : x)) }))}
                    onRemove={() => setDef(d => ({ ...d, filters: d.filters.filter((_, k) => k !== i) }))} />
                ))}
              </ul>
            )}
          </div>
          <div>
            <div className="mb-2 flex items-center justify-between">
              <h3 className="text-sm font-semibold text-ink">Điều kiện cố định</h3>
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDef(d => ({ ...d, fixedFilters: [...d.fixedFilters, { dimension: 'PROJECT_STATUS', op: 'EQ', value: '' }] }))}>Thêm điều kiện cố định</Button>
            </div>
            {def.fixedFilters.length > 0 && (
              <ul className="space-y-2">
                {def.fixedFilters.map((f, i) => (
                  <FilterRow key={i} index={i} f={f} dims={dims} label="Điều kiện cố định" onChange={nf => setDef(d => ({ ...d, fixedFilters: d.fixedFilters.map((x, k) => (k === i ? nf : x)) }))}
                    onRemove={() => setDef(d => ({ ...d, fixedFilters: d.fixedFilters.filter((_, k) => k !== i) }))} />
                ))}
              </ul>
            )}
          </div>
        </CardBody>
      </Card>

      <div className="grid gap-4 xl:grid-cols-[18rem_1fr_22rem]">
        <Card className="order-3 xl:order-1">
          <CardHeader title="Dữ liệu" subtitle={widget ? `Thêm vào: ${widget.title || widgetTypeLabel[widget.type]}` : 'Chọn một widget để thêm dữ liệu'} />
          <CardBody className="space-y-4">
            <Input aria-label="Tìm chỉ số" placeholder="Tìm chỉ số…" leading={<Search className="h-4 w-4" />} value={search} onChange={e => setSearch(e.target.value)} />
            <div className="max-h-[22rem] space-y-3 overflow-y-auto pr-1" data-testid="builder-measures">
              {def.calculations.length > 0 && (
                <fieldset>
                  <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">Trường tính của dashboard</legend>
                  <ul className="space-y-1">
                    {def.calculations.map(c => (
                      <li key={c.code} className="flex items-center justify-between gap-1 text-sm">
                        <span className="min-w-0 truncate" title={c.expression}>{c.label}</span>
                        <span className="flex shrink-0">
                          <IconButton label={`Sửa trường tính ${c.label}`} onClick={() => setCalc({ open: true, initial: c })}><Calculator className="h-4 w-4" /></IconButton>
                          <IconButton label={`Xóa trường tính ${c.label}`} onClick={() => setDef(d => ({ ...d, calculations: d.calculations.filter(x => x.code !== c.code) }))}><Trash2 className="h-4 w-4" /></IconButton>
                          <IconButton label={`Thêm “${c.label}” vào widget`} disabled={!widget} onClick={() => addMeasure(c.code)}><Plus className="h-4 w-4" /></IconButton>
                        </span>
                      </li>
                    ))}
                  </ul>
                </fieldset>
              )}
              {[...groups.entries()].map(([g, items]) => (
                <fieldset key={g}>
                  <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">{g}</legend>
                  <ul className="space-y-1">
                    {items.map(x => (
                      <li key={x.measureCode} className="flex items-center justify-between gap-1 text-sm">
                        <span className={cx('min-w-0 truncate', !x.accessible && 'text-ink-muted')} title={x.description}>{x.displayName}</span>
                        <span className="flex shrink-0 items-center gap-1">
                          {!x.accessible && <Badge tone="warning">Không có quyền</Badge>}
                          <IconButton label={`Thêm “${x.displayName}” vào widget`} disabled={!widget || !x.accessible} onClick={() => addMeasure(x.measureCode)}><Plus className="h-4 w-4" /></IconButton>
                        </span>
                      </li>
                    ))}
                  </ul>
                </fieldset>
              ))}
            </div>
            <Button size="sm" variant="secondary" icon={<Calculator className="h-4 w-4" />} onClick={() => setCalc({ open: true, initial: null })}>Thêm trường tính</Button>
            <fieldset>
              <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">Chiều phân tích</legend>
              <ul className="space-y-1">
                {dims.map(d => (
                  <li key={d.dimensionCode} className="flex items-center justify-between gap-1 text-sm">
                    <span>{d.displayName}</span>
                    <IconButton label={`Thêm chiều “${d.displayName}”`} disabled={!widget || widget.type === 'KPI'} onClick={() => addDim(d.dimensionCode)}><Plus className="h-4 w-4" /></IconButton>
                  </li>
                ))}
              </ul>
            </fieldset>
          </CardBody>
        </Card>

        <div className="order-1 min-w-0 space-y-3 xl:order-2">
          <div className="flex flex-wrap gap-2" role="group" aria-label="Thêm widget">
            {(Object.keys(widgetTypeLabel) as WidgetType[]).map(t => <Button key={t} size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => addWidget(t)}>{widgetTypeLabel[t]}</Button>)}
          </div>
          <ol className="grid gap-3 lg:grid-cols-12" aria-label="Các widget của dashboard">
            {def.widgets.map((w, i) => {
              const p = preview[w.id];
              return (
                <li key={w.id} className={cx('min-w-0', spanClass[w.span] ?? 'lg:col-span-6')}>
                  <div className={cx('rounded-xl border bg-white', w.id === sel ? 'border-primary ring-2 ring-primary/40' : 'border-line')}>
                    <div className="flex items-center justify-between gap-2 border-b border-line px-3 py-2">
                      <button type="button" className="min-w-0 truncate text-left text-sm font-semibold text-ink hover:underline" aria-pressed={w.id === sel} onClick={() => setSel(w.id)}>
                        {w.title || 'Widget chưa đặt tên'} <Badge>{widgetTypeLabel[w.type]}</Badge>
                      </button>
                      <span className="flex shrink-0">
                        <IconButton label={`Đưa “${w.title}” lên`} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp className="h-4 w-4" /></IconButton>
                        <IconButton label={`Đưa “${w.title}” xuống`} disabled={i === def.widgets.length - 1} onClick={() => move(i, 1)}><ArrowDown className="h-4 w-4" /></IconButton>
                        <IconButton label={`Xóa widget “${w.title}”`} disabled={def.widgets.length === 1} onClick={() => { setDef(d => ({ ...d, widgets: d.widgets.filter(x => x.id !== w.id) })); if (sel === w.id) setSel(def.widgets[0]!.id); }}><Trash2 className="h-4 w-4" /></IconButton>
                      </span>
                    </div>
                    <div className="p-3 text-sm">
                      {p ? <div className="grid"><WidgetView w={{ ...p, span: 12, title: null }} dims={dims} /></div> : (
                        <p className="text-ink-muted">
                          {[(w.measures ?? []).map(c => measureName.get(c) ?? c).join(', ') || 'Chưa chọn chỉ số',
                            (w.dimensions ?? []).length ? `theo ${(w.dimensions ?? []).map(d => levelName(d, dims)).join(', ')}` : '',
                            (w.drillPath ?? []).length ? `› ${(w.drillPath ?? []).map(d => levelName(d, dims)).join(' › ')}` : ''].filter(Boolean).join(' ')}
                          {' – bấm Xem trước để xem số liệu.'}
                        </p>
                      )}
                    </div>
                  </div>
                </li>
              );
            })}
          </ol>
        </div>

        <Card className="order-2 xl:order-3">
          <CardHeader title="Thuộc tính widget" />
          <CardBody>
            {!widget ? <p className="text-sm text-ink-muted">Chọn một widget.</p> : (
              <div className="space-y-3">
                <Field label="Loại widget">
                  <Select value={widget.type} onChange={e => {
                    const t = e.target.value as WidgetType;
                    const dimsNow = t === 'KPI' ? [] : charts.includes(t) ? (widget.dimensions ?? []).slice(0, 1) : widget.dimensions ?? [];
                    setWidget({ ...widget, type: t, dimensions: dimsNow, crossFilter: t !== 'KPI' && t !== 'INSIGHT' && widget.crossFilter, drillPath: dimsNow.length === 1 && t !== 'INSIGHT' ? widget.drillPath : [],
                      insight: t === 'INSIGHT' ? widget.insight ?? { kind: 'FORECAST', months: 12, horizon: 3 } : null, ...(t === 'INSIGHT' ? { drillReportId: null, drillReportParameter: null, sort: [], limit: null } : {}) });
                  }}>{(Object.keys(widgetTypeLabel) as WidgetType[]).map(t => <option key={t} value={t}>{widgetTypeLabel[t]}</option>)}</Select>
                </Field>
                {widget.type === 'INSIGHT' && widget.insight && (
                  <fieldset className="space-y-2 rounded-lg border border-line p-3">
                    <legend className="px-1 text-sm font-medium text-ink">Phân tích</legend>
                    <Field label="Loại phân tích">
                      <Select value={widget.insight.kind} onChange={e => setWidget({ ...widget, insight: { ...widget.insight!, kind: e.target.value as InsightWidgetKind, groupBy: null } })}>
                        {(Object.keys(insightKindLabel) as InsightWidgetKind[]).map(k => <option key={k} value={k}>{insightKindLabel[k]}</option>)}
                      </Select>
                    </Field>
                    {widget.insight.kind === 'ANOMALY' && (
                      <Field label="So sánh trong cùng" hint="Chiều khác chiều phân tích, không phải thời gian">
                        <Select value={widget.insight.groupBy ?? ''} onChange={e => setWidget({ ...widget, insight: { ...widget.insight!, groupBy: e.target.value || null } })}>
                          <option value="">— Toàn bộ —</option>
                          {dims.filter(d => d.dimensionType === 'ATTRIBUTE').map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}
                        </Select>
                      </Field>
                    )}
                    {widget.insight.kind !== 'RECOMMENDATIONS' && (
                      <div className="grid grid-cols-2 gap-2">
                        <Field label="Số tháng lịch sử"><Input type="number" min={6} max={36} value={widget.insight.months ?? 12} onChange={e => setWidget({ ...widget, insight: { ...widget.insight!, months: Number(e.target.value) } })} /></Field>
                        {widget.insight.kind === 'FORECAST' && <Field label="Số tháng dự báo"><Input type="number" min={1} max={12} value={widget.insight.horizon ?? 3} onChange={e => setWidget({ ...widget, insight: { ...widget.insight!, horizon: Number(e.target.value) } })} /></Field>}
                      </div>
                    )}
                    <p className="text-xs text-ink-muted">{widget.insight.kind === 'FORECAST' ? 'Chọn đúng 1 chỉ số, không chọn chiều.' : widget.insight.kind === 'ANOMALY' ? 'Chọn 1 chỉ số và 1 chiều (Thời gian = theo tháng).' : 'Chọn 2–12 chỉ số; chiều mặc định là Dự án.'} Bộ lọc thời gian của dashboard không áp dụng – phân tích dùng cửa sổ thời gian riêng.</p>
                  </fieldset>
                )}
                <Field label="Tiêu đề widget"><Input value={widget.title ?? ''} maxLength={200} onChange={e => setWidget({ ...widget, title: e.target.value })} /></Field>
                <Field label="Độ rộng widget">
                  <Select value={widget.span} onChange={e => setWidget({ ...widget, span: Number(e.target.value) })}>{Object.entries(spanLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
                </Field>
                <div>
                  <p className="mb-1 text-sm font-medium text-ink">Chỉ số</p>
                  {(widget.measures ?? []).length === 0 ? <p className="text-xs text-ink-muted">Thêm từ khung Dữ liệu.{charts.includes(widget.type) ? ' Biểu đồ một trục: các chỉ số cùng đơn vị.' : ''}</p> : (
                    <ul className="space-y-1">
                      {(widget.measures ?? []).map(c => (
                        <li key={c} className="flex items-center justify-between gap-1 text-sm">
                          <span className="min-w-0 truncate">{measureName.get(c) ?? c}</span>
                          <IconButton label={`Bỏ chỉ số ${measureName.get(c) ?? c}`} onClick={() => setWidget({ ...widget, measures: (widget.measures ?? []).filter(x => x !== c) })}><Trash2 className="h-4 w-4" /></IconButton>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
                {widget.type !== 'KPI' && (
                  <div>
                    <p className="mb-1 text-sm font-medium text-ink">{charts.includes(widget.type) ? 'Trục phân loại' : 'Chiều (tối đa 3)'}</p>
                    {(widget.dimensions ?? []).length === 0 ? <p className="text-xs text-ink-muted">Thêm từ khung Dữ liệu.</p> : (
                      <ul className="space-y-1">
                        {(widget.dimensions ?? []).map((d, i) => (
                          <li key={d.dimension} className="flex items-end gap-1 text-sm">
                            <span className="flex-1 pb-2">{levelName({ dimension: d.dimension }, dims)}</span>
                            {d.dimension === 'TIME' && (
                              <Field label="Nhóm" className="w-24">
                                <Select value={d.bucket ?? 'MONTH'} onChange={e => setWidget({ ...widget, dimensions: (widget.dimensions ?? []).map((x, k) => (k === i ? { ...x, bucket: e.target.value } : x)), drillPath: [] })}>
                                  {bucketOptions.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                                </Select>
                              </Field>
                            )}
                            <IconButton label={`Bỏ chiều ${levelName({ dimension: d.dimension }, dims)}`} onClick={() => setWidget({ ...widget, dimensions: (widget.dimensions ?? []).filter((_, k) => k !== i), drillPath: [] })}><Trash2 className="h-4 w-4" /></IconButton>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                )}
                {widget.type !== 'KPI' && widget.type !== 'INSIGHT' && (widget.measures ?? []).length > 0 && (
                  <div className="grid grid-cols-2 gap-2">
                    <Field label="Sắp xếp theo">
                      <Select value={widget.sort?.[0]?.key ?? ''} onChange={e => setWidget({ ...widget, sort: e.target.value ? [{ key: e.target.value, desc: true }] : [] })}>
                        <option value="">Theo chiều</option>
                        {(widget.measures ?? []).map(c => <option key={c} value={c}>{measureName.get(c) ?? c} (giảm dần)</option>)}
                      </Select>
                    </Field>
                    <Field label="Số dòng tối đa"><Input type="number" min={1} max={1000} value={widget.limit ?? ''} onChange={e => setWidget({ ...widget, limit: e.target.value ? Number(e.target.value) : null })} /></Field>
                  </div>
                )}
                {single && (
                  <fieldset className="space-y-2 rounded-lg border border-line p-3">
                    <legend className="px-1 text-sm font-medium text-ink">Tương tác</legend>
                    <Checkbox label="Dùng để lọc chéo các widget khác" checked={widget.crossFilter} onChange={v => setWidget({ ...widget, crossFilter: v })} />
                    <p className="text-sm text-ink">Đi sâu: {levels.map(l => levelName(l, dims)).join(' › ')}</p>
                    <ul className="space-y-1">
                      {(widget.drillPath ?? []).map((d, i) => (
                        <li key={i} className="flex items-center justify-between gap-1 text-sm">
                          <span>Mức {i + 2}: {levelName(d, dims)}</span>
                          <IconButton label={`Bỏ mức đi sâu ${i + 2}`} onClick={() => setWidget({ ...widget, drillPath: (widget.drillPath ?? []).slice(0, i) })}><Trash2 className="h-4 w-4" /></IconButton>
                        </li>
                      ))}
                    </ul>
                    {(widget.drillPath ?? []).length < 3 && (
                      <Field label="Thêm mức đi sâu">
                        <Select value="" onChange={e => {
                          if (!e.target.value) return;
                          const [dimension, bucket] = e.target.value.split(':');
                          setWidget({ ...widget, drillPath: [...(widget.drillPath ?? []), { dimension: dimension!, bucket: bucket || null }] });
                        }}>
                          <option value="">— Chọn chiều —</option>
                          {dims.flatMap(d => (d.dimensionType === 'TIME'
                            ? bucketOptions.map(([b, l]) => <option key={`${d.dimensionCode}:${b}`} value={`${d.dimensionCode}:${b}`}>{d.displayName} ({l.toLowerCase()})</option>)
                            : [<option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>]))}
                        </Select>
                      </Field>
                    )}
                    <Field label="Báo cáo chi tiết (drill-through)">
                      <Select value={widget.drillReportId ?? ''} onChange={e => setWidget({ ...widget, drillReportId: e.target.value ? Number(e.target.value) : null, drillReportParameter: null })}>
                        <option value="">Không</option>
                        {(reports.data?.items ?? []).map(r => <option key={r.id} value={r.id}>{r.reportName}</option>)}
                      </Select>
                    </Field>
                    {widget.drillReportId && (
                      <Field label="Tham số nhận giá trị" hint={reportParams.length === 0 ? 'Báo cáo cần tham số Bằng/Thuộc trên một chiều widget hiển thị.' : undefined}>
                        <Select value={widget.drillReportParameter ?? ''} onChange={e => setWidget({ ...widget, drillReportParameter: e.target.value || null })}>
                          <option value="">— Chọn —</option>
                          {reportParams.map(p => <option key={p.code} value={p.code}>{p.label}</option>)}
                        </Select>
                      </Field>
                    )}
                  </fieldset>
                )}
                <div>
                  <div className="mb-1 flex items-center justify-between">
                    <p className="text-sm font-medium text-ink">Lọc riêng widget</p>
                    <Button size="sm" variant="ghost" icon={<Plus className="h-4 w-4" />} onClick={() => setWidget({ ...widget, filters: [...(widget.filters ?? []), { dimension: 'PROJECT_STATUS', op: 'EQ', value: '' }] })}>Thêm</Button>
                  </div>
                  <ul className="space-y-2">
                    {(widget.filters ?? []).map((f, i) => (
                      <FilterRow key={i} index={i} f={f} dims={dims} label="Lọc widget" onChange={nf => setWidget({ ...widget, filters: (widget.filters ?? []).map((x, k) => (k === i ? nf : x)) })}
                        onRemove={() => setWidget({ ...widget, filters: (widget.filters ?? []).filter((_, k) => k !== i) })} />
                    ))}
                  </ul>
                </div>
              </div>
            )}
          </CardBody>
        </Card>
      </div>
      <CalculationDialog open={calc.open} initial={calc.initial} onClose={() => setCalc({ open: false, initial: null })}
        onSave={c => { setDef(d => ({ ...d, calculations: [...d.calculations.filter(x => x.code !== c.code), c] })); setCalc({ open: false, initial: null }); }} />
      <AiGeneratorDialog open={aiOpen} kind="DASHBOARD" current={def.widgets.some(x => (x.measures ?? []).length > 0) ? def : null}
        onClose={() => { setAiOpen(false); if (params.get('ai')) setParams({}, { replace: true }); }}
        onApply={r => {
          const d = r.dashboard!;
          const x = { ...d, filters: d.filters ?? [], fixedFilters: d.fixedFilters ?? [], calculations: d.calculations ?? [] };
          setDef(x); setSel(x.widgets[0]?.id ?? '');
          if (!name.trim() && r.title) setName(r.title);
          setPreview(Object.fromEntries((r.dashboardPreview?.widgets ?? []).map(s => [s.id, s])));
          setAiOpen(false); if (params.get('ai')) setParams({}, { replace: true });
          toast.success('Đã áp dụng bản nháp của AI. Kiểm tra rồi bấm Lưu.');
        }} />
    </>
  );
}
