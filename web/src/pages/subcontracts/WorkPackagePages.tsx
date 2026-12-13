import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Edit3, FileSearch, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, useApprovedBoqItems } from '../../modules/purchasing/shared';
import { workPackageApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { WorkPackageDetail, WorkPackageListItem } from '../../types/procurement';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { contractStatus, rfqStatus, workPackageStatus } from '../../utils/labels';

interface Item { key: number; boqItemId: string; quantity: string; note: string }
let seq = 0;

export function WorkPackageFormDialog({ open, onClose, wp, projectId, onSaved }: { open: boolean; onClose: () => void; wp?: WorkPackageDetail; projectId?: number; onSaved: (w: WorkPackageDetail) => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, packageName: '', scopeOfWork: '', budget: '', plannedStart: '', plannedEnd: '' });
  const [items, setItems] = useState<Item[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const boq = useApprovedBoqItems(open ? f.projectId : null);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (wp) {
      setF({ projectId: wp.projectId, projectLabel: `${wp.projectCode} – ${wp.projectName}`, packageName: wp.packageName, scopeOfWork: wp.scopeOfWork ?? '', budget: String(wp.budgetAmount), plannedStart: wp.plannedStart ?? '', plannedEnd: wp.plannedEnd ?? '' });
      setItems(wp.items.map(i => ({ key: ++seq, boqItemId: String(i.boqItemId), quantity: String(i.quantity), note: i.note ?? '' })));
    } else { setF({ projectId: projectId ?? null, projectLabel: null, packageName: '', scopeOfWork: '', budget: '', plannedStart: '', plannedEnd: '' }); setItems([{ key: ++seq, boqItemId: '', quantity: '', note: '' }]); }
  }, [open, wp, projectId]);
  const estimate = items.reduce((s, i) => s + (parseNumber(i.quantity) ?? 0) * (boq.data?.find(b => b.id === Number(i.boqItemId))?.unitPrice ?? 0), 0);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.projectId) fe.projectId = 'Chọn dự án.';
    if (!f.packageName.trim()) fe.packageName = 'Nhập tên gói.';
    items.forEach((i, n) => { if (!i.boqItemId) fe[`items[${n}].boqItemId`] = 'Chọn hạng mục'; if (!(parseNumber(i.quantity)! > 0)) fe[`items[${n}].quantity`] = 'Khối lượng > 0'; });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        projectId: f.projectId!, packageName: f.packageName.trim(), scopeOfWork: f.scopeOfWork.trim() || null, budgetAmount: f.budget ? parseNumber(f.budget) : null,
        plannedStart: f.plannedStart || null, plannedEnd: f.plannedEnd || null, rowVersion: wp?.rowVersion ?? null,
        items: items.map(i => ({ boqItemId: Number(i.boqItemId), quantity: parseNumber(i.quantity)!, note: i.note.trim() || null })),
      };
      const saved = wp ? await workPackageApi.update(wp.id, body) : await workPackageApi.create(body);
      qc.invalidateQueries({ queryKey: ['work-packages'] }); toast.success(wp ? 'Đã cập nhật gói.' : `Đã tạo gói ${saved.packageCode}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={wp ? `Sửa gói ${wp.packageCode}` : 'Tạo gói thầu phụ'}
      description="Gói gồm các hạng mục của BOQ đã duyệt. Khối lượng một hạng mục chỉ được giao một lần trên các gói còn hiệu lực."
      footer={<><span className="mr-auto text-sm text-ink-muted">Theo đơn giá BOQ: <b className="tabular-nums text-ink">{fmtMoney(estimate)}</b></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required error={errs.projectId} className="sm:col-span-2">
          {wp ? <Input value={f.projectLabel ?? ''} disabled /> : <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />}
        </Field>
        <Field label="Tên gói" required error={errs.packageName} className="sm:col-span-2"><Input value={f.packageName} onChange={e => setF({ ...f, packageName: e.target.value })} maxLength={255} /></Field>
        <Field label="Phạm vi công việc" error={errs.scopeOfWork} className="sm:col-span-2"><Textarea value={f.scopeOfWork} onChange={e => setF({ ...f, scopeOfWork: e.target.value })} /></Field>
        <Field label="Bắt đầu KH" error={errs.plannedStart}><Input type="date" value={f.plannedStart} onChange={e => setF({ ...f, plannedStart: e.target.value })} /></Field>
        <Field label="Kết thúc KH" error={errs.plannedEnd}><Input type="date" value={f.plannedEnd} onChange={e => setF({ ...f, plannedEnd: e.target.value })} /></Field>
        <Field label="Ngân sách gói" error={errs.budgetAmount} hint="Bỏ trống: tính theo đơn giá BOQ"><Input inputMode="decimal" value={f.budget} onChange={e => setF({ ...f, budget: e.target.value })} /></Field>
      </div>
      <div className="mb-2 mt-5 flex items-center justify-between"><h3 className="text-sm font-semibold">Hạng mục ({items.length})</h3>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={!f.projectId} onClick={() => setItems(is => [...is, { key: ++seq, boqItemId: '', quantity: '', note: '' }])}>Thêm hạng mục</Button></div>
      {f.projectId && boq.data?.length === 0 && <Alert tone="warning" className="mb-2">Dự án chưa có BOQ đã duyệt.</Alert>}
      {errs.items && <Alert tone="danger" className="mb-2">{errs.items}</Alert>}
      <ol className="space-y-2">{items.map((i, n) => {
        const b = boq.data?.find(x => x.id === Number(i.boqItemId));
        const upd = (p: Partial<Item>) => setItems(is => is.map(x => (x.key === i.key ? { ...x, ...p } : x)));
        return (
          <li key={i.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
            <Field label={`Hạng mục ${n + 1}`} className="sm:col-span-6" error={errs[`items[${n}].boqItemId`]}>
              <Select value={i.boqItemId} onChange={e => { const x = boq.data?.find(y => y.id === Number(e.target.value)); upd({ boqItemId: e.target.value, quantity: i.quantity || (x ? String(x.quantity) : '') }); }}>
                <option value="">— Chọn —</option>{boq.data?.map(x => <option key={x.id} value={x.id}>{x.boqNo} · {x.itemNo} {x.description}</option>)}
              </Select>
            </Field>
            <Field label={`Khối lượng${b ? ` (BOQ ${fmtNumber(b.quantity)} ${b.uomCode ?? ''})` : ''}`} className="sm:col-span-3" error={errs[`items[${n}].quantity`]}><Input inputMode="decimal" value={i.quantity} onChange={e => upd({ quantity: e.target.value })} /></Field>
            <Field label="Ghi chú" className="sm:col-span-2"><Input value={i.note} onChange={e => upd({ note: e.target.value })} /></Field>
            <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa hạng mục ${n + 1}`} disabled={items.length === 1} onClick={() => setItems(is => is.filter(x => x.key !== i.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
          </li>);
      })}</ol>
    </Modal>
  );
}

export default function WorkPackageListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['work-packages', params], queryFn: () => workPackageApi.list(params), placeholderData: keepPreviousData });
  const [open, setOpen] = useState(false);
  const columns: Column<WorkPackageListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'packageCode', cell: r => <span className="font-medium text-primary">{r.packageCode}</span> },
    { key: 'name', header: 'Tên gói', sortKey: 'packageName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.packageName}</p><p className="text-xs text-ink-muted">{r.items} hạng mục</p></div> },
    { key: 'prj', header: 'Dự án', sortKey: 'projectName', cell: r => r.projectCode, hideBelow: 'md' },
    { key: 'plan', header: 'Kế hoạch', sortKey: 'plannedStart', cell: r => `${fmtDate(r.plannedStart)} – ${fmtDate(r.plannedEnd)}`, hideBelow: 'xl' },
    { key: 'budget', header: 'Ngân sách', sortKey: 'budgetAmount', align: 'right', cell: r => <span className="whitespace-nowrap tabular-nums">{fmtMoney(r.budgetAmount)}</span> },
    { key: 'ctr', header: 'Hợp đồng', cell: r => r.contractNo ?? '—', hideBelow: 'lg' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={workPackageStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Gói thầu phụ" subtitle="Chia BOQ đã duyệt thành gói giao thầu phụ → mời báo giá thầu phụ → chọn → hợp đồng thầu phụ."
        actions={<Can perm={P.sub.packageManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo gói</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, dự án…" label="Tìm gói thầu phụ" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(workPackageStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
        </div>
        <DataTable caption="Danh sách gói thầu phụ" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/work-packages/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.packageCode} · {r.packageName}</p><LabelBadge map={workPackageStatus} status={r.status} /></div>
              <p className="text-xs text-ink-muted">{r.projectCode} · {r.items} hạng mục · {fmtMoney(r.budgetAmount)}</p>
            </div>
          )} />
      </Card>
      <WorkPackageFormDialog open={open} onClose={() => setOpen(false)} onSaved={w => nav(`/work-packages/${w.id}`)} />
    </>
  );
}

function RfqDialog({ wp, open, onClose }: { wp: WorkPackageDetail; open: boolean; onClose: () => void }) {
  const nav = useNavigate();
  const [f, setF] = useState({ title: '', deadline: '', location: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    const d = new Date(Date.now() + 5 * 86_400_000); d.setHours(17, 0, 0, 0);
    setF({ title: '', deadline: new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16), location: '' }); setErr(undefined);
  }, [open]);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      const r = await workPackageApi.createRfq(wp.id, { title: f.title.trim() || null, deadlineAt: new Date(f.deadline).toISOString(), currencyCode: 'VND', deliveryLocation: f.location.trim() || null, terms: null });
      toast.success(`Đã tạo ${r.rfqNo}. Mời thầu phụ để gửi.`); nav(`/rfqs/${r.id}`);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Mời báo giá thầu phụ" description="Danh mục = các hạng mục của gói (khối lượng, ĐVT theo BOQ). Chỉ mời được đối tác là thầu phụ đã duyệt. Giá niêm phong đến khi mở thầu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo yêu cầu báo giá</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Tiêu đề" hint="Bỏ trống: theo mã & tên gói"><Input value={f.title} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
        <Field label="Hạn nộp báo giá" required><Input type="datetime-local" value={f.deadline} onChange={e => setF({ ...f, deadline: e.target.value })} /></Field>
        <Field label="Địa điểm thi công"><Input value={f.location} onChange={e => setF({ ...f, location: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function WorkPackageDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['work-package', id], queryFn: () => workPackageApi.get(id) });
  const canManage = useCan(P.sub.packageManage);
  const canRfq = useCan(P.rfq.manage);
  const [dlg, setDlg] = useState<null | 'edit' | 'rfq' | 'cancel'>(null);
  useCrumb(`/work-packages/${id}`, q.data?.packageCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const w = q.data;
  const set = (d: WorkPackageDetail) => { qc.setQueryData(['work-package', id], d); qc.invalidateQueries({ queryKey: ['work-packages'] }); };
  return (
    <>
      <PageHeader title={w.packageName} meta={<><Badge>{w.packageCode}</Badge><LabelBadge map={workPackageStatus} status={w.status} dot /></>}
        subtitle={<>Dự án <Link to={`/projects/${w.projectId}`} className="font-medium text-primary hover:underline">{w.projectCode} – {w.projectName}</Link></>}
        actions={canManage && <>
          {w.status === 'DRAFT' && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>}
          {w.status === 'DRAFT' && canRfq && <Button icon={<FileSearch className="h-4 w-4" />} onClick={() => setDlg('rfq')}>Mời báo giá thầu phụ</Button>}
          {(w.status === 'DRAFT' || w.status === 'AWARDED') && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy gói</Button>}
        </>} />
      {w.status === 'AWARDED' && <Alert tone="info" className="mb-4">Đã chọn thầu phụ. Mở phiên báo giá đã trao để lập hợp đồng thầu phụ.</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Hạng mục" subtitle="Khối lượng giao / khối lượng BOQ" />
          {w.items.length === 0 ? <EmptyState title="Chưa có hạng mục" /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Hạng mục gói thầu phụ</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Hạng mục</th><th className="px-4 py-2 text-right">KL giao</th><th className="px-4 py-2 text-right">KL BOQ</th><th className="px-4 py-2 text-right">Đơn giá BOQ</th><th className="px-4 py-2 text-right">Thành tiền</th></tr></thead>
              <tbody className="divide-y divide-line">{w.items.map(i => (
                <tr key={i.id}><td className="px-4 py-2"><span className="font-mono text-xs">{i.itemNo}</span> {i.description}{i.note && <p className="text-xs text-ink-muted">{i.note}</p>}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(i.quantity)} {i.uomCode}</td><td className="px-4 py-2 text-right tabular-nums">{fmtNumber(i.boqQuantity)}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(i.unitPrice)}</td><td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(i.amount)}</td></tr>))}</tbody>
            </table></div>)}
        </Card>
        <div className="space-y-4">
          <Card><CardBody><dl className="grid grid-cols-2 gap-4">
            <Info label="Ngân sách"><span className="tabular-nums">{fmtMoney(w.budgetAmount)}</span></Info>
            <Info label="Kế hoạch">{fmtDate(w.plannedStart)} – {fmtDate(w.plannedEnd)}</Info>
            <Info label="Hợp đồng">{w.contractId ? <Link to={`/contracts/${w.contractId}`} className="text-primary hover:underline">{w.contractNo}</Link> : null}</Info>
            <Info label="Giá trị HĐ">{w.contractValue != null ? <span className="tabular-nums">{fmtMoney(w.contractValue)}</span> : null}</Info>
          </dl>{w.contractStatus && <div className="mt-3"><LabelBadge map={contractStatus} status={w.contractStatus} /></div>}
            {w.scopeOfWork && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm">{w.scopeOfWork}</p>}</CardBody></Card>
          <Card><CardHeader title="Yêu cầu báo giá" />{w.rfqs.length === 0 ? <EmptyState title="Chưa mời báo giá" /> : (
            <ul className="divide-y divide-line">{w.rfqs.map(r => <li key={r.id} className="flex items-center gap-3 px-4 py-3"><Link to={`/rfqs/${r.id}`} className="min-w-0 flex-1 truncate font-medium hover:text-primary">{r.no} <span className="font-normal text-ink-muted">{r.title}</span></Link><LabelBadge map={rfqStatus} status={r.status} /></li>)}</ul>)}</Card>
        </div>
      </div>
      <WorkPackageFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} wp={w} onSaved={set} />
      <RfqDialog wp={w} open={dlg === 'rfq'} onClose={() => setDlg(null)} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy gói thầu phụ" confirmLabel="Hủy gói" tone="danger" requireReason
        message="Khối lượng của gói được trả lại BOQ để giao gói khác. Gói không bị xóa."
        onConfirm={async r => { set(await workPackageApi.cancel(id, r)); toast.success('Đã hủy gói.'); }} />
    </>
  );
}
