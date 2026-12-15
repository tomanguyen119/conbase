import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Calculator, Eye, Play } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { Info } from '../../modules/purchasing/shared';
import { depreciationApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { DepreciationLineDto, DepreciationPreview, DepreciationRunListItem } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { depreciationStatus } from '../../utils/labels';

const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: Math.max(items.length, 1), total: items.length });
const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

/** Lines of a preview or a posted run: asset, accumulated before, this period, after, book value and the project shares by days assigned. */
function LinesTable({ lines, caption }: { lines: DepreciationLineDto[]; caption: string }) {
  const columns: Column<DepreciationLineDto>[] = [
    { key: 'eq', header: 'Tài sản', cell: l => <div><Link to={`/equipment/${l.equipmentId}`} onClick={e => e.stopPropagation()} className="font-medium text-primary hover:underline">{l.equipmentCode}</Link>
      <p className="text-xs text-ink-muted">{l.equipmentName} · NG {fmtMoney(l.purchaseCost)} · {l.usefulLifeMonths} tháng</p></div> },
    { key: 'open', header: 'Lũy kế đầu kỳ', align: 'right', hideBelow: 'md', cell: l => <span className="tabular-nums">{fmtMoney(l.openingAccumulated)}</span> },
    { key: 'amt', header: 'Trích kỳ này', align: 'right', cell: l => <span className="font-medium tabular-nums">{fmtMoney(l.amount)}</span> },
    { key: 'acc', header: 'Lũy kế cuối kỳ', align: 'right', hideBelow: 'lg', cell: l => <span className="tabular-nums">{fmtMoney(l.accumulatedAmount)}</span> },
    { key: 'bv', header: 'Giá trị còn lại', align: 'right', hideBelow: 'lg', cell: l => <span className="tabular-nums">{fmtMoney(l.bookValue)}</span> },
    { key: 'prj', header: 'Phân bổ dự án', cell: l => (l.projects.length === 0 ? <span className="text-ink-muted">Không điều động</span>
      : <ul className="text-xs">{l.projects.map(x => <li key={x.projectId}><Link to={`/projects/${x.projectId}`} onClick={e => e.stopPropagation()} className="text-primary hover:underline">{x.projectCode}</Link>
        {' '}· {x.days} ngày · <span className="tabular-nums">{fmtMoney(x.amount)}</span></li>)}</ul>) },
  ];
  return <DataTable caption={caption} columns={columns} data={paged(lines)} rowKey={l => l.equipmentId}
    empty={<EmptyState title="Không có tài sản cần trích" />}
    mobileCard={l => <div><div className="flex justify-between gap-2"><p className="font-medium">{l.equipmentCode}</p><span className="tabular-nums">{fmtMoney(l.amount)}</span></div>
      <p className="text-xs text-ink-muted">{l.equipmentName}{l.projectAmount ? ` · dự án ${fmtMoney(l.projectAmount)}` : ''}</p></div>} />;
}

// ------------------------------------------------------------------ run dialog
function RunDialog({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved: (id: number) => void }) {
  const periods = useQuery({ queryKey: ['depreciation-periods'], queryFn: depreciationApi.periods, enabled: open });
  const [f, setF] = useState({ periodId: '', toProjects: true, note: '' });
  const [preview, setPreview] = useState<DepreciationPreview>();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ periodId: '', toProjects: true, note: '' }); setPreview(undefined); setErr(undefined); } }, [open]);
  const open_ = (periods.data ?? []).filter(p => !p.isClosed).sort((a, b) => b.startDate.localeCompare(a.startDate));
  const input = () => ({ fiscalPeriodId: Number(f.periodId), postToProjects: f.toProjects, note: f.note.trim() || null });
  const change = (p: Partial<typeof f>) => { setF(x => ({ ...x, ...p })); setPreview(undefined); setErr(undefined); };
  const doPreview = async () => {
    if (!f.periodId) { setErr('Chọn kỳ kế toán.'); return; }
    setBusy(true); setErr(undefined);
    try { setPreview(await depreciationApi.preview(input())); } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const run = async () => {
    setBusy(true); setErr(undefined);
    try { const r = await depreciationApi.run(input()); toast.success(`Đã trích khấu hao kỳ ${r.run.periodCode}.`); onSaved(r.run.id); }
    catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Trích khấu hao theo kỳ"
      description="Đường thẳng theo tháng tròn cho thiết bị sở hữu còn sử dụng (kể cả thanh lý trong kỳ). Kỳ trước chưa trích thì kỳ này trích bù đến cuối kỳ. Mỗi kỳ chỉ trích một lần và phải trích theo thứ tự."
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button>
        {preview ? <Button loading={busy} icon={<Play className="h-4 w-4" />} disabled={preview.assetCount === 0} onClick={run}>Trích khấu hao</Button>
          : <Button loading={busy} icon={<Eye className="h-4 w-4" />} onClick={doPreview}>Xem trước</Button>}</>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {periods.error && <Alert tone="danger" className="mb-3">{errText(periods.error)}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Kỳ kế toán" required hint="Chỉ các kỳ chưa khóa sổ; kỳ phải kết thúc trước hôm nay.">
          <Select value={f.periodId} onChange={e => change({ periodId: e.target.value })}>
            <option value="">Chọn kỳ…</option>{open_.map(p => <option key={p.id} value={p.id}>{p.periodCode} ({fmtDate(p.startDate)} – {fmtDate(p.endDate)})</option>)}
          </Select>
        </Field>
        <Field label="Phân bổ vào chi phí dự án">
          <label className="flex min-h-10 items-center gap-2 text-sm">
            <input type="checkbox" className="h-4 w-4" checked={f.toProjects} onChange={e => change({ toProjects: e.target.checked })} />
            Chia theo số ngày điều động trong kỳ, ghi vào sổ chi phí dự án
          </label>
        </Field>
        <Field label="Ghi chú" className="sm:col-span-2"><Textarea rows={2} maxLength={500} value={f.note} onChange={e => change({ note: e.target.value })} /></Field>
      </div>
      {preview && <div className="mt-4">
        <dl className="mb-3 grid gap-3 sm:grid-cols-3">
          <Info label="Số tài sản"><span className="tabular-nums">{preview.assetCount}</span></Info>
          <Info label="Tổng khấu hao kỳ"><span className="tabular-nums">{fmtMoney(preview.totalAmount)}</span></Info>
          <Info label="Phân bổ dự án"><span className="tabular-nums">{fmtMoney(preview.projectAmount)}</span>
            {preview.postToProjects && <span className="block text-xs font-normal text-ink-muted">Phần ngày không điều động không phân bổ.</span>}</Info>
        </dl>
        <LinesTable lines={preview.lines} caption={`Xem trước khấu hao kỳ ${preview.periodCode}`} />
      </div>}
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function DepreciationListPage() {
  const nav = useNavigate();
  const qc = useQueryClient();
  const [year, setYear] = useState(String(new Date().getFullYear()));
  const [running, setRunning] = useState(false);
  const q = useQuery({ queryKey: ['depreciation-runs', year], queryFn: () => depreciationApi.list(year ? Number(year) : null), placeholderData: keepPreviousData });
  const now = new Date().getFullYear();
  const columns: Column<DepreciationRunListItem>[] = [
    { key: 'p', header: 'Kỳ', cell: r => <div><p className="font-medium text-primary">{r.periodCode}</p><p className="text-xs text-ink-muted">{fmtDate(r.startDate)} – {fmtDate(r.endDate)}</p></div> },
    { key: 'n', header: 'Tài sản', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{r.assetCount}</span> },
    { key: 'amt', header: 'Khấu hao', align: 'right', cell: r => <span className="tabular-nums">{fmtMoney(r.totalAmount)}</span> },
    { key: 'prj', header: 'Phân bổ dự án', align: 'right', hideBelow: 'md', cell: r => (r.postToProjects ? <span className="tabular-nums">{fmtMoney(r.projectAmount)}</span> : <span className="text-ink-muted">Không phân bổ</span>) },
    { key: 'by', header: 'Người trích', hideBelow: 'lg', cell: r => <span className="text-sm">{r.createdByName} · {fmtDateTime(r.createdAt)}</span> },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={depreciationStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Trích khấu hao thiết bị" subtitle="Khấu hao TSCĐ theo kỳ kế toán, phân bổ vào chi phí dự án theo ngày điều động."
        actions={<Can perm={P.eqp.manage}><Button icon={<Calculator className="h-4 w-4" />} onClick={() => setRunning(true)}>Trích khấu hao</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row sm:items-center">
          <Select aria-label="Năm" value={year} onChange={e => setYear(e.target.value)} className="sm:w-36">
            <option value="">Mọi năm</option>{Array.from({ length: 8 }, (_, i) => now + 1 - i).map(y => <option key={y} value={y}>Năm {y}</option>)}
          </Select>
        </div>
        <DataTable caption="Các lần trích khấu hao" columns={columns} data={q.data && paged(q.data)} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/equipment-depreciation/${r.id}`)}
          empty={<EmptyState icon={<Calculator className="h-6 w-6" />} title="Chưa trích khấu hao" description="Cuối mỗi kỳ (sau khi kỳ kết thúc, trước khi khóa sổ) trích khấu hao thiết bị sở hữu." />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.periodCode}</p><LabelBadge map={depreciationStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.assetCount} tài sản · {fmtMoney(r.totalAmount)}</p></div>} />
      </Card>
      <RunDialog open={running} onClose={() => setRunning(false)} onSaved={id => { setRunning(false); qc.invalidateQueries({ queryKey: ['depreciation-runs'] }); nav(`/equipment-depreciation/${id}`); }} />
    </>
  );
}

// ------------------------------------------------------------------ detail
export function DepreciationDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['depreciation-run', id], queryFn: () => depreciationApi.get(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.eqp.manage);
  const [cancelling, setCancelling] = useState(false);
  useCrumb(`/equipment-depreciation/${id}`, q.data ? `Kỳ ${q.data.run.periodCode}` : undefined);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const { run: r, lines, canCancel } = q.data;
  return (
    <>
      <PageHeader title={`Khấu hao kỳ ${r.periodCode}`} meta={<><LabelBadge map={depreciationStatus} status={r.status} dot />{r.postToProjects && <Badge tone="info">Phân bổ dự án</Badge>}</>}
        subtitle={`${fmtDate(r.startDate)} – ${fmtDate(r.endDate)}`}
        actions={canManage && canCancel && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancelling(true)}>Hủy lần trích</Button>} />
      {r.status === 'CANCELLED' && <Alert tone="info" className="mb-4">Đã hủy bởi {r.cancelledByName} lúc {fmtDateTime(r.cancelledAt!)}: {r.cancelReason}</Alert>}
      {r.status === 'POSTED' && !canCancel && canManage && <Alert tone="info" className="mb-4">Chỉ hủy được lần trích mới nhất, khi kỳ chưa khóa sổ.</Alert>}
      <Card className="mb-4"><CardHeader title="Tổng hợp" /><CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <Info label="Số tài sản"><span className="tabular-nums">{r.assetCount}</span></Info>
        <Info label="Tổng khấu hao"><span className="tabular-nums">{fmtMoney(r.totalAmount)}</span></Info>
        <Info label="Phân bổ dự án">{r.postToProjects ? <span className="tabular-nums">{fmtMoney(r.projectAmount)}</span> : 'Không phân bổ'}</Info>
        <Info label="Người trích">{r.createdByName} · {fmtDateTime(r.createdAt)}</Info>
        {r.note && <Info label="Ghi chú"><span className="whitespace-pre-line">{r.note}</span></Info>}
      </dl></CardBody></Card>
      <Card><LinesTable lines={lines} caption={`Chi tiết khấu hao kỳ ${r.periodCode}`} /></Card>
      <ConfirmDialog open={cancelling} onClose={() => setCancelling(false)} title="Hủy lần trích khấu hao" tone="danger" confirmLabel="Hủy lần trích" requireReason
        message={r.postToProjects ? 'Hệ thống ghi bút toán đảo phần đã phân bổ vào chi phí dự án (ngày hôm nay) và đánh dấu lần trích đã hủy; có thể trích lại kỳ này.'
          : 'Lần trích được đánh dấu đã hủy; có thể trích lại kỳ này.'}
        onConfirm={async reason => {
          qc.setQueryData(['depreciation-run', id], await depreciationApi.cancel(id, reason!));
          qc.invalidateQueries({ queryKey: ['depreciation-runs'] }); qc.invalidateQueries({ queryKey: ['equipment-item'] });
          toast.success('Đã hủy lần trích khấu hao.');
        }} />
    </>
  );
}
