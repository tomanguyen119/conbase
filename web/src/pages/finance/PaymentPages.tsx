import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, BadgeCheck, CalendarRange, CheckCircle2, Landmark, Lock, Plus, Send, Trash2, XCircle } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { ApprovalCard, today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { useActiveBanks, useFinAction, useIdempotencyKey } from '../../modules/finance/hooks';
import { orderApi, payableApi, planApi } from '../../services/financeApi';
import { useAuth } from '../../stores/authStore';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { PaymentOrderDto, PlanDetail, PlanLineDto, PlanListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { orderStatus, planLineStatus, planStatus, priority } from '../../utils/labels';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const nextMonday = () => { const d = new Date(); d.setDate(d.getDate() + ((8 - d.getDay()) % 7 || 7)); return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 10); };

function PlanCreateDialog({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved: (p: PlanDetail) => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ week: '', note: '' });
  useLayoutEffect(() => { if (open) { setF({ week: nextMonday(), note: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Lập kế hoạch thanh toán tuần" description="Mỗi tuần (ISO) có một kế hoạch; không lập cho tuần đã qua."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => f.week ? void a.run(() => planApi.create({ weekDate: f.week, note: f.note.trim() || null }), 'Đã lập kế hoạch.').then(p => p && onSaved(p)) : a.setErr('Chọn một ngày trong tuần.')}>Lập</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Một ngày trong tuần" required><Input type="date" min={today()} value={f.week} onChange={e => setF({ ...f, week: e.target.value })} /></Field>
        <Field label="Ghi chú"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function PaymentPlanListPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['plans', params], queryFn: () => planApi.list(params), placeholderData: keepPreviousData });
  const banks = useActiveBanks();
  const [open, setOpen] = useState(false);
  const vnd = (banks.data ?? []).filter(b => b.currencyCode === 'VND');
  const columns: Column<PlanListItem>[] = [
    { key: 'no', header: 'Kế hoạch', cell: r => <div><p className="font-medium text-primary">{r.planNo}</p><p className="text-xs text-ink-muted">Tuần {r.weekNo}/{r.weekYear}</p></div> },
    { key: 'week', header: 'Thời gian', cell: r => `${fmtDate(r.weekStart)} – ${fmtDate(r.weekEnd)}`, hideBelow: 'md' },
    { key: 'lines', header: 'Khoản chi', align: 'right', cell: r => r.lineCount, hideBelow: 'lg' },
    { key: 'prop', header: 'Đề xuất', align: 'right', cell: r => <Money v={r.totalProposed} />, hideBelow: 'md' },
    { key: 'appr', header: 'Được duyệt', align: 'right', cell: r => <Money v={r.totalApproved} /> },
    { key: 'paid', header: 'Đã chi', align: 'right', cell: r => <Money v={r.paidAmount} />, hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={planStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Kế hoạch chi" subtitle="Chi tiền chỉ từ kế hoạch đã duyệt, trong giới hạn tiền khả dụng; mỗi khoản chi được xác nhận theo chứng từ ngân hàng."
        actions={<><ProcessMapButton module="cash" />{<Can perm={P.pay.planManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Lập kế hoạch</Button></Can>}</>} />
      <div className="mb-4 grid gap-3 sm:grid-cols-3">
        <StatCard label="Số dư ngân hàng (VND)" value={fmtMoney(vnd.reduce((s, b) => s + b.balance, 0))} icon={<Landmark className="h-5 w-5" />} to="/bank-accounts" />
        <StatCard label="Lệnh chi đang xử lý" value={fmtMoney(vnd.reduce((s, b) => s + b.pendingOut, 0))} icon={<Lock className="h-5 w-5" />} tone="warning" to="/payment-orders" />
        <StatCard label="Khả dụng để chi" value={fmtMoney(vnd.reduce((s, b) => s + Math.max(0, b.available), 0))} icon={<CheckCircle2 className="h-5 w-5" />} tone="success" />
      </div>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-48">
            <option value="">Mọi trạng thái</option>{Object.entries(planStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách kế hoạch thanh toán" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/payment-plans/${r.id}`)} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<CalendarRange className="h-6 w-6" />} title="Chưa có kế hoạch thanh toán" />}
          mobileCard={r => <div><div className="flex justify-between gap-2"><p className="font-medium">{r.planNo} · tuần {r.weekNo}</p><LabelBadge map={planStatus} status={r.status} /></div>
            <p className="text-sm">Duyệt <Money v={r.totalApproved} /> · đã chi <Money v={r.paidAmount} /></p></div>} />
      </Card>
      <PlanCreateDialog open={open} onClose={() => setOpen(false)} onSaved={p => nav(`/payment-plans/${p.id}`)} />
    </>
  );
}

function AddLineDialog({ plan, open, onClose }: { plan: PlanDetail; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const banks = useActiveBanks(open);
  const payables = useQuery({ queryKey: ['payables', 'plannable'], enabled: open, queryFn: () => payableApi.list({ openOnly: true, pageSize: 200, sort: 'dueDate' }) });
  const choices = (payables.data?.items ?? []).filter(p => p.unscheduled > 0 && !plan.lines.some(l => l.payableId === p.id));
  const [f, setF] = useState({ payable: '', amount: '', priority: 'NORMAL', bank: '', desc: '' });
  useLayoutEffect(() => { if (open) { setF({ payable: '', amount: '', priority: 'NORMAL', bank: '', desc: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const chosen = choices.find(p => p.id === Number(f.payable));
  const submit = () => {
    const v = parseNumber(f.amount);
    if (!chosen) return a.setErr('Chọn công nợ.');
    if (v == null || v <= 0 || v > chosen.unscheduled) return a.setErr(`Số tiền phải > 0 và không vượt phần chưa lên kế hoạch (${fmtMoney(chosen.unscheduled)}).`);
    void a.run(() => planApi.addLine(plan.id, { payableId: chosen.id, amount: v, priority: f.priority, sourceBankAccountId: f.bank ? Number(f.bank) : null, description: f.desc.trim() || null }), 'Đã thêm khoản chi.');
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Thêm khoản chi" description="Số tiền được giữ chỗ trên công nợ ngay khi thêm – một công nợ không thể được lên kế hoạch quá số còn phải trả."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Thêm</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Công nợ phải trả" required className="sm:col-span-2"><Select value={f.payable} onChange={e => { const p = choices.find(x => x.id === Number(e.target.value)); setF({ ...f, payable: e.target.value, amount: p ? String(p.unscheduled) : '' }); }}>
          <option value="">{payables.isLoading ? 'Đang tải…' : 'Chọn công nợ…'}</option>
          {choices.map(p => <option key={p.id} value={p.id}>{p.payableNo} · {p.partnerName} · hạn {fmtDate(p.dueDate)} · còn {new Intl.NumberFormat('vi-VN').format(p.unscheduled)}</option>)}</Select></Field>
        <Field label="Số tiền đề xuất" required><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Ưu tiên"><Select value={f.priority} onChange={e => setF({ ...f, priority: e.target.value })}>{Object.entries(priority).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tài khoản chi dự kiến" className="sm:col-span-2"><Select value={f.bank} onChange={e => setF({ ...f, bank: e.target.value })}>
          <option value="">Chọn khi lập lệnh chi</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode} – khả dụng {new Intl.NumberFormat('vi-VN').format(b.available)}</option>)}</Select></Field>
      </div>
    </Modal>
  );
}

function AmountDialog({ title, description, max, initial, open, onClose, onSave }: { title: string; description: string; max: number; initial: number; open: boolean; onClose: () => void; onSave: (v: number) => Promise<unknown> }) {
  const a = useFinAction(onClose);
  const [v, setV] = useState('');
  useLayoutEffect(() => { if (open) { setV(String(initial)); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => { const n = parseNumber(v); if (n == null || n < 0 || n > max) return a.setErr(`Số tiền từ 0 đến ${fmtMoney(max)}.`); void a.run(() => onSave(n), 'Đã cập nhật.'); };
  return (
    <Modal open={open} onClose={onClose} size="sm" title={title} description={description}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <Field label="Số tiền" hint={`Tối đa ${fmtMoney(max)}`}><Input inputMode="decimal" value={v} onChange={e => setV(e.target.value)} /></Field>
    </Modal>
  );
}

function OrderDialog({ plan, line, open, onClose }: { plan: PlanDetail; line: PlanLineDto; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const idem = useIdempotencyKey();
  const banks = useActiveBanks(open);
  const [bank, setBank] = useState('');
  useLayoutEffect(() => { if (open) { setBank(line.sourceBankAccountId ? String(line.sourceBankAccountId) : ''); a.setErr(undefined); idem.renew(); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const amount = line.approvedAmount ?? 0;
  const chosen = (banks.data ?? []).find(b => b.id === Number(bank));
  return (
    <Modal open={open} onClose={onClose} size="md" title={`Lập lệnh chi – ${line.payableNo}`}
      description="Lệnh chi giữ chỗ trên số dư khả dụng của tài khoản. Tiền chỉ được coi là đã chi khi người có quyền xác nhận theo chứng từ ngân hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={() => bank ? void a.run(() => planApi.order(plan.id, line.id, Number(bank), idem.key), 'Đã lập lệnh chi.') : a.setErr('Chọn tài khoản chi.')}>Lập lệnh chi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <p className="mb-3 text-sm">Thụ hưởng <span className="font-medium">{line.partnerName}</span> · số tiền <Money v={amount} strong /></p>
      <Field label="Tài khoản chi" required><Select value={bank} onChange={e => setBank(e.target.value)}>
        <option value="">Chọn tài khoản…</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName} – khả dụng {new Intl.NumberFormat('vi-VN').format(b.available)}</option>)}</Select></Field>
      {chosen && chosen.available < amount && <Alert tone="warning" className="mt-3">Số dư khả dụng không đủ – hệ thống sẽ từ chối lệnh chi.</Alert>}
    </Modal>
  );
}

export function PaymentPlanDetailPage() {
  const id = Number(useParams().id);
  const me = useAuth(s => s.me);
  const q = useQuery({ queryKey: ['plan', id], queryFn: () => planApi.get(id) });
  const canManage = useCan(P.pay.planManage);
  const canApprove = useCan(P.pay.planApprove);
  const [dlg, setDlg] = useState<null | 'add' | 'submit' | 'cancel' | 'close'>(null);
  const [edit, setEdit] = useState<PlanLineDto | null>(null);
  const [approve, setApprove] = useState<PlanLineDto | null>(null);
  const [order, setOrder] = useState<PlanLineDto | null>(null);
  const [remove, setRemove] = useState<PlanLineDto | null>(null);
  const act = useFinAction();
  useCrumb(`/payment-plans/${id}`, q.data?.planNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const p = q.data;
  const draft = p.status === 'DRAFT';
  const executing = p.status === 'APPROVED' || p.status === 'EXECUTING';
  const canAdjust = canApprove && p.status === 'PENDING_APPROVAL' && p.createdBy !== me?.userId;
  const headroom = p.availableCash - p.committedElsewhere;
  return (
    <>
      <PageHeader title={`${p.planNo} · tuần ${p.weekNo}/${p.weekYear}`} meta={<LabelBadge map={planStatus} status={p.status} dot />}
        subtitle={`${fmtDate(p.weekStart)} – ${fmtDate(p.weekEnd)} · lập bởi ${p.createdByName ?? '—'}`}
        actions={canManage && <>
          {draft && <><Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>
            <Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('add')}>Thêm khoản chi</Button>
            <Button icon={<Send className="h-4 w-4" />} disabled={p.lines.length === 0} onClick={() => setDlg('submit')}>Trình duyệt</Button></>}
          {executing && <Button variant="secondary" icon={<Lock className="h-4 w-4" />} onClick={() => setDlg('close')}>Đóng kế hoạch</Button>}
        </>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {(draft || p.status === 'PENDING_APPROVAL') && (
        <Alert tone={p.totalApproved > headroom ? 'danger' : 'info'} className="mb-4">
          Tiền khả dụng {fmtMoney(p.availableCash)} − đã duyệt ở kế hoạch khác {fmtMoney(p.committedElsewhere)} = <span className="font-semibold">{fmtMoney(headroom)}</span>.
          {p.totalApproved > headroom ? ' Tổng duyệt vượt tiền khả dụng – hệ thống sẽ từ chối phê duyệt.' : ' Khi phê duyệt, tổng được duyệt phải nằm trong giới hạn này.'}
        </Alert>)}
      <div className="mb-4 grid gap-3 sm:grid-cols-3">
        <StatCard label="Đề xuất" value={fmtMoney(p.totalProposed)} icon={<CalendarRange className="h-5 w-5" />} />
        <StatCard label="Được duyệt" value={fmtMoney(p.totalApproved)} icon={<BadgeCheck className="h-5 w-5" />} tone="info" />
        <StatCard label="Đã chi (xác nhận)" value={fmtMoney(p.lines.reduce((s, l) => s + l.paidAmount, 0))} icon={<CheckCircle2 className="h-5 w-5" />} tone="success" />
      </div>
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2"><CardHeader title="Khoản chi" />
          {p.lines.length === 0 ? <EmptyState title="Chưa có khoản chi" description="Thêm công nợ phải trả đến hạn vào kế hoạch." /> : (
            <ul className="divide-y divide-line">{p.lines.map(l => (
              <li key={l.id} className="flex flex-col gap-2 px-4 py-3 lg:flex-row lg:items-center">
                <div className="min-w-0 flex-1">
                  <p className="font-medium"><Link to={`/payables/${l.payableId}`} className="text-primary hover:underline">{l.payableNo}</Link> · {l.partnerName}</p>
                  <p className="text-xs text-ink-muted">{[l.projectCode, l.contractNo, `hạn ${fmtDate(l.dueDate)}`, priority[l.priority], l.sourceBankCode].filter(Boolean).join(' · ')}</p>
                  <p className="text-xs text-ink-muted">{l.description}</p>
                </div>
                <div className="text-right text-sm">
                  <p>Đề xuất <Money v={l.proposedAmount} /></p>
                  {l.approvedAmount != null && <p>Duyệt <Money v={l.approvedAmount} strong /></p>}
                  {l.paidAmount > 0 && <p className="text-success">Đã chi <Money v={l.paidAmount} /></p>}
                </div>
                <div className="flex flex-wrap items-center gap-2 lg:w-64 lg:justify-end">
                  <LabelBadge map={planLineStatus} status={l.status} />
                  {l.orderNo && <Link to={`/payment-orders?planId=${p.id}`} className="text-xs text-primary hover:underline">{l.orderNo} ({orderStatus[l.orderStatus ?? '']?.label ?? l.orderStatus})</Link>}
                  {canManage && draft && <><Button size="sm" variant="ghost" onClick={() => setEdit(l)}>Sửa</Button>
                    <IconButton label={`Bỏ ${l.payableNo}`} onClick={() => setRemove(l)}><Trash2 className="h-4 w-4" /></IconButton></>}
                  {canAdjust && <Button size="sm" variant="secondary" onClick={() => setApprove(l)}>Số duyệt</Button>}
                  {canManage && executing && l.status === 'APPROVED' && !['CREATED', 'SENT_TO_BANK'].includes(l.orderStatus ?? '') &&
                    <Button size="sm" icon={<Landmark className="h-4 w-4" />} onClick={() => setOrder(l)}>Lập lệnh chi</Button>}
                </div>
              </li>))}</ul>)}
        </Card>
        <div className="space-y-4">
          {p.note && <Card><CardBody><p className="whitespace-pre-line text-sm">{p.note}</p></CardBody></Card>}
          <ApprovalCard type="PAYMENT_PLAN" id={p.id} />
        </div>
      </div>
      <AddLineDialog plan={p} open={dlg === 'add'} onClose={() => setDlg(null)} />
      {edit && <AmountDialog open title={`Sửa số đề xuất – ${edit.payableNo}`} description="Không vượt phần còn phải trả chưa lên kế hoạch." max={edit.openAmountSnapshot}
        initial={edit.proposedAmount} onClose={() => setEdit(null)} onSave={v => planApi.updateLine(p.id, edit.id, { amount: v, priority: edit.priority, sourceBankAccountId: edit.sourceBankAccountId })} />}
      {approve && <AmountDialog open title={`Số tiền duyệt – ${approve.payableNo}`} description="Người duyệt có thể duyệt thấp hơn đề xuất; phần còn lại được trả về công nợ." max={approve.proposedAmount}
        initial={approve.approvedAmount ?? approve.proposedAmount} onClose={() => setApprove(null)} onSave={v => planApi.approvedAmount(p.id, approve.id, v)} />}
      {order && <OrderDialog plan={p} line={order} open onClose={() => setOrder(null)} />}
      <ConfirmDialog open={!!remove} title="Bỏ khoản chi" confirmLabel="Bỏ" tone="danger" onClose={() => setRemove(null)}
        message="Phần giữ chỗ trên công nợ được trả lại." onConfirm={() => planApi.removeLine(p.id, remove!.id).then(() => act.run(async () => null, 'Đã bỏ khoản chi.'))} />
      <ConfirmDialog open={dlg === 'submit'} title="Trình duyệt kế hoạch" confirmLabel="Trình duyệt" onClose={() => setDlg(null)}
        message="Số duyệt mặc định bằng số đề xuất; người duyệt có thể điều chỉnh. Khi phê duyệt, hệ thống kiểm tra tiền khả dụng."
        onConfirm={() => planApi.submit(p.id).then(() => act.run(async () => null, 'Đã trình duyệt.'))} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy kế hoạch" tone="danger" confirmLabel="Hủy kế hoạch" onClose={() => setDlg(null)}
        message="Toàn bộ phần giữ chỗ trên công nợ được trả lại." onConfirm={() => planApi.cancel(p.id).then(() => act.run(async () => null, 'Đã hủy kế hoạch.'))} />
      <ConfirmDialog open={dlg === 'close'} title="Đóng kế hoạch" confirmLabel="Đóng" onClose={() => setDlg(null)}
        message="Các khoản được duyệt nhưng chưa chi sẽ được trả về công nợ để đưa vào kế hoạch sau. Không đóng được khi còn lệnh chi đang xử lý."
        onConfirm={() => planApi.close(p.id).then(() => act.run(async () => null, 'Đã đóng kế hoạch.'))} />
    </>
  );
}

// ---- payment orders -------------------------------------------------------------------------------------------------------
function ConfirmPaidDialog({ order, open, onClose }: { order: PaymentOrderDto; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ ref: '', date: today(), checked: false });
  useLayoutEffect(() => { if (open) { setF({ ref: '', date: today(), checked: false }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    if (!f.ref.trim()) return a.setErr('Nhập số tham chiếu giao dịch trên sao kê / chứng từ ngân hàng.');
    if (!f.checked) return a.setErr('Xác nhận bạn đã đối chiếu chứng từ ngân hàng.');
    void a.run(() => orderApi.confirm(order.id, { bankReference: f.ref.trim(), paidDate: f.date || null }), 'Đã xác nhận chi – công nợ và sổ quỹ đã cập nhật.');
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title={`Xác nhận đã chi – ${order.orderNo}`}
      description="Chỉ xác nhận khi ngân hàng đã thực hiện giao dịch. Mỗi số tham chiếu chỉ ghi nhận một lần; người lập lệnh không tự xác nhận."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant="success" loading={a.busy} onClick={submit}>Xác nhận đã chi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <p className="mb-3 text-sm">{order.partnerName} · <Money v={order.amount} strong /> từ {order.bankAccountCode}</p>
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Số tham chiếu ngân hàng" required><Input value={f.ref} maxLength={100} onChange={e => setF({ ...f, ref: e.target.value })} /></Field>
        <Field label="Ngày chi"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
      </div>
      <label className="mt-4 flex items-start gap-2 text-sm"><input type="checkbox" className="mt-0.5 h-4 w-4" checked={f.checked} onChange={e => setF({ ...f, checked: e.target.checked })} />
        Tôi đã đối chiếu sao kê / giấy báo nợ của ngân hàng cho giao dịch này.</label>
    </Modal>
  );
}

export function PaymentOrderListPage() {
  const me = useAuth(s => s.me);
  const [sp] = useSearchParams();
  const { params, update } = useListState();
  const planId = sp.get('planId');
  const query = { ...params, ...(planId ? { planId } : {}) };
  const q = useQuery({ queryKey: ['orders', query], queryFn: () => orderApi.list(query), placeholderData: keepPreviousData });
  const canManage = useCan(P.pay.planManage);
  const canConfirm = useCan(P.pay.orderConfirm);
  const [confirm, setConfirm] = useState<PaymentOrderDto | null>(null);
  const [fail, setFail] = useState<PaymentOrderDto | null>(null);
  const [cancel, setCancel] = useState<PaymentOrderDto | null>(null);
  const act = useFinAction();
  const pending = (o: PaymentOrderDto) => o.status === 'CREATED' || o.status === 'SENT_TO_BANK';
  const actions = (o: PaymentOrderDto) => (
    <div className="flex flex-wrap justify-end gap-2" onClick={e => e.stopPropagation()}>
      {canManage && o.status === 'CREATED' && <Button size="sm" variant="secondary" onClick={() => void act.run(() => orderApi.sent(o.id), 'Đã chuyển ngân hàng.')}>Đã gửi NH</Button>}
      {canConfirm && pending(o) && o.createdBy !== me?.userId && <Button size="sm" variant="success" onClick={() => setConfirm(o)}>Xác nhận chi</Button>}
      {canConfirm && pending(o) && <IconButton label={`Ghi nhận thất bại ${o.orderNo}`} onClick={() => setFail(o)}><XCircle className="h-4 w-4" /></IconButton>}
      {canManage && o.status === 'CREATED' && <IconButton label={`Hủy ${o.orderNo}`} onClick={() => setCancel(o)}><Ban className="h-4 w-4" /></IconButton>}
    </div>
  );
  const columns: Column<PaymentOrderDto>[] = [
    { key: 'no', header: 'Lệnh chi', cell: r => <div><p className="font-medium">{r.orderNo}</p><p className="text-xs text-ink-muted"><Link to={`/payment-plans/${r.planId}`} className="text-primary hover:underline" onClick={e => e.stopPropagation()}>{r.planNo}</Link> · {r.payableNo}</p></div> },
    { key: 'ben', header: 'Thụ hưởng', cell: r => <div><p>{r.partnerName}</p><p className="text-xs text-ink-muted">{r.partnerBankAccount ?? 'Chưa có TK thụ hưởng'}</p></div> },
    { key: 'bank', header: 'Tài khoản chi', cell: r => r.bankAccountCode, hideBelow: 'lg' },
    { key: 'amt', header: 'Số tiền', align: 'right', cell: r => <Money v={r.amount} strong /> },
    { key: 'ref', header: 'Chứng từ', cell: r => r.status === 'CONFIRMED' ? <div className="text-xs"><p>TC {r.bankReference}</p><p className="text-ink-muted">{r.voucherNo} · {r.confirmedByName}</p></div>
      : r.status === 'FAILED' ? <span className="text-xs text-danger">{r.failureReason}</span> : r.sentAt ? <span className="text-xs text-ink-muted">Gửi {fmtDateTime(r.sentAt)}</span> : '—', hideBelow: 'md' },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={orderStatus} status={r.status} dot /> },
    { key: 'act', header: '', cell: actions },
  ];
  return (
    <>
      <PageHeader title="Lệnh chi" subtitle="“Đã gửi ngân hàng” chưa phải là đã chi: tiền chỉ được ghi nhận khi người có quyền (khác người lập lệnh) nhập số tham chiếu giao dịch của ngân hàng."  actions={<ProcessMapButton module="cash" />}/>
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {planId && <Alert tone="info" className="mb-4">Đang lọc theo kế hoạch #{planId}. <Link to="/payment-orders" className="font-medium text-primary hover:underline">Xem tất cả</Link></Alert>}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-52">
            <option value="">Mọi trạng thái</option>{Object.entries(orderStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>
        <DataTable caption="Danh sách lệnh chi" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })} empty={<EmptyState icon={<Landmark className="h-6 w-6" />} title="Chưa có lệnh chi" description="Lệnh chi được lập từ khoản chi đã duyệt của kế hoạch thanh toán tuần." />}
          mobileCard={r => <div className="space-y-1"><div className="flex justify-between gap-2"><p className="font-medium">{r.orderNo}</p><LabelBadge map={orderStatus} status={r.status} /></div>
            <p className="text-xs text-ink-muted">{r.partnerName} · {r.bankAccountCode}</p><p className="text-sm"><Money v={r.amount} strong /></p>
            {r.status === 'CONFIRMED' && <p className="text-xs text-ink-muted">TC {r.bankReference} · {r.voucherNo}</p>}
            {r.status === 'FAILED' && <p className="text-xs text-danger">{r.failureReason}</p>}{actions(r)}</div>} />
      </Card>
      {confirm && <ConfirmPaidDialog order={confirm} open onClose={() => setConfirm(null)} />}
      <ConfirmDialog open={!!fail} title="Ghi nhận chuyển tiền thất bại" tone="danger" confirmLabel="Ghi nhận thất bại" requireReason onClose={() => setFail(null)}
        message="Lệnh chi chuyển sang Thất bại, khoản chi được mở lại để lập lệnh mới. Không phát sinh bút toán." onConfirm={r => orderApi.fail(fail!.id, r).then(() => act.run(async () => null, 'Đã ghi nhận thất bại.'))} />
      <ConfirmDialog open={!!cancel} title="Hủy lệnh chi" tone="danger" confirmLabel="Hủy lệnh" requireReason onClose={() => setCancel(null)}
        message="Chỉ hủy lệnh chưa gửi ngân hàng." onConfirm={r => orderApi.cancel(cancel!.id, r).then(() => act.run(async () => null, 'Đã hủy lệnh chi.'))} />
    </>
  );
}
