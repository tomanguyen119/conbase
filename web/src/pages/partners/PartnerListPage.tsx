import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Download, Plus } from 'lucide-react';
import { Badge, Button, Card, Select, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { partnerApi } from '../../services/api';
import type { PartnerListItem } from '../../types/api';
import { P } from '../../types/permissions';
import { partnerRoles, partnerStatus as statusLabel } from '../../utils/labels';
import { PartnerRoleBadges } from '../../components/PartnerRoleBadges';

export default function PartnerListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState({ sort: 'partnerName' });
  const q = useQuery({ queryKey: ['partners', params], queryFn: () => partnerApi.list(params), placeholderData: keepPreviousData });
  const [exporting, setExporting] = useState(false);
  const columns: Column<PartnerListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'partnerCode', cell: r => <span className="font-medium text-primary">{r.partnerCode}</span> },
    { key: 'name', header: 'Tên đối tác', sortKey: 'partnerName', cell: r => <div className="max-w-xs"><p className="truncate font-medium">{r.partnerName}</p>{r.shortName && <p className="truncate text-xs text-ink-muted">{r.shortName}</p>}</div> },
    { key: 'tax', header: 'Mã số thuế', sortKey: 'taxCode', cell: r => r.taxCode ?? '—' },
    { key: 'contact', header: 'Liên hệ', cell: r => <div className="text-xs"><p>{r.phone ?? ''}</p><p className="text-ink-muted">{r.email ?? ''}</p></div>, hideBelow: 'xl' },
    { key: 'roles', header: 'Vai trò', cell: r => <PartnerRoleBadges p={r} /> },
    { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: r => <Badge tone={r.status === 'ACTIVE' ? 'success' : r.status === 'BLACKLISTED' ? 'danger' : 'neutral'}>{statusLabel[r.status] ?? r.status}</Badge> },
  ];
  return (
    <>
      <PageHeader title="Chủ đầu tư & đối tác" subtitle="Danh mục đối tác dùng chung: một pháp nhân – nhiều vai trò (chủ đầu tư, khách hàng, nhà cung cấp, thầu phụ, đối thủ)."
        actions={<>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} loading={exporting} onClick={async () => { setExporting(true); try { await partnerApi.export({ ...params, page: undefined, pageSize: undefined }); } catch (e) { toast.error(e); } finally { setExporting(false); } }}>Xuất Excel</Button>
          <Can perm={P.core.partnerManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => nav('/partners/new')}>Thêm đối tác</Button></Can>
        </>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row sm:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, MST, email…" label="Tìm đối tác" />
          <Select aria-label="Lọc theo vai trò" value={(params.role as string) ?? ''} onChange={e => update({ role: e.target.value })} className="sm:w-44">
            <option value="">Mọi vai trò</option>{partnerRoles.map(r => <option key={r.role} value={r.role}>{r.label}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="sm:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(statusLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted sm:ml-auto">{q.data.total.toLocaleString('vi-VN')} đối tác</p>}
        </div>
        <DataTable caption="Danh sách đối tác" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/partners/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.partnerName}</p><span className="shrink-0 text-xs text-ink-muted">{r.partnerCode}</span></div>
              <p className="text-xs text-ink-muted">{r.taxCode ? `MST ${r.taxCode}` : 'Chưa có MST'}{r.phone ? ` · ${r.phone}` : ''}</p>
              <div className="mt-2"><PartnerRoleBadges p={r} /></div>
            </div>
          )} />
      </Card>
    </>
  );
}
