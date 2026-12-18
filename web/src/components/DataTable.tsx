import type { ReactNode } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight } from 'lucide-react';
import { cx, EmptyState, ErrorState, Skeleton } from '../design-system';
import type { PagedResult } from '../types/api';

export interface Column<T> {
  key: string;
  header: string;
  cell: (row: T) => ReactNode;
  sortKey?: string;            // must exist in the server-side sort whitelist
  align?: 'left' | 'right' | 'center';
  className?: string;
  hideBelow?: 'md' | 'lg' | 'xl';
}

interface Props<T> {
  columns: Column<T>[];
  data?: PagedResult<T>;
  loading?: boolean;
  error?: unknown;
  onRetry?: () => void;
  rowKey: (row: T) => string | number;
  onRowClick?: (row: T) => void;
  sort?: string;
  desc?: boolean;
  onSort?: (key: string) => void;
  onPage?: (page: number) => void;
  onPageSize?: (size: number) => void;
  /** Card renderer used below the lg breakpoint instead of a horizontally-scrolling table. */
  mobileCard: (row: T) => ReactNode;
  empty?: ReactNode;
  caption: string;
  /** Optional row selection (checkbox column on desktop, a checkbox beside each card on phones). */
  select?: RowSelection<T>;
}

export interface RowSelection<T> {
  isSelected: (row: T) => boolean;
  onToggle: (row: T, selected: boolean) => void;
  onToggleAll: (rows: T[], selected: boolean) => void;
  /** Accessible name of a row checkbox, e.g. "Chọn PR-0012". */
  rowLabel: (row: T) => string;
  allLabel: string;
}

const hide = { md: 'hidden md:table-cell', lg: 'hidden lg:table-cell', xl: 'hidden xl:table-cell' };

/** Server-driven data table: paging, sorting and filtering are all done by the API (no client-side slicing). */
export function DataTable<T>({ columns, data, loading, error, onRetry, rowKey, onRowClick, sort, desc, onSort, onPage, onPageSize, mobileCard, empty, caption, select }: Props<T>) {
  if (error) return <ErrorState error={error} onRetry={onRetry} />;
  const items = data?.items ?? [];
  const showSkeleton = loading && !data;
  const allSelected = !!select && items.length > 0 && items.every(select.isSelected);

  return (
    <div>
      {/* Desktop / tablet landscape */}
      <div className="hidden overflow-x-auto lg:block">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">{caption}</caption>
          <thead className="sticky top-0 z-[1] bg-slate-50 text-xs uppercase tracking-wide text-ink-muted">
            <tr>
              {select && (
                <th scope="col" className="w-10 border-b border-line px-4 py-3">
                  <input type="checkbox" className="h-4 w-4 rounded border-line text-primary focus:ring-primary" aria-label={select.allLabel}
                    checked={allSelected} disabled={items.length === 0} onChange={e => select.onToggleAll(items, e.target.checked)} />
                </th>
              )}
              {columns.map(c => {
                const active = c.sortKey && sort === c.sortKey;
                const Icon = active ? (desc ? ArrowDown : ArrowUp) : ArrowUpDown;
                return (
                  <th key={c.key} scope="col" aria-sort={active ? (desc ? 'descending' : 'ascending') : undefined}
                    className={cx('whitespace-nowrap border-b border-line px-4 py-3 font-semibold', c.align === 'right' && 'text-right', c.align === 'center' && 'text-center', c.hideBelow && hide[c.hideBelow])}>
                    {c.sortKey && onSort ? (
                      <button type="button" onClick={() => onSort(c.sortKey!)} className={cx('inline-flex items-center gap-1 uppercase hover:text-ink', active && 'text-ink')}>
                        {c.header}<Icon className="h-3.5 w-3.5" aria-hidden />
                      </button>
                    ) : c.header}
                  </th>
                );
              })}
            </tr>
          </thead>
          <tbody className={cx('divide-y divide-line', loading && data && 'opacity-60')}>
            {showSkeleton && Array.from({ length: 6 }).map((_, i) => (
              <tr key={i}>{select && <td className="px-4 py-3" />}{columns.map(c => <td key={c.key} className={cx('px-4 py-3', c.hideBelow && hide[c.hideBelow])}><Skeleton className="h-4 w-full" /></td>)}</tr>
            ))}
            {items.map(row => (
              <tr key={rowKey(row)} onClick={onRowClick ? () => onRowClick(row) : undefined}
                className={cx('bg-surface', onRowClick && 'cursor-pointer hover:bg-slate-50')}>
                {select && (
                  <td className="w-10 px-4 py-3 align-middle" onClick={e => e.stopPropagation()}>
                    <input type="checkbox" className="h-4 w-4 rounded border-line text-primary focus:ring-primary" aria-label={select.rowLabel(row)}
                      checked={select.isSelected(row)} onChange={e => select.onToggle(row, e.target.checked)} />
                  </td>
                )}
                {columns.map(c => (
                  <td key={c.key} className={cx('px-4 py-3 align-middle', c.align === 'right' && 'whitespace-nowrap text-right tabular-nums', c.align === 'center' && 'text-center', c.hideBelow && hide[c.hideBelow], c.className)}>
                    {c.cell(row)}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {/* Mobile / tablet portrait: cards */}
      <ul className={cx('divide-y divide-line lg:hidden', loading && data && 'opacity-60')} aria-label={caption}>
        {showSkeleton && Array.from({ length: 4 }).map((_, i) => <li key={i} className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-3 w-1/2" /></li>)}
        {items.map(row => (
          <li key={rowKey(row)} className={cx(select && 'flex items-stretch')}>
            {select && (
              <label className="flex w-12 shrink-0 cursor-pointer items-start justify-center pt-4">
                <input type="checkbox" className="h-5 w-5 rounded border-line text-primary focus:ring-primary" aria-label={select.rowLabel(row)}
                  checked={select.isSelected(row)} onChange={e => select.onToggle(row, e.target.checked)} />
              </label>
            )}
            {onRowClick
              ? <button type="button" onClick={() => onRowClick(row)} className={cx('block w-full min-w-0 p-4 text-left active:bg-slate-50', select && 'pl-0')}>{mobileCard(row)}</button>
              : <div className={cx('min-w-0 flex-1 p-4', select && 'pl-0')}>{mobileCard(row)}</div>}
          </li>
        ))}
      </ul>

      {!loading && data && items.length === 0 && (empty ?? <EmptyState title="Không có dữ liệu" description="Thử thay đổi bộ lọc hoặc từ khóa tìm kiếm." />)}
      {data && data.total > 0 && <Pagination data={data} onPage={onPage} onPageSize={onPageSize} />}
    </div>
  );
}

export function Pagination<T>({ data, onPage, onPageSize }: { data: PagedResult<T>; onPage?: (p: number) => void; onPageSize?: (s: number) => void }) {
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize));
  const from = (data.page - 1) * data.pageSize + 1;
  const to = Math.min(data.total, data.page * data.pageSize);
  return (
    <nav aria-label="Phân trang" className="flex flex-wrap items-center justify-between gap-3 border-t border-line px-4 py-3 text-sm text-ink-muted">
      <span>{from}–{to} / {data.total.toLocaleString('vi-VN')}</span>
      <div className="flex items-center gap-2">
        {onPageSize && (
          <label className="hidden items-center gap-2 sm:flex">
            <span>Mỗi trang</span>
            <select className="h-8 rounded-md border border-line bg-surface px-2 text-ink" value={data.pageSize} onChange={e => onPageSize(Number(e.target.value))}>
              {[10, 20, 50, 100].map(n => <option key={n} value={n}>{n}</option>)}
            </select>
          </label>
        )}
        <button type="button" aria-label="Trang trước" disabled={data.page <= 1} onClick={() => onPage?.(data.page - 1)}
          className="inline-flex h-9 w-9 items-center justify-center rounded-md border border-line bg-surface text-ink disabled:opacity-40"><ChevronLeft className="h-4 w-4" /></button>
        <span className="min-w-[64px] text-center text-ink">{data.page} / {pages}</span>
        <button type="button" aria-label="Trang sau" disabled={data.page >= pages} onClick={() => onPage?.(data.page + 1)}
          className="inline-flex h-9 w-9 items-center justify-center rounded-md border border-line bg-surface text-ink disabled:opacity-40"><ChevronRight className="h-4 w-4" /></button>
      </div>
    </nav>
  );
}
