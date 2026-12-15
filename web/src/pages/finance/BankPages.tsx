import { useLayoutEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, Edit3, FileSpreadsheet, Landmark, Lock, Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import { bankApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BankAccountDto, BankTxnDto } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, parseNumber } from '../../utils/format';
import { bankStatus, txnDirection, txnSource } from '../../utils/labels';

function BankFormDialog({ open, onClose, initial, onSaved }: { open: boolean; onClose: () => void; initial?: BankAccountDto; onSaved?: (b: BankAccountDto) => void }) {
  const empty = { type: 'BANK', code: '', bank: '', branch: '', no: '', name: '', currency: 'VND', opening: '0', openingDate: today(), minimum: '0' };
  const [f, setF] = useState(empty);
  const a = useFinAction(onClose);
  const locked = !!initial && initial.transactions > 0;
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    setF(initial ? { type: initial.accountType, code: initial.accountCode, bank: initial.bankName, branch: initial.bankBranch ?? '', no: initial.accountNo, name: initial.accountName, currency: initial.currencyCode,
      opening: String(initial.openingBalance), openingDate: initial.openingDate, minimum: String(initial.minimumBalance) } : empty);
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = () => {
    const cash = f.type === 'CASH';
    if (!f.code.trim() || !f.name.trim() || (!cash && (!f.bank.trim() || !f.no.trim())))
      return a.setErr(cash ? 'Nhập mã và tên quỹ.' : 'Nhập mã, ngân hàng, số và tên tài khoản.');
    const opening = parseNumber(f.opening), minimum = parseNumber(f.minimum);
    if (opening == null || minimum == null || minimum < 0) return a.setErr('Số dư đầu kỳ và số dư tối thiểu phải là số (tối thiểu không âm).');
    const body = { accountType: f.type, accountCode: f.code.trim(), bankName: f.bank.trim(), bankBranch: f.branch.trim() || null, accountNo: f.no.trim(), accountName: f.name.trim(),
      currencyCode: f.currency, openingBalance: opening, openingDate: f.openingDate, minimumBalance: minimum, rowVersion: initial?.rowVersion ?? null };
    void a.run(() => initial ? bankApi.update(initial.id, body) : bankApi.create(body), initial ? 'Đã cập nhật tài khoản.' : 'Đã thêm tài khoản.').then(x => x && onSaved?.(x));
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={initial ? `Sửa ${initial.accountCode}` : 'Thêm tài khoản / quỹ tiền mặt'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {locked && <Alert tone="info" className="mb-3">Tài khoản đã phát sinh giao dịch: không đổi loại, tiền tệ, ngày và số dư đầu kỳ.</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại" required className="sm:col-span-2">
          <Select value={f.type} disabled={locked} onChange={e => setF({ ...f, type: e.target.value })}>
            <option value="BANK">Tài khoản ngân hàng</option><option value="CASH">Quỹ tiền mặt</option>
          </Select>
        </Field>
        <Field label="Mã tài khoản" required><Input value={f.code} maxLength={50} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tiền tệ" required><Select value={f.currency} disabled={locked} onChange={e => setF({ ...f, currency: e.target.value })}><option value="VND">VND</option><option value="USD">USD</option></Select></Field>
        {f.type !== 'CASH' && <>
          <Field label="Ngân hàng" required><Input value={f.bank} maxLength={255} onChange={e => setF({ ...f, bank: e.target.value })} /></Field>
          <Field label="Chi nhánh"><Input value={f.branch} maxLength={255} onChange={e => setF({ ...f, branch: e.target.value })} /></Field>
          <Field label="Số tài khoản" required><Input value={f.no} maxLength={50} onChange={e => setF({ ...f, no: e.target.value })} /></Field>
        </>}
        <Field label={f.type === 'CASH' ? 'Tên quỹ' : 'Tên chủ tài khoản'} required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Số dư đầu kỳ" required><Input inputMode="decimal" disabled={locked} value={f.opening} onChange={e => setF({ ...f, opening: e.target.value })} /></Field>
        <Field label="Ngày số dư đầu kỳ" required><Input type="date" disabled={locked} value={f.openingDate} onChange={e => setF({ ...f, openingDate: e.target.value })} /></Field>
        <Field label="Số dư tối thiểu phải giữ" hint="Không được dùng để lập kế hoạch chi"><Input inputMode="decimal" value={f.minimum} onChange={e => setF({ ...f, minimum: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function BankAccountListPage() {
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['banks', 'all'], queryFn: () => bankApi.list(false) });
  const [open, setOpen] = useState(false);
  const active = (q.data ?? []).filter(b => b.status === 'ACTIVE' && b.currencyCode === 'VND');
  return (
    <>
      <PageHeader title="Ngân hàng & quỹ tiền mặt" subtitle="Số dư = đầu kỳ + giao dịch đã ghi nhận. Khả dụng = số dư − số dư tối thiểu − lệnh chi đang xử lý."
        actions={<>
          <Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => nav('/bank-statements')}>Đối chiếu sao kê</Button>
          <Can perm={P.pay.bankManage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm tài khoản / quỹ</Button></Can>
        </>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <>
          <div className="mb-4 grid gap-3 sm:grid-cols-3">
            <StatCard label="Tổng số dư (VND)" value={fmtMoney(active.reduce((s, b) => s + b.balance, 0))} icon={<Landmark className="h-5 w-5" />} />
            <StatCard label="Lệnh chi đang xử lý" value={fmtMoney(active.reduce((s, b) => s + b.pendingOut, 0))} icon={<Lock className="h-5 w-5" />} tone="warning" />
            <StatCard label="Khả dụng để chi" value={fmtMoney(active.reduce((s, b) => s + Math.max(0, b.available), 0))} icon={<Landmark className="h-5 w-5" />} tone="success" />
          </div>
          {(q.data ?? []).length === 0 ? <Card><EmptyState icon={<Landmark className="h-6 w-6" />} title="Chưa có tài khoản ngân hàng" description="Thêm tài khoản để lập kế hoạch chi và ghi nhận thu tiền." /></Card> : (
            <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">{q.data!.map(b => (
              <button key={b.id} type="button" onClick={() => nav(`/bank-accounts/${b.id}`)} className="text-left">
                <Card className="h-full p-4 transition-shadow hover:shadow-pop">
                  <div className="flex items-start justify-between gap-2"><div><p className="font-semibold text-ink">{b.accountCode}</p><p className="text-sm text-ink-muted">{b.accountType === 'CASH' ? `Quỹ tiền mặt · ${b.accountName}` : `${b.bankName} · ${b.accountNo}`}</p></div>
                    <LabelBadge map={bankStatus} status={b.status} /></div>
                  <p className="mt-3 text-2xl font-semibold tabular-nums">{fmtMoney(b.balance, b.currencyCode)}</p>
                  <p className="text-sm text-ink-muted">Khả dụng <span className={b.available < 0 ? 'font-medium text-danger' : 'font-medium text-ink'}>{fmtMoney(b.available, b.currencyCode)}</span></p>
                </Card>
              </button>))}</div>)}
        </>)}
      <BankFormDialog open={open} onClose={() => setOpen(false)} onSaved={b => nav(`/bank-accounts/${b.id}`)} />
    </>
  );
}

function TxnDialog({ bank, open, onClose }: { bank: BankAccountDto; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [f, setF] = useState({ date: today(), dir: 'IN', amount: '', desc: '', party: '', ref: '' });
  useLayoutEffect(() => { if (open) { setF({ date: today(), dir: 'IN', amount: '', desc: '', party: '', ref: '' }); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const submit = () => {
    const v = parseNumber(f.amount);
    if (v == null || v <= 0) return a.setErr('Số tiền phải > 0.');
    if (!f.desc.trim()) return a.setErr('Nhập diễn giải.');
    void a.run(() => bankApi.addTransaction(bank.id, { txnDate: f.date || null, direction: f.dir, amount: v, description: f.desc.trim(), counterpartyName: f.party.trim() || null, reference: f.ref.trim() || null }), 'Đã ghi giao dịch.');
  };
  return (
    <Modal open={open} onClose={onClose} title={`Ghi giao dịch – ${bank.accountCode}`} size="md"
      description="Dùng cho phí, lãi, chuyển nội bộ… theo sao kê. Thanh toán công nợ phải đi qua lệnh chi; thu công nợ ghi ở màn hình công nợ phải thu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Ghi</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại"><Select value={f.dir} onChange={e => setF({ ...f, dir: e.target.value })}><option value="IN">Thu (báo có)</option><option value="OUT">Chi (báo nợ)</option></Select></Field>
        <Field label="Ngày"><Input type="date" max={today()} value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Số tiền" required><Input inputMode="decimal" value={f.amount} onChange={e => setF({ ...f, amount: e.target.value })} /></Field>
        <Field label="Số tham chiếu"><Input value={f.ref} maxLength={100} onChange={e => setF({ ...f, ref: e.target.value })} /></Field>
        <Field label="Đối tác" className="sm:col-span-2"><Input value={f.party} maxLength={255} onChange={e => setF({ ...f, party: e.target.value })} /></Field>
        <Field label="Diễn giải" required className="sm:col-span-2"><Textarea value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function BankAccountDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['bank', id], queryFn: () => bankApi.get(id) });
  const { params, update } = useListState();
  const txns = useQuery({ queryKey: ['bank-txns', id, params], queryFn: () => bankApi.transactions(id, params), placeholderData: keepPreviousData });
  const canManage = useCan(P.pay.bankManage);
  const [dlg, setDlg] = useState<null | 'edit' | 'txn' | 'close' | 'reopen'>(null);
  const [voiding, setVoiding] = useState<BankTxnDto | null>(null);
  const act = useFinAction();
  useCrumb(`/bank-accounts/${id}`, q.data?.accountCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const b = q.data;
  const columns: Column<BankTxnDto>[] = [
    { key: 'date', header: 'Ngày', cell: r => fmtDate(r.txnDate) },
    { key: 'desc', header: 'Diễn giải', cell: r => <div><p className={r.status === 'VOID' ? 'line-through text-ink-muted' : ''}>{r.description ?? '—'}</p>
      <p className="text-xs text-ink-muted">{[r.counterpartyName, r.reference && `TC ${r.reference}`, r.voucherNo && `PC ${r.voucherNo}`, r.receivableNo && `Thu ${r.receivableNo}`, r.receiptVoucherNo && `Phiếu thu ${r.receiptVoucherNo}`, r.refundVoucherNo && `Hoàn trả phiếu thu ${r.refundVoucherNo}`].filter(Boolean).join(' · ')}</p></div> },
    { key: 'src', header: 'Nguồn', cell: r => txnSource[r.source] ?? r.source, hideBelow: 'lg' },
    { key: 'amt', header: 'Số tiền', align: 'right', cell: r => <span className={r.direction === 'IN' ? 'text-success' : 'text-danger'}><LabelBadge map={txnDirection} status={r.direction} /> <Money v={r.amount} /></span> },
    { key: 'act', header: '', cell: r => canManage && r.status === 'POSTED' && !r.paymentVoucherId && !r.receivableId && !r.receiptVoucherId && !r.refundVoucherId
      ? <Button size="sm" variant="ghost" onClick={e => { e.stopPropagation(); setVoiding(r); }}>Hủy</Button> : r.status === 'VOID' ? <Badge tone="neutral">Đã hủy</Badge> : null },
  ];
  return (
    <>
      <PageHeader title={b.accountType === 'CASH' ? `${b.accountCode} · Quỹ tiền mặt` : `${b.accountCode} · ${b.bankName}`} meta={<LabelBadge map={bankStatus} status={b.status} dot />}
        subtitle={b.accountType === 'CASH' ? b.accountName : `${b.accountNo} – ${b.accountName}${b.bankBranch ? ` · ${b.bankBranch}` : ''}`}
        actions={<>
          {b.accountType !== 'CASH' && <Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => nav(`/bank-statements?bankAccountId=${b.id}`)}>Sao kê</Button>}
          {canManage && <>
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
          {b.status === 'ACTIVE' ? <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('close')}>Đóng tài khoản</Button>
            : <Button variant="secondary" onClick={() => setDlg('reopen')}>Mở lại</Button>}
          {b.status === 'ACTIVE' && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('txn')}>Ghi giao dịch</Button>}
          </>}
        </>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <Card className="mb-4"><CardBody><dl className="grid gap-4 sm:grid-cols-3 lg:grid-cols-6">
        <Info label="Đầu kỳ"><Money v={b.openingBalance} currency={b.currencyCode} /> <span className="text-xs text-ink-muted">({fmtDate(b.openingDate)})</span></Info>
        <Info label="Số dư sổ sách"><Money v={b.balance} currency={b.currencyCode} strong /></Info>
        <Info label="Tối thiểu phải giữ"><Money v={b.minimumBalance} currency={b.currencyCode} /></Info>
        <Info label="Lệnh chi đang xử lý"><Money v={b.pendingOut} currency={b.currencyCode} /></Info>
        <Info label="Khả dụng"><span className={b.available < 0 ? 'text-danger' : ''}><Money v={b.available} currency={b.currencyCode} strong /></span></Info>
        <Info label="Số giao dịch">{b.transactions}</Info>
      </dl></CardBody></Card>
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <Field label="Từ ngày" className="md:w-44"><Input type="date" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} /></Field>
          <Field label="Đến ngày" className="md:w-44"><Input type="date" value={(params.to as string) ?? ''} onChange={e => update({ to: e.target.value })} /></Field>
          <Field label="Loại" className="md:w-40"><Select value={(params.direction as string) ?? ''} onChange={e => update({ direction: e.target.value })}><option value="">Thu và chi</option><option value="IN">Thu</option><option value="OUT">Chi</option></Select></Field>
        </div>
        <DataTable caption="Giao dịch ngân hàng" columns={columns} data={txns.data} loading={txns.isFetching} error={txns.error} onRetry={() => txns.refetch()} rowKey={r => r.id}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })} empty={<EmptyState title="Chưa có giao dịch" />}
          mobileCard={r => <div className="flex justify-between gap-2"><div><p className="text-sm">{r.description}</p><p className="text-xs text-ink-muted">{fmtDate(r.txnDate)} {r.reference && `· TC ${r.reference}`}</p></div>
            <span className={r.direction === 'IN' ? 'text-success' : 'text-danger'}>{r.direction === 'IN' ? '+' : '−'}<Money v={r.amount} /></span></div>} />
      </Card>
      <BankFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} initial={b} />
      <TxnDialog bank={b} open={dlg === 'txn'} onClose={() => setDlg(null)} />
      <ConfirmDialog open={dlg === 'close' || dlg === 'reopen'} title={dlg === 'close' ? 'Đóng tài khoản' : 'Mở lại tài khoản'} confirmLabel={dlg === 'close' ? 'Đóng' : 'Mở lại'} onClose={() => setDlg(null)}
        message={dlg === 'close' ? 'Tài khoản đóng không dùng để chi/thu và không tính vào tiền khả dụng. Không đóng được khi còn lệnh chi đang xử lý.' : 'Tài khoản sẽ được dùng lại để chi/thu.'}
        onConfirm={() => bankApi.setStatus(b.id, dlg === 'close' ? 'CLOSED' : 'ACTIVE').then(() => act.run(async () => null, 'Đã cập nhật trạng thái.'))} />
      <ConfirmDialog open={!!voiding} title="Hủy giao dịch" tone="danger" confirmLabel="Hủy giao dịch" requireReason onClose={() => setVoiding(null)}
        message="Giao dịch được đánh dấu đã hủy (không xóa) và không còn tính vào số dư. Giao dịch gắn lệnh chi / thu công nợ không hủy ở đây."
        onConfirm={r => bankApi.voidTransaction(b.id, voiding!.id, r).then(() => act.run(async () => null, 'Đã hủy giao dịch.'))} />
    </>
  );
}
