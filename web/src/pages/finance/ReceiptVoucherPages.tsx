import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { AlarmClock, Ban, Banknote, HandCoins, Landmark, ListChecks, Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { PartnerPicker } from '../../components/PartnerPicker';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { Figures, Money } from '../../modules/finance/shared';
import { useActiveBanks, useFinAction } from '../../modules/finance/hooks';
import { allocatedTotal, allocationLines, autoAllocate, receiptFormErrors, type ReceiptForm } from '../../modules/finance/receiptVouchers';
import { receivableApi, receiptVoucherApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ReceiptVoucherDetail, ReceiptVoucherListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { debtSource, receiptVoucherStatus, receivableStatus } from '../../utils/labels';

// ------------------------------------------------------------------ form
const emptyForm = (): ReceiptForm => ({ partnerId: null, bankAccountId: '', date: today(), reference: '', total: '', desc: '', amounts: {} });

function ReceiptVoucherFormDialog({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved?: (x: ReceiptVoucherDetail) => void }) {
  const [f, setF] = useState<ReceiptForm>(emptyForm);
  const [partner, setPartner] = useState<string | null>(null);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [note, setNote] = useState<string>();
  const a = useFinAction(onClose);
  const banks = useActiveBanks(open);
  useLayoutEffect(() => { if (open) { setF(emptyForm()); setPartner(null); setErrs({}); setNote(undefined); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const receivables = useQuery({
    queryKey: ['receivables', 'receipt-voucher', f.partnerId], enabled: open && !!f.partnerId,
    queryFn: () => receivableApi.list({ partnerId: f.partnerId!, openOnly: true, sort: 'dueDate', pageSize: 100 }),
  });
  const open_ = receivables.data?.items ?? [];
  const set = (p: Partial<ReceiptForm>, errKeys: string[] = []) => {
    setF(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !errKeys.includes(k))));
  };
  const setLine = (id: number, v: string) => set({ amounts: { ...f.amounts, [id]: v } }, [`line-${id}`, 'allocations']);
  const allocate = () => {
    const t = parseNumber(f.total);
    if (t == null || t <= 0) { setErrs(e => ({ ...e, total: 'Nhập số tiền về để phân bổ.' })); return; }
    const r = autoAllocate(t, open_);
    set({ amounts: r.amounts }, ['allocations', 'total', ...open_.map(x => `line-${x.id}`)]);
    setNote(r.left > 0 ? `Còn ${fmtMoney(r.left)} vượt tổng công nợ đang mở – kiểm tra lại số tiền hoặc ghi nhận tạm ứng trước.` : undefined);
  };
  const allocated = allocatedTotal(f.amounts);
  const save = () => {
    const fe = receiptFormErrors(f, open_, today());
    setErrs(fe);
    if (Object.keys(fe).length) return;
    const allocations = allocationLines(f.amounts).filter(l => l.amount! > 0).map(l => ({ receivableId: l.receivableId, amount: l.amount! }));
    void a.run(() => receiptVoucherApi.create({
      partnerId: f.partnerId!, bankAccountId: Number(f.bankAccountId), receiptDate: f.date, bankReference: f.reference.trim(), description: f.desc.trim() || null, allocations,
    }), 'Đã lập phiếu thu.').then(x => x && onSaved?.(x));
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Lập phiếu thu"
      description="Ghi theo sao kê / giấy báo có của ngân hàng: một khoản tiền khách hàng chuyển, phân bổ cho các công nợ phải thu đang mở của họ. Phiếu được ghi sổ ngay khi lưu; ghi nhầm thì hủy phiếu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Ghi sổ phiếu thu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Khách hàng / chủ đầu tư" required error={errs.partnerId} className="sm:col-span-2">
          <PartnerPicker value={f.partnerId} valueLabel={partner} invalid={!!errs.partnerId}
            onChange={(id, l) => { set({ partnerId: id, amounts: {} }, ['partnerId', 'allocations']); setPartner(l); setNote(undefined); }} />
        </Field>
        <Field label="Tài khoản nhận" required error={errs.bankAccountId}>
          <Select value={f.bankAccountId} invalid={!!errs.bankAccountId} onChange={e => set({ bankAccountId: e.target.value }, ['bankAccountId'])}>
            <option value="">Chọn tài khoản…</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName} {b.accountNo}</option>)}
          </Select>
        </Field>
        <Field label="Ngày tiền về" required error={errs.receiptDate}>
          <Input type="date" max={today()} value={f.date} invalid={!!errs.receiptDate} onChange={e => set({ date: e.target.value }, ['receiptDate'])} />
        </Field>
        <Field label="Số tham chiếu ngân hàng" required error={errs.bankReference} hint="Mã giao dịch trên sao kê – mỗi số chỉ ghi nhận một lần trên một tài khoản">
          <Input value={f.reference} maxLength={100} invalid={!!errs.bankReference} onChange={e => set({ reference: e.target.value }, ['bankReference'])} />
        </Field>
        <Field label="Số tiền về" error={errs.total} hint="Tùy chọn: nhập để phân bổ tự động và kiểm tra tổng">
          <div className="flex gap-2">
            <Input inputMode="numeric" value={f.total} invalid={!!errs.total} onChange={e => set({ total: e.target.value }, ['total', 'allocations'])} />
            <Button variant="secondary" icon={<ListChecks className="h-4 w-4" />} onClick={allocate} disabled={!open_.length}>Phân bổ</Button>
          </div>
        </Field>
        <Field label="Diễn giải" className="sm:col-span-2" error={errs.description}>
          <Textarea value={f.desc} maxLength={1000} rows={2} onChange={e => set({ desc: e.target.value }, ['description'])} />
        </Field>
      </div>

      <fieldset className="mt-4">
        <legend className="mb-2 text-sm font-medium">Công nợ được thu</legend>
        {errs.allocations && <Alert tone="danger" className="mb-2">{errs.allocations}</Alert>}
        {note && <Alert tone="warning" className="mb-2">{note}</Alert>}
        {!f.partnerId ? <p className="text-sm text-ink-muted">Chọn khách hàng để xem các công nợ đang mở.</p>
          : receivables.isLoading ? <p className="text-sm text-ink-muted">Đang tải công nợ…</p>
          : receivables.error ? <ErrorState error={receivables.error} onRetry={() => receivables.refetch()} />
          : !open_.length ? <EmptyState title="Không có công nợ đang mở" description="Khách hàng này không còn khoản phải thu nào." />
          : (
            <ul className="divide-y divide-line rounded-lg border border-line">
              {open_.map(r => {
                const err = errs[`line-${r.id}`];
                return (
                  <li key={r.id} className="grid gap-2 px-3 py-2 text-sm sm:grid-cols-[1fr_12rem] sm:items-center">
                    <div className="min-w-0">
                      <p className="font-medium">{r.receivableNo} <span className="font-normal text-ink-muted">· {debtSource[r.sourceType] ?? r.sourceType}{r.sourceNo ? ` ${r.sourceNo}` : ''}</span></p>
                      <p className="truncate text-xs text-ink-muted">{r.projectCode} · hạn {fmtDate(r.dueDate)}{r.overdueDays > 0 ? ` · quá hạn ${r.overdueDays} ngày` : ''} · còn {fmtMoney(r.openAmount)}</p>
                    </div>
                    <div>
                      <Input inputMode="numeric" aria-label={`Số tiền thu cho ${r.receivableNo}`} placeholder="0" value={f.amounts[r.id] ?? ''} invalid={!!err}
                        aria-describedby={err ? `rv-line-${r.id}` : undefined} onChange={e => setLine(r.id, e.target.value)} />
                      {err && <p id={`rv-line-${r.id}`} className="mt-1 text-xs text-danger">{err}</p>}
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        <p className="mt-2 text-sm text-ink-muted" aria-live="polite">Tổng phân bổ: <span className="font-semibold tabular-nums text-ink">{fmtMoney(allocated)}</span></p>
      </fieldset>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function ReceiptVoucherListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['receipt-vouchers', params], queryFn: () => receiptVoucherApi.list(params), placeholderData: keepPreviousData });
  const filter = { from: params.from, to: params.to, partnerId: params.partnerId, projectId: params.projectId, bankAccountId: params.bankAccountId };
  const sum = useQuery({ queryKey: ['receipt-vouchers', 'summary', filter], queryFn: () => receiptVoucherApi.summary(filter), placeholderData: keepPreviousData });
  const banks = useActiveBanks();
  const [creating, setCreating] = useState(false);
  const columns: Column<ReceiptVoucherListItem>[] = [
    { key: 'no', header: 'Phiếu thu', sortKey: 'voucherNo', cell: r => <div><p className="font-medium text-primary">{r.voucherNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.receiptDate)}</p></div> },
    { key: 'p', header: 'Khách hàng', sortKey: 'partnerName', cell: r => <div className="max-w-xs"><p className="truncate">{r.partnerName}</p>
      <p className="truncate text-xs text-ink-muted">{r.allocations} công nợ{r.projects ? ` · ${r.projects}` : ''}</p></div> },
    { key: 'bank', header: 'Tài khoản · tham chiếu', hideBelow: 'lg', cell: r => <div><p>{r.bankAccountCode}</p><p className="text-xs text-ink-muted">{r.bankReference}</p></div> },
    { key: 'amt', header: 'Số tiền', sortKey: 'amount', align: 'right', cell: r => <Money v={r.amount} /> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={receiptVoucherStatus} status={r.status} dot /> },
  ];
  const s = sum.data;
  return (
    <>
      <PageHeader title="Phiếu thu" subtitle="Tiền khách hàng, chủ đầu tư chuyển về tài khoản công ty, phân bổ cho từng công nợ phải thu."
        actions={<Can perm={P.fin.receivableManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Lập phiếu thu</Button></Can>} />
      {s && (
        <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Đã thu" value={fmtCompactMoney(s.postedAmount)} hint={`${s.posted.toLocaleString('vi-VN')} phiếu · ${fmtMoney(s.postedAmount)}`} icon={<Banknote className="h-5 w-5" />} tone="success" />
          <StatCard label="Còn phải thu" value={fmtCompactMoney(s.openReceivables)} hint={fmtMoney(s.openReceivables)} icon={<HandCoins className="h-5 w-5" />} to="/receivables" />
          <StatCard label="Quá hạn" value={fmtCompactMoney(s.overdueReceivables)} hint={fmtMoney(s.overdueReceivables)} icon={<AlarmClock className="h-5 w-5" />}
            tone={s.overdueReceivables > 0 ? 'danger' : 'success'} />
          <StatCard label="Phiếu đã hủy" value={s.cancelled.toLocaleString('vi-VN')} hint="Ghi nhầm, đã đảo" icon={<Ban className="h-5 w-5" />} tone={s.cancelled ? 'warning' : 'info'} />
        </div>
      )}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số phiếu, tham chiếu, khách hàng…" label="Tìm phiếu thu" />
          <Select aria-label="Lọc theo tài khoản nhận" value={(params.bankAccountId as string) ?? ''} onChange={e => update({ bankAccountId: e.target.value })} className="lg:w-48">
            <option value="">Mọi tài khoản</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(receiptVoucherStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày thu" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày thu" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} phiếu</p>}
        </div>
        <DataTable caption="Danh sách phiếu thu" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/receipt-vouchers/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<Banknote className="h-6 w-6" />} title="Chưa có phiếu thu" />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.voucherNo}</p><LabelBadge map={receiptVoucherStatus} status={r.status} /></div>
              <p className="truncate text-sm">{r.partnerName}</p>
              <p className="truncate text-xs text-ink-muted">{fmtDate(r.receiptDate)} · {r.bankAccountCode} · {r.allocations} công nợ</p>
              <p className="text-sm"><Money v={r.amount} /></p>
            </div>
          )} />
      </Card>
      <ReceiptVoucherFormDialog open={creating} onClose={() => setCreating(false)} onSaved={x => nav(`/receipt-vouchers/${x.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
export function ReceiptVoucherDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['receipt-voucher', id], queryFn: () => receiptVoucherApi.get(id) });
  const [cancelling, setCancelling] = useState(false);
  const act = useFinAction();
  useCrumb(`/receipt-vouchers/${id}`, q.data?.voucherNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  return (
    <>
      <PageHeader title={`Phiếu thu ${v.voucherNo}`} meta={<LabelBadge map={receiptVoucherStatus} status={v.status} dot />}
        subtitle={<>{v.partnerName}{v.partnerTaxCode ? ` · MST ${v.partnerTaxCode}` : ''}</>}
        actions={v.canManage && v.status === 'POSTED' && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancelling(true)}>Hủy phiếu thu</Button>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {v.status === 'CANCELLED' && (
        <Alert tone="info" className="mb-4">Phiếu thu đã hủy{v.cancelReason ? `: ${v.cancelReason}` : '.'} Giao dịch ngân hàng đã hủy, số tiền đã trả lại các công nợ và bút toán doanh thu đã được đảo.
          {v.cancelledByName && ` (${v.cancelledByName} · ${fmtDateTime(v.cancelledAt)})`}</Alert>
      )}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[{ label: 'Tiền về', value: v.amount, strong: true }, { label: `Phân bổ cho ${v.allocations.length} công nợ`, value: v.allocations.reduce((s, a) => s + a.amount, 0) }]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Ngày tiền về">{fmtDate(v.receiptDate)}</Info>
          <Info label="Tài khoản nhận"><span className="inline-flex items-center gap-1"><Landmark className="h-4 w-4 text-ink-muted" aria-hidden />
            <Link to={`/bank-accounts/${v.bankAccountId}`} className="text-primary hover:underline">{v.bankAccountCode}</Link> · {v.bankName} {v.bankAccountNo}</span></Info>
          <Info label="Số tham chiếu ngân hàng">{v.bankReference}</Info>
          <Info label="Diễn giải">{v.description}</Info>
          <Info label="Người lập">{v.createdByName} · {fmtDateTime(v.createdAt)}</Info>
        </dl></CardBody></Card>
      </div>
      <Card className="mt-4"><CardHeader title="Công nợ được thu" subtitle="Tình trạng hiện tại của từng công nợ." />
        <ul className="divide-y divide-line">
          {v.allocations.map(a => (
            <li key={a.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
              <div className="min-w-0">
                <p className="font-medium"><Link to={`/receivables/${a.receivableId}`} className="text-primary hover:underline">{a.receivableNo}</Link>
                  <span className="font-normal text-ink-muted"> · {debtSource[a.sourceType] ?? a.sourceType}{a.sourceNo ? ` ${a.sourceNo}` : ''}</span></p>
                <p className="truncate text-ink-muted">{a.projectCode}{a.contractNo ? ` · HĐ ${a.contractNo}` : ''}{a.description && !(a.sourceNo && a.description.includes(a.sourceNo)) ? ` · ${a.description}` : ''}</p>
              </div>
              <div className="flex items-center gap-3">
                <div className="text-right"><p className="tabular-nums font-medium">{fmtMoney(a.amount)}</p>
                  <p className="text-xs text-ink-muted">đã thu {fmtMoney(a.receivableReceived)} / {fmtMoney(a.receivableAmount)}</p></div>
                <LabelBadge map={receivableStatus} status={a.receivableStatus} />
              </div>
            </li>
          ))}
        </ul>
      </Card>
      {v.status === 'POSTED' && <p className="mt-3 text-xs text-ink-muted"><Badge tone="neutral">Lưu ý</Badge> Phiếu thu không sửa được. Ghi nhầm thì hủy phiếu (bắt buộc lý do) và lập phiếu mới.</p>}
      <ConfirmDialog open={cancelling} title="Hủy phiếu thu" tone="danger" confirmLabel="Hủy phiếu thu" requireReason onClose={() => setCancelling(false)}
        message={`Giao dịch ngân hàng ${fmtMoney(v.amount)} bị hủy, số tiền trả lại ${v.allocations.length} công nợ và bút toán doanh thu được đảo. Số phiếu và số tham chiếu không dùng lại.`}
        onConfirm={r => receiptVoucherApi.cancel(v.id, r).then(() => act.run(async () => null, 'Đã hủy phiếu thu.'))} />
    </>
  );
}
