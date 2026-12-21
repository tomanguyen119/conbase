import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { ArrowDownLeft, ArrowLeftRight, ArrowUpRight, Ban, Calculator, FolderKanban, Landmark, Plus, Printer, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { PartnerPicker } from '../../components/PartnerPicker';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { needsLaborChoice, useActiveBanks, useFinAction, useIdempotencyKey } from '../../modules/finance/hooks';
import { amountInWords } from '../../modules/finance/receiptVouchers';
import {
  cashVoucherErrors, categoriesOf, counterpartyOf, isCrossCurrency, isTransfer, payingAccountOf, receivingAccountOf, toInput, type CashVoucherForm,
} from '../../modules/finance/cashVouchers';
import {
  ALLOCATION_BASES, allocationBasisLabel, allocationErrors, allocationTotal, basisHasPeriod, proposalErrors, ratioPercent, toAllocationLines,
  toProposalInput, type AllocationRow, type ProposalForm,
} from '../../modules/finance/cashCounts';
import { boqApi } from '../../services/commercialApi';
import { cashVoucherApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BankAccountDto, CashVoucherDetail, CashVoucherListItem } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { cashVoucherCategory, cashVoucherStatus, txnDirection } from '../../utils/labels';

const accountLabel = (b: BankAccountDto) => (b.accountType === 'CASH' ? `${b.accountCode} – Quỹ tiền mặt` : `${b.accountCode} – ${b.bankName} ${b.accountNo}`);
const kindOf = (v: { direction: string; category: string }) => (v.category === 'TRANSFER' ? 'Chuyển nội bộ' : v.direction === 'IN' ? 'Thu khác' : 'Chi khác');

/**
 * A voucher recorded from a bank statement line (account, direction, date and amount are the line's) or settling the difference of a cash count
 * (also its category: other receipt of a surplus, other payment of a shortage), or collecting the proceeds / paying the cost of an equipment disposal
 * (direction and category are fixed; account, date and amount are chosen – bankAccountId 0 means not chosen yet).
 */
export interface CashVoucherPrefill {
  statementLineId?: number; cashCountId?: number; cashCountNo?: string; equipmentDisposalId?: number; equipmentDisposalNo?: string; category?: string; bankAccountId: number; direction: 'IN' | 'OUT'; date: string;
  amount: number; reference: string | null; description: string | null; counterpartyName: string | null;
}

const emptyForm = (direction: 'IN' | 'OUT', bankAccountId = ''): CashVoucherForm => ({
  direction, category: '', bankAccountId, targetAccountId: '', date: today(), amount: '', partnerId: null, person: '', reference: '', desc: '', docs: '',
  targetAmount: '',
});

export function CashVoucherFormDialog({ open, onClose, onSaved, direction = 'OUT', accountId, prefill }: {
  open: boolean; onClose: () => void; onSaved?: (x: CashVoucherDetail) => void; direction?: 'IN' | 'OUT'; accountId?: number; prefill?: CashVoucherPrefill;
}) {
  const [f, setF] = useState<CashVoucherForm>(() => emptyForm(direction));
  const [partner, setPartner] = useState<string | null>(null);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const a = useFinAction(onClose);
  const idem = useIdempotencyKey();
  const banks = useActiveBanks(open);
  useLayoutEffect(() => {
    if (!open) return;
    idem.renew();
    setF(prefill ? { ...emptyForm(prefill.direction, prefill.bankAccountId ? String(prefill.bankAccountId) : ''), category: prefill.category ?? '', date: prefill.date, amount: String(prefill.amount),
      reference: prefill.reference ?? '', desc: prefill.description ?? '', person: prefill.counterpartyName ?? '' }
      : emptyForm(direction, accountId ? String(accountId) : ''));
    setPartner(null); setErrs({}); a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const fromDisposal = prefill?.equipmentDisposalId != null;
  const fromLine = !!prefill && !fromDisposal;
  const fromCount = prefill?.cashCountId != null;
  const list = banks.data ?? [];
  const main = list.find(b => String(b.id) === f.bankAccountId);
  const paying = list.find(b => String(b.id) === payingAccountOf(f));
  const receiving = list.find(b => String(b.id) === receivingAccountOf(f));
  const transfer = isTransfer(f);
  const currencies = { from: paying?.currencyCode, to: receiving?.currencyCode };
  const cross = isCrossCurrency(f, currencies);
  // A transfer received, recorded from the receiving account's statement line: across currencies the line is the amount received.
  const lineOnReceiving = fromLine && transfer && f.direction === 'IN';
  const set = (p: Partial<CashVoucherForm>, keys: string[] = []) => {
    setF(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !keys.includes(k))));
  };
  const save = () => {
    const fe = cashVoucherErrors(f, today(), paying?.balance, currencies, (paying ?? main)?.currencyCode);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    void a.run(() => cashVoucherApi.create({ ...toInput(f, parseNumber(f.amount)!, cross ? parseNumber(f.targetAmount ?? '') : null), statementLineId: prefill?.statementLineId ?? null,
      cashCountId: prefill?.cashCountId ?? null, equipmentDisposalId: prefill?.equipmentDisposalId ?? null }, idem.key),
      f.direction === 'IN' && !transfer ? 'Đã lập phiếu thu khác.' : transfer ? 'Đã ghi chuyển tiền nội bộ.' : 'Đã lập phiếu chi khác.')
      .then(x => x && onSaved?.(x));
  };
  const isIn = f.direction === 'IN';
  const title = fromDisposal ? `${isIn ? 'Thu tiền' : 'Chi phí'} thanh lý – biên bản ${prefill?.equipmentDisposalNo ?? ''}` : fromCount ? `Xử lý ${isIn ? 'thừa' : 'thiếu'} quỹ – biên bản ${prefill?.cashCountNo ?? ''}` : fromLine ? 'Lập chứng từ từ dòng sao kê'
    : isIn ? 'Lập phiếu thu khác' : 'Lập phiếu chi khác';
  return (
    <Modal open={open} onClose={onClose} size="lg" title={title}
      description="Tiền vào / ra không gắn công nợ: phí và lãi ngân hàng, vay, góp vốn, thuế, lương, ký quỹ, chuyển tiền giữa các tài khoản và quỹ của công ty. Chi phí dự án đi qua phiếu yêu cầu thanh toán chi phí. Chứng từ ghi sổ ngay khi lưu; ghi nhầm thì hủy có lý do."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Ghi sổ</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {fromCount && <Alert tone="info" className="mb-3">{isIn ? 'Phiếu thu đưa số tiền thừa vào sổ quỹ' : 'Phiếu chi ghi giảm sổ quỹ số tiền thiếu'} để sổ khớp với tiền
        thực tế. Mỗi biên bản chỉ xử lý bằng một phiếu; hủy phiếu thì biên bản trở lại chưa xử lý.</Alert>}
      {fromDisposal && <Alert tone="info" className="mb-3">{isIn ? 'Phiếu thu ghi nhận tiền bán / thu hồi thiết bị' : 'Phiếu chi ghi nhận chi phí thanh lý'} và gắn với
        biên bản thanh lý. Có thể thu / chi nhiều lần nhưng tổng không vượt {isIn ? 'giá trị thu hồi' : 'chi phí thanh lý'} còn lại; hủy phiếu thì số đó trở lại chưa {isIn ? 'thu' : 'chi'}.</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại chứng từ" required>
          <Select value={f.direction} disabled={fromLine || fromDisposal} onChange={e => set({ direction: e.target.value as 'IN' | 'OUT', category: '', targetAccountId: '' }, ['category', 'targetAccountId', 'amount'])}>
            <option value="IN">Thu (tiền vào)</option><option value="OUT">Chi (tiền ra)</option>
          </Select>
        </Field>
        <Field label="Nội dung" required error={errs.category}>
          <Select value={f.category} disabled={fromCount || fromDisposal} invalid={!!errs.category} onChange={e => set({ category: e.target.value, targetAccountId: '' }, ['category', 'targetAccountId', 'amount'])}>
            <option value="">Chọn nội dung…</option>{categoriesOf(f.direction).map(c => <option key={c.value} value={c.value}>{c.label}</option>)}
          </Select>
        </Field>
        <Field label={transfer && isIn ? 'Tài khoản / quỹ nhận' : isIn ? 'Tài khoản / quỹ nhận tiền' : 'Tài khoản / quỹ chi tiền'} required error={errs.bankAccountId}
          hint={main && (!isIn || transfer) ? `Số dư ${fmtMoney(main.balance)}` : undefined}>
          <Select value={f.bankAccountId} disabled={fromLine} invalid={!!errs.bankAccountId} onChange={e => set({ bankAccountId: e.target.value }, ['bankAccountId', 'amount', 'targetAccountId'])}>
            <option value="">Chọn tài khoản…</option>{list.map(b => <option key={b.id} value={b.id}>{accountLabel(b)}</option>)}
          </Select>
        </Field>
        {transfer ? (
          <Field label={isIn ? 'Chuyển từ tài khoản / quỹ' : 'Chuyển đến tài khoản / quỹ'} required error={errs.targetAccountId}
            hint={isIn && paying ? `Số dư ${fmtMoney(paying.balance)}` : undefined}>
            <Select value={f.targetAccountId} invalid={!!errs.targetAccountId} onChange={e => {
              const other = list.find(b => String(b.id) === e.target.value);
              const nowCross = !!other && !!main && other.currencyCode !== main.currencyCode;
              // recorded from the receiving account's line: the line amount is what was received when the currencies differ
              const amounts = lineOnReceiving && prefill ? (nowCross ? { amount: '', targetAmount: String(prefill.amount) } : { amount: String(prefill.amount), targetAmount: '' }) : {};
              set({ targetAccountId: e.target.value, ...amounts }, ['targetAccountId', 'amount', 'targetAmount']);
            }}>
              <option value="">Chọn tài khoản…</option>
              {list.filter(b => String(b.id) !== f.bankAccountId).map(b => <option key={b.id} value={b.id}>{accountLabel(b)}{main && b.currencyCode !== main.currencyCode ? ` (${b.currencyCode})` : ''}</option>)}
            </Select>
          </Field>
        ) : (
          <Field label={isIn ? 'Người nộp tiền' : 'Người nhận tiền'} hint="Tên người / đơn vị in trên phiếu">
            <Input value={f.person} maxLength={255} onChange={e => set({ person: e.target.value })} />
          </Field>
        )}
        <Field label="Ngày chứng từ" required error={errs.voucherDate}>
          <Input type="date" max={today()} value={f.date} disabled={fromLine} invalid={!!errs.voucherDate} onChange={e => set({ date: e.target.value }, ['voucherDate'])} />
        </Field>
        <Field label={cross ? `Số tiền chuyển đi (${currencies.from})` : 'Số tiền'} required error={errs.amount}>
          <Input inputMode="numeric" value={f.amount} disabled={fromLine && !(lineOnReceiving && cross)} invalid={!!errs.amount} onChange={e => set({ amount: e.target.value }, ['amount'])} />
        </Field>
        {cross && (
          <Field label={`Số tiền nhận (${currencies.to})`} required error={errs.targetAmount}
            hint="Mua / bán ngoại tệ: sổ cái lấy giá trị theo phía VND; tài khoản ngoại tệ giữ số nguyên tệ, chênh lệch tỷ giá ghi khi kết chuyển cuối kỳ.">
            <Input inputMode="decimal" value={f.targetAmount ?? ''} disabled={lineOnReceiving} invalid={!!errs.targetAmount} onChange={e => set({ targetAmount: e.target.value }, ['targetAmount'])} />
          </Field>
        )}
        {!transfer && (
          <Field label="Đối tác" hint="Không bắt buộc – ngân hàng cho vay, cơ quan thuế, nhà cung cấp nhận ký quỹ…" className="sm:col-span-2">
            <PartnerPicker value={f.partnerId} valueLabel={partner} onChange={(id, l) => { set({ partnerId: id }); setPartner(l); }} />
          </Field>
        )}
        <Field label="Số tham chiếu" hint={main?.accountType === 'CASH' ? 'Không bắt buộc với quỹ tiền mặt' : 'Mã giao dịch trên sao kê – mỗi số chỉ ghi một lần trên một tài khoản'}>
          <Input value={f.reference} maxLength={100} disabled={fromLine && !!prefill?.reference} onChange={e => set({ reference: e.target.value })} />
        </Field>
        <Field label="Kèm theo chứng từ gốc" hint="Ví dụ: 1 giấy báo nợ, 2 hóa đơn">
          <Input value={f.docs} maxLength={255} onChange={e => set({ docs: e.target.value })} />
        </Field>
        <Field label="Diễn giải" required error={errs.description} className="sm:col-span-2">
          <Textarea rows={2} maxLength={1000} value={f.desc} invalid={!!errs.description} onChange={e => set({ desc: e.target.value }, ['description'])} />
        </Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function CashVoucherListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['cash-vouchers', params], queryFn: () => cashVoucherApi.list(params), placeholderData: keepPreviousData });
  const filter = { from: params.from, to: params.to, bankAccountId: params.bankAccountId, category: params.category, search: params.search };
  const sum = useQuery({ queryKey: ['cash-vouchers', 'summary', filter], queryFn: () => cashVoucherApi.summary(filter), placeholderData: keepPreviousData });
  const banks = useActiveBanks();
  const [creating, setCreating] = useState<null | 'IN' | 'OUT'>(null);
  const accountId = params.bankAccountId ? Number(params.bankAccountId) : undefined;
  const columns: Column<CashVoucherListItem>[] = [
    { key: 'no', header: 'Số chứng từ', sortKey: 'voucherNo', cell: r => <div><p className="font-medium text-primary">{r.voucherNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.voucherDate)}</p></div> },
    { key: 'cat', header: 'Nội dung', sortKey: 'category', cell: r => <div className="max-w-sm"><p>{cashVoucherCategory[r.category] ?? r.category}</p>
      <p className="truncate text-xs text-ink-muted">{r.description}</p></div> },
    { key: 'acc', header: 'Tài khoản', hideBelow: 'lg', cell: r => <div><p>{r.bankAccountCode}{r.targetAccountCode ? ` → ${r.targetAccountCode}` : ''}</p>
      <p className="text-xs text-ink-muted">{counterpartyOf(r) ?? ''}{r.reference ? ` · TC ${r.reference}` : ''}</p></div> },
    { key: 'amt', header: 'Số tiền', sortKey: 'amount', align: 'right', cell: r => <span className={r.category === 'TRANSFER' ? '' : r.direction === 'IN' ? 'text-success' : 'text-danger'}>
      {r.category === 'TRANSFER' ? <Badge tone="info">Chuyển</Badge> : <LabelBadge map={txnDirection} status={r.direction} />} <Money v={r.amount} /></span> },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={cashVoucherStatus} status={r.status} dot /> },
  ];
  const s = sum.data;
  return (
    <>
      <PageHeader title="Phiếu thu / chi khác" subtitle="Tiền vào, ra không gắn công nợ: phí, lãi, vay, vốn, thuế, lương, ký quỹ và chuyển tiền giữa các tài khoản, quỹ của công ty."
        actions={<Can perm={P.pay.bankManage}>
          <Button variant="secondary" icon={<ArrowDownLeft className="h-4 w-4" />} onClick={() => setCreating('IN')}>Lập phiếu thu</Button>
          <Button icon={<ArrowUpRight className="h-4 w-4" />} onClick={() => setCreating('OUT')}>Lập phiếu chi</Button>
        </Can>} />
      {s && (
        <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Thu khác" value={fmtCompactMoney(s.inAmount)} hint={`${s.inCount.toLocaleString('vi-VN')} phiếu · ${fmtMoney(s.inAmount)}`} icon={<ArrowDownLeft className="h-5 w-5" />} tone="success" />
          <StatCard label="Chi khác" value={fmtCompactMoney(s.outAmount)} hint={`${s.outCount.toLocaleString('vi-VN')} phiếu · ${fmtMoney(s.outAmount)}`} icon={<ArrowUpRight className="h-5 w-5" />} tone="danger" />
          <StatCard label="Chuyển nội bộ" value={fmtCompactMoney(s.transferAmount)} hint={`${s.transferCount.toLocaleString('vi-VN')} lần`} icon={<ArrowLeftRight className="h-5 w-5" />} tone="info" />
          <StatCard label="Đã hủy" value={s.cancelled.toLocaleString('vi-VN')} hint="phiếu" icon={<Ban className="h-5 w-5" />} />
        </div>
      )}
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số phiếu, tham chiếu, người nộp / nhận…" label="Tìm phiếu thu / chi khác" />
          <Select aria-label="Lọc theo tài khoản" value={(params.bankAccountId as string) ?? ''} onChange={e => update({ bankAccountId: e.target.value })} className="lg:w-44">
            <option value="">Mọi tài khoản</option>{(banks.data ?? []).map(b => <option key={b.id} value={b.id}>{b.accountCode}</option>)}
          </Select>
          <Select aria-label="Lọc theo nội dung" value={(params.category as string) ?? ''} onChange={e => update({ category: e.target.value })} className="lg:w-52">
            <option value="">Mọi nội dung</option>{Object.entries(cashVoucherCategory).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(cashVoucherStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} phiếu</p>}
        </div>
        <DataTable caption="Danh sách phiếu thu / chi khác" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/cash-vouchers/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<Landmark className="h-6 w-6" />} title="Chưa có phiếu thu / chi khác" />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.voucherNo}</p><LabelBadge map={cashVoucherStatus} status={r.status} /></div>
              <p className="text-sm">{cashVoucherCategory[r.category] ?? r.category} · {kindOf(r)}</p>
              <p className="truncate text-xs text-ink-muted">{fmtDate(r.voucherDate)} · {r.bankAccountCode}{r.targetAccountCode ? ` → ${r.targetAccountCode}` : ''} · {r.description}</p>
              <p className="text-sm"><Money v={r.amount} /></p>
            </div>
          )} />
      </Card>
      <CashVoucherFormDialog open={!!creating} direction={creating ?? 'OUT'} accountId={accountId} onClose={() => setCreating(null)} onSaved={x => nav(`/cash-vouchers/${x.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
export function CashVoucherDetailPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['cash-voucher', id], queryFn: () => cashVoucherApi.get(id) });
  const [cancelling, setCancelling] = useState(false);
  const act = useFinAction();
  useCrumb(`/cash-vouchers/${id}`, q.data?.voucherNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const transfer = v.category === 'TRANSFER';
  const docName = transfer ? 'Chuyển tiền nội bộ' : v.direction === 'IN' ? 'Phiếu thu' : 'Phiếu chi';
  return (
    <>
      <PageHeader title={`${docName} ${v.voucherNo}`} meta={<LabelBadge map={cashVoucherStatus} status={v.status} dot />}
        subtitle={<>{cashVoucherCategory[v.category] ?? v.category}{counterpartyOf(v) ? ` · ${counterpartyOf(v)}` : ''}</>}
        actions={<>
          <Button variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/cash-vouchers/${v.id}`, '_blank', 'noopener')}>In phiếu</Button>
          {v.canManage && v.status === 'POSTED' && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setCancelling(true)}>Hủy chứng từ</Button>}
        </>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {v.status === 'CANCELLED' && (
        <Alert tone="info" className="mb-4">Chứng từ đã hủy{v.cancelReason ? `: ${v.cancelReason}` : '.'} Giao dịch đã hủy, số dư đã trả lại.
          {v.cancelledByName && ` (${v.cancelledByName} · ${fmtDateTime(v.cancelledAt)})`}</Alert>
      )}
      <Card><CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <Info label="Số tiền"><Money v={v.amount} currency={v.currencyCode} strong /></Info>
        <Info label="Ngày chứng từ">{fmtDate(v.voucherDate)}</Info>
        <Info label={transfer ? 'Chuyển từ' : v.direction === 'IN' ? 'Tài khoản / quỹ nhận' : 'Tài khoản / quỹ chi'}>
          <Link to={`/bank-accounts/${v.bankAccountId}`} className="text-primary hover:underline">{v.bankAccountCode}</Link>{v.accountType === 'CASH' ? ' · Quỹ tiền mặt' : ` · ${v.bankName} ${v.bankAccountNo}`}</Info>
        {v.targetAmount != null && <Info label="Số tiền nhận"><Money v={v.targetAmount} currency={v.targetCurrencyCode ?? undefined} strong /></Info>}
        {transfer && v.targetAccountId && <Info label="Chuyển đến"><Link to={`/bank-accounts/${v.targetAccountId}`} className="text-primary hover:underline">{v.targetAccountCode}</Link>
          {v.targetAccountType === 'CASH' ? ' · Quỹ tiền mặt' : ` · ${v.targetBankName}`}</Info>}
        {!transfer && <Info label={v.direction === 'IN' ? 'Người nộp tiền' : 'Người nhận tiền'}>{v.personName ?? '—'}</Info>}
        {v.partnerName && <Info label="Đối tác">{v.partnerName}{v.partnerTaxCode ? ` · MST ${v.partnerTaxCode}` : ''}</Info>}
        <Info label="Số tham chiếu">{v.reference ?? '—'}</Info>
        <Info label="Kèm theo">{v.originalDocs ?? '—'}</Info>
        <Info label="Diễn giải">{v.description}</Info>
        <Info label="Người lập">{v.createdByName} · {fmtDateTime(v.createdAt)}</Info>
      </dl></CardBody></Card>
      {v.cashCountId && <Alert tone="info" className="mt-4">Phiếu xử lý chênh lệch của biên bản kiểm kê quỹ{' '}
        <Link to={`/cash-counts/${v.cashCountId}`} className="font-medium text-primary hover:underline">{v.cashCountNo}</Link>.</Alert>}
      {v.equipmentDisposalId && <Alert tone="info" className="mt-4">{v.direction === 'IN' ? 'Phiếu thu tiền' : 'Phiếu chi phí'} thanh lý theo biên bản {v.equipmentDisposalNo} của thiết bị{' '}
        <Link to={`/equipment/${v.equipmentId}`} className="font-medium text-primary hover:underline">{v.equipmentCode}</Link>.</Alert>}
      {(v.canAllocate || v.allocations.length > 0) && <AllocationCard v={v} />}
      <Card className="mt-4"><CardHeader title="Giao dịch" subtitle="Bút toán trên sổ tài khoản / quỹ. Đã đối chiếu = đã ghép với dòng sao kê ngân hàng." />
        <ul className="divide-y divide-line">{v.transactions.map(t => (
          <li key={t.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
            <div><p className="font-medium"><Link to={`/bank-accounts/${t.bankAccountId}`} className="text-primary hover:underline">{t.bankAccountCode}</Link> · {fmtDate(t.txnDate)}</p>
              <p className="text-xs text-ink-muted">{t.status === 'VOID' ? 'Đã hủy' : t.isReconciled ? 'Đã đối chiếu sao kê' : 'Chưa đối chiếu sao kê'}</p></div>
            <span className={t.status === 'VOID' ? 'text-ink-muted line-through' : t.direction === 'IN' ? 'text-success' : 'text-danger'}>
              <LabelBadge map={txnDirection} status={t.direction} /> <Money v={t.amount} /></span>
          </li>))}</ul>
      </Card>
      {v.status === 'POSTED' && <p className="mt-3 text-xs text-ink-muted"><Badge tone="neutral">Lưu ý</Badge> Chứng từ không sửa được. Ghi nhầm thì hủy (bắt buộc lý do) và lập chứng từ mới.</p>}
      <ConfirmDialog open={cancelling} title="Hủy chứng từ" tone="danger" confirmLabel="Hủy chứng từ" requireReason onClose={() => setCancelling(false)}
        message={`${transfer ? 'Hai giao dịch chuyển và nhận' : 'Giao dịch'} ${fmtMoney(v.amount)} bị hủy, số dư được trả lại; dòng sao kê đã ghép (nếu có) trở lại chưa ghép. Số phiếu không dùng lại.`}
        onConfirm={r => cashVoucherApi.cancel(v.id, r).then(() => act.run(async () => null, 'Đã hủy chứng từ.'))} />
    </>
  );
}

// ------------------------------------------------------------------ allocation to projects (V044)
function AllocationCard({ v }: { v: CashVoucherDetail }) {
  const [editing, setEditing] = useState(false);
  const total = v.allocations.reduce((s, x) => s + x.amount, 0);
  return (
    <Card className="mt-4">
      <CardHeader title="Phân bổ chi phí cho dự án"
        subtitle={v.allocations.length ? `Đã tính ${fmtMoney(total)} vào chi phí thực tế của ${new Set(v.allocations.map(x => x.projectId)).size} dự án; còn ${fmtMoney(v.amount - total)} là chi phí chung.`
          : 'Chưa phân bổ – toàn bộ là chi phí chung của công ty. Phí ngân hàng, lãi vay, thuế, lương của dự án nào thì phân bổ để tính vào giá thành dự án đó.'}
        actions={v.canManage && v.canAllocate ? <Button variant="secondary" icon={<FolderKanban className="h-4 w-4" />} onClick={() => setEditing(true)}>
          {v.allocations.length ? 'Sửa phân bổ' : 'Phân bổ cho dự án'}</Button> : undefined} />
      {v.allocations.length > 0 && (
        <p className="px-4 text-sm text-ink-muted sm:px-6" data-testid="allocation-basis">Cách phân bổ: <strong className="text-ink">{allocationBasisLabel(v.allocationBasis)}</strong>
          {v.allocationFrom && v.allocationTo ? ` – kỳ ${fmtDate(v.allocationFrom)} – ${fmtDate(v.allocationTo)}` : ''}</p>
      )}
      {v.allocations.length > 0 && (
        <ul className="divide-y divide-line">{v.allocations.map(x => (
          <li key={x.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
            <div><p className="font-medium"><Link to={`/projects/${x.projectId}`} className="text-primary hover:underline">{x.projectCode}</Link> – {x.projectName}</p>
              <p className="text-xs text-ink-muted">{x.costCode ? `${x.costCode} ${x.costName}` : 'Không mã chi phí'}{x.ratio != null ? ` · tỷ lệ ${ratioPercent(x.ratio)}` : ''}{x.note ? ` · ${x.note}` : ''}</p></div>
            <Money v={x.amount} />
          </li>))}</ul>
      )}
      {v.status === 'CANCELLED' && v.allocations.length > 0 && <p className="px-4 pb-3 text-xs text-ink-muted sm:px-6">Phiếu đã hủy – chi phí đã ghi vào các dự án đã được đảo.</p>}
      <AllocationDialog open={editing} v={v} onClose={() => setEditing(false)} />
    </Card>
  );
}

let rowSeq = 0;
const newRow = (p: Partial<AllocationRow> = {}): AllocationRow => ({ key: `r${++rowSeq}`, projectId: null, projectLabel: null, costCodeId: '', amount: '', note: '', ...p });

function AllocationDialog({ open, v, onClose }: { open: boolean; v: CashVoucherDetail; onClose: () => void }) {
  const [rows, setRows] = useState<AllocationRow[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [prop, setProp] = useState<ProposalForm>({ basis: 'MANUAL', from: '', to: '', amount: '', costCodeId: '' });
  /** The basis and period of the split now in the rows (MANUAL once an amount is edited by hand). */
  const [applied, setApplied] = useState<{ basis: string; from: string | null; to: string | null }>({ basis: 'MANUAL', from: null, to: null });
  const [proposing, setProposing] = useState(false);
  /** M-04: salary that is NOT the labour HrOnline already brought for the project and period – asked only when the server finds an overlap. */
  const [confirmLabor, setConfirmLabor] = useState(false);
  const a = useFinAction(onClose);
  const costCodes = useQuery({ queryKey: ['cost-codes'], queryFn: boqApi.costCodes, staleTime: 300_000, enabled: open });
  useLayoutEffect(() => {
    if (!open) return;
    setConfirmLabor(false);
    setRows(v.allocations.length
      ? v.allocations.map(x => newRow({ projectId: x.projectId, projectLabel: `${x.projectCode} – ${x.projectName}`, costCodeId: x.costCodeId ? String(x.costCodeId) : '', amount: String(x.amount), note: x.note ?? '', ratio: x.ratio }))
      : [newRow({ amount: String(v.amount) })]);
    const basis = v.allocations.length ? v.allocationBasis ?? 'MANUAL' : 'MANUAL';
    setApplied({ basis, from: v.allocationFrom, to: v.allocationTo });
    setProp({ basis, from: v.allocationFrom ?? '', to: v.allocationTo ?? '', amount: String(v.amount), costCodeId: '' });
    setErrs({}); a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const set = (key: string, p: Partial<AllocationRow>) => {
    // an amount or project changed by hand: the split is no longer the proposed one
    const manual = 'amount' in p || 'projectId' in p;
    setRows(rs => rs.map(r => (r.key === key ? { ...r, ...p, ...(manual ? { ratio: null } : {}) } : manual ? { ...r, ratio: null } : r)));
    if (manual) setApplied({ basis: 'MANUAL', from: null, to: null });
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !k.startsWith(`${key}.`) && k !== 'total' && k !== 'projects')));
  };
  const setP = (p: Partial<ProposalForm>) => {
    setProp(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !(k in p) && k !== 'projects')));
  };
  const propose = async () => {
    const fe = proposalErrors(prop, rows, v.amount, v.currencyCode);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    setProposing(true); a.setErr(undefined);
    try {
      const r = await cashVoucherApi.proposeAllocation(v.id, toProposalInput(prop, rows));
      const notes = new Map(rows.filter(x => x.projectId).map(x => [x.projectId, x]));
      setRows(r.lines.map(l => newRow({
        projectId: l.projectId, projectLabel: `${l.projectCode} – ${l.projectName}`, costCodeId: l.costCodeId ? String(l.costCodeId) : notes.get(l.projectId)?.costCodeId ?? '',
        amount: String(l.amount), note: notes.get(l.projectId)?.note ?? '', ratio: l.ratio, percent: notes.get(l.projectId)?.percent ?? '',
      })));
      setApplied({ basis: r.basis, from: r.from, to: r.to });
    } catch (e) {
      a.setErr(e instanceof Error ? e.message : 'Không tính được phân bổ.');
    } finally { setProposing(false); }
  };
  const total = allocationTotal(rows);
  const save = () => {
    const fe = allocationErrors(rows, v.amount, v.currencyCode);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    void a.run(() => cashVoucherApi.allocate(v.id, rows.length
      ? { lines: toAllocationLines(rows), basis: applied.basis, from: applied.from, to: applied.to, confirmLaborOverlap: confirmLabor }
      : { lines: [] }), rows.length ? 'Đã phân bổ chi phí cho dự án.' : 'Đã bỏ phân bổ – toàn bộ là chi phí chung.');
  };
  const hint = ALLOCATION_BASES.find(b => b.value === prop.basis)?.hint;
  return (
    <Modal open={open} onClose={onClose} size="xl" title={`Phân bổ ${v.voucherNo} cho dự án`}
      description={`Số tiền phiếu chi ${fmtMoney(v.amount)}. Mỗi dòng ghi vào chi phí thực tế (đã phát sinh và đã chi) của dự án. Lưu lại sẽ thay toàn bộ phân bổ cũ – bút toán cũ được đảo. Phần không phân bổ là chi phí chung.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Lưu phân bổ</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {needsLaborChoice(a.errCode) && <label className="mb-3 flex items-start gap-2 text-sm" data-testid="confirm-labor-overlap">
        <input type="checkbox" className="mt-0.5 h-4 w-4" checked={confirmLabor} onChange={e => setConfirmLabor(e.target.checked)} />
        Tôi xác nhận khoản lương này không nằm trong chi phí nhân công đã nhập từ HrOnline cho dự án và kỳ trên (không tính trùng).</label>}
      {errs.total && <Alert tone="danger" className="mb-3">{errs.total}</Alert>}
      <fieldset className="mb-4 grid gap-3 rounded-lg border border-line bg-surface-muted p-3 md:grid-cols-12" aria-describedby="basis-hint">
        <legend className="px-1 text-sm font-semibold">Phân bổ theo tỷ lệ</legend>
        <Field label="Cách phân bổ" error={errs.basis} className="md:col-span-4">
          <Select value={prop.basis} onChange={e => setP({ basis: e.target.value })}>
            {ALLOCATION_BASES.map(b => <option key={b.value} value={b.value}>{b.label}</option>)}
          </Select>
        </Field>
        {prop.basis !== 'MANUAL' && <>
          <Field label="Số tiền phân bổ" required error={errs.amount} className="md:col-span-3">
            <Input inputMode="numeric" value={prop.amount} invalid={!!errs.amount} onChange={e => setP({ amount: e.target.value })} />
          </Field>
          {basisHasPeriod(prop.basis) && <>
            <Field label="Từ ngày" required error={errs.from} className="md:col-span-2">
              <Input type="date" value={prop.from} invalid={!!errs.from} onChange={e => setP({ from: e.target.value })} />
            </Field>
            <Field label="Đến ngày" required error={errs.to} className="md:col-span-3">
              <Input type="date" value={prop.to} invalid={!!errs.to} onChange={e => setP({ to: e.target.value })} />
            </Field>
          </>}
          <Field label="Mã chi phí cho các dòng" className="md:col-span-4">
            <Select value={prop.costCodeId} onChange={e => setP({ costCodeId: e.target.value })}>
              <option value="">— Giữ theo từng dòng —</option>{costCodes.data?.filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} {c.costName}</option>)}
            </Select>
          </Field>
          <div className="flex items-end md:col-span-3">
            <Button variant="secondary" icon={<Calculator className="h-4 w-4" />} loading={proposing} onClick={() => void propose()}>Tính phân bổ</Button>
          </div>
        </>}
        <p id="basis-hint" className="text-xs text-ink-muted md:col-span-12">{hint}
          {prop.basis !== 'MANUAL' && prop.basis !== 'PERCENT' ? ' Đã chọn dự án ở các dòng thì chỉ chia cho các dự án đó; chưa chọn thì chia cho mọi dự án đang mở trong phạm vi của bạn có số liệu.' : ''}
          {prop.basis !== 'MANUAL' ? ' Số tiền làm tròn đến đồng, tổng luôn khớp; xem lại rồi bấm Lưu phân bổ.' : ''}</p>
        {errs.projects && <Alert tone="danger" className="md:col-span-12">{errs.projects}</Alert>}
      </fieldset>
      <div className="space-y-3">
        {rows.map((r, i) => (
          <fieldset key={r.key} className="grid gap-3 rounded-lg border border-line p-3 md:grid-cols-12">
            <legend className="sr-only">Dòng phân bổ {i + 1}</legend>
            <Field label="Dự án" required error={errs[`${r.key}.projectId`]} className="md:col-span-5">
              <ProjectPicker openOnly value={r.projectId} valueLabel={r.projectLabel} invalid={!!errs[`${r.key}.projectId`]} onChange={(id, l) => set(r.key, { projectId: id, projectLabel: l })} />
            </Field>
            <Field label="Mã chi phí" className="md:col-span-4">
              <Select value={r.costCodeId} onChange={e => set(r.key, { costCodeId: e.target.value })}>
                <option value="">— Không chọn —</option>{costCodes.data?.filter(c => c.isActive || String(c.id) === r.costCodeId).map(c => <option key={c.id} value={c.id}>{c.costCode} {c.costName}</option>)}
              </Select>
            </Field>
            <Field label="Số tiền" required error={errs[`${r.key}.amount`]} hint={r.ratio != null ? `Tỷ lệ ${ratioPercent(r.ratio)}` : undefined} className="md:col-span-3">
              <Input inputMode="numeric" value={r.amount} invalid={!!errs[`${r.key}.amount`]} onChange={e => set(r.key, { amount: e.target.value })} />
            </Field>
            {prop.basis === 'PERCENT' && (
              <Field label="Tỷ lệ %" required error={errs[`${r.key}.percent`]} className="md:col-span-2">
                <Input inputMode="decimal" value={r.percent ?? ''} invalid={!!errs[`${r.key}.percent`]}
                  onChange={e => { const val = e.target.value; setRows(rs => rs.map(x => (x.key === r.key ? { ...x, percent: val } : x))); setErrs(er => Object.fromEntries(Object.entries(er).filter(([k]) => k !== `${r.key}.percent` && k !== 'projects'))); }} />
              </Field>
            )}
            <Field label="Ghi chú" className={prop.basis === 'PERCENT' ? 'md:col-span-8' : 'md:col-span-10'}>
              <Input value={r.note} maxLength={500} onChange={e => set(r.key, { note: e.target.value })} />
            </Field>
            <div className="flex items-end md:col-span-2">
              <Button variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa dòng phân bổ ${i + 1}`} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))}>Xóa</Button>
            </div>
          </fieldset>
        ))}
        <div className="flex flex-wrap items-center justify-between gap-3">
          <Button variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={rows.length >= 50} onClick={() => setRows(rs => [...rs, newRow()])}>Thêm dự án</Button>
          <p className="text-sm" aria-live="polite">Đã phân bổ <strong>{fmtMoney(total)}</strong> · chi phí chung còn <strong>{fmtMoney(Math.max(v.amount - total, 0))}</strong></p>
        </div>
        {!rows.length && <Alert tone="warning">Không còn dòng nào – lưu sẽ bỏ toàn bộ phân bổ, chi phí đã ghi vào dự án được đảo.</Alert>}
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ print (mẫu 01-TT / 02-TT)
export function CashVoucherPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['cash-voucher', id], queryFn: () => cashVoucherApi.get(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const v = q.data;
  const isIn = v.direction === 'IN';
  const [y, m, d] = v.voucherDate.split('-');
  const who = counterpartyOf(v);
  const signers = ['Giám đốc', 'Kế toán trưởng', isIn ? 'Người nộp tiền' : 'Người nhận tiền', 'Người lập phiếu', 'Thủ quỹ'];
  const account = (code: string, type: string | null, bank: string | null, no?: string) => (type === 'CASH' ? `${code} (quỹ tiền mặt)` : `${code} – ${bank ?? ''}${no ? ` ${no}` : ''}`);
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[12mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden">
          <Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button>
        </div>
        <div className="flex justify-between gap-6">
          <div><p className="font-semibold uppercase">{v.companyName}</p>{v.companyAddress && <p>{v.companyAddress}</p>}{v.companyTaxCode && <p>MST: {v.companyTaxCode}</p>}</div>
          <div className="text-center"><p className="font-semibold">Mẫu số {isIn ? '01' : '02'} – TT</p><p className="text-xs italic">(Ban hành theo Thông tư số 200/2014/TT-BTC)</p></div>
        </div>
        <div className="mt-6 text-center">
          <h1 className="text-xl font-bold uppercase tracking-wide">{isIn ? 'Phiếu thu' : 'Phiếu chi'}</h1>
          <p className="italic">Ngày {d} tháng {m} năm {y}</p>
          <p>Số: <span className="font-semibold">{v.voucherNo}</span>{v.status === 'CANCELLED' && <span className="ml-2 font-semibold text-red-700">(ĐÃ HỦY)</span>}</p>
        </div>
        <dl className="mt-6 space-y-1.5">
          <div className="flex gap-2"><dt className="shrink-0">Họ và tên người {isIn ? 'nộp' : 'nhận'} tiền:</dt><dd className="font-medium">{who ?? '…………………………………………'}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Địa chỉ:</dt><dd>{v.partnerAddress ?? '…………………………………………'}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Lý do {isIn ? 'nộp' : 'chi'}:</dt><dd>{cashVoucherCategory[v.category] ?? v.category} – {v.description}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Số tiền:</dt><dd className="font-semibold">{fmtMoney(v.amount, v.currencyCode)}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">Viết bằng chữ:</dt><dd className="italic">{v.currencyCode === 'VND' ? amountInWords(v.amount) : '………………………………'}</dd></div>
          <div className="flex gap-2"><dt className="shrink-0">{isIn ? 'Nộp vào:' : 'Chi từ:'}</dt><dd>{account(v.bankAccountCode, v.accountType, v.bankName, v.bankAccountNo)}{v.reference ? ` · tham chiếu ${v.reference}` : ''}</dd></div>
          {v.targetAccountCode && <div className="flex gap-2"><dt className="shrink-0">Chuyển đến:</dt><dd>{account(v.targetAccountCode, v.targetAccountType, v.targetBankName)}</dd></div>}
          <div className="flex gap-2"><dt className="shrink-0">Kèm theo:</dt><dd>{v.originalDocs ?? '……… chứng từ gốc'}</dd></div>
        </dl>
        <div className="mt-10 grid grid-cols-5 gap-2 text-center text-[12px]">
          {signers.map(t => (
            <div key={t}><p className="font-semibold">{t}</p><p className="italic">(Ký, họ tên{t === 'Giám đốc' ? ', đóng dấu' : ''})</p>
              <div className="h-20" />{t === 'Người lập phiếu' && <p>{v.createdByName}</p>}{t.startsWith('Người n') && v.personName && <p>{v.personName}</p>}</div>
          ))}
        </div>
        <p className="mt-6 text-[12px]">Đã {isIn ? 'nhận' : 'chi'} đủ số tiền (viết bằng chữ): ………………………………………………………………</p>
      </div>
    </div>
  );
}
