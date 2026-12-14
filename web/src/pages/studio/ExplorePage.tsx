import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery } from '@tanstack/react-query';
import { BarChart3, Info, Play, Plus, Search, Table2, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, PageLoader, Select, cx } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ResultView } from '../../modules/analytics/ResultView';
import { opLabel } from '../../modules/analytics/spec';
import { bucketOptions, formatCellOf, kindLabel, toChartResult, unitLabel } from '../../modules/studio/format';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import type { ModelDimension, ModelMeasure, SemanticDimensionRef, SemanticFilter, SemanticResult } from '../../types/studio';

const TEXT_OPS = ['EQ', 'NE', 'IN', 'NOT_IN', 'CONTAINS', 'STARTS_WITH', 'IS_NULL', 'NOT_NULL'];
const TIME_OPS = ['THIS_YEAR', 'THIS_MONTH', 'LAST_DAYS', 'BETWEEN', 'GTE', 'LTE', 'EQ'];
const MAX_MEASURES = 12;

function FilterRow({ f, dims, onChange, onRemove, index }: { f: SemanticFilter; dims: ModelDimension[]; onChange: (f: SemanticFilter) => void; onRemove: () => void; index: number }) {
  const dim = dims.find(d => d.dimensionCode === f.dimension);
  const time = dim?.dimensionType === 'TIME';
  const ops = time ? TIME_OPS : TEXT_OPS;
  const arity = ['IS_NULL', 'NOT_NULL', 'THIS_MONTH', 'THIS_YEAR'].includes(f.op) ? 0 : f.op === 'BETWEEN' ? 2 : ['IN', 'NOT_IN'].includes(f.op) ? 'list' : 1;
  return (
    <li className="grid grid-cols-[1fr_auto] gap-2 rounded-lg border border-line p-2 sm:grid-cols-[1fr_1fr_1.4fr_auto] sm:items-end">
      <Field label={`Chiều lọc ${index + 1}`}>
        <Select value={f.dimension} onChange={e => {
          const d = dims.find(x => x.dimensionCode === e.target.value);
          onChange({ dimension: e.target.value, op: d?.dimensionType === 'TIME' ? 'THIS_YEAR' : 'EQ' });
        }}>
          {dims.map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}
        </Select>
      </Field>
      <div className="sm:hidden" />
      <Field label="Phép so sánh">
        <Select value={f.op} onChange={e => onChange({ dimension: f.dimension, op: e.target.value })}>
          {ops.map(o => <option key={o} value={o}>{opLabel[o] ?? o}</option>)}
        </Select>
      </Field>
      <div className="col-span-2 sm:col-span-1">
        {arity === 1 && (
          <Field label={f.op === 'LAST_DAYS' ? 'Số ngày' : 'Giá trị'}>
            <Input type={time && f.op !== 'LAST_DAYS' ? 'date' : 'text'} inputMode={f.op === 'LAST_DAYS' ? 'numeric' : undefined} value={f.value ?? ''}
              onChange={e => onChange({ ...f, value: e.target.value })} />
          </Field>
        )}
        {arity === 2 && (
          <div className="grid grid-cols-2 gap-2">
            <Field label="Từ ngày"><Input type="date" value={f.value ?? ''} onChange={e => onChange({ ...f, value: e.target.value })} /></Field>
            <Field label="Đến ngày"><Input type="date" value={f.value2 ?? ''} onChange={e => onChange({ ...f, value2: e.target.value })} /></Field>
          </div>
        )}
        {arity === 'list' && (
          <Field label="Các giá trị" hint="Phân tách bằng dấu phẩy">
            <Input value={(f.values ?? []).join(', ')} onChange={e => onChange({ ...f, values: e.target.value.split(',').map(s => s.trim()).filter(Boolean) })} />
          </Field>
        )}
      </div>
      <IconButton label={`Xóa điều kiện lọc ${index + 1}`} onClick={onRemove} className="self-end"><Trash2 className="h-4 w-4" /></IconButton>
    </li>
  );
}

function ResultTable({ r }: { r: SemanticResult }) {
  const cols = r.columns;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid="studio-result">
        <caption className="sr-only">Kết quả phân tích</caption>
        <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted">
          <tr>{cols.map(c => <th key={c.key} scope="col" className={cx('whitespace-nowrap px-3 py-2.5', c.kind === 'MEASURE' && 'text-right')}>{c.label}</th>)}</tr>
        </thead>
        <tbody className="divide-y divide-line">
          {r.rows.map((row, i) => (
            <tr key={i}>
              {cols.map(c => {
                const v = row[r.columns.indexOf(c)] ?? null;
                return <td key={c.key} className={cx('px-3 py-2', c.kind === 'MEASURE' ? 'text-right tabular-nums' : '', v == null && 'text-ink-muted')}>{formatCellOf(v, c)}</td>;
              })}
            </tr>
          ))}
        </tbody>
        {r.totals && (
          <tfoot className="border-t-2 border-line bg-slate-50 font-semibold">
            <tr>
              {cols.map((c, i) => (
                <td key={c.key} className={cx('px-3 py-2', c.kind === 'MEASURE' && 'text-right tabular-nums')}>
                  {c.kind === 'MEASURE' ? formatCellOf(r.totals![r.columns.indexOf(c)] ?? null, c) : i === 0 ? 'Tổng cộng' : ''}
                </td>
              ))}
            </tr>
          </tfoot>
        )}
      </table>
    </div>
  );
}

function Lineage({ r }: { r: SemanticResult }) {
  return (
    <ul className="space-y-3 text-sm" aria-label="Nguồn gốc số liệu">
      {r.lineage.map(l => (
        <li key={l.measureCode} className="rounded-lg border border-line p-3">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium text-ink">{l.name}</span>
            <Badge tone={l.kind === 'FORMULA' ? 'primary' : 'neutral'}>{kindLabel[l.kind]}</Badge>
            <Badge>v{l.version}{l.isSystem ? ' · hệ thống' : ''}</Badge>
          </div>
          {l.description && <p className="mt-1 text-ink-muted">{l.description}</p>}
          {l.kind === 'BASE' ? (
            <p className="mt-1 text-xs text-ink-muted">
              {l.aggregate} “{l.field}” trên <span className="font-medium text-ink">{l.sourceName}</span>
              {l.filters.length > 0 && <> · điều kiện: {l.filters.join('; ')}</>}
              {l.timeFields.length > 0 && <> · thời gian theo {l.timeFields.join(', ')}</>}
            </p>
          ) : (
            <p className="mt-1 font-mono text-xs text-ink-muted">{l.expression}</p>
          )}
          <p className="mt-1 text-xs text-ink-muted">Giá trị trống: {l.nullRule === 'ZERO' ? 'tính là 0' : 'để trống (không tính được)'}{l.scopeNote ? ` · ${l.scopeNote}` : ''}</p>
        </li>
      ))}
    </ul>
  );
}

/** Ask the semantic model: pick governed measures, slice by conformed dimensions, filter – numbers come with their lineage. */
export default function ExplorePage() {
  const [params] = useSearchParams();
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });
  const [measures, setMeasures] = useState<string[]>(() => (params.get('m') ?? '').split(',').filter(Boolean).slice(0, MAX_MEASURES));
  const [dims, setDims] = useState<SemanticDimensionRef[]>(() => (params.get('d') ?? '').split(',').filter(Boolean).map(d => ({ dimension: d, bucket: d === 'TIME' ? 'MONTH' : null })));
  const [filters, setFilters] = useState<SemanticFilter[]>([]);
  const [search, setSearch] = useState('');
  const [view, setView] = useState<'table' | 'chart'>('table');
  const run = useMutation({ mutationFn: studioApi.query });

  const all = useMemo(() => (model.data?.measures ?? []).filter(m => m.status === 'ACTIVE'), [model.data]);
  const selected = all.filter(m => measures.includes(m.measureCode));
  const allowedDims = useMemo(() => {
    const ds = model.data?.dimensions.filter(d => d.isActive) ?? [];
    if (selected.length === 0) return ds.map(d => ({ d, ok: true }));
    return ds.map(d => ({ d, ok: selected.every(m => m.dimensions.includes(d.dimensionCode)) }));
  }, [model.data, selected]);

  if (model.isLoading) return <PageLoader />;
  if (model.error) return <ErrorState error={model.error} onRetry={() => model.refetch()} />;
  const m = model.data!;
  const q = search.trim().toLowerCase();
  const groups = new Map<string, ModelMeasure[]>();
  for (const x of all.filter(x => !q || x.displayName.toLowerCase().includes(q) || x.measureCode.toLowerCase().includes(q))) {
    const g = x.kind === 'FORMULA' ? 'Công thức KPI' : x.sourceName ?? 'Khác';
    groups.set(g, [...(groups.get(g) ?? []), x]);
  }
  const toggle = (code: string, on: boolean) => setMeasures(s => (on ? [...s, code].slice(0, MAX_MEASURES) : s.filter(c => c !== code)));
  const dimOk = (code: string) => allowedDims.find(x => x.d.dimensionCode === code)?.ok ?? false;
  const problems = [
    ...(measures.length === 0 ? ['Chọn ít nhất một chỉ số.'] : []),
    ...dims.filter(d => !dimOk(d.dimension)).map(d => `Chiều “${m.dimensions.find(x => x.dimensionCode === d.dimension)?.displayName}” không áp dụng được cho mọi chỉ số đã chọn.`),
    ...filters.filter(f => !dimOk(f.dimension)).map(f => `Điều kiện lọc theo “${m.dimensions.find(x => x.dimensionCode === f.dimension)?.displayName}” không áp dụng được cho mọi chỉ số đã chọn.`),
  ];
  const execute = () => run.mutate({ measures, dimensions: dims, filters, includeTotals: true });
  const result = run.data;
  const chart = result ? toChartResult(result) : null;
  const error = run.error instanceof HttpError ? run.error.message : run.error ? 'Không chạy được truy vấn.' : null;

  return (
    <>
      <PageHeader title="Khám phá số liệu" subtitle="Chọn chỉ số đã được định nghĩa thống nhất, phân tích theo chiều và lọc. Mỗi số đi kèm nguồn gốc; quyền của bạn được kiểm tra ở mỗi lần chạy."
        actions={<Link to="/studio/model" className="text-sm font-medium text-primary hover:underline">Định nghĩa chỉ số</Link>} />
      <div className="grid gap-4 lg:grid-cols-[22rem_1fr]">
        <div className="space-y-4">
          <Card>
            <CardHeader title={`Chỉ số (${measures.length}/${MAX_MEASURES})`} />
            <CardBody className="space-y-3">
              <Input aria-label="Tìm chỉ số" placeholder="Tìm chỉ số…" leading={<Search className="h-4 w-4" />} value={search} onChange={e => setSearch(e.target.value)} />
              <div className="max-h-[26rem] space-y-3 overflow-y-auto pr-1" data-testid="measure-picker">
                {[...groups.entries()].map(([g, items]) => (
                  <fieldset key={g}>
                    <legend className="mb-1 text-xs font-semibold uppercase text-ink-muted">{g}</legend>
                    <ul className="space-y-1">
                      {items.map(x => (
                        <li key={x.measureCode} className="flex items-start justify-between gap-2">
                          <Checkbox label={x.displayName} checked={measures.includes(x.measureCode)} disabled={!x.accessible || (!measures.includes(x.measureCode) && measures.length >= MAX_MEASURES)}
                            onChange={v => toggle(x.measureCode, v)} />
                          <span className="flex shrink-0 gap-1">
                            {!x.accessible && <Badge tone="warning">Không có quyền</Badge>}
                            {x.sensitive && <Badge tone="danger">Nhạy cảm</Badge>}
                          </span>
                        </li>
                      ))}
                    </ul>
                  </fieldset>
                ))}
                {groups.size === 0 && <p className="text-sm text-ink-muted">Không có chỉ số phù hợp.</p>}
              </div>
            </CardBody>
          </Card>

          <Card>
            <CardHeader title="Phân tích theo" />
            <CardBody className="space-y-2">
              <ul className="space-y-2">
                {dims.map((d, i) => {
                  const dim = m.dimensions.find(x => x.dimensionCode === d.dimension);
                  return (
                    <li key={d.dimension} className="flex items-end gap-2">
                      <div className="flex-1">
                        <p className="text-sm font-medium text-ink">{dim?.displayName}</p>
                        {!dimOk(d.dimension) && <p className="text-xs text-danger">Không áp dụng được cho mọi chỉ số đã chọn</p>}
                      </div>
                      {dim?.dimensionType === 'TIME' && (
                        <Field label="Nhóm theo" className="w-28">
                          <Select value={d.bucket ?? 'MONTH'} onChange={e => setDims(s => s.map((x, k) => (k === i ? { ...x, bucket: e.target.value } : x)))}>
                            {bucketOptions.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
                          </Select>
                        </Field>
                      )}
                      <IconButton label={`Bỏ chiều ${dim?.displayName}`} onClick={() => setDims(s => s.filter((_, k) => k !== i))}><Trash2 className="h-4 w-4" /></IconButton>
                    </li>
                  );
                })}
              </ul>
              {dims.length < 6 && (
                <Field label="Thêm chiều">
                  <Select value="" onChange={e => e.target.value && setDims(s => [...s, { dimension: e.target.value, bucket: e.target.value === 'TIME' ? 'MONTH' : null }])}>
                    <option value="">— Chọn chiều —</option>
                    {allowedDims.filter(x => !dims.some(d => d.dimension === x.d.dimensionCode)).map(({ d, ok }) => (
                      <option key={d.dimensionCode} value={d.dimensionCode} disabled={!ok}>{d.displayName}{ok ? '' : ' (không áp dụng)'}</option>
                    ))}
                  </Select>
                </Field>
              )}
            </CardBody>
          </Card>
        </div>

        <div className="min-w-0 space-y-4">
          <Card>
            <CardHeader title="Điều kiện lọc" actions={
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setFilters(s => [...s, { dimension: 'PROJECT', op: 'EQ', value: '' }])}>Thêm điều kiện</Button>
            } />
            <CardBody className="space-y-3">
              {filters.length === 0 ? <p className="text-sm text-ink-muted">Không lọc – lấy toàn bộ dữ liệu trong phạm vi bạn được xem.</p> : (
                <ul className="space-y-2">
                  {filters.map((f, i) => (
                    <FilterRow key={i} index={i} f={f} dims={m.dimensions.filter(d => d.isActive)} onChange={nf => setFilters(s => s.map((x, k) => (k === i ? nf : x)))}
                      onRemove={() => setFilters(s => s.filter((_, k) => k !== i))} />
                  ))}
                </ul>
              )}
              {problems.length > 0 && measures.length > 0 && <Alert tone="warning">{problems.join(' ')}</Alert>}
              <div className="flex justify-end">
                <Button icon={<Play className="h-4 w-4" />} loading={run.isPending} disabled={problems.length > 0} onClick={execute}>Chạy phân tích</Button>
              </div>
            </CardBody>
          </Card>

          {error && <Alert tone="danger">{error}</Alert>}
          {!result && !error && (
            <EmptyState icon={<BarChart3 className="h-6 w-6" />} title="Chưa có kết quả" description="Chọn chỉ số (ví dụ Chi phí thực tế, Ngân sách được duyệt), thêm chiều Dự án rồi bấm Chạy phân tích." />
          )}
          {result && (
            <>
              {result.warnings.map(w => <Alert key={w} tone="warning">{w}</Alert>)}
              <Card>
                <CardHeader title="Kết quả" subtitle={`${result.totalRows.toLocaleString('vi-VN')} dòng · ${result.subQueries} truy vấn con · ${result.durationMs} ms`}
                  actions={chart && (
                    <div className="flex gap-1" role="group" aria-label="Cách hiển thị">
                      <IconButton label="Bảng" aria-pressed={view === 'table'} onClick={() => setView('table')} className={view === 'table' ? 'bg-slate-100 text-ink' : ''}><Table2 className="h-4 w-4" /></IconButton>
                      <IconButton label="Biểu đồ" aria-pressed={view === 'chart'} onClick={() => setView('chart')} className={view === 'chart' ? 'bg-slate-100 text-ink' : ''}><BarChart3 className="h-4 w-4" /></IconButton>
                    </div>
                  )} />
                <CardBody>
                  {view === 'chart' && chart ? (
                    <>
                      {chart.skipped.length > 0 && <p className="mb-2 text-xs text-ink-muted">Biểu đồ chỉ vẽ các chỉ số cùng đơn vị {unitLabel[result.columns.find(c => c.kind === 'MEASURE')?.unit ?? ''] ?? ''}; xem bảng cho: {chart.skipped.join(', ')}.</p>}
                      <ResultView result={chart.result} visual={{ type: 'BAR', labelColumn: 0, valueColumns: chart.result.columns.slice(1).map((_, i) => i + 1) }} />
                    </>
                  ) : <ResultTable r={result} />}
                </CardBody>
              </Card>
              <Card>
                <CardHeader title={<span className="inline-flex items-center gap-2"><Info className="h-4 w-4" aria-hidden />Nguồn gốc số liệu</span>}
                  subtitle="Định nghĩa, nguồn, điều kiện và phiên bản của từng chỉ số trong kết quả." />
                <CardBody><Lineage r={result} /></CardBody>
              </Card>
            </>
          )}
        </div>
      </div>
    </>
  );
}
