import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, CalendarClock, ClipboardCheck, Plus, Printer, Scale } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { useActiveBanks, useFinAction } from '../../modules/finance/hooks';
import { amountInWords } from '../../modules/finance/receiptVouchers';
import {
  COUNT_FREQUENCIES, cashCountErrors, countedAmount, denominationsFor, differenceLabel, dueStatusOf, frequencyLabel, quantityOf, rateOf,
  settlementOf, toCountInput, vndOf, type CashCountForm,
} from '../../modules/finance/cashCounts';
import { EntityPicker } from '../../components/EntityPicker';
import { bankApi, cashCountApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { CashCountDetail, CashCountListItem, CashCountScheduleDto } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { cashCountStatus } from '../../utils/labels';
import { CashVoucherFormDialog } from './CashVoucherPages';

const emptyForm = (bankAccountId = ''): CashCountForm => ({
  bankAccountId, date: today(), byDenomination: true, quantities: {}, actual: '', members: '', cashier: '', reason: '', conclusion: '', exchangeRate: '',
});

function Difference({ v, currency }: { v: number; currency?: string }) {
  const d = differenceLabel(v);
  return <span className={d.tone === 'success' ? 'text-success' : d.tone === 'warning' ? 'text-amber-700' : 'text-danger'}>
    {v > 0 ? '+' : ''}<Money v={v} currency={currency} /> <span className="text-xs">({d.label})</span></span>;
}
const unit = (currency: string) => (currency === 'VND' ? '₫' : currency);

// ------------------------------------------------------------------ create
export function CashCountFormDialog({ open, onClose, onSaved, accountId }: {
  open: boolean; onClose: () => void; onSaved?: (x: CashCountDetail) => void; accountId?: number;
}) {
  const [f, setF] = useState<CashCountForm>(() => emptyForm());
  const [errs, setErrs] = useState<Record<string, string>>({});
  const a = useFinAction(onClose);
  const banks = useActiveBanks(open);
  const funds = (banks.data ?? []).filter(b => b.accountType === 'CASH');
  useLayoutEffect(() => {
    if (!open) return;
    setF(emptyForm(accountId ? String(accountId) : '')); setErrs({}); a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const fund = funds.find(b => String(b.id) === f.bankAccountId);
  const currency = fund?.currencyCode ?? 'VND';
  const foreign = currency !== 'VND';
  const denoms = denominationsFor(currency);
  const rate = rateOf(f.exchangeRate);
  // Book balance at the end of the count date: the closing balance of the one-day book (same figure the server records).
  const book = useQuery({ queryKey: ['bank', 'book', f.bankAccountId, f.date], enabled: open && !!fund && !!f.date && f.date <= today(),
    queryFn: () => bankApi.book(Number(f.bankAccountId), f.date, f.date), retry: false });
  const bookBalance = book.data?.closingBalance;
  const actual = countedAmount(f, denoms);
  const diff = bookBalance != null && actual != null ? actual - bookBalance : null;
  const set = (p: Partial<CashCountForm>, keys: string[] = []) => {
    setF(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !keys.includes(k))));
  };
  const save = () => {
    const fe = cashCountErrors(f, today(), bookBalance, currency);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    void a.run(() => cashCountApi.create(toCountInput(f, currency)), 'Đã lập biên bản kiểm kê quỹ.').then(x => x && onSaved?.(x));
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Lập biên bản kiểm kê quỹ"
      description="Đếm tiền mặt thực tế trong quỹ, so với số dư sổ quỹ cuối ngày kiểm kê (mẫu 08a-TT; quỹ ngoại tệ theo mẫu 08b-TT, có quy đổi VND theo tỷ giá). Biên bản không làm thay đổi số dư; chênh lệch được xử lý bằng phiếu thu (thừa) hoặc phiếu chi (thiếu) sau khi lập."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Lập biên bản</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Quỹ tiền mặt" required error={errs.bankAccountId}>
          <Select value={f.bankAccountId} invalid={!!errs.bankAccountId} onChange={e => set({ bankAccountId: e.target.value, quantities: {}, exchangeRate: '' }, ['bankAccountId', 'reason', 'exchangeRate'])}>
            <option value="">Chọn quỹ…</option>{funds.map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.accountName}{b.currencyCode !== 'VND' ? ` (${b.currencyCode})` : ''}</option>)}
          </Select>
        </Field>
        <Field label="Ngày kiểm kê" required error={errs.countDate} hint="Số dư sổ lấy đến hết ngày này">
          <Input type="date" max={today()} value={f.date} invalid={!!errs.countDate} onChange={e => set({ date: e.target.value }, ['countDate', 'reason'])} />
        </Field>
      </div>
      {banks.data && !funds.length && <Alert tone="warning" className="mt-3">Công ty chưa có quỹ tiền mặt đang dùng.</Alert>}
      {foreign && (
        <div className="mt-4 grid gap-4 sm:grid-cols-2">
          <Field label={`Tỷ giá quy đổi (VND / 1 ${currency})`} required error={errs.exchangeRate} hint="Tỷ giá tại ngày kiểm kê – dùng để quy ra VND trên biên bản 08b-TT">
            <Input inputMode="decimal" value={f.exchangeRate ?? ''} invalid={!!errs.exchangeRate} onChange={e => set({ exchangeRate: e.target.value }, ['exchangeRate'])} />
          </Field>
        </div>
      )}
      <fieldset className="mt-4">
        <legend className="mb-2 text-sm font-medium">Cách nhập số tiền thực tế</legend>
        <div className="flex flex-wrap gap-4 text-sm">
          <label className="flex items-center gap-2"><input type="radio" name="count-mode" checked={f.byDenomination} onChange={() => set({ byDenomination: true }, ['actualAmount'])} />Đếm theo mệnh giá</label>
          <label className="flex items-center gap-2"><input type="radio" name="count-mode" checked={!f.byDenomination} onChange={() => set({ byDenomination: false })} />Chỉ nhập tổng số tiền</label>
        </div>
      </fieldset>
      {f.byDenomination ? (
        <table className="mt-3 w-full text-sm">
          <caption className="sr-only">Bảng kê mệnh giá tiền mặt kiểm kê</caption>
          <thead><tr className="border-b border-line text-left text-ink-muted"><th scope="col" className="py-2">Mệnh giá</th><th scope="col" className="py-2">Số tờ / miếng</th><th scope="col" className="py-2 text-right">Thành tiền</th></tr></thead>
          <tbody>{denoms.map(d => {
            const q = quantityOf(f.quantities[d]);
            return (
              <tr key={d} className="border-b border-line/60">
                <th scope="row" className="py-1.5 font-normal">{d.toLocaleString('vi-VN')} {unit(currency)}</th>
                <td className="py-1.5"><div className="w-28 sm:w-36"><Input inputMode="numeric" aria-label={`Số tờ mệnh giá ${d.toLocaleString('vi-VN')}`} value={f.quantities[d] ?? ''}
                  invalid={!!errs[`q${d}`]} onChange={e => set({ quantities: { ...f.quantities, [d]: e.target.value } }, [`q${d}`, 'reason'])} /></div>
                  {errs[`q${d}`] && <p className="mt-1 text-xs text-danger">{errs[`q${d}`]}</p>}</td>
                <td className="py-1.5 text-right">{q ? fmtMoney(q * d, currency) : '—'}</td>
              </tr>);
          })}</tbody>
          <tfoot><tr><th scope="row" colSpan={2} className="py-2 text-left">Tổng thực tế</th><td className="py-2 text-right font-semibold">{fmtMoney(actual ?? 0, currency)}</td></tr></tfoot>
        </table>
      ) : (
        <Field label="Số tiền thực tế đếm được" required error={errs.actualAmount} className="mt-3 sm:w-1/2">
          <Input inputMode="numeric" value={f.actual} invalid={!!errs.actualAmount} onChange={e => set({ actual: e.target.value }, ['actualAmount', 'reason'])} />
        </Field>
      )}
      <div className="mt-4 grid gap-3 rounded-lg bg-canvas p-3 text-sm sm:grid-cols-3" aria-live="polite">
        <div><p className="text-ink-muted">Số dư theo sổ quỹ</p><p className="font-semibold">{book.isFetching ? '…' : bookBalance != null ? fmtMoney(bookBalance, currency) : '—'}</p>
          {foreign && rate != null && bookBalance != null && <p className="text-xs text-ink-muted">≈ {fmtMoney(vndOf(bookBalance, rate))}</p>}</div>
        <div><p className="text-ink-muted">Thực tế</p><p className="font-semibold">{actual != null ? fmtMoney(actual, currency) : '—'}</p>
          {foreign && rate != null && actual != null && <p className="text-xs text-ink-muted">≈ {fmtMoney(vndOf(actual, rate))}</p>}</div>
        <div><p className="text-ink-muted">Chênh lệch (thực tế − sổ)</p><p className="font-semibold">{diff != null ? <Difference v={diff} currency={currency} /> : '—'}</p>
          {foreign && rate != null && actual != null && bookBalance != null && <p className="text-xs text-ink-muted">≈ {fmtMoney(vndOf(actual, rate) - vndOf(bookBalance, rate))}</p>}</div>
      </div>
      {book.error && <Alert tone="warning" className="mt-3">Chưa lấy được số dư sổ quỹ ngày này – máy chủ sẽ tính khi lập biên bản.</Alert>}
      <div className="mt-4 grid gap-4 sm:grid-cols-2">
        <Field label="Thành phần kiểm kê" hint="Mỗi người một dòng: Ông/Bà … – đại diện kế toán / thủ quỹ / …" className="sm:col-span-2">
          <Textarea rows={3} maxLength={1000} value={f.members} onChange={e => set({ members: e.target.value })} />
        </Field>
        <Field label="Thủ quỹ">
          <Input value={f.cashier} maxLength={255} onChange={e => set({ cashier: e.target.value })} />
        </Field>
        <Field label="Lý do thừa / thiếu" required={diff != null && diff !== 0} error={errs.reason}>
          <Input value={f.reason} maxLength={1000} invalid={!!errs.reason} onChange={e => set({ reason: e.target.value }, ['reason'])} />
        </Field>
        <Field label="Kết luận sau kiểm kê" className="sm:col-span-2">
          <Textarea rows={2} maxLength={1000} value={f.conclusion} onChange={e => set({ conclusion: e.target.value })} />
        </Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function CashCountListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['cash-counts', params], queryFn: () => cashCountApi.list(params), placeholderData: keepPreviousData });
  const banks = useActiveBanks();
  const funds = (banks.data ?? []).filter(b => b.accountType === 'CASH');
  const [creating, setCreating] = useState(false);
  const accountId = params.bankAccountId ? Number(params.bankAccountId) : undefined;
  const fund = funds.find(b => b.id === accountId);
  const columns: Column<CashCountListItem>[] = [
    { key: 'no', header: 'Số biên bản', sortKey: 'countNo', cell: r => <div><p className="font-medium text-primary">{r.countNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.countDate)}</p></div> },
    { key: 'fund', header: 'Quỹ', cell: r => <div><p>{r.accountCode}</p><p className="text-xs text-ink-muted">{r.accountName}</p></div>, hideBelow: 'md' },
    { key: 'book', header: 'Theo sổ', align: 'right', hideBelow: 'lg', cell: r => <Money v={r.bookBalance} currency={r.currencyCode} /> },
    { key: 'actual', header: 'Thực tế', align: 'right', hideBelow: 'lg', cell: r => <Money v={r.actualAmount} currency={r.currencyCode} /> },
    { key: 'diff', header: 'Chênh lệch', sortKey: 'difference', align: 'right', cell: r => <Difference v={r.difference} currency={r.currencyCode} /> },
    { key: 'set', header: 'Xử lý', hideBelow: 'md', cell: r => (r.difference === 0 ? <span className="text-ink-muted">Không cần</span>
      : r.settlementVoucherId ? <span>{r.settlementVoucherNo}</span> : r.status === 'RECORDED' ? <Badge tone="warning">Chưa xử lý</Badge> : '—') },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={cashCountStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title={fund ? `Kiểm kê quỹ ${fund.accountCode}` : 'Kiểm kê quỹ tiền mặt'}
        subtitle="Biên bản kiểm kê quỹ (mẫu 08a-TT, quỹ ngoại tệ 08b-TT): đếm tiền thực tế, so với sổ quỹ, xử lý chênh lệch bằng phiếu thu / chi khác."
        actions={<Can perm={P.pay.bankManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Lập biên bản kiểm kê</Button></Can>} />
      <CountSchedulesCard onCount={id => { update({ bankAccountId: String(id) }); setCreating(true); }} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số biên bản, lý do, mã quỹ…" label="Tìm biên bản kiểm kê" />
          <Select aria-label="Lọc theo quỹ" value={(params.bankAccountId as string) ?? ''} onChange={e => update({ bankAccountId: e.target.value })} className="lg:w-44">
            <option value="">Mọi quỹ</option>{funds.map(b => <option key={b.id} value={b.id}>{b.accountCode}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(cashCountStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} biên bản</p>}
        </div>
        <DataTable caption="Danh sách biên bản kiểm kê quỹ" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/cash-counts/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<ClipboardCheck className="h-6 w-6" />} title="Chưa có biên bản kiểm kê quỹ" />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.countNo}</p><LabelBadge map={cashCountStatus} status={r.status} /></div>
              <p className="text-xs text-ink-muted">{fmtDate(r.countDate)} · {r.accountCode}</p>
              <p className="text-sm"><Difference v={r.difference} currency={r.currencyCode} /></p>
            </div>
          )} />
      </Card>
      <CashCountFormDialog open={creating} accountId={accountId} onClose={() => setCreating(false)} onSaved={x => nav(`/cash-counts/${x.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
export function CashCountDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['cash-count', id], queryFn: () => cashCountApi.get(id) });
  const [dlg, setDlg] = useState<null | 'cancel' | 'settle'>(null);
  const act = useFinAction();
  useCrumb(`/cash-counts/${id}`, q.data?.countNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const recorded = c.status === 'RECORDED';
  const needsSettlement = recorded && c.difference !== 0 && !c.settlementVoucherId;
  const s = settlementOf(c);
  return (
    <>
      <PageHeader title={`Biên bản kiểm kê quỹ ${c.countNo}`} meta={<LabelBadge map={cashCountStatus} status={c.status} dot />}
        subtitle={<>Quỹ <Link to={`/bank-accounts/${c.bankAccountId}`} className="font-medium text-primary hover:underline">{c.accountCode}</Link> · ngày {fmtDate(c.countDate)}</>}
        actions={<>
          <Button variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/cash-counts/${c.id}`, '_blank', 'noopener')}>In biên bản</Button>
          {c.canManage && needsSettlement && <Button icon={<Scale className="h-4 w-4" />} onClick={() => setDlg('settle')}>
            {c.difference > 0 ? 'Lập phiếu thu xử lý thừa' : 'Lập phiếu chi xử lý thiếu'}</Button>}
          {c.canManage && recorded && !c.settlementVoucherId && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy biên bản</Button>}
        </>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {c.status === 'CANCELLED' && <Alert tone="info" className="mb-4">Biên bản đã hủy{c.cancelReason ? `: ${c.cancelReason}` : '.'}
        {c.cancelledByName && ` (${c.cancelledByName} · ${fmtDateTime(c.cancelledAt)})`}</Alert>}
      {needsSettlement && <Alert tone="warning" className="mb-4">Quỹ {c.difference > 0 ? 'thừa' : 'thiếu'} {fmtMoney(Math.abs(c.difference), c.currencyCode)} so với sổ – chưa xử lý.
        Lập {c.difference > 0 ? 'phiếu thu khác' : 'phiếu chi khác'} để sổ quỹ khớp với tiền thực tế.</Alert>}
      {c.settlementVoucherId && <Alert tone="success" className="mb-4">Chênh lệch đã xử lý bằng phiếu{' '}
        <Link to={`/cash-vouchers/${c.settlementVoucherId}`} className="font-medium text-primary hover:underline">{c.settlementVoucherNo}</Link>.</Alert>}
      <Card><CardBody><dl className="grid gap-4 sm:grid-cols-3">
        <Info label="Số dư theo sổ quỹ"><Money v={c.bookBalance} currency={c.currencyCode} />{c.bookBalanceVnd != null && <span className="block text-xs text-ink-muted">≈ {fmtMoney(c.bookBalanceVnd)}</span>}</Info>
        <Info label="Số kiểm kê thực tế"><Money v={c.actualAmount} currency={c.currencyCode} strong />{c.actualAmountVnd != null && <span className="block text-xs text-ink-muted">≈ {fmtMoney(c.actualAmountVnd)}</span>}</Info>
        <Info label="Chênh lệch (thực tế − sổ)"><Difference v={c.difference} currency={c.currencyCode} />{c.differenceVnd != null && <span className="block text-xs text-ink-muted">≈ {fmtMoney(c.differenceVnd)}</span>}</Info>
        {c.exchangeRate != null && <Info label="Tỷ giá quy đổi">{c.exchangeRate.toLocaleString('vi-VN', { maximumFractionDigits: 6 })} VND / {c.currencyCode}</Info>}
        <Info label="Mẫu biên bản">{c.formCode}</Info>
        <Info label="Thủ quỹ">{c.cashierName ?? '—'}</Info>
        <Info label="Lý do thừa / thiếu">{c.reason ?? '—'}</Info>
        <Info label="Kết luận">{c.conclusion ?? '—'}</Info>
        <Info label="Thành phần kiểm kê"><span className="whitespace-pre-line">{c.members ?? '—'}</span></Info>
        <Info label="Người lập">{c.createdByName} · {fmtDateTime(c.createdAt)}</Info>
      </dl></CardBody></Card>
      {c.lines.length > 0 && (
        <Card className="mt-4"><CardHeader title="Bảng kê mệnh giá" />
          <table className="w-full text-sm">
            <caption className="sr-only">Bảng kê mệnh giá</caption>
            <thead><tr className="border-b border-line text-left text-ink-muted"><th scope="col" className="px-4 py-2 sm:px-6">Mệnh giá</th><th scope="col" className="px-4 py-2 text-right">Số tờ / miếng</th><th scope="col" className="px-4 py-2 text-right sm:px-6">Thành tiền</th></tr></thead>
            <tbody>{c.lines.map(l => <tr key={l.denomination} className="border-b border-line/60"><th scope="row" className="px-4 py-2 font-normal sm:px-6">{fmtMoney(l.denomination, c.currencyCode)}</th>
              <td className="px-4 py-2 text-right">{l.quantity.toLocaleString('vi-VN')}</td><td className="px-4 py-2 text-right sm:px-6"><Money v={l.amount} currency={c.currencyCode} /></td></tr>)}</tbody>
          </table>
        </Card>
      )}
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy biên bản kiểm kê" tone="danger" confirmLabel="Hủy biên bản" requireReason onClose={() => setDlg(null)}
        message="Biên bản được đánh dấu đã hủy (không xóa), số biên bản không dùng lại. Biên bản không làm thay đổi số dư quỹ."
        onConfirm={r => cashCountApi.cancel(c.id, r).then(() => act.run(async () => null, 'Đã hủy biên bản.'))} />
      <CashVoucherFormDialog open={dlg === 'settle'} onClose={() => setDlg(null)} onSaved={x => nav(`/cash-vouchers/${x.id}`)}
        prefill={{ ...s, cashCountNo: c.countNo, reference: null, counterpartyName: c.cashierName }} />
    </>
  );
}

// ------------------------------------------------------------------ periodic count schedules (V050)
const SCHEDULES_SHOWN = 5;
function CountSchedulesCard({ onCount }: { onCount: (bankAccountId: number) => void }) {
  const q = useQuery({ queryKey: ['cash-count-schedules'], queryFn: cashCountApi.schedules });
  const [editing, setEditing] = useState<CashCountScheduleDto | null>(null);
  const [all, setAll] = useState(false);
  if (q.isLoading || !q.data?.length) return q.error ? <Alert tone="warning" className="mb-4">Chưa tải được lịch kiểm kê quỹ.</Alert> : null;
  const pending = q.data.filter(s => s.dueStatus === 'DUE' || s.dueStatus === 'OVERDUE').length;
  // what needs action first: overdue, due, scheduled, then funds without a schedule
  const rank = (s: CashCountScheduleDto) => ({ OVERDUE: 0, DUE: 1, UPCOMING: 2, DONE: 2 } as Record<string, number>)[s.dueStatus] ?? (s.scheduleId ? 3 : 4);
  const sorted = [...q.data].sort((a, b) => rank(a) - rank(b) || a.accountCode.localeCompare(b.accountCode));
  return (
    <Card className="mb-4">
      <CardHeader title="Lịch kiểm kê định kỳ"
        subtitle={pending ? `${pending} quỹ đến hạn / quá hạn kiểm kê.` : 'Đặt chu kỳ kiểm kê cho từng quỹ – người phụ trách được nhắc khi đến hạn (2 ngày trước cuối kỳ) và khi quá hạn (5 ngày sau cuối kỳ).'} />
      <ul className="divide-y divide-line" aria-label="Lịch kiểm kê theo quỹ">{(all ? sorted : sorted.slice(0, SCHEDULES_SHOWN)).map(s => {
        const st = dueStatusOf(s);
        return (
          <li key={s.bankAccountId} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6" data-testid={`schedule-${s.accountCode}`}>
            <div>
              <p className="font-medium">{s.accountCode} – {s.accountName}{s.currencyCode !== 'VND' ? ` (${s.currencyCode})` : ''}</p>
              <p className="text-xs text-ink-muted">{s.frequency ? `${frequencyLabel(s.frequency)}${s.isActive ? '' : ' (đã tắt)'} · phụ trách: ${s.responsibleName ?? 'người đặt lịch'}` : 'Chưa đặt lịch'}
                {s.lastCountDate ? ` · lần kiểm kê gần nhất ${fmtDate(s.lastCountDate)}` : ''}</p>
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <Badge tone={st.tone}>{st.label}</Badge>
              <Can perm={P.pay.bankManage}>
                {(s.dueStatus === 'DUE' || s.dueStatus === 'OVERDUE') && <Button size="sm" onClick={() => onCount(s.bankAccountId)}>Kiểm kê ngay</Button>}
                <Button size="sm" variant="secondary" icon={<CalendarClock className="h-4 w-4" />} onClick={() => setEditing(s)} aria-label={`Đặt lịch kiểm kê quỹ ${s.accountCode}`}>
                  {s.scheduleId ? 'Sửa lịch' : 'Đặt lịch'}</Button>
              </Can>
            </div>
          </li>);
      })}</ul>
      {sorted.length > SCHEDULES_SHOWN && (
        <div className="border-t border-line px-4 py-2 sm:px-6">
          <Button variant="ghost" size="sm" aria-expanded={all} onClick={() => setAll(x => !x)}>{all ? 'Thu gọn' : `Xem tất cả ${sorted.length} quỹ`}</Button>
        </div>
      )}
      <ScheduleDialog s={editing} onClose={() => setEditing(null)} />
    </Card>
  );
}

function ScheduleDialog({ s, onClose }: { s: CashCountScheduleDto | null; onClose: () => void }) {
  const [f, setF] = useState({ frequency: 'MONTHLY', responsibleId: null as number | null, responsibleLabel: null as string | null, isActive: true, effectiveFrom: today() });
  const a = useFinAction(onClose);
  useLayoutEffect(() => {
    if (!s) return;
    setF({ frequency: s.frequency ?? 'MONTHLY', responsibleId: s.responsibleUserId, responsibleLabel: s.responsibleName, isActive: s.scheduleId ? s.isActive : true,
      effectiveFrom: s.effectiveFrom ?? today() });
    a.setErr(undefined);
  }, [s]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!s) return null;
  const save = () => void a.run(() => cashCountApi.saveSchedule(s.bankAccountId, {
    frequency: f.frequency, responsibleUserId: f.responsibleId, isActive: f.isActive, effectiveFrom: f.effectiveFrom || null, rowVersion: s.rowVersion,
  }), 'Đã lưu lịch kiểm kê.');
  return (
    <Modal open onClose={onClose} title={`Lịch kiểm kê quỹ ${s.accountCode}`}
      description="Quỹ được kiểm kê vào cuối mỗi kỳ. Người phụ trách nhận thông báo 2 ngày trước cuối kỳ và một lần nữa nếu 5 ngày sau cuối kỳ vẫn chưa có biên bản. Biên bản lập từ 4 ngày trước cuối kỳ được tính cho kỳ đó."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Lưu lịch</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Chu kỳ" required>
          <Select value={f.frequency} onChange={e => setF(x => ({ ...x, frequency: e.target.value }))}>
            {COUNT_FREQUENCIES.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
          </Select>
        </Field>
        <Field label="Áp dụng từ ngày" hint="Không nhắc các kỳ kết thúc trước ngày này">
          <Input type="date" value={f.effectiveFrom} onChange={e => setF(x => ({ ...x, effectiveFrom: e.target.value }))} />
        </Field>
        <Field label="Người phụ trách" hint="Để trống: nhắc người đặt lịch" className="sm:col-span-2">
          <EntityPicker value={f.responsibleId} valueLabel={f.responsibleLabel} queryKey="cash-count-staff" placeholder="Tìm nhân viên…" emptyText="Không tìm thấy nhân viên"
            search={async q => (await cashCountApi.scheduleStaff(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }))}
            onChange={(id, label) => setF(x => ({ ...x, responsibleId: id, responsibleLabel: label }))} />
        </Field>
        <label className="flex items-center gap-2 text-sm sm:col-span-2">
          <input type="checkbox" checked={f.isActive} onChange={e => setF(x => ({ ...x, isActive: e.target.checked }))} />Đang áp dụng (bỏ chọn để tạm dừng nhắc)
        </label>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ print (mẫu 08a-TT / 08b-TT)
export function CashCountPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['cash-count', id], queryFn: () => cashCountApi.get(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const c = q.data;
  const [y, m, d] = c.countDate.split('-');
  const gap = c.bookBalance - c.actualAmount; // III = I − II on the form
  const fx = c.currencyCode !== 'VND';
  const vnd = (x: number) => (c.exchangeRate != null ? fmtMoney(vndOf(x, c.exchangeRate)) : '');
  const members = (c.members ?? '').split('\n').map(x => x.trim()).filter(Boolean);
  const td = 'border border-black px-2 py-1';
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[12mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        <div className="flex justify-between gap-6">
          <div><p className="font-semibold uppercase">{c.companyName}</p>{c.companyAddress && <p>{c.companyAddress}</p>}{c.companyTaxCode && <p>MST: {c.companyTaxCode}</p>}</div>
          <div className="text-center"><p className="font-semibold">Mẫu số {fx ? '08b' : '08a'} – TT</p><p className="text-xs italic">(Ban hành theo Thông tư số 200/2014/TT-BTC)</p></div>
        </div>
        <div className="mt-6 text-center">
          <h1 className="text-xl font-bold uppercase tracking-wide">Biên bản kiểm kê quỹ</h1>
          <p className="italic">{fx ? '(Dùng cho ngoại tệ)' : '(Dùng cho VND)'}</p>
          <p>Số: <span className="font-semibold">{c.countNo}</span>{c.status === 'CANCELLED' && <span className="ml-2 font-semibold text-red-700">(ĐÃ HỦY)</span>}</p>
        </div>
        <p className="mt-4">Hôm nay, vào …… giờ …… ngày {d} tháng {m} năm {y}, kiểm kê quỹ tiền mặt {c.accountCode} – {c.accountName}{fx ? ` (${c.currencyCode}, tỷ giá ${c.exchangeRate?.toLocaleString('vi-VN', { maximumFractionDigits: 6 }) ?? '……'} VND/${c.currencyCode})` : ''}.</p>
        <p className="mt-2">Chúng tôi gồm:</p>
        {members.length ? <ul className="ml-6 list-disc">{members.map(x => <li key={x}>{x}</li>)}</ul>
          : <p className="ml-6">– Ông/Bà: …………………………… đại diện kế toán<br />– Ông/Bà: …………………………… đại diện thủ quỹ<br />– Ông/Bà: …………………………… đại diện ……………</p>}
        <p className="mt-2">Cùng tiến hành kiểm kê quỹ tiền mặt, kết quả như sau:</p>
        <table className="mt-2 w-full border-collapse">
          <thead><tr><th className={td}>STT</th><th className={td}>Diễn giải</th><th className={td}>Số lượng (tờ)</th><th className={td}>Số tiền{fx ? ` (${c.currencyCode})` : ''}</th>
            {fx && <th className={td}>Quy ra VND</th>}</tr></thead>
          <tbody>
            <tr><td className={`${td} text-center`}>I</td><td className={td}>Số dư theo sổ quỹ</td><td className={td} /><td className={`${td} text-right`}>{fmtMoney(c.bookBalance, c.currencyCode)}</td>
              {fx && <td className={`${td} text-right`}>{vnd(c.bookBalance)}</td>}</tr>
            <tr><td className={`${td} text-center`}>II</td><td className={td}>Số kiểm kê thực tế</td><td className={td} /><td className={`${td} text-right`}>{fmtMoney(c.actualAmount, c.currencyCode)}</td>
              {fx && <td className={`${td} text-right`}>{vnd(c.actualAmount)}</td>}</tr>
            {c.lines.map((l, i) => (
              <tr key={l.denomination}><td className={`${td} text-center`}>{i + 1}</td><td className={td}>– Loại {l.denomination.toLocaleString('vi-VN')} {unit(c.currencyCode)}</td>
                <td className={`${td} text-right`}>{l.quantity.toLocaleString('vi-VN')}</td><td className={`${td} text-right`}>{fmtMoney(l.amount, c.currencyCode)}</td>
                {fx && <td className={`${td} text-right`}>{vnd(l.amount)}</td>}</tr>))}
            <tr><td className={`${td} text-center`}>III</td><td className={td}>Chênh lệch (III = I – II)</td><td className={td} /><td className={`${td} text-right font-semibold`}>{fmtMoney(gap, c.currencyCode)}</td>
              {fx && <td className={`${td} text-right font-semibold`}>{c.bookBalanceVnd != null && c.actualAmountVnd != null ? fmtMoney(c.bookBalanceVnd - c.actualAmountVnd) : ''}</td>}</tr>
          </tbody>
        </table>
        {fx ? c.actualAmountVnd != null && <p className="mt-2 italic">Số tiền thực tế quy ra VND bằng chữ: {amountInWords(c.actualAmountVnd)}</p>
          : <p className="mt-2 italic">Số tiền thực tế bằng chữ: {amountInWords(c.actualAmount)}</p>}
        <p className="mt-3">– Lý do: + Thừa: {gap < 0 ? c.reason ?? '' : '……………………'}</p>
        <p className="ml-14">+ Thiếu: {gap > 0 ? c.reason ?? '' : '……………………'}</p>
        <p>– Kết luận sau khi kiểm kê quỹ: {c.conclusion ?? '…………………………………………………………'}</p>
        <div className="mt-10 grid grid-cols-3 gap-2 text-center text-[12px]">
          {['Kế toán trưởng', 'Thủ quỹ', 'Người chịu trách nhiệm kiểm kê quỹ'].map(t => (
            <div key={t}><p className="font-semibold">{t}</p><p className="italic">(Ký, họ tên)</p><div className="h-20" />{t === 'Thủ quỹ' && c.cashierName && <p>{c.cashierName}</p>}</div>
          ))}
        </div>
      </div>
    </div>
  );
}
