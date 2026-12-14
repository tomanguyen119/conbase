import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowRight, CheckCircle2, History, Lock, Pencil, Plus, Power, Trash2, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Tabs, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { useDebounce } from '../../hooks/useDebounce';
import { useListState } from '../../hooks/useListState';
import { opLabel, opsFor } from '../../modules/analytics/spec';
import { definitionText, kindLabel, roleLabel, unitLabel } from '../../modules/studio/format';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import type { QueryFilter } from '../../types/analytics';
import type { FormulaCheck, MeasureInput, ModelField, ModelMeasure, ModelSource, QueryLogRow, SemanticModelDto } from '../../types/studio';
import { fmtDateTime } from '../../utils/format';

const AGGS: [string, string][] = [['SUM', 'Tổng'], ['COUNT', 'Đếm dòng'], ['COUNT_DISTINCT', 'Đếm khác nhau'], ['AVG', 'Trung bình'], ['MIN', 'Nhỏ nhất'], ['MAX', 'Lớn nhất']];
const blank: MeasureInput = { measureCode: '', displayName: '', description: '', kind: 'FORMULA', expression: '', unit: 'MONEY', decimalPlaces: 0, nullRule: 'ZERO', filters: [] };

function errorText(e: unknown) {
  if (e instanceof HttpError) {
    const details = e.error.details ? Object.values(e.error.details).flat() : [];
    return details.length ? details.join(' ') : e.message;
  }
  return 'Không lưu được.';
}

function MeasureEditor({ model, editing, onClose }: { model: SemanticModelDto; editing: ModelMeasure | null; onClose: (saved?: ModelMeasure) => void }) {
  const [v, setV] = useState<MeasureInput>(() => editing ? {
    measureCode: editing.measureCode, displayName: editing.displayName, description: editing.description, kind: editing.kind, sourceCode: editing.sourceCode,
    fieldCode: editing.fieldCode, aggregate: editing.aggregate, filters: editing.filters, expression: editing.expression, unit: editing.unit,
    decimalPlaces: editing.decimalPlaces, nullRule: editing.nullRule, scopeNote: editing.scopeNote, rowVersion: editing.rowVersion,
  } : blank);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [check, setCheck] = useState<FormulaCheck | null>(null);
  const expr = useDebounce(v.expression ?? '', 400);
  useEffect(() => {
    if (v.kind !== 'FORMULA' || !expr.trim()) { setCheck(null); return; }
    let live = true;
    studioApi.checkFormula(expr, v.measureCode || undefined).then(r => live && setCheck(r)).catch(() => live && setCheck(null));
    return () => { live = false; };
  }, [expr, v.kind, v.measureCode]);

  const source = model.sources.find(s => s.sourceCode === v.sourceCode);
  const field = source?.fields.find(f => f.fieldCode === v.fieldCode);
  const filters = v.filters ?? [];
  const set = (p: Partial<MeasureInput>) => setV(s => ({ ...s, ...p }));
  const usable = model.measures.filter(m => m.status === 'ACTIVE' && m.measureCode !== v.measureCode);

  const save = async () => {
    setBusy(true); setError(null);
    try {
      const body: MeasureInput = v.kind === 'FORMULA'
        ? { ...v, sourceCode: null, fieldCode: null, aggregate: null, filters: null }
        : { ...v, expression: null, fieldCode: v.fieldCode || '*' };
      const saved = editing ? await studioApi.updateMeasure(editing.id, body) : await studioApi.createMeasure(body);
      toast.success(editing ? `Đã lưu phiên bản ${saved.version}.` : 'Đã tạo chỉ số.');
      onClose(saved);
    } catch (e) { setError(errorText(e)); } finally { setBusy(false); }
  };

  return (
    <Modal open onClose={() => onClose()} size="lg" title={editing ? `Sửa chỉ số ${editing.measureCode}` : 'Tạo chỉ số / công thức'}
      description="Định nghĩa thống nhất cho mọi báo cáo, bảng điều khiển và AI. Mỗi lần sửa tạo một phiên bản mới; số liệu cũ vẫn giải thích được."
      footer={<><Button variant="secondary" onClick={() => onClose()}>Hủy</Button><Button loading={busy} onClick={save} disabled={v.kind === 'FORMULA' && check?.valid === false}>Lưu</Button></>}>
      <div className="space-y-4">
        {error && <Alert tone="danger">{error}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Loại" required>
            <Select value={v.kind} disabled={!!editing} onChange={e => set({ kind: e.target.value as 'BASE' | 'FORMULA' })}>
              <option value="FORMULA">Công thức trên các chỉ số</option>
              <option value="BASE">Chỉ số gốc (tổng hợp một trường)</option>
            </Select>
          </Field>
          <Field label="Mã chỉ số" required hint="Chữ in hoa, số, dấu _ – không đổi sau khi tạo">
            <Input value={v.measureCode} disabled={!!editing} onChange={e => set({ measureCode: e.target.value.toUpperCase().replace(/[^A-Z0-9_]/g, '_') })} />
          </Field>
          <Field label="Tên hiển thị" required className="sm:col-span-2"><Input value={v.displayName} onChange={e => set({ displayName: e.target.value })} /></Field>
          <Field label="Định nghĩa nghiệp vụ" required className="sm:col-span-2" hint="Nói rõ chỉ số tính gì, gồm và không gồm những gì (tối thiểu 10 ký tự).">
            <Textarea rows={2} value={v.description} onChange={e => set({ description: e.target.value })} />
          </Field>
        </div>

        {v.kind === 'FORMULA' ? (
          <div className="space-y-2">
            <Field label="Công thức" required hint="Tham chiếu chỉ số bằng [MÃ]. Hàm: IF, ROUND, ABS, MIN, MAX, COALESCE, DIVIDE, PCT. Không có SQL, không chạy mã.">
              <Textarea rows={3} className="font-mono" value={v.expression ?? ''} onChange={e => set({ expression: e.target.value })} />
            </Field>
            <Field label="Chèn chỉ số">
              <Select value="" onChange={e => e.target.value && set({ expression: `${v.expression ?? ''}[${e.target.value}]` })}>
                <option value="">— Chọn để chèn vào công thức —</option>
                {usable.map(m => <option key={m.measureCode} value={m.measureCode}>{m.displayName} [{m.measureCode}]</option>)}
              </Select>
            </Field>
            {check && (check.valid
              ? <Alert tone="success"><span className="inline-flex items-center gap-1"><CheckCircle2 className="h-4 w-4" aria-hidden />Hợp lệ.</span> Thứ tự tính: <code>{check.canonical}</code>. Thành phần gốc: {check.baseMeasures.join(', ')} – nguồn: {check.sources.join(', ')}.</Alert>
              : <Alert tone="danger"><span className="inline-flex items-center gap-1"><XCircle className="h-4 w-4" aria-hidden />{check.error}</span></Alert>)}
          </div>
        ) : (
          <div className="space-y-3">
            <div className="grid gap-3 sm:grid-cols-3">
              <Field label="Nguồn dữ liệu" required>
                <Select value={v.sourceCode ?? ''} disabled={!!editing} onChange={e => set({ sourceCode: e.target.value, fieldCode: '*', aggregate: 'COUNT', filters: [] })}>
                  <option value="">— Chọn nguồn —</option>
                  {model.sources.filter(s => s.accessible).map(s => <option key={s.sourceCode} value={s.sourceCode}>{s.displayName}</option>)}
                </Select>
              </Field>
              <Field label="Trường">
                <Select value={v.fieldCode ?? '*'} disabled={!source} onChange={e => set({ fieldCode: e.target.value, aggregate: e.target.value === '*' ? 'COUNT' : source?.fields.find(f => f.fieldCode === e.target.value)?.aggregates[0] ?? null })}>
                  <option value="*">Số dòng</option>
                  {source?.fields.filter(f => f.aggregates.length > 0).map(f => <option key={f.fieldCode} value={f.fieldCode}>{f.displayName}{f.sensitive ? ' (nhạy cảm)' : ''}</option>)}
                </Select>
              </Field>
              <Field label="Phép tổng hợp" required>
                <Select value={v.aggregate ?? ''} disabled={!source} onChange={e => set({ aggregate: e.target.value })}>
                  {AGGS.filter(([a]) => (v.fieldCode ?? '*') === '*' ? a === 'COUNT' : field?.aggregates.includes(a)).map(([a, l]) => <option key={a} value={a}>{l}</option>)}
                </Select>
              </Field>
            </div>
            {source && (
              <fieldset className="space-y-2">
                <legend className="text-sm font-medium text-ink">Điều kiện cố định của chỉ số</legend>
                {source.grain && <p className="text-xs text-ink-muted">{source.grain}.</p>}
                {filters.map((f, i) => <FixedFilter key={i} source={source} f={f} index={i}
                  onChange={nf => set({ filters: filters.map((x, k) => (k === i ? nf : x)) })} onRemove={() => set({ filters: filters.filter((_, k) => k !== i) })} />)}
                <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => set({ filters: [...filters, { field: source.fields.find(x => x.filterable)?.fieldCode ?? '', op: 'EQ', value: '' }] })}>Thêm điều kiện</Button>
              </fieldset>
            )}
          </div>
        )}

        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Đơn vị" required>
            <Select value={v.unit} onChange={e => set({ unit: e.target.value })}>{Object.entries(unitLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select>
          </Field>
          <Field label="Số chữ số thập phân"><Input type="number" min={0} max={6} value={v.decimalPlaces} onChange={e => set({ decimalPlaces: Number(e.target.value) })} /></Field>
          <Field label="Khi không có dữ liệu">
            <Select value={v.nullRule} onChange={e => set({ nullRule: e.target.value })}>
              <option value="ZERO">Tính là 0</option><option value="NULL">Để trống (không tính được)</option>
            </Select>
          </Field>
          <Field label="Phạm vi áp dụng / ghi chú" className="sm:col-span-3"><Input value={v.scopeNote ?? ''} onChange={e => set({ scopeNote: e.target.value })} /></Field>
          {editing && <Field label="Lý do thay đổi" className="sm:col-span-3"><Input value={v.changeNote ?? ''} onChange={e => set({ changeNote: e.target.value })} /></Field>}
        </div>
      </div>
    </Modal>
  );
}

function FixedFilter({ source, f, index, onChange, onRemove }: { source: ModelSource; f: QueryFilter; index: number; onChange: (f: QueryFilter) => void; onRemove: () => void }) {
  const fld = source.fields.find(x => x.fieldCode === f.field);
  const list = f.op === 'IN' || f.op === 'NOT_IN';
  return (
    <div className="grid grid-cols-[1fr_1fr_1fr_auto] items-end gap-2">
      <Field label={`Trường điều kiện ${index + 1}`}>
        <Select value={f.field} onChange={e => onChange({ field: e.target.value, op: 'EQ', value: '' })}>
          {source.fields.filter(x => x.filterable).map(x => <option key={x.fieldCode} value={x.fieldCode}>{x.displayName}</option>)}
        </Select>
      </Field>
      <Field label="Phép so sánh">
        <Select value={f.op} onChange={e => onChange({ ...f, op: e.target.value })}>{opsFor(fld?.dataType ?? 'STRING').map(o => <option key={o} value={o}>{opLabel[o] ?? o}</option>)}</Select>
      </Field>
      <Field label={list ? 'Giá trị (phẩy)' : 'Giá trị'}>
        <Input value={list ? (f.values ?? []).join(', ') : f.value ?? ''}
          onChange={e => onChange(list ? { ...f, values: e.target.value.split(',').map(s => s.trim()).filter(Boolean) } : { ...f, value: e.target.value })} />
      </Field>
      <IconButton label={`Xóa điều kiện ${index + 1}`} onClick={onRemove}><Trash2 className="h-4 w-4" /></IconButton>
    </div>
  );
}

function VersionsDialog({ measure, onClose }: { measure: ModelMeasure; onClose: () => void }) {
  const q = useQuery({ queryKey: ['measure-versions', measure.id], queryFn: () => studioApi.versions(measure.id) });
  return (
    <Modal open onClose={onClose} title={`Lịch sử ${measure.displayName}`} description="Mỗi phiên bản giữ nguyên định nghĩa đã dùng để tính số liệu tại thời điểm đó." size="lg">
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : (
        <ol className="space-y-3">
          {q.data!.map(v => (
            <li key={v.version} className="rounded-lg border border-line p-3 text-sm">
              <p className="font-medium text-ink">Phiên bản {v.version} · {fmtDateTime(v.changedAt)}{v.changedBy ? ` · ${v.changedBy}` : ''}</p>
              {v.changeNote && <p className="text-ink-muted">{v.changeNote}</p>}
              <pre className="mt-2 overflow-x-auto rounded bg-slate-50 p-2 text-xs">{JSON.stringify(v.definition, null, 2)}</pre>
            </li>
          ))}
        </ol>
      )}
    </Modal>
  );
}

function MeasuresTab({ model, onChanged }: { model: SemanticModelDto; onChanged: () => void }) {
  const [search, setSearch] = useState('');
  const [kind, setKind] = useState('');
  const [editing, setEditing] = useState<ModelMeasure | 'new' | null>(null);
  const [history, setHistory] = useState<ModelMeasure | null>(null);
  const can = model.capabilities.manageModel;
  const q = search.trim().toLowerCase();
  const rows = model.measures.filter(m => (!kind || m.kind === kind) && (!q || m.displayName.toLowerCase().includes(q) || m.measureCode.toLowerCase().includes(q)));
  const toggle = async (m: ModelMeasure) => {
    try {
      await studioApi.setMeasureStatus(m.id, m.status !== 'ACTIVE', m.rowVersion);
      toast.success(m.status === 'ACTIVE' ? 'Đã ngừng sử dụng chỉ số.' : 'Đã dùng lại chỉ số.');
      onChanged();
    } catch (e) { toast.error(errorText(e)); }
  };
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <Field label="Tìm" className="w-64"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên hoặc mã chỉ số" /></Field>
        <Field label="Loại" className="w-48">
          <Select value={kind} onChange={e => setKind(e.target.value)}><option value="">Tất cả</option><option value="BASE">Chỉ số gốc</option><option value="FORMULA">Công thức</option></Select>
        </Field>
        <div className="flex-1" />
        {can && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setEditing('new')}>Tạo chỉ số</Button>}
      </div>
      <div className="overflow-x-auto rounded-lg border border-line">
        <table className="w-full text-sm" data-testid="measure-table">
          <caption className="sr-only">Danh mục chỉ số và công thức</caption>
          <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted">
            <tr><th scope="col" className="px-3 py-2.5">Chỉ số</th><th scope="col" className="px-3 py-2.5">Cách tính</th><th scope="col" className="hidden px-3 py-2.5 md:table-cell">Đơn vị</th>
              <th scope="col" className="px-3 py-2.5">Phiên bản</th><th scope="col" className="px-3 py-2.5"><span className="sr-only">Thao tác</span></th></tr>
          </thead>
          <tbody className="divide-y divide-line">
            {rows.map(m => (
              <tr key={m.id} className={m.status === 'RETIRED' ? 'opacity-60' : ''}>
                <td className="px-3 py-2 align-top">
                  <p className="font-medium text-ink">{m.displayName}</p>
                  <p className="font-mono text-xs text-ink-muted">{m.measureCode}</p>
                  <div className="mt-1 flex flex-wrap gap-1">
                    <Badge tone={m.kind === 'FORMULA' ? 'primary' : 'neutral'}>{kindLabel[m.kind]}</Badge>
                    {m.isSystem && <Badge tone="info"><Lock className="mr-1 inline h-3 w-3" aria-hidden />Hệ thống</Badge>}
                    {m.status === 'RETIRED' && <Badge tone="warning">Ngừng sử dụng</Badge>}
                    {m.sensitive && <Badge tone="danger">Nhạy cảm</Badge>}
                    {!m.accessible && <Badge tone="warning">Không có quyền nguồn</Badge>}
                  </div>
                </td>
                <td className="max-w-md px-3 py-2 align-top">
                  <p className="text-ink">{m.description}</p>
                  <p className="mt-1 break-words font-mono text-xs text-ink-muted">{definitionText(m)}</p>
                </td>
                <td className="hidden px-3 py-2 align-top md:table-cell">{unitLabel[m.unit]}</td>
                <td className="px-3 py-2 align-top tabular-nums">v{m.version}</td>
                <td className="px-3 py-2 align-top">
                  <div className="flex justify-end gap-1">
                    {m.accessible && m.status === 'ACTIVE' && <Link to={`/studio/explore?m=${m.measureCode}&d=PROJECT`} aria-label={`Phân tích ${m.displayName}`} title="Phân tích"
                      className="inline-flex h-10 w-10 items-center justify-center rounded-lg text-ink-muted hover:bg-slate-100 hover:text-ink"><ArrowRight className="h-4 w-4" /></Link>}
                    <IconButton label={`Lịch sử ${m.displayName}`} onClick={() => setHistory(m)}><History className="h-4 w-4" /></IconButton>
                    {can && !m.isSystem && <>
                      <IconButton label={`Sửa ${m.displayName}`} onClick={() => setEditing(m)}><Pencil className="h-4 w-4" /></IconButton>
                      <IconButton label={m.status === 'ACTIVE' ? `Ngừng dùng ${m.displayName}` : `Dùng lại ${m.displayName}`} onClick={() => toggle(m)}><Power className="h-4 w-4" /></IconButton>
                    </>}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {rows.length === 0 && <EmptyState title="Không có chỉ số phù hợp" />}
      </div>
      {editing && <MeasureEditor model={model} editing={editing === 'new' ? null : editing} onClose={saved => { setEditing(null); if (saved) onChanged(); }} />}
      {history && <VersionsDialog measure={history} onClose={() => setHistory(null)} />}
    </div>
  );
}

function SensitivityControl({ f, onChanged }: { f: ModelField; onChanged: () => void }) {
  const value = f.hasTenantPolicy ? (f.sensitive ? 'yes' : 'no') : 'default';
  const change = async (next: string) => {
    try {
      await studioApi.setFieldPolicy(f.id, next === 'default' ? null : next === 'yes');
      toast.success('Đã cập nhật mức nhạy cảm của trường.');
      onChanged();
    } catch (e) { toast.error(errorText(e)); }
  };
  return (
    <Select aria-label={`Mức nhạy cảm của ${f.displayName}`} value={value} onChange={e => change(e.target.value)} className="h-8 text-xs">
      <option value="default">Mặc định ({f.sensitiveDefault ? 'nhạy cảm' : 'thường'})</option>
      <option value="yes">Nhạy cảm</option>
      <option value="no">Không nhạy cảm</option>
    </Select>
  );
}

function SourcesTab({ model, onChanged }: { model: SemanticModelDto; onChanged: () => void }) {
  const [open, setOpen] = useState<string | null>(null);
  return (
    <ul className="space-y-2">
      {model.sources.map(s => (
        <li key={s.sourceCode}>
          <Card>
            <button type="button" className="flex w-full items-start justify-between gap-3 p-4 text-left" aria-expanded={open === s.sourceCode}
              onClick={() => setOpen(o => (o === s.sourceCode ? null : s.sourceCode))}>
              <span>
                <span className="block font-medium text-ink">{s.displayName} {!s.accessible && <Badge tone="warning">Không có quyền</Badge>}</span>
                <span className="block text-sm text-ink-muted">{s.description}</span>
                <span className="block text-xs text-ink-muted">{s.grain}{s.viewName ? ` · ${s.viewName} · quyền ${s.requiredPermission}` : ''}</span>
              </span>
              <Badge>{s.fields.length} trường</Badge>
            </button>
            {open === s.sourceCode && (
              <CardBody className="overflow-x-auto border-t border-line">
                <table className="w-full text-sm">
                  <caption className="sr-only">Trường của {s.displayName}</caption>
                  <thead className="text-left text-xs uppercase text-ink-muted"><tr><th scope="col" className="py-2 pr-3">Trường</th><th scope="col" className="py-2 pr-3">Vai trò</th>
                    <th scope="col" className="py-2 pr-3">Kiểu</th><th scope="col" className="py-2 pr-3">Tổng hợp</th><th scope="col" className="py-2">Nhạy cảm</th></tr></thead>
                  <tbody className="divide-y divide-line">
                    {s.fields.map(f => (
                      <tr key={f.fieldCode}>
                        <td className="py-2 pr-3"><p className="text-ink">{f.displayName}</p><p className="font-mono text-xs text-ink-muted">{f.fieldCode}</p></td>
                        <td className="py-2 pr-3">{roleLabel[f.role]}</td>
                        <td className="py-2 pr-3">{f.dataType}</td>
                        <td className="py-2 pr-3 text-xs">{f.aggregates.join(', ') || '—'}</td>
                        <td className="py-2">{model.capabilities.manageFields ? <SensitivityControl f={f} onChanged={onChanged} /> : f.sensitive ? <Badge tone="danger">Nhạy cảm</Badge> : '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </CardBody>
            )}
          </Card>
        </li>
      ))}
    </ul>
  );
}

function DimensionsTab({ model }: { model: SemanticModelDto }) {
  return (
    <div className="grid gap-3 md:grid-cols-2">
      {model.dimensions.map(d => (
        <Card key={d.dimensionCode}>
          <CardHeader title={d.displayName} subtitle={d.description ?? undefined}
            actions={<>{d.dimensionType === 'TIME' && <Badge tone="info">Thời gian: {d.hierarchy}</Badge>}{!d.isSystem && <Badge>Của doanh nghiệp</Badge>}</>} />
          <CardBody>
            <p className="mb-2 text-xs text-ink-muted">Trường mang chiều này trong từng nguồn{d.homeSource ? ` · các nguồn khác nối qua quan hệ với ${model.sources.find(s => s.sourceCode === d.homeSource)?.displayName}` : ''}:</p>
            <ul className="space-y-1 text-sm">
              {d.bindings.map(b => (
                <li key={b.sourceCode} className="flex justify-between gap-2"><span>{b.sourceName}</span><span className="font-mono text-xs text-ink-muted">{b.note ?? b.keyField}{b.labelField ? ` → ${b.labelField}` : ''}</span></li>
              ))}
            </ul>
          </CardBody>
        </Card>
      ))}
    </div>
  );
}

function RelationshipsTab({ model }: { model: SemanticModelDto }) {
  const name = (c: string) => model.sources.find(s => s.sourceCode === c)?.displayName ?? c;
  return (
    <Card>
      <CardHeader title="Quan hệ được duyệt" subtitle="Chỉ các quan hệ này được dùng để tra cứu chiều; không nối hai bảng số liệu với nhau (tránh nhân đôi số)." />
      <CardBody className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">Quan hệ giữa các nguồn dữ liệu</caption>
          <thead className="text-left text-xs uppercase text-ink-muted"><tr><th scope="col" className="py-2 pr-3">Từ</th><th scope="col" className="py-2 pr-3">Đến</th><th scope="col" className="py-2 pr-3">Kiểu</th><th scope="col" className="py-2">Mô tả</th></tr></thead>
          <tbody className="divide-y divide-line">
            {model.relationships.map(r => (
              <tr key={r.id}>
                <td className="py-2 pr-3">{name(r.fromSource)} <span className="font-mono text-xs text-ink-muted">.{r.fromField}</span></td>
                <td className="py-2 pr-3">{name(r.toSource)} <span className="font-mono text-xs text-ink-muted">.{r.toField}</span></td>
                <td className="py-2 pr-3"><Badge>{r.cardinality === 'MANY_TO_ONE' ? 'Nhiều – một' : r.cardinality}</Badge></td>
                <td className="py-2 text-ink-muted">{r.description}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </CardBody>
    </Card>
  );
}

const outcomeTone: Record<string, 'success' | 'warning' | 'danger' | 'neutral'> = { OK: 'success', TRUNCATED: 'warning', DENIED: 'danger', INVALID: 'warning', ERROR: 'danger', TIMEOUT: 'danger' };
const outcomeLabel: Record<string, string> = { OK: 'Thành công', TRUNCATED: 'Bị cắt bớt', DENIED: 'Bị từ chối', INVALID: 'Không hợp lệ', ERROR: 'Lỗi', TIMEOUT: 'Quá thời gian' };

function LogTab() {
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['studio-log', params], queryFn: () => studioApi.queryLog(params), placeholderData: keepPreviousData });
  const columns: Column<QueryLogRow>[] = [
    { key: 'at', header: 'Thời điểm', cell: r => fmtDateTime(r.createdAt) },
    { key: 'user', header: 'Người chạy', cell: r => r.userName, hideBelow: 'md' },
    { key: 'what', header: 'Chỉ số · chiều', cell: r => <span className="font-mono text-xs">{r.measures}{r.dimensions ? ` · ${r.dimensions}` : ''}</span> },
    { key: 'outcome', header: 'Kết quả', cell: r => <span title={r.errorMessage ?? undefined}><Badge tone={outcomeTone[r.outcome] ?? 'neutral'}>{outcomeLabel[r.outcome] ?? r.outcome}</Badge></span> },
    { key: 'perf', header: 'Dòng · ms', cell: r => `${r.resultRows} · ${r.durationMs}`, align: 'right', hideBelow: 'lg' },
  ];
  return (
    <DataTable caption="Nhật ký truy vấn" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
      onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
      empty={<EmptyState title="Chưa có lượt chạy" description="Mỗi lần phân tích được ghi lại kèm kết quả kiểm tra quyền." />}
      mobileCard={r => <div><p className="font-mono text-xs">{r.measures}</p><p className="text-xs text-ink-muted">{fmtDateTime(r.createdAt)} · {outcomeLabel[r.outcome] ?? r.outcome}</p></div>} />
  );
}

/** The semantic layer as business users see it: KPI / formula registry, dimensions, sources with meaning, approved relationships, execution log. */
export default function ModelPage() {
  const [params, setParams] = useSearchParams();
  const tab = params.get('tab') ?? 'measures';
  const qc = useQueryClient();
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model });
  const counts = useMemo(() => model.data && ({ measures: model.data.measures.length, dims: model.data.dimensions.length, sources: model.data.sources.length }), [model.data]);
  if (model.isLoading) return <PageLoader />;
  if (model.error) return <ErrorState error={model.error} onRetry={() => model.refetch()} />;
  const m = model.data!;
  const refresh = () => void qc.invalidateQueries({ queryKey: ['studio-model'] });
  return (
    <>
      <PageHeader title="Mô hình dữ liệu & chỉ số" subtitle="Một định nghĩa cho mỗi con số: doanh thu ghi nhận khác giá trị hợp đồng, chi phí thực tế khác chi phí cam kết, đã thu khác phải thu." />
      <Tabs idPrefix="model" value={tab} onChange={k => setParams({ tab: k }, { replace: true })} items={[
        { key: 'measures', label: 'Chỉ số & công thức', count: counts?.measures },
        { key: 'dimensions', label: 'Chiều phân tích', count: counts?.dims },
        { key: 'sources', label: 'Nguồn & trường', count: counts?.sources },
        { key: 'relationships', label: 'Quan hệ' },
        { key: 'log', label: 'Nhật ký truy vấn' },
      ]} />
      <div className="mt-4" role="tabpanel" id={`model-panel-${tab}`} aria-labelledby={`model-${tab}`}>
        {tab === 'measures' && <MeasuresTab model={m} onChanged={refresh} />}
        {tab === 'dimensions' && <DimensionsTab model={m} />}
        {tab === 'sources' && <SourcesTab model={m} onChanged={refresh} />}
        {tab === 'relationships' && <RelationshipsTab model={m} />}
        {tab === 'log' && <LogTab />}
      </div>
    </>
  );
}
