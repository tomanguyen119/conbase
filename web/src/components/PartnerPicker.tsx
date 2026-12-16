import { useEffect, useId, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ChevronsUpDown, X } from 'lucide-react';
import { cx, Spinner, useFieldControl } from '../design-system';
import { partnerApi } from '../services/api';
import { useDebounce } from '../hooks/useDebounce';

interface Props {
  value: number | null; valueLabel?: string | null; onChange: (id: number | null, label: string | null) => void;
  role?: 'INVESTOR' | 'CUSTOMER' | 'SUPPLIER' | 'SUBCONTRACTOR' | 'COMPETITOR' | 'VENDOR'; invalid?: boolean; id?: string; placeholder?: string;
  'aria-describedby'?: string;
}

/** Async combobox over the unified partner master (server-side search, filtered by role). */
export function PartnerPicker({ value, valueLabel, onChange, role, placeholder = 'Tìm đối tác theo tên, mã, MST…', ...props }: Props) {
  const { id, invalid, aria } = useFieldControl(props);
  const [open, setOpen] = useState(false);
  const [text, setText] = useState('');
  const [active, setActive] = useState(0);
  const q = useDebounce(text, 250);
  const listId = useId();
  const box = useRef<HTMLDivElement>(null);
  const { data, isFetching } = useQuery({
    queryKey: ['partner-pick', role, q], enabled: open,
    queryFn: () => partnerApi.list({ search: q || undefined, role, status: 'ACTIVE', pageSize: 20, sort: 'partnerName' }),
  });
  const items = data?.items ?? [];
  useEffect(() => {
    const h = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);
  useEffect(() => setActive(0), [q]);

  const pick = (i: number) => { const p = items[i]; if (p) { onChange(p.id, p.partnerName); setOpen(false); setText(''); } };
  return (
    <div ref={box} className="relative">
      <div className={cx('flex h-10 items-center rounded-lg border bg-surface pr-1 focus-within:ring-2 focus-within:ring-primary/30', invalid ? 'border-danger' : 'border-line focus-within:border-primary')}>
        <input id={id} role="combobox" aria-expanded={open} aria-controls={listId} aria-autocomplete="list" {...aria}
          aria-activedescendant={open && items[active] ? `${listId}-${items[active].id}` : undefined}
          className="h-full min-w-0 flex-1 rounded-lg bg-transparent px-3 text-sm text-ink outline-none placeholder:text-slate-400"
          placeholder={value ? valueLabel ?? '' : placeholder} value={open ? text : value ? valueLabel ?? `#${value}` : ''}
          onFocus={() => setOpen(true)} onChange={e => { setText(e.target.value); setOpen(true); }}
          onKeyDown={e => {
            if (e.key === 'ArrowDown') { e.preventDefault(); setOpen(true); setActive(a => Math.min(items.length - 1, a + 1)); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); setActive(a => Math.max(0, a - 1)); }
            else if (e.key === 'Enter' && open) { e.preventDefault(); pick(active); }
            else if (e.key === 'Escape') setOpen(false);
          }} />
        {isFetching && <Spinner className="mr-1 h-4 w-4 text-ink-muted" />}
        {value ? <button type="button" aria-label="Bỏ chọn" onClick={() => onChange(null, null)} className="rounded p-1.5 text-ink-muted hover:bg-slate-100"><X className="h-4 w-4" /></button>
          : <ChevronsUpDown className="mr-2 h-4 w-4 text-ink-muted" aria-hidden />}
      </div>
      {open && (
        <ul id={listId} role="listbox" className="absolute z-30 mt-1 max-h-64 w-full overflow-auto rounded-lg border border-line bg-surface py-1 shadow-pop">
          {items.length === 0 && !isFetching && <li className="px-3 py-2 text-sm text-ink-muted">Không tìm thấy đối tác phù hợp</li>}
          {items.map((p, i) => (
            <li key={p.id} id={`${listId}-${p.id}`} role="option" aria-selected={p.id === value}
              onMouseDown={e => { e.preventDefault(); pick(i); }} onMouseEnter={() => setActive(i)}
              className={cx('cursor-pointer px-3 py-2 text-sm', i === active ? 'bg-primary-soft' : '', p.id === value && 'font-medium')}>
              <div className="text-ink">{p.partnerName}</div>
              <div className="text-xs text-ink-muted">{p.partnerCode}{p.taxCode ? ` · MST ${p.taxCode}` : ''}</div>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
