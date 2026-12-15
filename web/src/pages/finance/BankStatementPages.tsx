import { useLayoutEffect, useMemo, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { ArrowDownLeft, PlugZap, ArrowUpRight, Ban as BanIcon, CheckCheck, Copy, FileSpreadsheet, Link2, Link2Off, Plus, ReceiptText, RotateCcw, Trash2, Upload, Wand2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { useActiveBanks, useFinAction } from '../../modules/finance/hooks';
import { MAP_FIELDS, STATEMENT_ACCEPT, columnOptions, isMt940Name, mapErrors, signedAmount, statementFormatLabel } from '../../modules/finance/bankStatements';
import { BankConnectionDialog } from './BankConnectionDialog';
import { bankApi, bankStatementApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BankStatementDetail, BankStatementListItem, StatementColumnMap, StatementLineDto, StatementPreview } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { statementLineStatus, statementMatchMethod } from '../../utils/labels';
import { ReceiptVoucherFormDialog, type ReceiptPrefill } from './ReceiptVoucherPages';
import { CashVoucherFormDialog, type CashVoucherPrefill } from './CashVoucherPages';

// ------------------------------------------------------------------ import: choose file → preview (columns can be corrected) → import
function ImportDialog({ open, onClose, accountId }: { open: boolean; onClose: () => void; accountId?: number }) {
  const nav = useNavigate();
  const banks = useActiveBanks(open);
  const [bank, setBank] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<StatementPreview | null>(null);
  const [map, setMap] = useState<StatementColumnMap | null>(null);
  const [note, setNote] = useState('');
  const a = useFinAction();
  useLayoutEffect(() => {
    if (!open) return;
    setBank(accountId ? String(accountId) : ''); setFile(null); setPreview(null); setMap(null); setNote(''); a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const accounts = (banks.data ?? []).filter(b => b.accountType !== 'CASH');
  const mt940 = preview?.format === 'MT940' || (!!file && isMt940Name(file.name));
  const mErr = map && !mt940 ? mapErrors(map) : {};
  const read = async (m: StatementColumnMap | null) => {
    if (!bank) return a.setErr('Chọn tài khoản ngân hàng của sao kê.');
    if (!file) return a.setErr('Chọn tệp sao kê (Excel, .csv hoặc MT940).');
    a.setErr(undefined);
    try {
      const p = await bankStatementApi.preview(Number(bank), file, mt940 ? null : m);
      setPreview(p); setMap(p.map);
    } catch (e) { a.setErr(e instanceof Error ? e.message : String(e)); setPreview(null); }
  };
  const doImport = () => {
    if (!preview || (!map && !mt940) || Object.keys(mErr).length) return;
    void a.run(() => bankStatementApi.import(Number(bank), file!, mt940 ? null : map, note.trim() || null), 'Đã nhập sao kê.').then(s => { if (s) { onClose(); nav(`/bank-statements/${s.id}`); } });
  };
  const opts = columnOptions(preview?.headers ?? [], 1);
  const changed = !!preview && !mt940 && JSON.stringify(map) !== JSON.stringify(preview.map);
  return (
    <Modal open={open} onClose={onClose} size="xl" title="Nhập sao kê ngân hàng"
      description="Tệp Excel (.xlsx, .xls), .csv hoặc MT940 (.sta, .940) tải từ ngân hàng điện tử. Hệ thống tự nhận dòng tiêu đề và các cột; giao dịch đã nhập trước đây được bỏ qua. Nhập sao kê không làm thay đổi số dư – chỉ để đối chiếu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        {preview && !changed && <Button loading={a.busy} disabled={preview.lineCount === 0 || preview.errorCount > 0} icon={<Upload className="h-4 w-4" />} onClick={doImport}>
          Nhập {preview.lineCount} giao dịch</Button>}</>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tài khoản ngân hàng" required>
          <Select value={bank} disabled={!!accountId} onChange={e => { setBank(e.target.value); setPreview(null); }}>
            <option value="">Chọn tài khoản…</option>
            {accounts.map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName} {b.accountNo}</option>)}
          </Select>
        </Field>
        <Field label="Tệp sao kê" required hint="Tối đa 10 MB, 5.000 dòng. MT940: số tài khoản trong tệp phải là tài khoản đã chọn.">
          <Input type="file" accept={STATEMENT_ACCEPT} onChange={e => { setFile(e.target.files?.[0] ?? null); setPreview(null); }} />
        </Field>
        <Field label="Ghi chú" className="sm:col-span-2"><Input value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>
      </div>
      <div className="mt-3"><Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => void read(changed ? map : null)} disabled={!bank || !file}>
        {changed ? 'Đọc lại theo cột đã chọn' : 'Đọc tệp'}</Button></div>

      {preview && mt940 && (preview.statements ?? []).length > 0 && (
        <div className="mt-5 rounded-lg border border-line p-3 text-sm">
          <p className="font-medium">Sao kê MT940 · {preview.statements!.length} kỳ</p>
          <ul className="mt-1 list-disc pl-5 text-ink-muted">{preview.statements!.map((st, i) => (
            <li key={`${st.reference}-${i}`}>{st.reference} · TK {st.account} · {st.currency} · {st.lineCount} giao dịch
              {st.opening != null && <> · đầu kỳ {fmtMoney(st.opening)}</>}{st.closing != null && <> · cuối kỳ {fmtMoney(st.closing)}</>}
              {st.balanceMismatch && <span className="text-warning"> · số dư cuối kỳ của ngân hàng khác số dư cộng dồn</span>}</li>))}</ul>
        </div>)}
      {preview && map && !mt940 && <>
        <fieldset className="mt-5">
          <legend className="mb-2 text-sm font-medium">Cột của sao kê <span className="font-normal text-ink-muted">(trang “{preview.sheet}”, tiêu đề ở dòng {map.headerRow})</span></legend>
          {mErr.money && <Alert tone="danger" className="mb-2">{mErr.money}</Alert>}
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Field label="Dòng tiêu đề" error={mErr.headerRow}>
              <Input inputMode="numeric" value={String(map.headerRow)} onChange={e => setMap({ ...map, headerRow: Number(e.target.value) || 0 })} />
            </Field>
            {MAP_FIELDS.map(fd => (
              <Field key={fd.key} label={fd.label}>
                <Select value={map[fd.key] == null ? '' : String(map[fd.key])}
                  onChange={e => setMap({ ...map, [fd.key]: e.target.value === '' ? (fd.key === 'dateColumn' ? map.dateColumn : null) : Number(e.target.value) })}>
                  {fd.key !== 'dateColumn' && <option value="">Không có</option>}
                  {opts.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
                </Select>
              </Field>))}
          </div>
          {changed && <p className="mt-2 text-sm text-warning">Đã đổi cột – bấm “Đọc lại theo cột đã chọn” để kiểm tra trước khi nhập.</p>}
        </fieldset>
      </>}
      {preview && (map || mt940) && <>

        <div className="mt-4 grid gap-3 sm:grid-cols-4">
          <StatCard label="Giao dịch mới" value={String(preview.lineCount)} icon={<FileSpreadsheet className="h-5 w-5" />} hint={preview.fromDate ? `${fmtDate(preview.fromDate)} – ${fmtDate(preview.toDate!)}` : undefined} />
          <StatCard label={`Tiền vào (${preview.inCount})`} value={fmtMoney(preview.inAmount)} icon={<ArrowDownLeft className="h-5 w-5" />} tone="success" />
          <StatCard label={`Tiền ra (${preview.outCount})`} value={fmtMoney(preview.outAmount)} icon={<ArrowUpRight className="h-5 w-5" />} tone="danger" />
          <StatCard label="Đã nhập trước đây" value={String(preview.duplicateCount)} icon={<Copy className="h-5 w-5" />} hint="Bỏ qua, không nhập lại" />
        </div>
        {preview.balances && (preview.balances.consistent
          ? <Alert tone="success" className="mt-3">Số dư trên tệp khớp từng dòng: đầu kỳ {fmtMoney(preview.balances.opening!)}, cuối kỳ {fmtMoney(preview.balances.closing!)} (ngày {fmtDate(preview.balances.closingDate!)}) – sẽ dùng để đối chiếu với sổ sách.</Alert>
          : <Alert tone="warning" className="mt-3">Cột số dư không khớp {preview.balances.missingCount > 0 ? `(${preview.balances.missingCount} dòng thiếu số dư, từ dòng ${preview.balances.brokenRowNo})` : `từ dòng ${preview.balances.brokenRowNo}`} – sao kê vẫn nhập được nhưng không lưu số dư để đối chiếu cuối kỳ. Kiểm tra lại cột “Số dư”.</Alert>)}
        {preview.errorCount > 0 && <Alert tone="danger" className="mt-3"><p className="font-medium">{preview.errorCount} dòng không đọc được – sửa tệp hoặc chọn lại cột</p>
          <ul className="list-disc pl-5">{preview.errors.slice(0, 8).map(e => <li key={e.rowNo}>Dòng {e.rowNo}: {e.message}</li>)}</ul></Alert>}
        {preview.sample.length > 0 && (
          <div className="mt-3 overflow-x-auto rounded-lg border border-line">
            <table className="w-full text-sm">
              <caption className="sr-only">Các dòng đầu của sao kê</caption>
              <thead className="bg-surface-sunken text-left text-xs text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Dòng</th><th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2">Tham chiếu</th>
                <th scope="col" className="px-3 py-2">Nội dung</th><th scope="col" className="px-3 py-2 text-right">Số tiền</th></tr></thead>
              <tbody className="divide-y divide-line">{preview.sample.map(l => (
                <tr key={l.rowNo}><td className="px-3 py-1.5 text-ink-muted">{l.rowNo}</td><td className="px-3 py-1.5">{fmtDate(l.txnDate)}</td>
                  <td className="px-3 py-1.5">{l.reference ?? '—'}</td><td className="max-w-xs truncate px-3 py-1.5">{l.description ?? l.counterpartyName ?? '—'}</td>
                  <td className={`px-3 py-1.5 text-right tabular-nums ${l.direction === 'IN' ? 'text-success' : 'text-danger'}`}>{fmtMoney(signedAmount(l.direction, l.amount))}</td></tr>))}
              </tbody>
            </table>
          </div>)}
      </>}
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export function BankStatementListPage() {
  const nav = useNavigate();
  const { params, update } = useListState();
  const q = useQuery({ queryKey: ['bank-statements', params], queryFn: () => bankStatementApi.list(params), placeholderData: keepPreviousData });
  const banks = useQuery({ queryKey: ['banks', 'all'], queryFn: () => bankApi.list(false) });
  const [open, setOpen] = useState(false);
  const [connOpen, setConnOpen] = useState(false);
  const columns: Column<BankStatementListItem>[] = [
    { key: 'file', header: 'Tệp sao kê', cell: r => <div><Link to={`/bank-statements/${r.id}`} className="font-medium text-ink hover:underline" onClick={e => e.stopPropagation()}>{r.fileName}</Link><p className="text-xs text-ink-muted">{r.bankAccountCode} · {r.bankName}</p></div> },
    { key: 'period', header: 'Kỳ', cell: r => `${fmtDate(r.fromDate)} – ${fmtDate(r.toDate)}` },
    { key: 'fmt', header: 'Nguồn', hideBelow: 'md', cell: r => <Badge tone={r.format === 'API' ? 'info' : 'neutral'}>{statementFormatLabel[r.format] ?? r.format}</Badge> },
    { key: 'lines', header: 'Giao dịch', align: 'right', cell: r => r.lineCount },
    { key: 'progress', header: 'Đối chiếu', cell: r => r.unmatched === 0 ? <Badge tone="success">Đã xử lý hết</Badge>
      : <span className="text-sm"><span className="font-medium text-warning">{r.unmatched} chưa ghép</span><span className="text-ink-muted"> · {r.matched} đã ghép{r.ignored ? ` · ${r.ignored} bỏ qua` : ''}</span></span> },
    { key: 'by', header: 'Nhập lúc', hideBelow: 'lg', cell: r => <span className="text-sm">{fmtDateTime(r.importedAt)}<span className="block text-xs text-ink-muted">{r.importedByName}</span></span> },
  ];
  return (
    <>
      <PageHeader title="Đối chiếu sao kê ngân hàng" subtitle="Nhập sao kê, tự ghép với giao dịch đã ghi trong hệ thống; dòng chưa ghép thì lập phiếu thu, ghi phí / lãi hoặc bỏ qua."
        actions={<Can perm={P.pay.bankManage}>
          <Button variant="secondary" icon={<PlugZap className="h-4 w-4" />} onClick={() => setConnOpen(true)}>Kết nối API ngân hàng</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Nhập sao kê</Button></Can>} />
      <Card>
        <div className="border-b border-line p-4">
          <Field label="Tài khoản" className="md:w-80">
            <Select value={(params.bankAccountId as string) ?? ''} onChange={e => update({ bankAccountId: e.target.value })}>
              <option value="">Tất cả tài khoản</option>
              {(banks.data ?? []).filter(b => b.accountType !== 'CASH').map(b => <option key={b.id} value={b.id}>{b.accountCode} – {b.bankName}</option>)}
            </Select>
          </Field>
        </div>
        <DataTable caption="Sao kê đã nhập" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/bank-statements/${r.id}`)}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<EmptyState icon={<FileSpreadsheet className="h-6 w-6" />} title="Chưa nhập sao kê nào" description="Tải sao kê từ ngân hàng điện tử (Excel, .csv, MT940) rồi bấm Nhập sao kê, hoặc kết nối API ngân hàng để lấy tự động." />}
          mobileCard={r => <div><p className="font-medium">{r.fileName}</p><p className="text-xs text-ink-muted">{r.bankAccountCode} · {fmtDate(r.fromDate)} – {fmtDate(r.toDate)} · {r.unmatched} chưa ghép</p></div>} />
      </Card>
      <ImportDialog open={open} onClose={() => setOpen(false)} accountId={params.bankAccountId ? Number(params.bankAccountId) : undefined} />
      <BankConnectionDialog open={connOpen} onClose={() => setConnOpen(false)} accountId={params.bankAccountId ? Number(params.bankAccountId) : undefined} />
    </>
  );
}

// ------------------------------------------------------------------ resolving one line
function ResolveDialog({ s, line, onClose }: { s: BankStatementDetail; line: StatementLineDto | null; onClose: () => void }) {
  const open = !!line;
  const c = useQuery({ queryKey: ['statement-candidates', line?.id], queryFn: () => bankStatementApi.candidates(line!.id), enabled: open });
  const a = useFinAction(onClose);
  const [mode, setMode] = useState<null | 'receipt' | 'voucher' | 'ignore'>(null);
  useLayoutEffect(() => { if (open) { setMode(null); a.setErr(undefined); } }, [open, line?.id]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!line) return null;
  const isIn = line.direction === 'IN';
  const prefill: ReceiptPrefill = {
    statementLineId: line.id, bankAccountId: s.bankAccountId, date: line.txnDate, amount: line.amount, reference: line.reference,
    description: line.description, partnerId: c.data?.suggestedPartnerId ?? null, partnerName: c.data?.suggestedPartnerName ?? null,
    receivableIds: c.data?.receivables.filter(r => r.partnerId === c.data?.suggestedPartnerId).map(r => r.id) ?? [],
  };
  const voucher: CashVoucherPrefill = {
    statementLineId: line.id, bankAccountId: s.bankAccountId, direction: isIn ? 'IN' : 'OUT', date: line.txnDate, amount: line.amount,
    reference: line.reference, description: line.description, counterpartyName: line.counterpartyName,
  };
  return (
    <>
      <Modal open={open && mode === null} onClose={onClose} size="lg" title={`Xử lý dòng sao kê ${line.rowNo}`}
        description={`${fmtDate(line.txnDate)} · ${isIn ? 'Tiền vào' : 'Tiền ra'} ${fmtMoney(line.amount)}${line.reference ? ` · TC ${line.reference}` : ''}`}
        footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
        {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
        <p className="mb-4 rounded-lg bg-surface-sunken px-3 py-2 text-sm">{line.description ?? '—'}{line.counterpartyName && <span className="block text-xs text-ink-muted">{line.counterpartyName}{line.counterpartyAccount ? ` · TK ${line.counterpartyAccount}` : ''}</span>}</p>
        {c.isLoading ? <PageLoader /> : c.error ? <ErrorState error={c.error} onRetry={() => c.refetch()} /> : <>
          <section aria-labelledby="cand-h" className="mb-5">
            <h3 id="cand-h" className="mb-2 text-sm font-semibold">Giao dịch đã ghi trong hệ thống</h3>
            {c.data!.transactions.length === 0 ? <p className="text-sm text-ink-muted">Không có giao dịch chưa ghép cùng số tiền trong ±10 ngày.</p> : (
              <ul className="divide-y divide-line rounded-lg border border-line">{c.data!.transactions.map(t => (
                <li key={t.id} className="flex items-center justify-between gap-3 px-3 py-2 text-sm">
                  <div className="min-w-0"><p className="truncate">{t.description ?? '—'}</p>
                    <p className="text-xs text-ink-muted">{fmtDate(t.txnDate)}{t.reference ? ` · TC ${t.reference}` : ''}{t.receiptVoucherNo ? ` · Phiếu thu ${t.receiptVoucherNo}` : ''}{t.paymentVoucherNo ? ` · PC ${t.paymentVoucherNo}` : ''}{t.cashVoucherNo ? ` · ${t.cashVoucherNo}` : ''}</p></div>
                  <Button size="sm" icon={<Link2 className="h-4 w-4" />} loading={a.busy} onClick={() => void a.run(() => bankStatementApi.match(line.id, t.id), 'Đã ghép dòng sao kê.')}>Ghép</Button>
                </li>))}</ul>)}
          </section>
          {isIn && s.canReceive && (
            <section aria-labelledby="rv-h" className="mb-5">
              <h3 id="rv-h" className="mb-2 text-sm font-semibold">Tiền khách hàng trả</h3>
              {c.data!.suggestedPartnerName && <p className="mb-1 text-sm">Gợi ý người trả: <strong>{c.data!.suggestedPartnerName}</strong> <span className="text-ink-muted">({c.data!.partnerReason})</span></p>}
              {c.data!.receivables.length > 0 && <ul className="mb-2 text-sm text-ink-muted">{c.data!.receivables.map(r => <li key={r.id}>{r.receivableNo} · {r.projectCode} · còn {fmtMoney(r.openAmount)} – {r.reason}</li>)}</ul>}
              <Button icon={<ReceiptText className="h-4 w-4" />} onClick={() => setMode('receipt')}>Lập phiếu thu từ dòng này</Button>
            </section>)}
          <section aria-labelledby="txn-h" className="mb-5">
            <h3 id="txn-h" className="mb-2 text-sm font-semibold">Khoản khác (phí, lãi, chuyển nội bộ…)</h3>
            <Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setMode('voucher')}>Lập phiếu {isIn ? 'thu' : 'chi'} khác từ dòng này</Button>
            {!isIn && <p className="mt-1 text-xs text-ink-muted">Thanh toán nhà cung cấp / thầu phụ phải đi qua lệnh chi – sau khi xác nhận lệnh chi, dòng sẽ tự ghép theo số tham chiếu.</p>}
          </section>
          <Button variant="ghost" onClick={() => setMode('ignore')}>Bỏ qua dòng này…</Button>
        </>}
      </Modal>
      <ReceiptVoucherFormDialog open={open && mode === 'receipt'} onClose={onClose} prefill={prefill} />
      <CashVoucherFormDialog open={open && mode === 'voucher'} onClose={onClose} prefill={voucher} />
      <ConfirmDialog open={open && mode === 'ignore'} title="Bỏ qua dòng sao kê" confirmLabel="Bỏ qua" requireReason onClose={() => setMode(null)}
        message="Dòng được đánh dấu đã xem, không cần chứng từ (ví dụ đã hạch toán gộp). Có thể khôi phục sau."
        onConfirm={r => a.run(() => bankStatementApi.ignore(line.id, r), 'Đã bỏ qua dòng sao kê.').then(() => undefined)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
export function BankStatementDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['bank-statement', id], queryFn: () => bankStatementApi.get(id) });
  const { params, update } = useListState({ pageSize: 50 });
  const status = (params.status as string | undefined) ?? 'UNMATCHED';   // unmatched lines first: that is the work left
  const lineParams = { ...params, status: status === 'ALL' ? undefined : status };
  const lines = useQuery({ queryKey: ['statement-lines', id, lineParams], queryFn: () => bankStatementApi.lines(id, lineParams), placeholderData: keepPreviousData });
  const [resolving, setResolving] = useState<StatementLineDto | null>(null);
  const [confirm, setConfirm] = useState<null | 'delete' | { unmatch: StatementLineDto }>(null);
  const act = useFinAction();
  useCrumb(`/bank-statements/${id}`, q.data?.fileName);
  const columns = useMemo<Column<StatementLineDto>[]>(() => [
    { key: 'date', header: 'Ngày', cell: r => <span className="whitespace-nowrap">{fmtDate(r.txnDate)}</span> },
    { key: 'desc', header: 'Nội dung', cell: r => <div className="min-w-0"><p className="line-clamp-2">{r.description ?? '—'}</p>
      <p className="text-xs text-ink-muted">{[r.reference && `TC ${r.reference}`, r.counterpartyName].filter(Boolean).join(' · ')}</p></div> },
    { key: 'amt', header: 'Số tiền', align: 'right', cell: r => <span className={`tabular-nums ${r.direction === 'IN' ? 'text-success' : 'text-danger'}`}>{r.direction === 'IN' ? '+' : '−'}<Money v={r.amount} /></span> },
    { key: 'st', header: 'Đối chiếu', cell: r => <div><LabelBadge map={statementLineStatus} status={r.status} />
      {r.status === 'MATCHED' && <p className="mt-1 text-xs text-ink-muted">{r.receiptVoucherId ? <Link className="text-brand underline" to={`/receipt-vouchers/${r.receiptVoucherId}`}>Phiếu thu {r.receiptVoucherNo}</Link>
        : r.cashVoucherId ? <Link className="text-brand underline" to={`/cash-vouchers/${r.cashVoucherId}`}>{r.cashVoucherNo}</Link>
        : r.paymentVoucherNo ? `Phiếu chi ${r.paymentVoucherNo}` : r.txnDescription} · {statementMatchMethod[r.matchMethod ?? ''] ?? r.matchMethod}</p>}
      {r.status === 'IGNORED' && <p className="mt-1 text-xs text-ink-muted">{r.ignoreReason}</p>}</div> },
    { key: 'act', header: '', cell: r => !q.data?.canManage ? null
      : r.status === 'UNMATCHED' ? <Button size="sm" onClick={() => setResolving(r)}>Xử lý</Button>
      : r.status === 'MATCHED' ? <Button size="sm" variant="ghost" icon={<Link2Off className="h-4 w-4" />} onClick={() => setConfirm({ unmatch: r })}>Bỏ ghép</Button>
      : <Button size="sm" variant="ghost" icon={<RotateCcw className="h-4 w-4" />} onClick={() => void act.run(() => bankStatementApi.restore(r.id), 'Đã khôi phục dòng sao kê.')}>Khôi phục</Button> },
  ], [q.data?.canManage]); // eslint-disable-line react-hooks/exhaustive-deps
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const s = q.data;
  return (
    <>
      <PageHeader title={s.fileName} subtitle={`${s.bankAccountCode} · ${s.bankName} ${s.bankAccountNo} · ${fmtDate(s.fromDate)} – ${fmtDate(s.toDate)} · ${statementFormatLabel[s.format] ?? s.format}`}
        meta={s.unmatched === 0 ? <Badge tone="success">Đã xử lý hết</Badge> : <Badge tone="warning">{s.unmatched} dòng chưa ghép</Badge>}
        actions={s.canManage && <>
          <Button variant="secondary" icon={<Wand2 className="h-4 w-4" />} loading={act.busy} onClick={() => void act.run(async () => {
            const before = s.matched; const r = await bankStatementApi.autoMatch(s.id); return r.matched - before;
          }, 'Đã chạy tự ghép.')}>Tự ghép lại</Button>
          {s.matched === 0 && <Button variant="secondary" icon={<Trash2 className="h-4 w-4" />} onClick={() => setConfirm('delete')}>Xóa sao kê</Button>}
        </>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <StatCard label="Đã ghép" value={`${s.matched} / ${s.lineCount}`} icon={<CheckCheck className="h-5 w-5" />} tone="success" />
        <StatCard label="Tiền vào chưa ghép" value={fmtMoney(s.unmatchedIn)} icon={<ArrowDownLeft className="h-5 w-5" />} hint={`Tổng tiền vào ${fmtMoney(s.inAmount)}`} tone={s.unmatchedIn > 0 ? 'warning' : undefined} />
        <StatCard label="Tiền ra chưa ghép" value={fmtMoney(s.unmatchedOut)} icon={<ArrowUpRight className="h-5 w-5" />} hint={`Tổng tiền ra ${fmtMoney(s.outAmount)}`} tone={s.unmatchedOut > 0 ? 'warning' : undefined} />
        <StatCard label="Bỏ qua" value={String(s.ignored)} icon={<BanIcon className="h-5 w-5" />} hint={s.skippedDuplicates ? `${s.skippedDuplicates} giao dịch trùng sao kê trước không nhập lại` : undefined} />
      </div>
      {s.closingBalance != null && s.bookBalance != null ? (
        <Card className="mb-4">
          <CardHeader title={`Đối chiếu số dư cuối ngày ${fmtDate(s.balanceDate!)}`}
            actions={<Link className="text-sm text-brand underline" to={`/bank-accounts/${s.bankAccountId}/book?from=${s.fromDate}&to=${s.balanceDate}`}>Xem sổ tiền gửi</Link>} />
          <CardBody>
            <dl className="grid gap-4 sm:grid-cols-3">
              <div><dt className="text-xs text-ink-muted">Theo sao kê ngân hàng</dt><dd className="text-lg font-semibold tabular-nums">{fmtMoney(s.closingBalance)}</dd>
                <dd className="text-xs text-ink-muted">Đầu kỳ tệp: {fmtMoney(s.openingBalance ?? 0)}</dd></div>
              <div><dt className="text-xs text-ink-muted">Theo sổ sách Conbase</dt><dd className="text-lg font-semibold tabular-nums">{fmtMoney(s.bookBalance)}</dd>
                <dd className="text-xs text-ink-muted">Giao dịch đã ghi đến hết ngày</dd></div>
              <div><dt className="text-xs text-ink-muted">Chênh lệch (sao kê − sổ)</dt>
                <dd className={`text-lg font-semibold tabular-nums ${s.balanceDifference === 0 ? 'text-success' : 'text-danger'}`}>{fmtMoney(s.balanceDifference ?? 0)}</dd></div>
            </dl>
            {s.balanceDifference === 0
              ? <Alert tone="success" className="mt-3">Số dư sổ sách khớp với ngân hàng.</Alert>
              : <Alert tone="warning" className="mt-3">Chênh lệch thường do: dòng sao kê chưa ghép (tiền vào {fmtMoney(s.unmatchedIn)}, tiền ra {fmtMoney(s.unmatchedOut)}){s.ignored > 0 ? `, ${s.ignored} dòng đã bỏ qua` : ''}; giao dịch đã ghi sổ nhưng chưa có trên sao kê hoặc ghi khác ngày; hoặc số dư đầu kỳ của tài khoản trong Conbase khác ngân hàng.</Alert>}
          </CardBody>
        </Card>)
        : <p className="mb-4 text-sm text-ink-muted">Tệp sao kê không có cột số dư hợp lệ nên chưa đối chiếu được số dư cuối kỳ.</p>}
      {s.note && <Card className="mb-4"><CardBody><p className="text-sm">{s.note}</p></CardBody></Card>}
      <Card>
        <CardHeader title="Các dòng sao kê" subtitle={`Nhập lúc ${fmtDateTime(s.importedAt)}${s.importedByName ? ` bởi ${s.importedByName}` : ''}`} />
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-end">
          <Field label="Trạng thái" className="md:w-48">
            <Select value={status} onChange={e => update({ status: e.target.value === 'UNMATCHED' ? undefined : e.target.value })}>
              <option value="ALL">Tất cả</option><option value="UNMATCHED">Chưa ghép</option><option value="MATCHED">Đã ghép</option><option value="IGNORED">Bỏ qua</option>
            </Select>
          </Field>
          <Field label="Chiều tiền" className="md:w-40">
            <Select value={(params.direction as string) ?? ''} onChange={e => update({ direction: e.target.value })}>
              <option value="">Vào và ra</option><option value="IN">Tiền vào</option><option value="OUT">Tiền ra</option>
            </Select>
          </Field>
          <Field label="Tìm" className="md:w-72"><Input type="search" value={(params.search as string) ?? ''} placeholder="Nội dung, tham chiếu, người chuyển" onChange={e => update({ search: e.target.value })} /></Field>
        </div>
        <DataTable caption="Dòng sao kê" columns={columns} data={lines.data} loading={lines.isFetching} error={lines.error} onRetry={() => lines.refetch()} rowKey={r => r.id}
          onPage={p => update({ page: p }, false)} onPageSize={z => update({ pageSize: z })}
          empty={<EmptyState title={status === 'UNMATCHED' ? 'Không còn dòng chưa ghép' : 'Không có dòng nào'} />}
          mobileCard={r => <div className="space-y-1">
            <div className="flex justify-between gap-2"><span className="text-sm">{fmtDate(r.txnDate)}</span>
              <span className={r.direction === 'IN' ? 'text-success' : 'text-danger'}>{r.direction === 'IN' ? '+' : '−'}<Money v={r.amount} /></span></div>
            <p className="line-clamp-2 text-sm">{r.description}</p>
            <div className="flex items-center justify-between"><LabelBadge map={statementLineStatus} status={r.status} />
              {s.canManage && r.status === 'UNMATCHED' && <Button size="sm" onClick={() => setResolving(r)}>Xử lý</Button>}</div></div>} />
      </Card>
      <ResolveDialog s={s} line={resolving} onClose={() => setResolving(null)} />
      <ConfirmDialog open={confirm === 'delete'} title="Xóa sao kê" tone="danger" confirmLabel="Xóa" onClose={() => setConfirm(null)}
        message="Các dòng của sao kê bị xóa; giao dịch ngân hàng và chứng từ không bị ảnh hưởng. Có thể nhập lại tệp sau."
        onConfirm={() => bankStatementApi.remove(s.id).then(() => act.run(async () => null, 'Đã xóa sao kê.')).then(() => nav('/bank-statements'))} />
      <ConfirmDialog open={!!confirm && typeof confirm === 'object'} title="Bỏ ghép dòng sao kê" confirmLabel="Bỏ ghép" onClose={() => setConfirm(null)}
        message="Dòng trở về chưa ghép; giao dịch và chứng từ đã ghi giữ nguyên (hủy chứng từ ở màn hình của chứng từ đó nếu ghi nhầm)."
        onConfirm={() => act.run(() => bankStatementApi.unmatch((confirm as { unmatch: StatementLineDto }).unmatch.id), 'Đã bỏ ghép.').then(() => undefined)} />
      {s.lineCount > 0 && <p className="mt-3 text-xs text-ink-muted">Ngày hôm nay {fmtDate(today())}. Nhập sao kê không thay đổi số dư; tiền chỉ thay đổi qua phiếu thu, lệnh chi và giao dịch ghi nhận.</p>}
    </>
  );
}
