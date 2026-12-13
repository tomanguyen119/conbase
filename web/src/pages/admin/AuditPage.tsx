import { useState } from 'react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Badge, Card, Input, Modal } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { useListState } from '../../hooks/useListState';
import { adminApi } from '../../services/api';
import type { AuditLogDto } from '../../types/api';
import { fmtDateTime } from '../../utils/format';

const pretty = (s: string | null) => { if (!s) return null; try { return JSON.stringify(JSON.parse(s), null, 2); } catch { return s; } };

export default function AuditPage() {
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['audit', params], queryFn: () => adminApi.audit(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState<AuditLogDto | null>(null);
  const columns: Column<AuditLogDto>[] = [
    { key: 't', header: 'Thời điểm', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtDateTime(r.createdAt)}</span> },
    { key: 'u', header: 'Người thực hiện', cell: r => r.userName ?? 'Hệ thống' },
    { key: 'a', header: 'Hành động', cell: r => <Badge tone={r.action.includes('DELETE') ? 'danger' : r.action.includes('LOGIN') ? 'info' : 'neutral'}>{r.action}</Badge> },
    { key: 'e', header: 'Đối tượng', cell: r => <span className="font-mono text-xs">{r.entityName}{r.entityId ? ` #${r.entityId}` : ''}</span> },
    { key: 'ip', header: 'IP', cell: r => r.ipAddress ?? '—', hideBelow: 'xl' },
  ];
  return (
    <>
      <PageHeader title="Nhật ký hệ thống" subtitle="Nhật ký chỉ ghi thêm (append-only): ai, làm gì, khi nào, giá trị trước/sau." />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo hành động, đối tượng…" label="Tìm nhật ký" />
          <label className="flex items-center gap-2 text-sm text-ink-muted">Từ<Input type="date" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="w-40" /></label>
          <label className="flex items-center gap-2 text-sm text-ink-muted">Đến<Input type="date" value={(params.to as string) ?? ''} onChange={e => update({ to: e.target.value })} className="w-40" /></label>
        </div>
        <DataTable caption="Nhật ký hệ thống" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id} onRowClick={setOpen}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => <div><div className="flex justify-between gap-2"><Badge>{r.action}</Badge><span className="text-xs text-ink-muted">{fmtDateTime(r.createdAt)}</span></div><p className="mt-1 font-mono text-xs">{r.entityName}{r.entityId ? ` #${r.entityId}` : ''}</p><p className="text-xs text-ink-muted">{r.userName ?? 'Hệ thống'}</p></div>} />
      </Card>
      <Modal open={!!open} onClose={() => setOpen(null)} size="lg" title={open?.action ?? ''} description={open ? `${open.entityName}${open.entityId ? ` #${open.entityId}` : ''} · ${open.userName ?? 'Hệ thống'} · ${fmtDateTime(open.createdAt)}` : undefined}>
        {open && <div className="grid gap-4 lg:grid-cols-2">
          {(['beforeJson', 'afterJson'] as const).map(k => (
            <div key={k}><p className="mb-1 text-sm font-semibold">{k === 'beforeJson' ? 'Trước' : 'Sau'}</p>
              <pre className="max-h-96 overflow-auto rounded-lg bg-slate-900 p-3 text-xs text-slate-100">{pretty(open[k]) ?? '—'}</pre></div>
          ))}
        </div>}
      </Modal>
    </>
  );
}
