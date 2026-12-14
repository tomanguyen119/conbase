import { useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Calculator, Eye, Plus, Save, Search, Trash2 } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, cx, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { FilterRow } from '../../modules/studio/components';
import { SectionView } from '../../modules/studio/report';
import { bucketOptions, defaultParamValues, paramOpLabel, unitLabel } from '../../modules/studio/format';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type {
  ModelDimension, ReportParameter, ReportSection, SectionRun, SectionType, SemanticCalculation, SemanticModelDto, StudioReportDefinition,
} from '../../types/studio';

const typeLabel: Record<SectionType, string> = { KPI: 'Thẻ KPI', TABLE: 'Bảng', MATRIX: 'Ma trận', CHART: 'Biểu đồ', TEXT: 'Văn bản' };
const chartLabel: Record<string, string> = { BAR: 'Cột', LINE: 'Đường', AREA: 'Vùng', PIE: 'Tròn', DONUT: 'Vành khuyên' };
const PARAM_OPS = ['EQ', 'IN', 'BETWEEN', 'GTE', 'LTE', 'LAST_DAYS', 'THIS_MONTH', 'THIS_YEAR'];
const TIME_PARAM_OPS = ['BETWEEN', 'GTE', 'LTE', 'LAST_DAYS', 'THIS_MONTH', 'THIS_YEAR', 'EQ'];

const newId = () => `s${Date.now().toString(36)}${Math.floor(Math.random() * 1000).toString(36)}`;
const blank = (type: SectionType): ReportSection => ({
  id: newId(), type, title: typeLabel[type], measures: [], dimensions: [], columnDimension: null, filters: [], sort: [], limit: null,
  chart: type === 'CHART' ? 'BAR' : null, text: type === 'TEXT' ? '' : null, width: type === 'CHART' ? 'HALF' : 'FULL', showTotals: true,
});
const emptyDef: StudioReportDefinition = { sections: [blank('KPI')], parameters: [], filters: [], calculations: [] };

function CalculationDialog({ open, initial, onClose, onSave }: {
  open: boolean; initial: SemanticCalculation | null; onClose: () => void; onSave: (c: SemanticCalculation) => void;
}) {
  const [c, setC] = useState<SemanticCalculation>({ code: '', label: '', expression: '', unit: 'NUMBER', decimals: 2, nullRule: 'NULL' });
  useEffect(() => { if (open) setC(initial ?? { code: '', label: '', expression: '', unit: 'NUMBER', decimals: 2, nullRule: 'NULL' }); }, [open, initial]);
  const ok = /^[A-Z][A-Z0-9_]{1,49}$/.test(c.code) && c.label.trim() && c.expression.trim();
  return (
    <Modal open={open} onClose={onClose} title={initial ? 'Sửa trường tính' : 'Thêm trường tính'}
      description="Công thức trên các chỉ số (ví dụ [BUDGET_APPROVED] - [COST_COMMITTED]); tính sau khi gộp, kiểm tra khi xem trước và khi lưu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button disabled={!ok} onClick={() => onSave({ ...c, label: c.label.trim(), expression: c.expression.trim() })}>Lưu trường tính</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Mã trường tính" required hint="Chữ in hoa, số, dấu _"><Input value={c.code} disabled={!!initial} onChange={e => setC({ ...c, code: e.target.value.toUpperCase().replace(/[^A-Z0-9_]/g, '') })} /></Field>
        <Field label="Tên hiển thị" required><Input value={c.label} onChange={e => setC({ ...c, label: e.target.value })} /></Field>
        <Field label="Công thức trường tính" required className="sm:col-span-2"><Textarea rows={3} className="font-mono" value={c.expression} onChange={e => setC({ ...c, expression: e.target.value })} /></Field>
        <Field label="Đơn vị trường tính">
          <Select value={c.unit} onChange={e => setC({ ...c, unit: e.target.value })}>{Object.entries(unitLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        </Field>
        <Field label="Số chữ số thập phân">
          <Select value={c.decimals} onChange={e => setC({ ...c, decimals: Number(e.target.value) })}>{[0, 1, 2, 3, 4].map(n => <option key={n} value={n}>{n}</option>)}</Select>
        </Field>
        <Field label="Khi không tính được" className="sm:col-span-2">
          <Select value={c.nullRule} onChange={e => setC({ ...c, nullRule: e.target.value as 'ZERO' | 'NULL' })}>
            <option value="NULL">Để trống (khuyên dùng cho tỷ lệ)</option><option value="ZERO">Tính là 0</option>
          </Select>
        </Field>
      </div>
    </Modal>
  );
}

function ParameterRow({ p, dims, index, onChange, onRemove }: { p: ReportParameter; dims: ModelDimension[]; index: number; onChange: (p: ReportParameter) => void; onRemove: () => void }) {
  const time = dims.find(d => d.dimensionCode === p.dimension)?.dimensionType === 'TIME';
  const ops = time ? TIME_PARAM_OPS : PARAM_OPS.filter(o => ['EQ', 'IN'].includes(o));
  return (
    <li className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-2 lg:grid-cols-[1fr_1fr_1fr_1.2fr_auto_auto] lg:items-end">
      <Field label={`Tên tham số ${index + 1}`}><Input value={p.label} onChange={e => onChange({ ...p, label: e.target.value })} /></Field>
      <Field label="Chiều">
        <Select value={p.dimension} onChange={e => {
          const t = dims.find(d => d.dimensionCode === e.target.value)?.dimensionType === 'TIME';
          onChange({ ...p, dimension: e.target.value, op: t ? 'BETWEEN' : 'IN', defaultValue: null, defaultValue2: null, defaultValues: null });
        }}>{dims.map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}</Select>
      </Field>
      <Field label="Cách lọc">
        <Select value={p.op} onChange={e => onChange({ ...p, op: e.target.value })}>{ops.map(o => <option key={o} value={o}>{paramOpLabel[o]}</option>)}</Select>
      </Field>
      <Field label="Giá trị mặc định" hint={p.op === 'IN' ? 'Phân tách bằng dấu phẩy' : undefined}>
        {p.op === 'IN'
          ? <Input value={(p.defaultValues ?? []).join(', ')} onChange={e => onChange({ ...p, defaultValues: e.target.value.split(',').map(x => x.trim()).filter(Boolean) })} />
          : p.op === 'BETWEEN'
            ? <div className="grid grid-cols-2 gap-1"><Input type="date" aria-label="Từ ngày mặc định" value={p.defaultValue ?? ''} onChange={e => onChange({ ...p, defaultValue: e.target.value || null })} />
                <Input type="date" aria-label="Đến ngày mặc định" value={p.defaultValue2 ?? ''} onChange={e => onChange({ ...p, defaultValue2: e.target.value || null })} /></div>
            : ['THIS_MONTH', 'THIS_YEAR'].includes(p.op) ? <p className="py-2 text-sm text-ink-muted">Không cần</p>
              : <Input type={time && p.op !== 'LAST_DAYS' ? 'date' : 'text'} value={p.defaultValue ?? ''} onChange={e => onChange({ ...p, defaultValue: e.target.value || null })} />}
      </Field>
      <div className="pb-2"><Checkbox label="Bắt buộc" checked={p.required} onChange={v => onChange({ ...p, required: v })} /></div>
      <IconButton label={`Xóa tham số ${index + 1}`} onClick={onRemove} className="self-end"><Trash2 className="h-4 w-4" /></IconButton>
    </li>
  );
}

/** Report builder: report settings (name, parameters, report filters) · data (measures, dimensions, calculations) · page (sections) · section properties. */
export default function StudioReportBuilderPage() {
  const { id } = useParams();
  const editId = id ? Number(id) : null;
  const nav = useNavigate();
  const qc = useQueryClient();
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const existing = useQuery({ queryKey: ['studio-report', editId], queryFn: () => studioApi.report(editId!), enabled: editId != null });
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [isShared, setIsShared] = useState(false);
  const [note, setNote] = useState('');
  const [def, setDef] = useState<StudioReportDefinition>(emptyDef);
  const [sel, setSel] = useState<string>(emptyDef.sections[0]!.id);
  const [search, setSearch] = useState('');
  const [calc, setCalc] = useState<{ open: boolean; initial: SemanticCalculation | null }>({ open: false, initial: null });
  const [preview, setPreview] = useState<Record<string, SectionRun>>({});
  useCrumb(editId ? `/studio/reports/${editId}/edit` : '/studio/reports/new', editId ? 'Sửa báo cáo' : 'Báo cáo mới');

  useEffect(() => {
    const r = existing.data;
    if (!r) return;
    setName(r.reportName); setDescription(r.description ?? ''); setIsShared(r.isShared);
    const d = { ...r.definition, parameters: r.definition.parameters ?? [], filters: r.definition.filters ?? [], calculations: r.definition.calculations ?? [] };
    setDef(d); setSel(d.sections[0]?.id ?? '');
  }, [existing.data]);

  const run = useMutation({
    mutationFn: () => studioApi.previewReport(def, defaultParamValues(def.parameters)),
    onSuccess: r => setPreview(Object.fromEntries(r.sections.map(s => [s.id, s]))),
  });
  const save = useMutation({
    mutationFn: () => {
      const input = { reportName: name.trim(), description: description.trim() || null, definition: def, isShared, changeNote: note.trim() || null };
      return editId ? studioApi.updateReport(editId, { ...input, rowVersion: existing.data!.rowVersion }) : studioApi.createReport(input);
    },
    onSuccess: r => {
      qc.setQueryData(['studio-report', r.id], r);
      qc.invalidateQueries({ queryKey: ['studio-reports'] });
      toast.success(editId ? `Đã lưu phiên bản ${r.version}.` : 'Đã tạo báo cáo.');
      nav(`/studio/reports/${r.id}`);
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
  const dimName = (code: string) => dims.find(d => d.dimensionCode === code)?.displayName ?? code;
  const section = def.sections.find(s => s.id === sel);
  const setSection = (s: ReportSection) => setDef(d => ({ ...d, sections: d.sections.map(x => (x.id === s.id ? s : x)) }));
  const move = (i: number, by: number) => setDef(d => {
    const list = [...d.sections];
    const [x] = list.splice(i, 1);
    list.splice(i + by, 0, x!);
    return { ...d, sections: list };
  });
  const addSection = (t: SectionType) => { const s = blank(t); setDef(d => ({ ...d, sections: [...d.sections, s] })); setSel(s.id); };
  const canAddData = section && section.type !== 'TEXT';
  const addMeasure = (code: string) => section && !(section.measures ?? []).includes(code) && setSection({ ...section, measures: [...(section.measures ?? []), code] });
  const addDim = (code: string) => section && section.type !== 'KPI' && !(section.dimensions ?? []).some(x => x.dimension === code)
    && setSection({ ...section, dimensions: [...(section.dimensions ?? []), { dimension: code, bucket: code === 'TIME' ? 'MONTH' : null }] });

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
      <PageHeader title={editId ? `Sửa báo cáo: ${existing.data?.reportName ?? ''}` : 'Báo cáo mới'}
        subtitle="Dựng báo cáo nhiều phần trên mô hình dữ liệu: thẻ KPI, bảng, ma trận, biểu đồ, văn bản. Người xem chỉ thấy số liệu trong quyền của họ."
        actions={<>
          <Button variant="secondary" icon={<Eye className="h-4 w-4" />} loading={run.isPending} onClick={() => run.mutate()}>Xem trước</Button>
          <Button icon={<Save className="h-4 w-4" />} loading={save.isPending} disabled={!name.trim()} onClick={() => save.mutate()}>{editId ? 'Lưu phiên bản mới' : 'Lưu báo cáo'}</Button>
        </>} />
      {(run.error || save.error) && <Alert tone="danger" className="mb-3">{error(save.error ?? run.error)}</Alert>}

      <Card className="mb-4">
        <CardHeader title="Thiết lập báo cáo" subtitle="Tên, tham số người xem nhập khi chạy, và điều kiện lọc chung cho mọi phần." />
        <CardBody className="space-y-4">
          <div className="grid gap-3 md:grid-cols-[1fr_1.5fr_auto] md:items-end">
            <Field label="Tên báo cáo" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
            <Field label="Mô tả"><Input value={description} maxLength={1000} onChange={e => setDescription(e.target.value)} /></Field>
            <div className="pb-2"><Checkbox label="Chia sẻ toàn công ty" checked={isShared} onChange={setIsShared} disabled={!!existing.data && !existing.data.isOwner} /></div>
          </div>
          {editId && <Field label="Lý do thay đổi" hint="Ghi vào lịch sử phiên bản"><Input value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>}
          <div>
            <div className="mb-2 flex items-center justify-between">
              <h3 className="text-sm font-semibold text-ink">Tham số ({def.parameters.length}/8)</h3>
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={def.parameters.length >= 8}
                onClick={() => setDef(d => ({ ...d, parameters: [...d.parameters, { code: `P${Date.now().toString(36).toUpperCase()}`.slice(0, 30), label: 'Dự án', dimension: 'PROJECT', op: 'IN', required: false }] }))}>Thêm tham số</Button>
            </div>
            {def.parameters.length === 0 ? <p className="text-sm text-ink-muted">Không có tham số – báo cáo luôn chạy với điều kiện cố định.</p> : (
              <ul className="space-y-2">
                {def.parameters.map((p, i) => (
                  <ParameterRow key={p.code} p={p} index={i} dims={dims} onChange={np => setDef(d => ({ ...d, parameters: d.parameters.map((x, k) => (k === i ? np : x)) }))}
                    onRemove={() => setDef(d => ({ ...d, parameters: d.parameters.filter((_, k) => k !== i) }))} />
                ))}
              </ul>
            )}
          </div>
          <div>
            <div className="mb-2 flex items-center justify-between">
              <h3 className="text-sm font-semibold text-ink">Điều kiện lọc chung</h3>
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDef(d => ({ ...d, filters: [...d.filters, { dimension: 'PROJECT_STATUS', op: 'EQ', value: '' }] }))}>Thêm điều kiện chung</Button>
            </div>
            {def.filters.length > 0 && (
              <ul className="space-y-2">
                {def.filters.map((f, i) => (
                  <FilterRow key={i} index={i} f={f} dims={dims} label="Điều kiện chung" onChange={nf => setDef(d => ({ ...d, filters: d.filters.map((x, k) => (k === i ? nf : x)) }))}
                    onRemove={() => setDef(d => ({ ...d, filters: d.filters.filter((_, k) => k !== i) }))} />
                ))}
              </ul>
            )}
          </div>
        </CardBody>
      </Card>

      <div className="grid gap-4 xl:grid-cols-[18rem_1fr_22rem]">
        {/* data */}
        <Card className="order-3 xl:order-1">
          <CardHeader title="Dữ liệu" subtitle={section ? `Thêm vào: ${section.title || typeLabel[section.type]}` : 'Chọn một phần để thêm dữ liệu'} />
          <CardBody className="space-y-4">
            <Input aria-label="Tìm chỉ số" placeholder="Tìm chỉ số…" leading={<Search className="h-4 w-4" />} value={search} onChange={e => setSearch(e.target.value)} />
            <div className="max-h-[22rem] space-y-3 overflow-y-auto pr-1" data-testid="builder-measures">
              {def.calculations.length > 0 && (
                <fieldset>
                  <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">Trường tính của báo cáo</legend>
                  <ul className="space-y-1">
                    {def.calculations.map(c => (
                      <li key={c.code} className="flex items-center justify-between gap-1 text-sm">
                        <span className="min-w-0 truncate" title={c.expression}>{c.label}</span>
                        <span className="flex shrink-0">
                          <IconButton label={`Sửa trường tính ${c.label}`} onClick={() => setCalc({ open: true, initial: c })}><Calculator className="h-4 w-4" /></IconButton>
                          <IconButton label={`Xóa trường tính ${c.label}`} onClick={() => setDef(d => ({ ...d, calculations: d.calculations.filter(x => x.code !== c.code) }))}><Trash2 className="h-4 w-4" /></IconButton>
                          <IconButton label={`Thêm “${c.label}” vào phần`} disabled={!canAddData} onClick={() => addMeasure(c.code)}><Plus className="h-4 w-4" /></IconButton>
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
                          <IconButton label={`Thêm “${x.displayName}” vào phần`} disabled={!canAddData || !x.accessible} onClick={() => addMeasure(x.measureCode)}><Plus className="h-4 w-4" /></IconButton>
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
                    <IconButton label={`Thêm chiều “${d.displayName}”`} disabled={!section || ['KPI', 'TEXT'].includes(section.type)} onClick={() => addDim(d.dimensionCode)}><Plus className="h-4 w-4" /></IconButton>
                  </li>
                ))}
              </ul>
            </fieldset>
          </CardBody>
        </Card>

        {/* page */}
        <div className="order-1 min-w-0 space-y-3 xl:order-2">
          <div className="flex flex-wrap gap-2" role="group" aria-label="Thêm phần">
            {(Object.keys(typeLabel) as SectionType[]).map(t => <Button key={t} size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => addSection(t)}>{typeLabel[t]}</Button>)}
          </div>
          <ol className="grid gap-3 lg:grid-cols-2" aria-label="Các phần của báo cáo">
            {def.sections.map((s, i) => {
              const p = preview[s.id];
              return (
                <li key={s.id} className={cx('min-w-0', s.width === 'HALF' ? 'lg:col-span-1' : 'lg:col-span-2')}>
                  <div className={cx('rounded-xl border bg-white', s.id === sel ? 'border-primary ring-2 ring-primary/40' : 'border-line')}>
                    <div className="flex items-center justify-between gap-2 border-b border-line px-3 py-2">
                      <button type="button" className="min-w-0 truncate text-left text-sm font-semibold text-ink hover:underline" aria-pressed={s.id === sel} onClick={() => setSel(s.id)}>
                        {s.title || 'Phần chưa đặt tên'} <Badge>{typeLabel[s.type]}</Badge>
                      </button>
                      <span className="flex shrink-0">
                        <IconButton label={`Đưa “${s.title}” lên`} disabled={i === 0} onClick={() => move(i, -1)}><ArrowUp className="h-4 w-4" /></IconButton>
                        <IconButton label={`Đưa “${s.title}” xuống`} disabled={i === def.sections.length - 1} onClick={() => move(i, 1)}><ArrowDown className="h-4 w-4" /></IconButton>
                        <IconButton label={`Xóa phần “${s.title}”`} disabled={def.sections.length === 1} onClick={() => { setDef(d => ({ ...d, sections: d.sections.filter(x => x.id !== s.id) })); if (sel === s.id) setSel(def.sections[0]!.id); }}><Trash2 className="h-4 w-4" /></IconButton>
                      </span>
                    </div>
                    <div className="p-3 text-sm">
                      {p ? <SectionView s={{ ...p, title: null }} /> : (
                        <p className="text-ink-muted">
                          {s.type === 'TEXT' ? (s.text || 'Nội dung văn bản…') : [
                            (s.measures ?? []).map(c => measureName.get(c) ?? c).join(', ') || 'Chưa chọn chỉ số',
                            (s.dimensions ?? []).length ? `theo ${(s.dimensions ?? []).map(d => dimName(d.dimension)).join(', ')}` : '',
                            s.columnDimension ? `× ${dimName(s.columnDimension.dimension)}` : '',
                          ].filter(Boolean).join(' ')}
                          {s.type !== 'TEXT' && ' – bấm Xem trước để xem số liệu.'}
                        </p>
                      )}
                    </div>
                  </div>
                </li>
              );
            })}
          </ol>
        </div>

        {/* properties */}
        <Card className="order-2 xl:order-3">
          <CardHeader title="Thuộc tính phần" />
          <CardBody>
            {!section ? <p className="text-sm text-ink-muted">Chọn một phần.</p> : (
              <div className="space-y-3">
                <Field label="Loại phần">
                  <Select value={section.type} onChange={e => {
                    const t = e.target.value as SectionType;
                    setSection({ ...section, type: t, chart: t === 'CHART' ? section.chart ?? 'BAR' : null, columnDimension: t === 'MATRIX' ? section.columnDimension : null,
                      dimensions: t === 'KPI' || t === 'TEXT' ? [] : section.dimensions, measures: t === 'TEXT' ? [] : section.measures, text: t === 'TEXT' ? section.text ?? '' : null });
                  }}>{(Object.keys(typeLabel) as SectionType[]).map(t => <option key={t} value={t}>{typeLabel[t]}</option>)}</Select>
                </Field>
                <Field label="Tiêu đề phần"><Input value={section.title ?? ''} maxLength={200} onChange={e => setSection({ ...section, title: e.target.value })} /></Field>
                <Field label="Độ rộng">
                  <Select value={section.width} onChange={e => setSection({ ...section, width: e.target.value as 'FULL' | 'HALF' })}><option value="FULL">Toàn chiều rộng</option><option value="HALF">Một nửa</option></Select>
                </Field>
                {section.type === 'TEXT' && (
                  <Field label="Nội dung" hint="Văn bản thuần, tối đa 4.000 ký tự"><Textarea rows={6} maxLength={4000} value={section.text ?? ''} onChange={e => setSection({ ...section, text: e.target.value })} /></Field>
                )}
                {section.type === 'CHART' && (
                  <Field label="Loại biểu đồ" hint="Một trục: các chỉ số phải cùng đơn vị">
                    <Select value={section.chart ?? 'BAR'} onChange={e => setSection({ ...section, chart: e.target.value })}>{Object.entries(chartLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
                  </Field>
                )}
                {section.type !== 'TEXT' && (
                  <div>
                    <p className="mb-1 text-sm font-medium text-ink">Chỉ số</p>
                    {(section.measures ?? []).length === 0 ? <p className="text-xs text-ink-muted">Thêm từ khung Dữ liệu.</p> : (
                      <ul className="space-y-1">
                        {(section.measures ?? []).map(c => (
                          <li key={c} className="flex items-center justify-between gap-1 text-sm">
                            <span className="min-w-0 truncate">{measureName.get(c) ?? c}</span>
                            <IconButton label={`Bỏ chỉ số ${measureName.get(c) ?? c}`} onClick={() => setSection({ ...section, measures: (section.measures ?? []).filter(x => x !== c) })}><Trash2 className="h-4 w-4" /></IconButton>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                )}
                {['TABLE', 'MATRIX', 'CHART'].includes(section.type) && (
                  <div>
                    <p className="mb-1 text-sm font-medium text-ink">{section.type === 'MATRIX' ? 'Chiều dòng' : section.type === 'CHART' ? 'Trục phân loại' : 'Chiều'}</p>
                    {(section.dimensions ?? []).length === 0 ? <p className="text-xs text-ink-muted">Thêm từ khung Dữ liệu.</p> : (
                      <ul className="space-y-1">
                        {(section.dimensions ?? []).map((d, i) => (
                          <li key={d.dimension} className="flex items-end gap-1 text-sm">
                            <span className="flex-1 pb-2">{dimName(d.dimension)}</span>
                            {d.dimension === 'TIME' && (
                              <Field label="Nhóm" className="w-24">
                                <Select value={d.bucket ?? 'MONTH'} onChange={e => setSection({ ...section, dimensions: (section.dimensions ?? []).map((x, k) => (k === i ? { ...x, bucket: e.target.value } : x)) })}>
                                  {bucketOptions.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                                </Select>
                              </Field>
                            )}
                            <IconButton label={`Bỏ chiều ${dimName(d.dimension)}`} onClick={() => setSection({ ...section, dimensions: (section.dimensions ?? []).filter((_, k) => k !== i) })}><Trash2 className="h-4 w-4" /></IconButton>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                )}
                {section.type === 'MATRIX' && (
                  <div className="grid grid-cols-[1fr_auto] gap-2">
                    <Field label="Chiều cột">
                      <Select value={section.columnDimension?.dimension ?? ''} onChange={e => setSection({ ...section, columnDimension: e.target.value ? { dimension: e.target.value, bucket: e.target.value === 'TIME' ? 'QUARTER' : null } : null })}>
                        <option value="">— Chọn —</option>
                        {dims.map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}
                      </Select>
                    </Field>
                    {section.columnDimension?.dimension === 'TIME' && (
                      <Field label="Nhóm cột" className="w-24">
                        <Select value={section.columnDimension.bucket ?? 'QUARTER'} onChange={e => setSection({ ...section, columnDimension: { dimension: 'TIME', bucket: e.target.value } })}>
                          {bucketOptions.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                        </Select>
                      </Field>
                    )}
                  </div>
                )}
                {['TABLE', 'MATRIX'].includes(section.type) && (
                  <>
                    <Field label="Sắp xếp theo">
                      <Select value={section.sort?.[0] ? `${section.sort[0].key}|${section.sort[0].desc ? 'd' : 'a'}` : ''}
                        onChange={e => { const [key, dir] = e.target.value.split('|'); setSection({ ...section, sort: key ? [{ key: key!, desc: dir === 'd' }] : [] }); }}>
                        <option value="">Mặc định (theo chiều)</option>
                        {(section.measures ?? []).flatMap(c => [<option key={`${c}d`} value={`${c}|d`}>{measureName.get(c) ?? c} – giảm dần</option>, <option key={`${c}a`} value={`${c}|a`}>{measureName.get(c) ?? c} – tăng dần</option>])}
                      </Select>
                    </Field>
                    <div className="grid grid-cols-2 gap-2">
                      <Field label="Số dòng tối đa"><Input inputMode="numeric" value={section.limit ?? ''} onChange={e => setSection({ ...section, limit: e.target.value ? Number(e.target.value.replace(/\D/g, '')) || null : null })} /></Field>
                      {section.type === 'TABLE' && <div className="self-end pb-2"><Checkbox label="Dòng tổng" checked={section.showTotals} onChange={v => setSection({ ...section, showTotals: v })} /></div>}
                    </div>
                  </>
                )}
                {section.type !== 'TEXT' && (
                  <div>
                    <div className="mb-1 flex items-center justify-between">
                      <p className="text-sm font-medium text-ink">Lọc riêng phần này</p>
                      <Button size="sm" variant="ghost" icon={<Plus className="h-4 w-4" />} onClick={() => setSection({ ...section, filters: [...(section.filters ?? []), { dimension: 'PROJECT', op: 'EQ', value: '' }] })}>Thêm</Button>
                    </div>
                    <ul className="space-y-2">
                      {(section.filters ?? []).map((f, i) => (
                        <FilterRow key={i} index={i} f={f} dims={dims} label="Lọc phần" onChange={nf => setSection({ ...section, filters: (section.filters ?? []).map((x, k) => (k === i ? nf : x)) })}
                          onRemove={() => setSection({ ...section, filters: (section.filters ?? []).filter((_, k) => k !== i) })} />
                      ))}
                    </ul>
                  </div>
                )}
              </div>
            )}
          </CardBody>
        </Card>
      </div>

      <CalculationDialog open={calc.open} initial={calc.initial} onClose={() => setCalc({ open: false, initial: null })}
        onSave={c => {
          setDef(d => ({ ...d, calculations: d.calculations.some(x => x.code === c.code) ? d.calculations.map(x => (x.code === c.code ? c : x)) : [...d.calculations, c] }));
          setCalc({ open: false, initial: null });
        }} />
    </>
  );
}
