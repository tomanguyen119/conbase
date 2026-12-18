import { useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, EmptyState, Field, Input, Modal, Select, Textarea, toast } from '../../../design-system';
import { DataTable, type Column } from '../../../components/DataTable';
import { PageHeader } from '../../../components/PageHeader';
import { SearchBox } from '../../../components/SearchBox';
import { ConfirmDialog } from '../../../components/ConfirmDialog';
import { MaterialPicker } from '../../../components/EntityPicker';
import { Can } from '../../../components/Can';
import { useCan } from '../../../hooks/usePermission';
import { useListState } from '../../../hooks/useListState';
import { errText, numOrNull, ResourcePicker, toNull } from '../../../modules/estimation/library/LibraryShared';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { ResourceDto, ResourceInput } from '../../../types/estLibrary';
import { P } from '../../../types/permissions';
import { fmtNumber } from '../../../utils/format';
import { resourceType } from '../../../utils/labels';

const blank = { resourceCode: '', resourceName: '', resourceType: 'MATERIAL', uomText: '', materialId: null as number | null, materialLabel: null as string | null,
  grade: '', specification: '', fuelResourceId: null as number | null, fuelLabel: null as string | null, fuelPerShift: '', isActive: true };

/**
 * Danh mục tài nguyên dự toán: vật liệu, nhân công (bậc thợ), máy thi công (nhiên liệu / ca), dùng chung cho mọi bộ định mức và bộ giá.
 * A material resource may link to the purchasing catalogue; a used resource keeps its type.
 */
export default function ResourcesPage() {
  const qc = useQueryClient();
  const canManage = useCan(P.est.libraryManage);
  const { params, update, toggleSort } = useListState({ sort: 'resourceCode' });
  const q = useQuery({ queryKey: ['est-resources', params], queryFn: () => estLibraryApi.resources(params), placeholderData: keepPreviousData });
  const [edit, setEdit] = useState<ResourceDto | 'new' | null>(null);
  const [f, setF] = useState(blank);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [del, setDel] = useState<ResourceDto | null>(null);
  const open = (r: ResourceDto | 'new') => {
    setEdit(r); setFe({}); setErr(undefined);
    setF(r === 'new' ? blank : {
      resourceCode: r.resourceCode, resourceName: r.resourceName, resourceType: r.resourceType, uomText: r.uomText, materialId: r.materialId,
      materialLabel: r.materialCode ? `${r.materialCode} – ${r.materialName}` : null, grade: r.grade ?? '', specification: r.specification ?? '',
      fuelResourceId: r.fuelResourceId, fuelLabel: r.fuelResourceCode, fuelPerShift: r.fuelPerShift == null ? '' : String(r.fuelPerShift), isActive: r.isActive,
    });
  };
  const used = edit && edit !== 'new' && (edit.usedInNorms > 0 || edit.usedInPrices > 0);
  const save = async () => {
    if (!edit) return;
    const fuel = f.resourceType === 'EQUIPMENT' ? numOrNull(f.fuelPerShift) : null;
    if (Number.isNaN(fuel)) { setFe({ fuelPerShift: 'Nhập số.' }); return; }
    const input: ResourceInput = {
      resourceCode: f.resourceCode.trim(), resourceName: f.resourceName.trim(), resourceType: f.resourceType, uomText: f.uomText.trim(),
      materialId: f.resourceType === 'MATERIAL' ? f.materialId : null, grade: toNull(f.grade), specification: toNull(f.specification),
      fuelResourceId: f.resourceType === 'EQUIPMENT' ? f.fuelResourceId : null, fuelPerShift: fuel, isActive: f.isActive, rowVersion: edit === 'new' ? null : edit.rowVersion,
    };
    setBusy(true); setErr(undefined); setFe({});
    try {
      if (edit === 'new') await estLibraryApi.createResource(input); else await estLibraryApi.updateResource(edit.id, input);
      toast.success('Đã lưu tài nguyên.'); setEdit(null); qc.invalidateQueries({ queryKey: ['est-resources'] });
    } catch (e) { if (e instanceof HttpError) setFe(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  const columns: Column<ResourceDto>[] = [
    { key: 'code', header: 'Mã', sortKey: 'resourceCode', cell: r => <span className="whitespace-nowrap font-medium">{r.resourceCode}</span> },
    { key: 'name', header: 'Tên tài nguyên', sortKey: 'resourceName', cell: r => <div className="max-w-md"><p className="truncate">{r.resourceName}</p>
      {(r.grade || r.specification || r.materialCode) && <p className="truncate text-xs text-ink-muted">{[r.grade, r.specification, r.materialCode && `Vật tư ${r.materialCode}`].filter(Boolean).join(' · ')}</p>}</div> },
    { key: 'type', header: 'Loại', sortKey: 'resourceType', cell: r => resourceType[r.resourceType] ?? r.resourceType, hideBelow: 'md' },
    { key: 'uom', header: 'Đơn vị', sortKey: 'uomText', cell: r => r.uomText },
    { key: 'fuel', header: 'Nhiên liệu / ca', hideBelow: 'xl', cell: r => r.fuelResourceCode ? `${fmtNumber(r.fuelPerShift)} ${r.fuelResourceCode}` : '' },
    { key: 'used', header: 'Dùng trong', hideBelow: 'lg', cell: r => <span className="text-xs">{r.usedInNorms} định mức · {r.usedInPrices} bảng giá</span> },
    { key: 'st', header: 'Trạng thái', cell: r => <Badge tone={r.isActive ? 'success' : 'neutral'}>{r.isActive ? 'Đang dùng' : 'Ngừng'}</Badge> },
  ];
  return (
    <>
      <PageHeader title="Tài nguyên dự toán" subtitle="Danh mục vật liệu, nhân công, máy thi công dùng chung cho các bộ định mức và bộ giá."
        actions={<Can perm={P.est.libraryManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => open('new')}>Thêm tài nguyên</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên…" label="Tìm tài nguyên" />
          <Select aria-label="Lọc theo loại tài nguyên" value={(params.resourceType as string) ?? ''} onChange={e => update({ resourceType: e.target.value || undefined })} className="lg:w-48">
            <option value="">Mọi loại</option>{Object.entries(resourceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
          <Select aria-label="Lọc theo trạng thái" value={params.active == null ? '' : String(params.active)} onChange={e => update({ active: e.target.value || undefined })} className="lg:w-40">
            <option value="">Tất cả</option><option value="true">Đang dùng</option><option value="false">Ngừng</option></Select>
        </div>
        <DataTable caption="Danh mục tài nguyên dự toán" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={canManage ? open : undefined} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState title="Chưa có tài nguyên" description="Thêm tay hoặc nhập bộ định mức / bảng giá – tài nguyên trong tệp sẽ được tạo khi nhập." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.resourceCode} · {r.resourceName}</p><Badge tone={r.isActive ? 'success' : 'neutral'}>{r.isActive ? 'Đang dùng' : 'Ngừng'}</Badge></div>
              <p className="text-xs text-ink-muted">{resourceType[r.resourceType]} · {r.uomText} · {r.usedInNorms} định mức</p>
            </div>
          )} />
      </Card>

      <Modal open={!!edit} onClose={() => !busy && setEdit(null)} size="lg" title={edit === 'new' ? 'Thêm tài nguyên' : 'Sửa tài nguyên'}
        footer={<>
          {edit !== 'new' && edit && !used && <Button variant="danger" className="mr-auto" onClick={() => { setDel(edit); setEdit(null); }}>Xóa</Button>}
          <Button variant="secondary" onClick={() => setEdit(null)} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Mã tài nguyên" required error={fe.resourceCode}><Input value={f.resourceCode} maxLength={50} onChange={e => setF({ ...f, resourceCode: e.target.value })} /></Field>
          <Field label="Loại" required error={fe.resourceType} hint={used ? 'Tài nguyên đã dùng – không đổi được loại.' : undefined}>
            <Select value={f.resourceType} disabled={!!used} onChange={e => setF({ ...f, resourceType: e.target.value })}>
              {Object.entries(resourceType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Tên tài nguyên" required error={fe.resourceName} className="sm:col-span-2"><Input value={f.resourceName} maxLength={500} onChange={e => setF({ ...f, resourceName: e.target.value })} /></Field>
          <Field label="Đơn vị" required error={fe.uomText}><Input value={f.uomText} maxLength={50} onChange={e => setF({ ...f, uomText: e.target.value })} /></Field>
          <Field label={f.resourceType === 'LABOR' ? 'Bậc thợ' : 'Mác / cấp'} error={fe.grade}><Input value={f.grade} maxLength={100} onChange={e => setF({ ...f, grade: e.target.value })} /></Field>
          <Field label="Quy cách" error={fe.specification} className="sm:col-span-2"><Textarea value={f.specification} maxLength={1000} rows={2} onChange={e => setF({ ...f, specification: e.target.value })} /></Field>
          {f.resourceType === 'MATERIAL' && <Field label="Liên kết vật tư mua hàng" error={fe.materialId} className="sm:col-span-2">
            <MaterialPicker value={f.materialId} valueLabel={f.materialLabel} onChange={(id, label) => setF({ ...f, materialId: id, materialLabel: label })} /></Field>}
          {f.resourceType === 'EQUIPMENT' && <>
            <Field label="Nhiên liệu" error={fe.fuelResourceId}><ResourcePicker value={f.fuelResourceId} valueLabel={f.fuelLabel} type="FUEL"
              onChange={(id, label) => setF({ ...f, fuelResourceId: id, fuelLabel: label })} /></Field>
            <Field label="Định mức nhiên liệu / ca" error={fe.fuelPerShift}><Input inputMode="decimal" value={f.fuelPerShift} onChange={e => setF({ ...f, fuelPerShift: e.target.value })} /></Field>
          </>}
          <Checkbox label="Đang sử dụng" checked={f.isActive} onChange={v => setF({ ...f, isActive: v })} />
        </div>
      </Modal>
      <ConfirmDialog open={!!del} title="Xóa tài nguyên" tone="danger" confirmLabel="Xóa" message={`Xóa tài nguyên ${del?.resourceCode ?? ''}?`}
        onClose={() => setDel(null)} onConfirm={async () => { await estLibraryApi.deleteResource(del!.id); toast.success('Đã xóa.'); qc.invalidateQueries({ queryKey: ['est-resources'] }); }} />
    </>
  );
}
