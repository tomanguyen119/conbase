import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { BadgeCheck, FolderPlus, Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, Field, Input, Modal, Select, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { materialApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { MaterialListItem } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney } from '../../utils/format';
import { materialStatus } from '../../utils/labels';
import { MaterialFormDialog } from './MaterialFormDialog';

function CategoryDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ categoryCode: '', categoryName: '', englishName: '', sortOrder: '0' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await materialApi.createCategory({ categoryCode: f.categoryCode.trim().toUpperCase(), categoryName: f.categoryName.trim(), englishName: f.englishName.trim() || null, sortOrder: Number(f.sortOrder) || 0 });
      qc.invalidateQueries({ queryKey: ['material-catalog'] }); toast.success('Đã thêm danh mục.'); setF({ categoryCode: '', categoryName: '', englishName: '', sortOrder: '0' }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Thêm danh mục vật tư" description="Mã danh mục là tiền tố cho mã vật tư tự sinh (VD: THEP → THEP-00001)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Mã danh mục" required error={errs.categoryCode}><Input value={f.categoryCode} onChange={e => setF({ ...f, categoryCode: e.target.value.toUpperCase() })} maxLength={30} /></Field>
        <Field label="Tên danh mục" required error={errs.categoryName}><Input value={f.categoryName} onChange={e => setF({ ...f, categoryName: e.target.value })} /></Field>
        <Field label="Tên tiếng Anh"><Input value={f.englishName} onChange={e => setF({ ...f, englishName: e.target.value })} /></Field>
        <Field label="Thứ tự"><Input type="number" value={f.sortOrder} onChange={e => setF({ ...f, sortOrder: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export default function MaterialListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState({ sort: 'materialCode' });
  const q = useQuery({ queryKey: ['materials', params], queryFn: () => materialApi.list(params), placeholderData: keepPreviousData });
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000 });
  const [formOpen, setFormOpen] = useState(false);
  const [catOpen, setCatOpen] = useState(false);
  const columns: Column<MaterialListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'materialCode', cell: r => <span className="font-mono text-sm font-medium text-primary">{r.materialCode}</span> },
    { key: 'name', header: 'Tên vật tư', sortKey: 'materialName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.materialName}</p><p className="truncate text-xs text-ink-muted">{[r.specification, r.brandName].filter(Boolean).join(' · ') || '—'}</p></div> },
    { key: 'cat', header: 'Danh mục', sortKey: 'categoryName', cell: r => <div className="text-sm"><p>{r.categoryName}</p>{r.groupName && <p className="text-xs text-ink-muted">{r.groupName}</p>}</div>, hideBelow: 'xl' },
    { key: 'uom', header: 'ĐVT', cell: r => r.baseUomCode, align: 'center' },
    { key: 'intl', header: 'Mã quốc tế', cell: r => r.internationalCodes === 0 ? <span className="text-xs text-ink-muted">Chưa ánh xạ</span>
      : <Badge tone={r.verifiedCodes > 0 ? 'success' : 'warning'}>{r.verifiedCodes > 0 && <BadgeCheck className="h-3.5 w-3.5" aria-hidden />}{r.verifiedCodes}/{r.internationalCodes} đã xác minh</Badge> },
    { key: 'price', header: 'Giá gần nhất', sortKey: 'lastPrice', align: 'right', cell: r => r.lastPrice == null ? '—' : <div><p>{fmtMoney(r.lastPrice)}</p><p className="text-xs text-ink-muted">{fmtDate(r.lastPriceDate)}</p></div> },
    { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: r => { const s = materialStatus[r.status]; return <Badge tone={s?.tone ?? 'neutral'} dot>{s?.label ?? r.status}</Badge>; } },
  ];
  return (
    <>
      <PageHeader title="Danh mục vật tư" subtitle="Một nguồn dữ liệu vật tư cho dự toán, báo giá, mua hàng và kho. Mã nội bộ không bao giờ được ghi như mã quốc tế."
        actions={<Can perm={P.mat.manage}>
          <Button variant="secondary" icon={<FolderPlus className="h-4 w-4" />} onClick={() => setCatOpen(true)}>Thêm danh mục</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => setFormOpen(true)}>Thêm vật tư</Button>
        </Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:flex-wrap md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, quy cách, mã NCC/quốc tế…" label="Tìm vật tư" />
          <Select aria-label="Lọc theo danh mục" value={(params.categoryId as string) ?? ''} onChange={e => update({ categoryId: e.target.value })} className="md:w-52">
            <option value="">Mọi danh mục</option>{cat.data?.categories.map(c => <option key={c.id} value={c.id}>{c.categoryName} ({c.materialCount})</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(materialStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <Select aria-label="Lọc theo mã quốc tế" value={(params.hasVerifiedCode as string) ?? ''} onChange={e => update({ hasVerifiedCode: e.target.value })} className="md:w-52">
            <option value="">Mã quốc tế: tất cả</option><option value="true">Có mã đã xác minh</option><option value="false">Chưa có mã xác minh</option>
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} vật tư</p>}
        </div>
        <DataTable caption="Danh mục vật tư" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/materials/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.materialName}</p><Badge tone={materialStatus[r.status]?.tone}>{materialStatus[r.status]?.label ?? r.status}</Badge></div>
              <p className="text-xs text-ink-muted"><span className="font-mono">{r.materialCode}</span> · {r.baseUomCode}{r.specification ? ` · ${r.specification}` : ''}</p>
              {r.lastPrice != null && <p className="mt-1 text-sm tabular-nums">{fmtMoney(r.lastPrice)} <span className="text-xs text-ink-muted">({fmtDate(r.lastPriceDate)})</span></p>}
            </div>
          )} />
      </Card>
      <MaterialFormDialog open={formOpen} onClose={() => setFormOpen(false)} onSaved={m => nav(`/materials/${m.id}`)} />
      <CategoryDialog open={catOpen} onClose={() => setCatOpen(false)} />
    </>
  );
}
