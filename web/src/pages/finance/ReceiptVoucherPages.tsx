import { useEffect, useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { AlarmClock, Ban, Banknote, HandCoins, Landmark, ListChecks, Plus, Printer, Split, Undo2, Wallet } from 'lucide-react';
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
import {
  allocateFormErrors, allocatedTotal, allocationLines, amountInWords, autoAllocate, receiptFormErrors, unallocatedOf, type ReceiptForm,
} from '../../modules/finance/receiptVouchers';
import { receivableApi, receiptVoucherApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BankAccountDto, ReceiptVoucherDetail, ReceiptVoucherListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { debtSource, receiptVoucherStatus, receivableStatus } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const accountLabel = (b: BankAccountDto) => (b.accountType === 'CASH' ? `${b.accountCode} – Quỹ tiền mặt` : `${b.accountCode} – ${b.bankName} ${b.accountNo}`);
const NO_PARTNER = 'Chưa xác định khách hàng';

// ------------------------------------------------------------------ open receivables of a partner, one amount input each
function OpenReceivableLines({ partnerId, amounts, errs, onChange, idPrefix }: {
  partnerId: number | null; amounts: Record<number, string>; errs: Record<string, string>; onChange: (id: number, v: string) => void; idPrefix: string;
}) {
  const q = useOpenReceivables(partnerId);
  const open = q.data?.items ?? [];
  if (!partnerId) return <p className="text-sm text-ink-muted">Chọn khách hàng để xem các công nợ đang mở.</p>;
  if (q.isLoading) return <p className="text-sm text-ink-muted">Đang tải công nợ…</p>;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!open.length) return <EmptyState title="Không có công nợ đang mở" description="Khách hàng này không còn khoản phải thu nào." />;
  return (
    <ul className="divide-y divide-line rounded-lg border border-line">
      {open.map(r => {
        const err = errs[`line-${r.id}`];
        return (
          <li key={r.id} className="grid gap-2 px-3 py-2 text-sm sm:grid-cols-[1fr_12rem] sm:items-center">
            <div className="min-w-0">
              <p className="font-medium">{r.receivableNo} <span className="font-normal text-ink-muted">· {debtSource[r.sourceType] ?? r.sourceType}{r.sourceNo ? ` ${r.sourceNo}` : ''}</span></p>
              <p className="truncate text-xs text-ink-muted">{r.projectCode} · hạn {fmtDate(r.dueDate)}{r.overdueDays > 0 ? ` · quá hạn ${r.overdueDays} ngày` : ''} · còn {fmtMoney(r.openAmount)}</p>
            </div>
            <div>
              <Input inputMode="numeric" aria-label={`Số tiền thu cho ${r.receivableNo}`} placeholder="0" value={amounts[r.id] ?? ''} invalid={!!err}
                aria-describedby={err ? `${idPrefix}-line-${r.id}` : undefined} onChange={e => onChange(r.id, e.target.value)} />
              {err && <p id={`${idPrefix}-line-${r.id}`} className="mt-1 text-xs text-danger">{err}</p>}
            </div>
          </li>
        );
      })}
    </ul>
  );
}

function useOpenReceivables(partnerId: number | null) {
  return useQuery({
    queryKey: ['receivables', 'receipt-voucher', partnerId], enabled: !!partnerId,
    queryFn: () => receivableApi.list({ partnerId: partnerId!, openOnly: true, sort: 'dueDate', pageSize: 100 }),
  });
}

// ------------------------------------------------------------------ form
const emptyForm = (): ReceiptForm => ({ partnerId: null, bankAccountId: '', date: today(), reference: '', total: '', desc: '', amounts: {} });

/** A receipt recorded from a bank statement line: account, date and amount are the line's; payer and receivables are suggestions. */
export interface ReceiptPrefill {
  statementLineId: number; bankAccountId: number; date: string; amount: number; reference: string | null; description: string | null;
  partnerId: number | null; partnerName: string | null; receivableIds: number[];
}

export function ReceiptVoucherFormDialog({ open, onClose, onSaved, prefill }: {
  open: boolean; onClose: () => void; onSaved?: (x: ReceiptVoucherDetail) => void; prefill?: ReceiptPrefill;
}) {
  const [f, setF] = useState<ReceiptForm>(emptyForm);
  const [partner, setPartner] = useState<string | null>(null);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [note, setNote] = useState<string>();
  const [suggested, setSuggested] = useState<number[]>([]);
  const a = useFinAction(onClose);
  const banks = useActiveBanks(open);
  useLayoutEffect(() => {
    if (!open) return;
    setF(prefill ? { ...emptyForm(), partnerId: prefill.partnerId, bankAccountId: String(prefill.bankAccountId), date: prefill.date, total: String(prefill.amount),
      reference: prefill.reference ?? '', desc: prefill.description ?? '' } : emptyForm());
    setPartner(prefill?.partnerName ?? null); setSuggested(prefill?.receivableIds ?? []); setErrs({}); setNote(undefined); a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const receivables = useOpenReceivables(open ? f.partnerId : null);
  const open_ = receivables.data?.items ?? [];
  // receivables named in the transfer description: allocate the money to them once they are loaded (the user can still change it)
  useEffect(() => {
    const items = receivables.data?.items ?? [];
    if (!suggested.length || !items.length || !prefill) return;
    const hits = items.filter(r => suggested.includes(r.id));
    setSuggested([]);
    if (hits.length) setF(x => ({ ...x, amounts: autoAllocate(prefill.amount, hits).amounts }));
  }, [receivables.data, suggested, prefill]);
  const fromLine = !!prefill;
  const cash = (banks.data ?? []).find(b => String(b.id) === f.bankAccountId)?.accountType === 'CASH';
  const set = (p: Partial<ReceiptForm>, errKeys: string[] = []) => {
    setF(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !errKeys.includes(k))));
  };
  const setLine = (id: number, v: string) => set({ amounts: { ...f.amounts, [id]: v } }, [`line-${id}`, 'allocations', 'partnerId']);
  const allocate = () => {
    const t = parseNumber(f.total);
    if (t == null || t <= 0) { setErrs(e => ({ ...e, total: 'Nhập số tiền về để phân bổ.' })); return; }
    const r = autoAllocate(t, open_);
    set({ amounts: r.amounts }, ['allocations', 'total', ...open_.map(x => `line-${x.id}`)]);
    setNote(r.left > 0 ? `${fmtMoney(r.left)} vượt tổng công nợ đang mở – sẽ để chưa phân bổ trên phiếu (phân bổ hoặc hoàn trả sau).` : undefined);
  };
  const allocated = allocatedTotal(f.amounts);
  const left = unallocatedOf(f);
  const save = () => {
    const fe = receiptFormErrors(f, open_, today(), { cash: cash || fromLine });   // a statement line without reference gets one from the server
    setErrs(fe);
    if (Object.keys(fe).length) return;
    const allocations = allocationLines(f.amounts).filter(l => l.amount! > 0).map(l => ({ receivableId: l.receivableId, amount: l.amount! }));
    void a.run(() => receiptVoucherApi.create({
      partnerId: f.partnerId, bankAccountId: Number(f.bankAccountId), receiptDate: f.date, bankReference: f.reference.trim() || null,
      description: f.desc.trim() || null, allocations, amount: f.total.trim() ? parseNumber(f.total) : null, statementLineId: prefill?.statementLineId ?? null,
    }), 'Đã lập phiếu thu.').then(x => x && onSaved?.(x));
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={fromLine ? 'Lập phiếu thu từ dòng sao kê' : 'Lập phiếu thu'}
      description={fromLine ? 'Tài khoản, ngày và số tiền lấy theo dòng sao kê. Chọn khách hàng và công nợ được thu; phần chưa xác định để chưa phân bổ trên phiếu. Phiếu được ghi sổ ngay khi lưu.' : "Ghi theo sao kê / giấy báo có hoặc tiền mặt nộp quỹ: một khoản tiền, phân bổ cho các công nợ phải thu đang mở. Chưa rõ người chuyển hoặc tiền về nhiều hơn công nợ thì phần còn lại để chưa phân bổ trên phiếu. Phiếu được ghi sổ ngay khi lưu; ghi nhầm thì hủy phiếu."}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Ghi sổ phiếu thu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Khách hàng / chủ đầu tư" error={errs.partnerId} hint="Để trống nếu chưa xác định người chuyển tiền" className="sm:col-span-2">
          <PartnerPicker value={f.partnerId} valueLabel={partner} invalid={!!errs.partnerId}
            onChange={(id, l) => { set({ partnerId: id, amounts: {} }, ['partnerId', 'allocations']); setPartner(l); setNote(undefined); }} />
        </Field>
        <Field label="Tài khoản / quỹ nhận" required error={errs.bankAccountId}>
          <Select value={f.bankAccountId} disabled={fromLine} invalid={!!errs.bankAccountId} onChange={e => set({ bankAccountId: e.target.value }, ['bankAccountId', 'bankReference'])}>
            <option value="">Chọn tài khoản…</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{accountLabel(b)}</option>)}
          </Select>
        </Field>
        <Field label="Ngày tiền về" required error={errs.receiptDate}>
          <Input type="date" max={today()} value={f.date} disabled={fromLine} invalid={!!errs.receiptDate} onChange={e => set({ date: e.target.value }, ['receiptDate'])} />
        </Field>
        <Field label="Số tham chiếu ngân hàng" required={!cash} error={errs.bankReference}
          hint={cash ? 'Không bắt buộc với quỹ tiền mặt – để trống thì dùng số phiếu' : 'Mã giao dịch trên sao kê – mỗi số chỉ ghi nhận một lần trên một tài khoản'}>
          <Input value={f.reference} maxLength={100} disabled={fromLine && !!prefill?.reference} invalid={!!errs.bankReference} onChange={e => set({ reference: e.target.value }, ['bankReference'])} />
        </Field>
        <Field label="Số tiền về" error={errs.total} hint="Bắt buộc khi chưa phân bổ; lớn hơn tổng phân bổ thì phần còn lại chưa phân bổ">
          <div className="flex gap-2">
            <Input inputMode="numeric" value={f.total} disabled={fromLine} invalid={!!errs.total} onChange={e => set({ total: e.target.value }, ['total', 'allocations'])} />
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
        <OpenReceivableLines partnerId={f.partnerId} amounts={f.amounts} errs={errs} onChange={setLine} idPrefix="rv" />
        <p className="mt-2 text-sm text-ink-muted" aria-live="polite">
          Tổng phân bổ: <span className="font-semibold tabular-nums text-ink">{fmtMoney(allocated)}</span>
          {left > 0 && <> · Chưa phân bổ: <span className="font-semibold tabular-nums text-ink">{fmtMoney(left)}</span></>}
        </p>
      </fieldset>
    </Modal>
  );
}

// ------------------------------------------------------------------ later allocation
function AllocateDialog({ v, open, onClose }: { v: ReceiptVoucherDetail; open: boolean; onClose: () => void }) {
  const [partnerId, setPartnerId] = useState<number | null>(v.partnerId);
  const [partner, setPartner] = useState<string | null>(v.partnerName);
  const [amounts, setAmounts] = useState<Record<number, string>>({});
  const [errs, setErrs] = useState<Record<string, string>>({});
  const a = useFinAction(onClose);
  useLayoutEffect(() => { if (open) { setPartnerId(v.partnerId); setPartner(v.partnerName); setAmounts({}); setErrs({}); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const q = useOpenReceivables(open ? partnerId : null);
  const openList = q.data?.items ?? [];
  const auto = () => { setAmounts(autoAllocate(v.unallocated, openList).amounts); setErrs({}); };
  const save = () => {
    const fe = allocateFormErrors(partnerId, amounts, openList, v.unallocated);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    void a.run(() => receiptVoucherApi.allocate(v.id, {
      partnerId: v.partnerId ? null : partnerId,
      allocations: allocationLines(amounts).filter(l => l.amount! > 0).map(l => ({ receivableId: l.receivableId, amount: l.amount! })),
    }), 'Đã phân bổ tiền thu.');
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Phân bổ tiền chưa phân bổ"
      description={`Phiếu ${v.voucherNo} còn ${fmtMoney(v.unallocated)} chưa phân bổ. Doanh thu đã thu được ghi nhận theo ngày phân bổ.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Phân bổ</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {v.partnerId ? <p className="mb-3 text-sm">Khách hàng: <span className="font-medium">{v.partnerName}</span></p> : (
        <Field label="Khách hàng / chủ đầu tư đã trả tiền" required error={errs.partnerId} className="mb-3">
          <PartnerPicker value={partnerId} valueLabel={partner} invalid={!!errs.partnerId}
            onChange={(id, l) => { setPartnerId(id); setPartner(l); setAmounts({}); setErrs({}); }} />
        </Field>
      )}
      <div className="mb-2 flex items-center justify-between gap-2">
        <p className="text-sm font-medium">Công nợ đang mở</p>
        <Button size="sm" variant="secondary" icon={<ListChecks className="h-4 w-4" />} onClick={auto} disabled={!openList.length}>Phân bổ tự động</Button>
      </div>
      {errs.allocations && <Alert tone="danger" className="mb-2">{errs.allocations}</Alert>}
      <OpenReceivableLines partnerId={partnerId} amounts={amounts} errs={errs} idPrefix="ra"
        onChange={(id, x) => { setAmounts(m => ({ ...m, [id]: x })); setErrs(e => { const n = { ...e }; delete n[`line-${id}`]; delete n.allocations; return n; }); }} />
      <p className="mt-2 text-sm text-ink-muted" aria-live="polite">Phân bổ lần này: <span className="font-semibold tabular-nums text-ink">{fmtMoney(allocatedTotal(amounts))}</span> / {fmtMoney(v.unallocated)}</p>
    </Modal>
  );
}

// ------------------------------------------------------------------ refund
function RefundDialog({ v, open, onClose }: { v: ReceiptVoucherDetail; open: boolean; onClose: () => void }) {
  const [amount, setAmount] = useState('');
  const [date, setDate] = useState(today());
  const [reference, setReference] = useState('');
  const [desc, setDesc] = useState('');
  const [errs, setErrs] = useState<Record<string, string>>({});
  const a = useFinAction(onClose);
  useEffect(() => { if (open) { setAmount(String(v.unallocated)); setDate(today()); setReference(''); setDesc(''); setErrs({}); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = () => {
    const n = parseNumber(amount);
    const fe: Record<string, string> = {};
    if (n == null || n <= 0 || !Number.isInteger(n)) fe.amount = 'Số tiền phải > 0 và tính bằng đồng.';
    else if (n > v.unallocated) fe.amount = `Tối đa ${fmtMoney(v.unallocated)} (số tiền chưa phân bổ).`;
    if (!date) fe.refundDate = 'Nhập ngày hoàn trả.';
    else if (date > today()) fe.refundDate = 'Ngày hoàn trả không được ở tương lai.';
    else if (date < v.receiptDate) fe.refundDate = 'Ngày hoàn trả trước ngày thu.';
    setErrs(fe);
    if (Object.keys(fe).length) return;
    void a.run(() => receiptVoucherApi.refund(v.id, { amount: n!, refundDate: date, reference: reference.trim() || null, description: desc.trim() || null }), 'Đã ghi nhận hoàn trả.');
  };
  return (
    <Modal open={open} onClose={onClose} title="Hoàn trả tiền thừa"
      description={`Chi trả lại khách hàng từ tài khoản ${v.bankAccountCode}: một giao dịch chi, trừ vào số tiền chưa phân bổ (${fmtMoney(v.unallocated)}).`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Ghi nhận hoàn trả</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Số tiền hoàn trả" required error={errs.amount}><Input inputMode="numeric" value={amount} invalid={!!errs.amount} onChange={e => setAmount(e.target.value)} /></Field>
        <Field label="Ngày hoàn trả" required error={errs.refundDate}><Input type="date" min={v.receiptDate} max={today()} value={date} invalid={!!errs.refundDate} onChange={e => setDate(e.target.value)} /></Field>
        <Field label="Số tham chiếu giao dịch chi" className="sm:col-span-2"><Input value={reference} maxLength={100} onChange={e => setReference(e.target.value)} /></Field>
        <Field label="Diễn giải" className="sm:col-span-2"><Textarea rows={2} maxLength={1000} value={desc} onChange={e => setDesc(e.target.value)} /></Field>
      </div>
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
    { key: 'p', header: 'Khách hàng', sortKey: 'partnerName', cell: r => <div className="max-w-xs"><p className={r.partnerName ? 'truncate' : 'truncate italic text-ink-muted'}>{r.partnerName ?? NO_PARTNER}</p>
      <p className="truncate text-xs text-ink-muted">{r.allocations} công nợ{r.projects ? ` · ${r.projects}` : ''}</p></div> },
    { key: 'bank', header: 'Tài khoản · tham chiếu', hideBelow: 'lg', cell: r => <div><p>{r.bankAccountCode}{r.accountType === 'CASH' ? ' (tiền mặt)' : ''}</p><p className="text-xs text-ink-muted">{r.bankReference}</p></div> },
    { key: 'amt', header: 'Số tiền', sortKey: 'amount', align: 'right', cell: r => <div><Money v={r.amount} />
      {r.unallocated > 0 && <p className="text-xs text-warning">chưa phân bổ {fmtMoney(r.unallocated)}</p>}</div> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={receiptVoucherStatus} status={r.status} dot /> },
  ];
  const s = sum.data;
  const onlyUnallocated = params.unallocated === 'true' || params.unallocated === true;
  return (
    <>
      <PageHeader title="Phiếu thu" subtitle="Tiền khách hàng, chủ đầu tư chuyển về tài khoản hoặc nộp quỹ tiền mặt, phân bổ cho từng công nợ phải thu."
        actions={<><ProcessMapButton module="cash" />{<Can perm={P.fin.receivableManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Lập phiếu thu</Button></Can>}</>} />
      {s && (
        <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Đã thu" value={fmtCompactMoney(s.postedAmount)} hint={`${s.posted.toLocaleString('vi-VN')} phiếu · ${s.cancelled.toLocaleString('vi-VN')} đã hủy`} icon={<Banknote className="h-5 w-5" />} tone="success" />
          <StatCard label="Chưa phân bổ" value={fmtCompactMoney(s.unallocatedAmount)} hint={`${s.unallocatedCount.toLocaleString('vi-VN')} phiếu · ${fmtMoney(s.unallocatedAmount)}`}
            icon={<Wallet className="h-5 w-5" />} tone={s.unallocatedAmount > 0 ? 'warning' : 'info'} to="/receipt-vouchers?unallocated=true" />
          <StatCard label="Còn phải thu" value={fmtCompactMoney(s.openReceivables)} hint={fmtMoney(s.openReceivables)} icon={<HandCoins className="h-5 w-5" />} to="/receivables" />
          <StatCard label="Quá hạn" value={fmtCompactMoney(s.overdueReceivables)} hint={fmtMoney(s.overdueReceivables)} icon={<AlarmClock className="h-5 w-5" />}
            tone={s.overdueReceivables > 0 ? 'danger' : 'success'} />
        </div>
      )}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số phiếu, tham chiếu, khách hàng…" label="Tìm phiếu thu" />
          <Select aria-label="Lọc theo tài khoản nhận" value={(params.bankAccountId as string) ?? ''} onChange={e => update({ bankAccountId: e.target.value })} className="lg:w-44">
            <option value="">Mọi tài khoản</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={onlyUnallocated ? 'UNALLOCATED' : (params.status as string) ?? ''} className="lg:w-48"
            onChange={e => e.target.value === 'UNALLOCATED' ? update({ unallocated: 'true', status: '' }) : update({ status: e.target.value, unallocated: '' })}>
            <option value="">Mọi trạng thái</option>{Object.entries(receiptVoucherStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
            <option value="UNALLOCATED">Còn tiền chưa phân bổ</option>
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
              <p className={r.partnerName ? 'truncate text-sm' : 'truncate text-sm italic text-ink-muted'}>{r.partnerName ?? NO_PARTNER}</p>
              <p className="truncate text-xs text-ink-muted">{fmtDate(r.receiptDate)} · {r.bankAccountCode} · {r.allocations} công nợ</p>
              <p className="text-sm"><Money v={r.amount} />{r.unallocated > 0 && <span className="text-xs text-warning"> · chưa phân bổ {fmtMoney(r.unallocated)}</span>}</p>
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
  const [allocating, setAllocating] = useState(false);
  const [refunding, setRefunding] = useState(false);
  const act = useFinAction();
  useCrumb(`/receipt-vouchers/${id}`, q.data?.voucherNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const open = v.canManage && v.status === 'POSTED';
  return (
    <>
      <PageHeader title={`Phiếu thu ${v.voucherNo}`} meta={<LabelBadge map={receiptVoucherStatus} status={v.status} dot />}
        subtitle={v.partnerName ? <>{v.partnerName}{v.partnerTaxCode ? ` · MST ${v.partnerTaxCode}` : ''}</> : <span className="italic">{NO_PARTNER}</span>}
        actions={<><DocumentTraceButton type="RECEIPT_VOUCHER" id={id} />{<>
          <Button variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/receipt-vouchers/${v.id}`, '_blank', 'noopener')}>In phiếu thu</Button>
          {open && v.unallocated > 0 && <Button icon={<Split className="h-4 w-4" />} onClick={() => setAllocating(true)}>Phân bổ</Button>}
          {open && v.unallocated > 0 && <Button variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setRefunding(true)}>Hoàn trả</Button>}
          {open && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancelling(true)}>Hủy phiếu thu</Button>}
        </>}</>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {v.status === 'CANCELLED' && (
        <Alert tone="info" className="mb-4">Phiếu thu đã hủy{v.cancelReason ? `: ${v.cancelReason}` : '.'} Giao dịch thu (và hoàn trả) đã hủy, số tiền đã trả lại các công nợ và bút toán doanh thu đã được đảo.
          {v.cancelledByName && ` (${v.cancelledByName} · ${fmtDateTime(v.cancelledAt)})`}</Alert>
      )}
      {v.status === 'POSTED' && v.unallocated > 0 && (
        <Alert tone="warning" className="mb-4">Còn {fmtMoney(v.unallocated)} chưa phân bổ{v.partnerId ? '' : ' và chưa xác định khách hàng'}. Phân bổ cho công nợ khi xác định được khoản thu, hoặc hoàn trả nếu khách chuyển thừa.</Alert>
      )}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[
            { label: 'Tiền về', value: v.amount, strong: true },
            { label: `Phân bổ cho ${v.allocations.length} công nợ`, value: v.allocated },
            ...(v.refunded > 0 ? [{ label: 'Đã hoàn trả', value: v.refunded }] : []),
            { label: 'Chưa phân bổ', value: v.unallocated, strong: v.unallocated > 0 },
          ]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Ngày tiền về">{fmtDate(v.receiptDate)}</Info>
          <Info label={v.accountType === 'CASH' ? 'Quỹ tiền mặt' : 'Tài khoản nhận'}><span className="inline-flex items-center gap-1"><Landmark className="h-4 w-4 text-ink-muted" aria-hidden />
            <Link to={`/bank-accounts/${v.bankAccountId}`} className="text-primary hover:underline">{v.bankAccountCode}</Link>{v.accountType === 'CASH' ? '' : ` · ${v.bankName} ${v.bankAccountNo}`}</span></Info>
          <Info label={v.accountType === 'CASH' ? 'Số tham chiếu' : 'Số tham chiếu ngân hàng'}>{v.bankReference}</Info>
          <Info label="Diễn giải">{v.description}</Info>
          <Info label="Người lập">{v.createdByName} · {fmtDateTime(v.createdAt)}</Info>
        </dl></CardBody></Card>
      </div>
      <Card className="mt-4"><CardHeader title="Công nợ được thu" subtitle="Tình trạng hiện tại của từng công nợ." />
        {v.allocations.length === 0 ? <CardBody><p className="text-sm text-ink-muted">Chưa phân bổ cho công nợ nào.</p></CardBody> : (
          <ul className="divide-y divide-line">
            {v.allocations.map(a => (
              <li key={a.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
                <div className="min-w-0">
                  <p className="font-medium"><Link to={`/receivables/${a.receivableId}`} className="text-primary hover:underline">{a.receivableNo}</Link>
                    <span className="font-normal text-ink-muted"> · {debtSource[a.sourceType] ?? a.sourceType}{a.sourceNo ? ` ${a.sourceNo}` : ''}</span></p>
                  <p className="truncate text-ink-muted">{a.projectCode}{a.contractNo ? ` · HĐ ${a.contractNo}` : ''}{a.description && !(a.sourceNo && a.description.includes(a.sourceNo)) ? ` · ${a.description}` : ''}
                    {a.allocatedAt ? ` · phân bổ sau ${fmtDateTime(a.allocatedAt)}${a.allocatedByName ? ` (${a.allocatedByName})` : ''}` : ''}</p>
                </div>
                <div className="flex items-center gap-3">
                  <div className="text-right"><p className="tabular-nums font-medium">{fmtMoney(a.amount)}</p>
                    <p className="text-xs text-ink-muted">đã thu {fmtMoney(a.receivableReceived)} / {fmtMoney(a.receivableAmount)}</p></div>
                  <LabelBadge map={receivableStatus} status={a.receivableStatus} />
                </div>
              </li>
            ))}
          </ul>
        )}
      </Card>
      {v.refunds.length > 0 && (
        <Card className="mt-4"><CardHeader title="Hoàn trả" />
          <ul className="divide-y divide-line">
            {v.refunds.map(r => (
              <li key={r.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
                <div className="min-w-0"><p className="font-medium">{fmtDate(r.refundDate)}{r.reference ? ` · ${r.reference}` : ''}</p>
                  <p className="truncate text-ink-muted">{r.description ?? 'Hoàn trả tiền thừa'} · {r.createdByName}</p></div>
                <p className="tabular-nums font-medium">{fmtMoney(r.amount)}</p>
              </li>
            ))}
          </ul>
        </Card>
      )}
      {v.status === 'POSTED' && <p className="mt-3 text-xs text-ink-muted"><Badge tone="neutral">Lưu ý</Badge> Phiếu thu không sửa được. Ghi nhầm thì hủy phiếu (bắt buộc lý do) và lập phiếu mới.</p>}
      <AllocateDialog v={v} open={allocating} onClose={() => setAllocating(false)} />
      <RefundDialog v={v} open={refunding} onClose={() => setRefunding(false)} />
      <ConfirmDialog open={cancelling} title="Hủy phiếu thu" tone="danger" confirmLabel="Hủy phiếu thu" requireReason onClose={() => setCancelling(false)}
        message={`Giao dịch thu ${fmtMoney(v.amount)}${v.refunds.length ? ' và các giao dịch hoàn trả' : ''} bị hủy, số tiền trả lại ${v.allocations.length} công nợ và bút toán doanh thu được đảo. Số phiếu và số tham chiếu không dùng lại.`}
        onConfirm={r => receiptVoucherApi.cancel(v.id, r).then(() => act.run(async () => null, 'Đã hủy phiếu thu.'))} />
    </>
  );
}

// ------------------------------------------------------------------ print (mẫu 01-TT)
export function ReceiptVoucherPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['receipt-voucher', id], queryFn: () => receiptVoucherApi.get(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const v = q.data;
  const reason = v.description ?? (v.allocations.length ? `Thu tiền ${v.allocations.map(a => a.receivableNo).join(', ')}` : 'Thu tiền');
  const [y, m, d] = v.receiptDate.split('-');
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[12mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden">
          <Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button>
        </div>
        <div className="flex justify-between gap-6">
          <div><p className="font-semibold uppercase">{v.companyName}</p>{v.companyAddress && <p>{v.companyAddress}</p>}{v.companyTaxCode && <p>MST: {v.companyTaxCode}</p>}</div>
          <div className="text-center"><p className="font-semibold">Mẫu số 01 – TT</p><p className="text-xs italic">(Ban hành theo Thông tư số 200/2014/TT-BTC)</p></div>
        </div>
        <div className="mt-6 text-center">
          <h1 className="text-xl font-bold uppercase tracking-wide">Phiếu thu</h1>
          <p className="italic">Ngày {d} tháng {m} năm {y}</p>
          <p>Số: <span className="font-semibold">{v.voucherNo}</span>{v.status === 'CANCELLED' && <span className="ml-2 font-semibold text-red-700">(ĐÃ HỦY)</span>}</p>
        </div>
        <dl className="mt-6 space-y-1.5">
          <div className="flex gap-2"><dt className="shrink-0">Họ và tên người nộp tiền:</dt><dd className="font-medium">{v.partnerName ?? '…………………………………………'}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Địa chỉ:</dt><dd>{v.partnerAddress ?? '…………………………………………'}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Lý do nộp:</dt><dd>{reason}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Số tiền:</dt><dd className="font-semibold">{fmtMoney(v.amount)}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Viết bằng chữ:</dt><dd className="italic">{amountInWords(v.amount)}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">{v.accountType === 'CASH' ? 'Nộp vào quỹ:' : 'Tài khoản nhận:'}</dt>
            <dd>{v.accountType === 'CASH' ? v.bankAccountCode : `${v.bankAccountCode} – ${v.bankName} ${v.bankAccountNo} · tham chiếu ${v.bankReference}`}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Kèm theo:</dt><dd>……… chứng từ gốc</dd></div>
        </dl>
        {v.allocations.length > 0 && (
          <table className="mt-4 w-full border-collapse text-[12px]">
            <thead><tr>{['Công nợ', 'Dự án', 'Chứng từ', 'Số tiền'].map(h => <th key={h} scope="col" className="border border-black px-2 py-1 text-left font-semibold">{h}</th>)}</tr></thead>
            <tbody>{v.allocations.map(a => (
              <tr key={a.id}><td className="border border-black px-2 py-1">{a.receivableNo}</td><td className="border border-black px-2 py-1">{a.projectCode}</td>
                <td className="border border-black px-2 py-1">{a.sourceNo ?? debtSource[a.sourceType] ?? a.sourceType}</td>
                <td className="border border-black px-2 py-1 text-right tabular-nums">{fmtMoney(a.amount)}</td></tr>
            ))}</tbody>
          </table>
        )}
        <div className="mt-10 grid grid-cols-5 gap-2 text-center text-[12px]">
          {['Giám đốc', 'Kế toán trưởng', 'Người nộp tiền', 'Người lập phiếu', 'Thủ quỹ'].map(t => (
            <div key={t}><p className="font-semibold">{t}</p><p className="italic">(Ký, họ tên{t === 'Giám đốc' ? ', đóng dấu' : ''})</p>
              <div className="h-20" />{t === 'Người lập phiếu' && <p>{v.createdByName}</p>}{t === 'Người nộp tiền' && <p>{v.partnerName}</p>}</div>
          ))}
        </div>
        <p className="mt-6 text-[12px]">Đã nhận đủ số tiền (viết bằng chữ): ………………………………………………………………</p>
      </div>
    </div>
  );
}
