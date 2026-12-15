import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { ArrowDownLeft, ArrowUpRight, Download, Printer, Scale, Wallet } from 'lucide-react';
import { Alert, Button, Card, CardBody, ErrorState, Field, Input, PageLoader } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { today } from '../../modules/purchasing/shared';
import { Money } from '../../modules/finance/shared';
import { bookCsv, bookForm, docLink, monthOf, periodErrors } from '../../modules/finance/bankBook';
import { bankApi } from '../../services/financeApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BankBook } from '../../types/finance';
import { fmtDate, fmtMoney } from '../../utils/format';

function usePeriod() {
  const [sp, setSp] = useSearchParams();
  const def = monthOf(today());
  const from = sp.get('from') ?? def.from;
  const to = sp.get('to') ?? def.to;
  return { from, to, set: (f: string, t: string) => setSp({ from: f, to: t }, { replace: true }) };
}

function useBook(id: number, from: string, to: string) {
  const errs = periodErrors(from, to);
  const ok = !errs.from && !errs.to;
  const q = useQuery({ queryKey: ['bank-book', id, from, to], queryFn: () => bankApi.book(id, from, to), enabled: ok, placeholderData: keepPreviousData });
  return { q, errs };
}

function download(b: BankBook) {
  const url = URL.createObjectURL(new Blob([bookCsv(b)], { type: 'text/csv;charset=utf-8' }));
  const a = Object.assign(document.createElement('a'), { href: url, download: `so-${b.accountType === 'CASH' ? 'quy' : 'tien-gui'}-${b.accountCode}-${b.from}-${b.to}.csv` });
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** Sổ quỹ tiền mặt / sổ tiền gửi ngân hàng of one account for a period: opening, every posted movement with its running balance, closing. */
export function BankBookPage() {
  const id = Number(useParams().id);
  const p = usePeriod();
  const [draft, setDraft] = useState({ from: p.from, to: p.to });
  const { q, errs } = useBook(id, p.from, p.to);
  const draftErrs = periodErrors(draft.from, draft.to);
  const b = q.data;
  const form = b ? bookForm(b.accountType) : null;
  useCrumb(`/bank-accounts/${id}`, b?.accountCode);
  useCrumb(`/bank-accounts/${id}/book`, form?.title);
  const apply = (f: string, t: string) => { setDraft({ from: f, to: t }); p.set(f, t); };
  const prevMonth = () => { const d = new Date(`${monthOf(today()).from}T00:00:00Z`); d.setUTCDate(0); return monthOf(d.toISOString().slice(0, 10)); };

  if (q.isLoading) return <PageLoader />;
  return (
    <>
      <PageHeader title={form ? `${form.title} · ${b!.accountCode}` : 'Sổ tiền'} subtitle={b ? `${b.accountType === 'CASH' ? b.accountName : `${b.bankName ?? ''} ${b.accountNo ?? ''} – ${b.accountName}`} · ${fmtDate(p.from)} – ${fmtDate(p.to)}` : undefined}
        actions={b && <>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => download(b)}>Tải CSV</Button>
          <Button icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/bank-accounts/${id}/book?from=${p.from}&to=${p.to}`, '_blank', 'noopener')}>In sổ ({form!.code})</Button>
        </>} />
      <Card className="mb-4"><CardBody>
        <form className="flex flex-col gap-3 md:flex-row md:items-end" onSubmit={e => { e.preventDefault(); if (!draftErrs.from && !draftErrs.to) p.set(draft.from, draft.to); }}>
          <Field label="Từ ngày" className="md:w-44" error={draftErrs.from}><Input type="date" value={draft.from} onChange={e => setDraft({ ...draft, from: e.target.value })} /></Field>
          <Field label="Đến ngày" className="md:w-44" error={draftErrs.to}><Input type="date" value={draft.to} onChange={e => setDraft({ ...draft, to: e.target.value })} /></Field>
          <Button type="submit" disabled={!!draftErrs.from || !!draftErrs.to}>Xem sổ</Button>
          <div className="flex gap-2">
            <Button type="button" variant="ghost" onClick={() => { const m = monthOf(today()); apply(m.from, m.to); }}>Tháng này</Button>
            <Button type="button" variant="ghost" onClick={() => { const m = prevMonth(); apply(m.from, m.to); }}>Tháng trước</Button>
          </div>
        </form>
      </CardBody></Card>
      {(errs.from || errs.to) && <Alert tone="warning" className="mb-4">{errs.from ?? errs.to}</Alert>}
      {q.error && <ErrorState error={q.error} onRetry={() => q.refetch()} />}
      {b && <>
        <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <StatCard label="Số dư đầu kỳ" value={fmtMoney(b.openingBalance)} icon={<Wallet className="h-5 w-5" />} hint={`Trước ngày ${fmtDate(b.from)}`} />
          <StatCard label={`${b.accountType === 'CASH' ? 'Thu' : 'Gửi vào'} (${b.inCount})`} value={fmtMoney(b.totalIn)} icon={<ArrowDownLeft className="h-5 w-5" />} tone="success" />
          <StatCard label={`${b.accountType === 'CASH' ? 'Chi' : 'Rút ra'} (${b.outCount})`} value={fmtMoney(b.totalOut)} icon={<ArrowUpRight className="h-5 w-5" />} tone="danger" />
          <StatCard label="Số dư cuối kỳ" value={fmtMoney(b.closingBalance)} icon={<Scale className="h-5 w-5" />} hint={`Đến hết ngày ${fmtDate(b.to)}`} tone={b.closingBalance < 0 ? 'danger' : undefined} />
        </div>
        <Card>
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">{form!.title} từ {fmtDate(b.from)} đến {fmtDate(b.to)}</caption>
              <thead className="bg-surface-sunken text-left text-xs text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2">Chứng từ</th><th scope="col" className="px-3 py-2">Diễn giải</th>
                <th scope="col" className="px-3 py-2 text-right">{b.accountType === 'CASH' ? 'Thu' : 'Gửi vào'}</th>
                <th scope="col" className="px-3 py-2 text-right">{b.accountType === 'CASH' ? 'Chi' : 'Rút ra'}</th>
                <th scope="col" className="px-3 py-2 text-right">Tồn</th></tr></thead>
              <tbody className="divide-y divide-line">
                <tr className="bg-surface-sunken/50 font-medium"><td className="px-3 py-2" colSpan={5}>Số dư đầu kỳ</td><td className="px-3 py-2 text-right"><Money v={b.openingBalance} /></td></tr>
                {b.lines.length === 0 && <tr><td colSpan={6} className="px-3 py-6 text-center text-ink-muted">Không có phát sinh trong kỳ.</td></tr>}
                {b.lines.map(l => {
                  const href = docLink(l);
                  return (
                    <tr key={l.txnId}>
                      <td className="whitespace-nowrap px-3 py-1.5">{fmtDate(l.txnDate)}</td>
                      <td className="whitespace-nowrap px-3 py-1.5">{href ? <Link className="text-brand underline" to={href}>{l.docNo}</Link> : l.docNo ?? <span className="text-ink-muted">—</span>}</td>
                      <td className="px-3 py-1.5"><p className="line-clamp-2">{l.description ?? '—'}</p>
                        {(l.counterpartyName || l.reference) && <p className="text-xs text-ink-muted">{[l.counterpartyName, l.reference && `TC ${l.reference}`].filter(Boolean).join(' · ')}</p>}</td>
                      <td className="px-3 py-1.5 text-right text-success">{l.inAmount ? <Money v={l.inAmount} /> : ''}</td>
                      <td className="px-3 py-1.5 text-right text-danger">{l.outAmount ? <Money v={l.outAmount} /> : ''}</td>
                      <td className={`px-3 py-1.5 text-right ${l.balance < 0 ? 'text-danger' : ''}`}><Money v={l.balance} /></td>
                    </tr>);
                })}
              </tbody>
              <tfoot className="border-t-2 border-line font-medium">
                <tr><td className="px-3 py-2" colSpan={3}>Cộng phát sinh</td><td className="px-3 py-2 text-right"><Money v={b.totalIn} /></td><td className="px-3 py-2 text-right"><Money v={b.totalOut} /></td><td /></tr>
                <tr><td className="px-3 py-2" colSpan={5}>Số dư cuối kỳ</td><td className="px-3 py-2 text-right"><Money v={b.closingBalance} strong /></td></tr>
              </tfoot>
            </table>
          </div>
        </Card>
        <p className="mt-3 text-xs text-ink-muted">Sổ gồm các giao dịch đã ghi (giao dịch đã hủy không vào sổ), xếp theo ngày rồi theo thứ tự ghi. Đơn vị: {b.currencyCode}.</p>
      </>}
    </>
  );
}

/** Printable book (mẫu S07-DN / S08-DN, Thông tư 200/2014/TT-BTC). */
export function BankBookPrintPage() {
  const id = Number(useParams().id);
  const p = usePeriod();
  const { q, errs } = useBook(id, p.from, p.to);
  if (errs.from || errs.to) return <div className="p-6"><Alert tone="warning">{errs.from ?? errs.to}</Alert></div>;
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const b = q.data;
  const form = bookForm(b.accountType);
  const cash = b.accountType === 'CASH';
  const n = (v: number) => (v ? fmtMoney(v) : '');
  const cell = 'border border-black px-1.5 py-1';
  return (
    <div className="min-h-screen bg-white text-[12px] leading-snug text-black">
      <div className="mx-auto max-w-[297mm] p-[10mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden">
          <Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button>
        </div>
        <div className="flex justify-between gap-6">
          <div><p className="font-semibold uppercase">{b.companyName}</p>{b.companyAddress && <p>{b.companyAddress}</p>}{b.companyTaxCode && <p>MST: {b.companyTaxCode}</p>}</div>
          <div className="text-center"><p className="font-semibold">Mẫu số {form.code}</p><p className="text-xs italic">(Ban hành theo Thông tư số 200/2014/TT-BTC)</p></div>
        </div>
        <div className="mt-5 text-center">
          <h1 className="text-lg font-bold uppercase tracking-wide">{form.title}</h1>
          <p>{cash ? `Quỹ: ${b.accountCode} – ${b.accountName}` : `Nơi mở tài khoản giao dịch: ${b.bankName ?? ''}${b.bankBranch ? ` – ${b.bankBranch}` : ''} · Số hiệu tài khoản: ${b.accountNo ?? ''}`}</p>
          <p className="italic">Từ ngày {fmtDate(b.from)} đến ngày {fmtDate(b.to)} · Loại tiền: {b.currencyCode}</p>
        </div>
        <table className="mt-4 w-full border-collapse">
          <thead className="text-center font-semibold">
            <tr>
              <th scope="col" rowSpan={2} className={cell}>Ngày ghi sổ</th>
              <th scope="col" colSpan={2} className={cell}>Số hiệu chứng từ</th>
              <th scope="col" rowSpan={2} className={cell}>Diễn giải</th>
              <th scope="col" colSpan={3} className={cell}>Số tiền</th>
            </tr>
            <tr>
              <th scope="col" className={cell}>{cash ? 'Thu' : 'Gửi vào'}</th><th scope="col" className={cell}>{cash ? 'Chi' : 'Rút ra'}</th>
              <th scope="col" className={cell}>{cash ? 'Thu' : 'Gửi vào'}</th><th scope="col" className={cell}>{cash ? 'Chi' : 'Rút ra'}</th><th scope="col" className={cell}>{cash ? 'Tồn' : 'Còn lại'}</th>
            </tr>
          </thead>
          <tbody>
            <tr className="font-semibold"><td className={cell} /><td className={cell} /><td className={cell} /><td className={cell}>Số dư đầu kỳ</td><td className={cell} /><td className={cell} /><td className={`${cell} text-right`}>{fmtMoney(b.openingBalance)}</td></tr>
            {b.lines.map(l => (
              <tr key={l.txnId} className="break-inside-avoid">
                <td className={`${cell} whitespace-nowrap`}>{fmtDate(l.txnDate)}</td>
                <td className={`${cell} whitespace-nowrap`}>{l.inAmount ? l.docNo ?? l.reference ?? '' : ''}</td>
                <td className={`${cell} whitespace-nowrap`}>{l.outAmount ? l.docNo ?? l.reference ?? '' : ''}</td>
                <td className={cell}>{[l.description, l.counterpartyName].filter(Boolean).join(' – ')}</td>
                <td className={`${cell} text-right tabular-nums`}>{n(l.inAmount)}</td>
                <td className={`${cell} text-right tabular-nums`}>{n(l.outAmount)}</td>
                <td className={`${cell} text-right tabular-nums`}>{fmtMoney(l.balance)}</td>
              </tr>))}
            <tr className="font-semibold"><td className={cell} /><td className={cell} /><td className={cell} /><td className={cell}>Cộng phát sinh trong kỳ</td>
              <td className={`${cell} text-right`}>{fmtMoney(b.totalIn)}</td><td className={`${cell} text-right`}>{fmtMoney(b.totalOut)}</td><td className={cell} /></tr>
            <tr className="font-semibold"><td className={cell} /><td className={cell} /><td className={cell} /><td className={cell}>Số dư cuối kỳ</td><td className={cell} /><td className={cell} />
              <td className={`${cell} text-right`}>{fmtMoney(b.closingBalance)}</td></tr>
          </tbody>
        </table>
        <p className="mt-3">Sổ này có …… trang, đánh số từ trang 01 đến trang …… · Ngày mở sổ: ……………</p>
        <div className="mt-6 grid grid-cols-3 gap-2 text-center break-inside-avoid">
          {['Người ghi sổ', 'Kế toán trưởng', 'Giám đốc'].map(t => (
            <div key={t}>{t === 'Giám đốc' && <p className="italic">Ngày …… tháng …… năm ……</p>}<p className="font-semibold">{t}</p>
              <p className="italic">(Ký, họ tên{t === 'Giám đốc' ? ', đóng dấu' : ''})</p><div className="h-20" /></div>))}
        </div>
      </div>
    </div>
  );
}
