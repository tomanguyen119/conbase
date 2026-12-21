import { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Lock, Network, Plus, ShoppingCart, Gavel } from 'lucide-react';
import { Badge, Button, Card, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { BoqCreateDialog } from '../../modules/estimates/BoqCreateDialog';
import { boqApi } from '../../services/commercialApi';
import type { BoqListItem } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtMoney } from '../../utils/format';
import { boqStatus, boqType } from '../../utils/labels';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const owners: Record<string, string> = { PROJECT: 'Dự toán dự án', TENDER: 'BOQ dự thầu', ALL: 'Tất cả' };

/**
 * "Dự toán công trình": every BOQ/estimate the user may see, across projects (project data scope) and – with tender access – tender packages.
 * Detail, items, approval, versions and estimates stay on the BOQ page; work packages, purchasing and contracts take their items from approved BOQs.
 */
export default function BoqListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState({ sort: 'createdAt', desc: true });
  const canTender = useCan(P.tnd.view);
  const owner = (params.owner as string) ?? 'PROJECT';
  const query = { ...params, owner: owner === 'ALL' ? undefined : owner };
  const q = useQuery({ queryKey: ['boqs', 'list', query], queryFn: () => boqApi.list(query), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const projectId = params.projectId ? Number(params.projectId) : null;
  const first = q.data?.items.find(b => b.projectId === projectId);
  const columns: Column<BoqListItem>[] = [
    { key: 'no', header: 'Số BOQ', sortKey: 'boqNo', cell: r => <span className="whitespace-nowrap font-medium text-primary">{r.boqNo} <span className="text-xs font-normal text-ink-muted">v{r.versionNo}</span></span> },
    { key: 'name', header: 'Tên dự toán', sortKey: 'boqName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.boqName}</p><p className="text-xs text-ink-muted">{r.items} dòng công việc</p></div> },
    { key: 'owner', header: 'Dự án / gói thầu', cell: r => r.projectId
      ? <span title={r.projectName ?? undefined}>{r.projectCode}<span className="hidden text-ink-muted xl:inline"> – {r.projectName}</span></span>
      : <span><Gavel className="mr-1 inline h-3.5 w-3.5 text-ink-muted" aria-label="Gói thầu" />{r.packageCode}</span>, hideBelow: 'md' },
    { key: 'type', header: 'Loại', sortKey: 'boqType', cell: r => boqType[r.boqType] ?? r.boqType, hideBelow: 'lg' },
    { key: 'total', header: 'Giá trị', sortKey: 'totalAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount, r.currencyCode)}</span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <Badge tone={boqStatus[r.status]?.tone}>{r.isLocked && <Lock className="h-3 w-3" aria-hidden />}{boqStatus[r.status]?.label ?? r.status}</Badge> },
  ];
  return (
    <>
      <PageHeader title="Dự toán công trình" subtitle="Khối lượng & dự toán (BOQ) theo dự án: lập → duyệt → giao gói thầu phụ, mua hàng, hợp đồng theo hạng mục đã duyệt. Bản đã duyệt bị khóa; điều chỉnh bằng phiên bản mới."
        actions={<><ProcessMapButton module="budget" />{<Can perm={P.est.boqManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo dự toán</Button></Can>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo số, tên BOQ, dự án…" label="Tìm dự toán" />
          <div className="lg:w-64"><label htmlFor="boq-project-filter" className="sr-only">Lọc theo dự án</label>
            <ProjectPicker id="boq-project-filter" value={projectId} valueLabel={first ? `${first.projectCode} – ${first.projectName}` : projectId ? `Dự án #${projectId}` : null}
              onChange={id => update({ projectId: id ?? undefined })} placeholder="Lọc theo dự án…" /></div>
          {canTender && <Select aria-label="Lọc theo nguồn" value={owner} onChange={e => update({ owner: e.target.value === 'PROJECT' ? undefined : e.target.value })} className="lg:w-44">
            {Object.entries(owners).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>}
          <Select aria-label="Lọc theo loại" value={(params.boqType as string) ?? ''} onChange={e => update({ boqType: e.target.value })} className="lg:w-40">
            <option value="">Mọi loại</option>{Object.entries(boqType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(boqStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách dự toán công trình" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/boqs/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.boqNo} v{r.versionNo} · {r.boqName}</p><Badge tone={boqStatus[r.status]?.tone}>{boqStatus[r.status]?.label ?? r.status}</Badge></div>
              <p className="text-xs text-ink-muted">{r.projectCode ?? r.packageCode} · {boqType[r.boqType] ?? r.boqType} · {fmtMoney(r.totalAmount, r.currencyCode)}</p>
            </div>
          )} />
      </Card>
      <nav aria-label="Chức năng liên quan" className="mt-4 flex flex-wrap gap-2 text-sm">
        <span className="text-ink-muted">Dùng dự toán đã duyệt để:</span>
        <Link to="/work-packages" className="inline-flex items-center gap-1 text-primary hover:underline"><Network className="h-4 w-4" aria-hidden />Lập gói thầu phụ</Link>
        <Link to="/purchase-requests" className="inline-flex items-center gap-1 text-primary hover:underline"><ShoppingCart className="h-4 w-4" aria-hidden />Đề nghị mua hàng</Link>
      </nav>
      <BoqCreateDialog open={open} onClose={() => setOpen(false)} />
    </>
  );
}
