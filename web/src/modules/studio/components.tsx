import { Trash2 } from 'lucide-react';
import { Badge, Field, IconButton, Input, Select, cx } from '../../design-system';
import { opLabel } from '../analytics/spec';
import { TEXT_OPS, TIME_OPS, formatCellOf, kindLabel } from './format';
import type { ModelDimension, SemanticFilter, SemanticResult } from '../../types/studio';

export function FilterRow({ f, dims, onChange, onRemove, index, label = 'Chiều lọc' }: { f: SemanticFilter; dims: ModelDimension[]; onChange: (f: SemanticFilter) => void; onRemove: () => void; index: number; label?: string }) {
  const dim = dims.find(d => d.dimensionCode === f.dimension);
  const time = dim?.dimensionType === 'TIME';
  const ops = time ? TIME_OPS : TEXT_OPS;
  const arity = ['IS_NULL', 'NOT_NULL', 'THIS_MONTH', 'THIS_YEAR'].includes(f.op) ? 0 : f.op === 'BETWEEN' ? 2 : ['IN', 'NOT_IN'].includes(f.op) ? 'list' : 1;
  return (
    <li className="grid grid-cols-[1fr_auto] gap-2 rounded-lg border border-line p-2 sm:grid-cols-[1fr_1fr_1.4fr_auto] sm:items-end">
      <Field label={`${label} ${index + 1}`}>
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
      <IconButton label={label === 'Chiều lọc' ? `Xóa điều kiện lọc ${index + 1}` : `Xóa điều kiện ${index + 1} (${label.toLowerCase()})`} onClick={onRemove} className="self-end"><Trash2 className="h-4 w-4" /></IconButton>
    </li>
  );
}

/** Semantic result with its totals row (computed by the server, never summed in the browser). */
export function SemanticTable({ r, testId, caption = 'Kết quả phân tích' }: { r: SemanticResult; testId?: string; caption?: string }) {
  const cols = r.columns;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid={testId}>
        <caption className="sr-only">{caption}</caption>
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

export function Lineage({ r }: { r: Pick<SemanticResult, 'lineage'> }) {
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

