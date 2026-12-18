import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2, X } from 'lucide-react';
import { Button, Checkbox, Field, Input, Select } from '../../design-system';
import { ProjectPicker } from '../../components/EntityPicker';
import { orgApi } from '../../services/platformApi';
import type { ConditionField, StepCondition } from '../../types/platform';
import { fmtNumber, parseNumber } from '../../utils/format';
import { conditionOperator } from '../../utils/labels';

/** One clause being edited; labels keep the names of picked projects for display. */
export interface CondForm { field: string; operator: string; values: string[]; labels: Record<string, string>; raw?: boolean }

export const MAX_CONDITIONS = 10;
export const operatorsFor = (type: string | undefined) => (type === 'number' ? ['eq', 'ne', 'gt', 'ge', 'lt', 'le', 'in'] : ['eq', 'ne', 'in']);

/** Loaded from the server: number values are invariant ("1000.5") until the user edits them (raw). */
export const toCondForm = (c: StepCondition): CondForm => ({ field: c.field, operator: c.operator, values: [...c.values], labels: {}, raw: true });
const shown = (c: CondForm, v: string) => (c.raw && Number.isFinite(Number(v)) ? fmtNumber(Number(v)) : v);

/** Number values are typed the Vietnamese way (50.000.000) and sent as plain invariant numbers. "in" for numbers: values separated by ";". */
export function toStepCondition(c: CondForm, fields: ConditionField[]): StepCondition | string {
  const f = fields.find(x => x.field === c.field);
  if (!f) return 'chọn trường điều kiện';
  const values = c.values.map(v => v.trim()).filter(Boolean);
  if (values.length === 0) return `nhập giá trị cho “${f.label}”`;
  if (f.type === 'number') {
    const nums = c.raw ? values.map(Number) : values.map(parseNumber);
    if (nums.some(n => n == null || !Number.isFinite(n) || n < 0)) return `“${f.label}” phải là số không âm`;
    return { field: c.field, operator: c.operator, values: nums.map(n => String(n)) };
  }
  return { field: c.field, operator: c.operator, values };
}

/** Readable sentence of the clauses (same wording as the server's ConditionText). */
export function describeConditions(conds: CondForm[], fields: ConditionField[], names: (field: ConditionField, value: string, c: CondForm) => string | undefined = () => undefined) {
  return conds.map(c => {
    const f = fields.find(x => x.field === c.field);
    if (!f) return '';
    const show = (v: string) => f.type === 'number' ? (c.raw ? shown(c, v) : parseNumber(v) != null ? fmtNumber(parseNumber(v)!) : v)
      : f.type === 'enum' ? f.options?.find(o => o.value === v)?.label ?? v : names(f, v, c) ?? c.labels[v] ?? `#${v}`;
    const vals = c.values.filter(Boolean);
    const value = c.operator === 'in' ? `{${vals.map(show).join(', ')}}` : vals[0] ? show(vals[0]) : '…';
    return `${f.label} ${conditionOperator[c.operator]?.symbol ?? c.operator} ${value}`;
  }).filter(Boolean).join(' và ');
}

/**
 * Safe step conditions: a fixed list of fields and operators, combined with AND (no free-form expressions).
 * <paramref name="subject"/> names what the clauses belong to in labels ("bước 2", "nhánh 1"); <paramref name="compact"/> stacks the inputs (side panels).
 */
export function ConditionEditor({ fields, value, onChange, stepNo, subject, emptyText, compact }: {
  fields: ConditionField[]; value: CondForm[]; onChange: (v: CondForm[]) => void; stepNo?: number; subject?: string; emptyText?: string; compact?: boolean;
}) {
  const of = subject ?? `bước ${stepNo ?? 1}`;
  const departments = useQuery({ queryKey: ['org-departments'], queryFn: orgApi.departments, enabled: fields.some(f => f.type === 'department') && value.some(c => fields.find(f => f.field === c.field)?.type === 'department'), retry: false });
  const set = (i: number, patch: Partial<CondForm>) => onChange(value.map((c, j) => (j === i ? { ...c, ...patch } : c)));
  const deptName = (id: string) => departments.data?.find(d => String(d.id) === id)?.departmentName;
  const text = describeConditions(value, fields, (f, v) => (f.type === 'department' ? deptName(v) : undefined));
  return (
    <fieldset className="rounded-md border border-dashed border-line p-3">
      <legend className="px-1 text-sm font-medium text-ink">Điều kiện áp dụng {of}</legend>
      {value.length === 0 && <p className="text-sm text-ink-muted">{emptyText ?? 'Không có điều kiện – bước luôn áp dụng (trừ ngưỡng giá trị ở trên).'}</p>}
      <ol className="space-y-3">
        {value.map((c, i) => {
          const f = fields.find(x => x.field === c.field);
          const multi = c.operator === 'in';
          const n = i + 1;
          return (
            <li key={i} className={compact ? 'flex flex-col gap-2 border-b border-line pb-3 last:border-0 [&>button]:self-end' : 'grid gap-2 sm:grid-cols-[minmax(0,12rem)_minmax(0,14rem)_minmax(0,1fr)_auto] sm:items-start'}>
              <Select aria-label={`Trường điều kiện ${n} của ${of}`} value={c.field}
                onChange={e => set(i, { field: e.target.value, operator: 'eq', values: [], labels: {}, raw: false })}>
                {fields.map(x => <option key={x.field} value={x.field}>{x.label}</option>)}
              </Select>
              <Select aria-label={`Phép so sánh ${n} của ${of}`} value={c.operator}
                onChange={e => set(i, { operator: e.target.value, values: e.target.value === 'in' ? c.values : c.values.slice(0, 1) })}>
                {operatorsFor(f?.type).map(o => <option key={o} value={o}>{conditionOperator[o]?.symbol} ({conditionOperator[o]?.label})</option>)}
              </Select>
              <div className="min-w-0">
                {f?.type === 'number' && (
                  <Input aria-label={`Giá trị điều kiện ${n} của ${of}`} inputMode="decimal" placeholder={multi ? 'Ví dụ: 1.000.000; 2.000.000' : 'Ví dụ: 50.000.000'}
                    value={multi ? c.values.map(v => shown(c, v)).join('; ') : c.values[0] != null ? shown(c, c.values[0]) : ''}
                    onChange={e => set(i, { raw: false, values: multi ? e.target.value.split(';').map(v => v.trim()) : [e.target.value] })} />
                )}
                {f?.type === 'enum' && (multi
                  ? <div role="group" aria-label={`Giá trị điều kiện ${n} của ${of}`} className="flex flex-wrap gap-x-4">
                      {f.options?.map(o => <Checkbox key={o.value} label={o.label} checked={c.values.includes(o.value)}
                        onChange={on => set(i, { values: on ? [...c.values, o.value] : c.values.filter(v => v !== o.value) })} />)}
                    </div>
                  : <Select aria-label={`Giá trị điều kiện ${n} của ${of}`} value={c.values[0] ?? ''} onChange={e => set(i, { values: [e.target.value] })}>
                      <option value="">— Chọn —</option>{f.options?.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
                    </Select>)}
                {f?.type === 'department' && (multi
                  ? <div role="group" aria-label={`Giá trị điều kiện ${n} của ${of}`} className="max-h-40 overflow-y-auto rounded-md border border-line px-2">
                      {departments.data?.map(d => <div key={d.id}><Checkbox label={d.departmentName} checked={c.values.includes(String(d.id))}
                        onChange={on => set(i, { values: on ? [...c.values, String(d.id)] : c.values.filter(v => v !== String(d.id)) })} /></div>)}
                    </div>
                  : <Select aria-label={`Giá trị điều kiện ${n} của ${of}`} value={c.values[0] ?? ''} onChange={e => set(i, { values: [e.target.value] })}>
                      <option value="">— Chọn phòng ban —</option>{departments.data?.map(d => <option key={d.id} value={d.id}>{d.departmentName}</option>)}
                    </Select>)}
                {f?.type === 'project' && (
                  <div className="space-y-2">
                    {multi && c.values.length > 0 && (
                      <ul className="flex flex-wrap gap-2" aria-label="Dự án đã chọn">
                        {c.values.map(v => (
                          <li key={v} className="inline-flex max-w-full items-center gap-1 rounded-full bg-slate-100 py-0.5 pl-2 pr-1 text-sm">
                            <span className="truncate">{c.labels[v] ?? `#${v}`}</span>
                            <button type="button" className="rounded-full p-1 hover:bg-slate-200" aria-label={`Bỏ ${c.labels[v] ?? v}`}
                              onClick={() => set(i, { values: c.values.filter(x => x !== v) })}><X className="h-3.5 w-3.5" /></button>
                          </li>
                        ))}
                      </ul>
                    )}
                    <Field label={`${multi ? 'Thêm dự án' : 'Dự án'} – điều kiện ${n} của ${of}`} className="[&>label]:sr-only">
                      <ProjectPicker value={multi ? null : c.values[0] ? Number(c.values[0]) : null} valueLabel={multi ? null : c.values[0] ? c.labels[c.values[0]] ?? `#${c.values[0]}` : null}
                        onChange={(id, label) => {
                          if (id == null) { if (!multi) set(i, { values: [] }); return; }
                          const labels = { ...c.labels, [String(id)]: label ?? `#${id}` };
                          set(i, { values: multi ? [...new Set([...c.values, String(id)])] : [String(id)], labels });
                        }} />
                    </Field>
                  </div>
                )}
              </div>
              <Button size="sm" variant="ghost" aria-label={`Xóa điều kiện ${n} của ${of}`} icon={<Trash2 className="h-4 w-4" />}
                onClick={() => onChange(value.filter((_, j) => j !== i))} />
            </li>
          );
        })}
      </ol>
      <div className="mt-2 flex flex-wrap items-center gap-3">
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={value.length >= MAX_CONDITIONS || fields.length === 0}
          onClick={() => onChange([...value, { field: fields[0]!.field, operator: fields[0]!.type === 'number' ? 'ge' : 'eq', values: [], labels: {} }])}>Thêm điều kiện</Button>
        {value.length > 0 && <p className="min-w-0 break-words text-sm text-ink" aria-live="polite"><span className="text-ink-muted">Chỉ áp dụng khi: </span>{text || '…'}</p>}
      </div>
    </fieldset>
  );
}
