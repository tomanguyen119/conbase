import { Plus, Trash2 } from 'lucide-react';
import { Button, Field, IconButton, Input, Select } from '../../design-system';
import type { DataSourceDto, QueryColumn, QueryFilter, QuerySpec } from '../../types/analytics';
import { aggregateLabel, bucketLabel, columnTitle, fieldOf, opArity, opLabel, opsFor } from './spec';

/**
 * Point-and-click query builder over the whitelisted catalogue: fields, aggregates, date buckets, filters, sort and limit.
 * There is no free-text SQL anywhere – the server validates the same spec against the catalogue before compiling it.
 */
export function QueryDesigner({ sources, sourceCode, spec, onSource, onChange, lockSource }: {
  sources: DataSourceDto[]; sourceCode: string; spec: QuerySpec; onSource: (code: string) => void; onChange: (s: QuerySpec) => void; lockSource?: boolean;
}) {
  const source = sources.find(s => s.sourceCode === sourceCode);
  const fields = source?.fields ?? [];
  const filters = spec.filters ?? [];
  const sort = spec.sort?.[0];

  const setCol = (i: number, c: QueryColumn) => onChange({ ...spec, columns: spec.columns.map((x, k) => (k === i ? c : x)), sort: [] });
  const removeCol = (i: number) => onChange({ ...spec, columns: spec.columns.filter((_, k) => k !== i), sort: [] });
  const setFilter = (i: number, f: QueryFilter) => onChange({ ...spec, filters: filters.map((x, k) => (k === i ? f : x)) });

  return (
    <div className="space-y-5">
      <Field label="Nguồn dữ liệu" required hint={lockSource ? 'Không đổi nguồn của báo cáo đã lưu – tạo báo cáo mới nếu cần.' : undefined}>
        <Select value={sourceCode} disabled={lockSource} onChange={e => onSource(e.target.value)}>
          <option value="">— Chọn nguồn —</option>
          {sources.map(s => <option key={s.sourceCode} value={s.sourceCode} disabled={!s.accessible}>{s.displayName}{s.accessible ? '' : ' (không có quyền)'}</option>)}
        </Select>
      </Field>

      {source && <>
        <fieldset>
          <legend className="mb-2 text-sm font-medium text-ink">Cột</legend>
          <ul className="space-y-2">
            {spec.columns.map((c, i) => {
              const f = fieldOf(source, c.field);
              const mode = c.aggregate ? `A:${c.aggregate}` : c.bucket ? `B:${c.bucket}` : '';
              return (
                <li key={i} className="grid grid-cols-[1fr_1fr_auto] items-end gap-2">
                  <Field label={`Trường cột ${i + 1}`}>
                    <Select value={c.field} onChange={e => setCol(i, { field: e.target.value, aggregate: e.target.value === '*' ? 'COUNT' : null, bucket: null })}>
                      <option value="*">Số dòng</option>
                      {fields.map(x => <option key={x.fieldCode} value={x.fieldCode}>{x.displayName}</option>)}
                    </Select>
                  </Field>
                  <Field label="Cách lấy">
                    <Select value={mode} onChange={e => {
                      const v = e.target.value;
                      setCol(i, { field: c.field, aggregate: v.startsWith('A:') ? v.slice(2) : null, bucket: v.startsWith('B:') ? v.slice(2) : null });
                    }}>
                      {c.field !== '*' && <option value="">Giá trị</option>}
                      {(c.field === '*' ? ['COUNT'] : f?.aggregates ?? []).map(a => <option key={a} value={`A:${a}`}>{aggregateLabel[a] ?? a}</option>)}
                      {f?.dataType === 'DATE' && Object.keys(bucketLabel).map(b => <option key={b} value={`B:${b}`}>{bucketLabel[b]}</option>)}
                    </Select>
                  </Field>
                  <IconButton label={`Xóa cột ${columnTitle(source, c)}`} onClick={() => removeCol(i)}><Trash2 className="h-4 w-4" /></IconButton>
                </li>
              );
            })}
          </ul>
          <Button variant="secondary" size="sm" className="mt-2" icon={<Plus className="h-4 w-4" />} disabled={spec.columns.length >= 20}
            onClick={() => onChange({ ...spec, columns: [...spec.columns, { field: fields[0]?.fieldCode ?? '*', aggregate: fields.length ? null : 'COUNT' }], sort: [] })}>Thêm cột</Button>
        </fieldset>

        <fieldset>
          <legend className="mb-2 text-sm font-medium text-ink">Điều kiện lọc</legend>
          {filters.length === 0 && <p className="text-sm text-ink-muted">Không lọc – lấy mọi dòng trong phạm vi quyền của bạn.</p>}
          <ul className="space-y-2">
            {filters.map((flt, i) => {
              const f = fieldOf(source, flt.field);
              const ops = opsFor(f?.dataType ?? 'STRING');
              const ar = opArity(flt.op);
              const type = f?.dataType === 'DATE' && flt.op !== 'LAST_DAYS' ? 'date' : 'text';
              return (
                <li key={i} className="grid gap-2 sm:grid-cols-[1fr_1fr_1.4fr_auto] sm:items-end">
                  <Field label={`Trường lọc ${i + 1}`}>
                    <Select value={flt.field} onChange={e => {
                      const nf = fieldOf(source, e.target.value);
                      setFilter(i, { field: e.target.value, op: opsFor(nf?.dataType ?? 'STRING')[0] });
                    }}>
                      {fields.filter(x => x.filterable).map(x => <option key={x.fieldCode} value={x.fieldCode}>{x.displayName}</option>)}
                    </Select>
                  </Field>
                  <Field label="Phép so sánh">
                    <Select value={flt.op} onChange={e => setFilter(i, { field: flt.field, op: e.target.value })}>
                      {ops.map(o => <option key={o} value={o}>{opLabel[o] ?? o}</option>)}
                    </Select>
                  </Field>
                  {ar === 0 ? <div className="hidden sm:block" /> : ar === 'list' ? (
                    <Field label="Giá trị" hint="Phân tách bằng dấu phẩy">
                      <Input value={(flt.values ?? []).join(', ')} onChange={e => setFilter(i, { ...flt, values: e.target.value.split(',').map(v => v.trim()).filter(Boolean) })} />
                    </Field>
                  ) : ar === 2 ? (
                    <div className="grid grid-cols-2 gap-2">
                      <Field label="Từ"><Input type={type} value={flt.value ?? ''} onChange={e => setFilter(i, { ...flt, value: e.target.value })} /></Field>
                      <Field label="Đến"><Input type={type} value={flt.value2 ?? ''} onChange={e => setFilter(i, { ...flt, value2: e.target.value })} /></Field>
                    </div>
                  ) : (
                    <Field label={flt.op === 'LAST_DAYS' ? 'Số ngày' : 'Giá trị'}>
                      <Input type={type} inputMode={flt.op === 'LAST_DAYS' || f?.dataType === 'NUMBER' || f?.dataType === 'MONEY' ? 'decimal' : undefined}
                        value={flt.value ?? ''} onChange={e => setFilter(i, { ...flt, value: e.target.value })} />
                    </Field>
                  )}
                  <IconButton label={`Xóa điều kiện ${i + 1}`} onClick={() => onChange({ ...spec, filters: filters.filter((_, k) => k !== i) })}><Trash2 className="h-4 w-4" /></IconButton>
                </li>
              );
            })}
          </ul>
          <Button variant="secondary" size="sm" className="mt-2" icon={<Plus className="h-4 w-4" />} disabled={filters.length >= 20 || !fields.some(x => x.filterable)}
            onClick={() => {
              const f = fields.find(x => x.filterable)!;
              onChange({ ...spec, filters: [...filters, { field: f.fieldCode, op: opsFor(f.dataType)[0] }] });
            }}>Thêm điều kiện</Button>
        </fieldset>

        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Sắp xếp theo">
            <Select value={sort ? String(sort.column) : ''} onChange={e => onChange({ ...spec, sort: e.target.value === '' ? [] : [{ column: +e.target.value, desc: sort?.desc ?? false }] })}>
              <option value="">Mặc định</option>
              {spec.columns.map((c, i) => <option key={i} value={i}>{columnTitle(source, c)}</option>)}
            </Select>
          </Field>
          <Field label="Thứ tự">
            <Select value={sort?.desc ? 'desc' : 'asc'} disabled={!sort} onChange={e => onChange({ ...spec, sort: sort ? [{ column: sort.column, desc: e.target.value === 'desc' }] : [] })}>
              <option value="asc">Tăng dần</option><option value="desc">Giảm dần</option>
            </Select>
          </Field>
          <Field label="Số dòng tối đa" hint={`Tối đa ${source.maxRows.toLocaleString('vi-VN')}`}>
            <Input inputMode="numeric" value={spec.limit ?? ''} placeholder="1000"
              onChange={e => { const n = parseInt(e.target.value, 10); onChange({ ...spec, limit: Number.isFinite(n) && n > 0 ? n : null }); }} />
          </Field>
        </div>
      </>}
    </div>
  );
}
