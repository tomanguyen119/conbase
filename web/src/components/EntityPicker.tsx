import { useEffect, useId, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ChevronsUpDown, X } from 'lucide-react';
import { cx, Spinner, useFieldControl } from '../design-system';
import { useDebounce } from '../hooks/useDebounce';
import { materialApi } from '../services/commercialApi';
import { documentApi, lookupApi, projectApi } from '../services/api';

export interface PickItem { id: number; label: string; sub?: string; extra?: unknown }

interface Props {
  value: number | null; valueLabel?: string | null; onChange: (id: number | null, label: string | null, item: PickItem | null) => void;
  queryKey: string; search: (q: string) => Promise<PickItem[]>; invalid?: boolean; id?: string; placeholder?: string; emptyText?: string;
  'aria-describedby'?: string;
}

/** Async combobox (server-side search). Same keyboard model as PartnerPicker: ↑/↓, Enter, Esc. */
export function EntityPicker({ value, valueLabel, onChange, queryKey, search, placeholder = 'Tìm…', emptyText = 'Không tìm thấy', ...props }: Props) {
  const { id, invalid, aria } = useFieldControl(props);
  const [open, setOpen] = useState(false);
  const [text, setText] = useState('');
  const [active, setActive] = useState(0);
  const q = useDebounce(text, 250);
  const listId = useId();
  const box = useRef<HTMLDivElement>(null);
  const { data, isFetching } = useQuery({ queryKey: ['pick', queryKey, q], enabled: open, queryFn: () => search(q) });
  const items = data ?? [];
  useEffect(() => {
    const h = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, []);
  useEffect(() => setActive(0), [q]);
  const pick = (i: number) => { const p = items[i]; if (p) { onChange(p.id, p.label, p); setOpen(false); setText(''); } };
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
        {value ? <button type="button" aria-label="Bỏ chọn" onClick={() => onChange(null, null, null)} className="rounded p-1.5 text-ink-muted hover:bg-slate-100"><X className="h-4 w-4" /></button>
          : <ChevronsUpDown className="mr-2 h-4 w-4 text-ink-muted" aria-hidden />}
      </div>
      {open && (
        <ul id={listId} role="listbox" className="absolute z-30 mt-1 max-h-64 w-full overflow-auto rounded-lg border border-line bg-surface py-1 shadow-pop">
          {items.length === 0 && !isFetching && <li className="px-3 py-2 text-sm text-ink-muted">{emptyText}</li>}
          {items.map((p, i) => (
            <li key={p.id} id={`${listId}-${p.id}`} role="option" aria-selected={p.id === value}
              onMouseDown={e => { e.preventDefault(); pick(i); }} onMouseEnter={() => setActive(i)}
              className={cx('cursor-pointer px-3 py-2 text-sm', i === active ? 'bg-primary-soft' : '', p.id === value && 'font-medium')}>
              <div className="text-ink">{p.label}</div>
              {p.sub && <div className="text-xs text-ink-muted">{p.sub}</div>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

export interface MaterialPick { id: number; materialCode: string; materialName: string; baseUomCode: string; specification: string | null; trackSerial?: boolean }

/** Only ACTIVE materials can be used in RFQs, BOQs and vendor catalogues. */
export function MaterialPicker(p: Omit<Props, 'queryKey' | 'search'>) {
  return <EntityPicker {...p} queryKey="material" placeholder={p.placeholder ?? 'Tìm vật tư theo mã, tên, quy cách…'} emptyText="Không có vật tư đang dùng phù hợp"
    search={async q => (await materialApi.list({ search: q || undefined, status: 'ACTIVE', pageSize: 20, sort: 'materialName' })).items.map(m => ({
      id: m.id, label: `${m.materialCode} – ${m.materialName}`, sub: [m.specification, m.brandName, m.baseUomCode].filter(Boolean).join(' · '),
      extra: { id: m.id, materialCode: m.materialCode, materialName: m.materialName, baseUomCode: m.baseUomCode, specification: m.specification, trackSerial: m.trackSerial } satisfies MaterialPick,
    }))} />;
}

export function ProjectPicker(p: Omit<Props, 'queryKey' | 'search'> & { openOnly?: boolean }) {
  const { openOnly, ...rest } = p;
  return <EntityPicker {...rest} queryKey={`project-${openOnly ? 'open' : 'all'}`} placeholder={p.placeholder ?? 'Tìm dự án theo mã, tên…'} emptyText="Không có dự án phù hợp"
    search={async q => (await projectApi.list({ search: q || undefined, pageSize: 20, sort: 'projectCode' })).items
      .filter(x => !openOnly || x.status === 'PLANNING' || x.status === 'ACTIVE')
      .map(x => ({ id: x.id, label: `${x.projectCode} – ${x.projectName}`, sub: x.investorName ?? undefined }))} />;
}

/** Documents (evidence: invoices, weighing slips, factor publications). With projectId, documents of that project and company-level ones. */
export function DocumentPicker(p: Omit<Props, 'queryKey' | 'search'> & { projectId?: number | null }) {
  const { projectId, ...rest } = p;
  return <EntityPicker {...rest} queryKey={`document-${projectId ?? 'all'}`} placeholder={p.placeholder ?? 'Tìm chứng từ theo số, tiêu đề…'} emptyText="Không có tài liệu phù hợp"
    search={async q => (await documentApi.list({ search: q || undefined, pageSize: 20 })).items
      .filter(d => projectId == null || d.projectId == null || d.projectId === projectId)
      .map(d => ({ id: d.id, label: `${d.documentNo} – ${d.title}`, sub: d.projectName ?? undefined }))} />;
}

/** Internal colleagues of the current company (assignee / person responsible). */
export function UserPicker(p: Omit<Props, 'queryKey' | 'search'>) {
  return <EntityPicker {...p} queryKey="staff" placeholder={p.placeholder ?? 'Tìm người theo tên, tên đăng nhập…'} emptyText="Không có người dùng phù hợp"
    search={async q => (await lookupApi.staff(q || undefined)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }))} />;
}
