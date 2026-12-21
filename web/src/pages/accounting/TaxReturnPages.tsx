import { useEffect, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, Download, FilePlus2, Lock, Printer, Save, XCircle } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, ErrorState, Field, Input, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { cx } from '../../design-system/cx';
import { useCan } from '../../hooks/usePermission';
import { vnToday } from '../../modules/accounting/labels';
import {
  defaultPeriod, initialEdits, periodKinds, periodNumbers, reliefCsv, reliefTotal, taxAmount, taxCsv, taxFileName, taxFormLabel, taxForms, taxSourceLabel, taxStatus, typedValues,
} from '../../modules/accounting/taxReturns';
import { saveCsv } from '../../modules/finance/bankBook';
import { taxApi } from '../../services/accountingApi';
import { HttpError } from '../../services/http';
import type { TaxFormCode, TaxLine, TaxReturnDetail, TaxReturnDto } from '../../types/accounting';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: Math.max(items.length, 1), total: items.length });
const rateOptions = [20, 17, 15];
const returnName = (r: TaxReturnDto) => `${taxFormLabel(r.formCode)} – ${r.periodLabel}${r.supplementNo ? ` (bổ sung lần ${r.supplementNo})` : ''}`;

// ---------------------------------------------------------------- list + new

function NewReturn({ onCreated }: { onCreated: (d: TaxReturnDetail) => void }) {
  const today = vnToday();
  const [form, setForm] = useState<TaxFormCode>('01/GTGT');
  const [kind, setKind] = useState<'M' | 'Q' | 'Y'>('Q');
  const first = defaultPeriod('Q', today);
  const [year, setYear] = useState(first.year);
  const [no, setNo] = useState(first.no);
  const [rate, setRate] = useState('20');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const pick = (f: TaxFormCode, k: 'M' | 'Q' | 'Y') => { const d = defaultPeriod(k, today); setForm(f); setKind(k); setYear(d.year); setNo(d.no); setErr(undefined); };
  const thisYear = Number(today.slice(0, 4));
  const years = Array.from({ length: 6 }, (_, i) => thisYear - i);
  const submit = async () => {
    const r = parseNumber(rate);
    if (form !== '01/GTGT' && (r === null || r < 0 || r > 50)) { setErr('Thuế suất từ 0 đến 50%.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const d = await taxApi.create({ formCode: form, periodKind: kind, year, periodNo: no, taxRate: form === '01/GTGT' ? null : r });
      toast.success(`Đã lập nháp ${d.title} – ${d.periodLabel}.`);
      onCreated(d);
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Lập tờ khai" subtitle="Số liệu lấy từ hóa đơn và sổ cái của công ty; chứng từ mới được định khoản trước khi tính. Bản nháp tự tính lại mỗi lần mở." />
      <CardBody>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          <Field label="Loại tờ khai" className="lg:col-span-2">
            <Select value={form} onChange={e => { const f = e.target.value as TaxFormCode; pick(f, periodKinds(f)[0]!.value); }}>
              {taxForms.map(f => <option key={f.code} value={f.code}>{f.label}</option>)}
            </Select>
          </Field>
          {form === '01/GTGT' && (
            <Field label="Kê khai">
              <Select value={kind} onChange={e => pick(form, e.target.value as 'M' | 'Q')}>
                {periodKinds(form).map(k => <option key={k.value} value={k.value}>{k.label}</option>)}
              </Select>
            </Field>
          )}
          {kind !== 'Y' && (
            <Field label={kind === 'M' ? 'Tháng' : 'Quý'}>
              <Select value={String(no)} onChange={e => setNo(Number(e.target.value))}>
                {periodNumbers(kind).map(p => <option key={p.value} value={p.value}>{p.label}</option>)}
              </Select>
            </Field>
          )}
          <Field label="Năm">
            <Select value={String(year)} onChange={e => setYear(Number(e.target.value))}>{years.map(y => <option key={y} value={y}>{y}</option>)}</Select>
          </Field>
          {form !== '01/GTGT' && (
            <Field label="Thuế suất (%)" hint="Phổ thông 20%; 15%/17% cho doanh nghiệp doanh thu nhỏ">
              <Input inputMode="decimal" list="tax-rates" value={rate} onChange={e => setRate(e.target.value)} />
            </Field>
          )}
        </div>
        <datalist id="tax-rates">{rateOptions.map(r => <option key={r} value={r} />)}</datalist>
        <p className="mt-2 text-sm text-ink-muted">{taxForms.find(f => f.code === form)?.hint}</p>
        {err && <Alert tone="danger" className="mt-3">{err}</Alert>}
        <Button className="mt-3" icon={<FilePlus2 className="h-4 w-4" />} loading={busy} onClick={submit}>Lập bản nháp</Button>
      </CardBody>
    </Card>
  );
}

export default function TaxReturnsPage() {
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.fin.glManage);
  const [year, setYear] = useState<number | ''>(Number(vnToday().slice(0, 4)));
  const list = useQuery({ queryKey: ['tax-returns', year], queryFn: () => taxApi.list(year || undefined) });
  const thisYear = Number(vnToday().slice(0, 4));
  const columns: Column<TaxReturnDto>[] = [
    { key: 'form', header: 'Tờ khai', cell: r => <Link to={`/gl/tax-returns/${r.id}`} className="font-medium text-primary hover:underline">{taxFormLabel(r.formCode)}</Link> },
    { key: 'period', header: 'Kỳ', cell: r => <span className="whitespace-nowrap">{r.periodLabel}{r.supplementNo ? ` · bổ sung ${r.supplementNo}` : ''}</span> },
    { key: 'pay', header: 'Phải nộp', align: 'right', cell: r => <span className="tabular-nums">{fmtMoney(r.payableAmount)}</span> },
    { key: 'carry', header: 'Chuyển kỳ sau / nộp thừa', align: 'right', hideBelow: 'md', cell: r => <span className="tabular-nums">{r.carryForwardAmount ? fmtMoney(r.carryForwardAmount) : '—'}</span> },
    { key: 'by', header: 'Chốt', hideBelow: 'lg', cell: r => r.finalizedAt ? <div><p>{r.finalizedByName ?? '—'}</p><p className="text-xs text-ink-muted">{fmtDateTime(r.finalizedAt)}</p></div> : '—' },
    { key: 'st', header: 'Trạng thái', cell: r => <div><LabelBadge map={taxStatus} status={r.status} dot />
      {r.cancelReason && <p className="text-xs text-ink-muted">Hủy: {r.cancelReason}</p>}</div> },
  ];
  return (
    <>
      <PageHeader title="Tờ khai thuế" subtitle="Lập 01/GTGT, bảng tính thuế TNDN tạm nộp quý và quyết toán năm từ dữ liệu của hệ thống. Kế toán nhập số liệu vào HTKK / Thuế điện tử để ký và nộp – hệ thống không tự nộp."  actions={<ProcessMapButton module="accounting" />}/>
      <div className="space-y-4">
        {canManage && <NewReturn onCreated={d => { qc.invalidateQueries({ queryKey: ['tax-returns'] }); nav(`/gl/tax-returns/${d.return.id}`); }} />}
        <Card>
          <CardHeader title="Các tờ khai" actions={
            <Select aria-label="Năm" value={String(year)} onChange={e => setYear(e.target.value ? Number(e.target.value) : '')} className="w-32">
              <option value="">Tất cả</option>{Array.from({ length: 6 }, (_, i) => thisYear - i).map(y => <option key={y} value={y}>{y}</option>)}
            </Select>} />
          {list.isLoading ? <PageLoader /> : list.error ? <ErrorState error={list.error} onRetry={() => list.refetch()} /> : (
            <DataTable caption="Các tờ khai thuế" columns={columns} data={paged(list.data ?? [])} rowKey={r => r.id}
              empty={<p className="py-6 text-center text-sm text-ink-muted">Chưa có tờ khai nào{year ? ` năm ${year}` : ''}.</p>}
              mobileCard={r => <div><Link to={`/gl/tax-returns/${r.id}`} className="font-medium text-primary">{returnName(r)}</Link>
                <p className="text-sm"><LabelBadge map={taxStatus} status={r.status} /> · phải nộp {fmtMoney(r.payableAmount)}</p></div>} />
          )}
        </Card>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- detail

function LinesTable({ lines, edits, setEdit, editable, print }: {
  lines: TaxLine[]; edits?: Record<string, string>; setEdit?: (code: string, v: string) => void; editable?: boolean; print?: boolean;
}) {
  return (
    <table className={cx('w-full text-sm', print ? 'border-collapse text-[12px]' : 'min-w-[720px]')}>
      <caption className="sr-only">Các chỉ tiêu của tờ khai</caption>
      <thead className={print ? '' : 'bg-slate-50 text-left text-xs text-ink-muted'}>
        <tr className={print ? '[&>th]:border [&>th]:border-black [&>th]:px-2 [&>th]:py-1' : ''}>
          <th scope="col" className="w-16 px-3 py-2 text-center">Mã</th>
          <th scope="col" className="px-3 py-2 text-left">Chỉ tiêu</th>
          <th scope="col" className="w-44 px-3 py-2 text-right">Số tiền (đồng)</th>
          {!print && <th scope="col" className="px-3 py-2 text-left">Cách tính / nguồn số liệu</th>}
        </tr>
      </thead>
      <tbody>
        {lines.filter(l => !(print && l.memo && !l.amount)).map(l => (
          <tr key={l.code} className={cx(print ? '[&>*]:border [&>*]:border-black [&>*]:px-2 [&>*]:py-0.5' : 'border-t border-line', l.memo && !print && 'bg-slate-50/60')}>
            <td className="px-3 py-1 text-center tabular-nums">{l.memo ? '' : `[${l.code}]`}</td>
            <th scope="row" className={cx('px-3 py-1 text-left', l.bold ? 'font-semibold' : 'font-normal', l.memo && 'italic')} style={{ paddingLeft: `${0.75 + l.level}rem` }}>{l.label}</th>
            <td className="px-3 py-1 text-right tabular-nums">
              {editable && l.editable && edits && setEdit
                ? <div><Input aria-label={`[${l.code}] ${l.label}`} inputMode="numeric" className="text-right" value={edits[l.code] ?? ''}
                    placeholder={fmtNumber(l.amount)} onChange={e => setEdit(l.code, e.target.value)} />
                  {!l.isManual && l.amount !== 0 && <span className="sr-only">Đang dùng số tính: {fmtNumber(l.amount)}</span>}</div>
                : <span className={cx(l.bold && 'font-semibold')}>{taxAmount(l)}</span>}
            </td>
            {!print && <td className="px-3 py-1 text-xs text-ink-muted">
              {l.isManual && <span className="mr-1 rounded bg-amber-100 px-1 text-amber-900">Nhập tay</span>}{l.formula ?? l.source}
              {l.editable && !l.isManual && editable && <span className="ml-1">(để trống = dùng số tính)</span>}</td>}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function Checks({ d }: { d: TaxReturnDetail }) {
  return (
    <div className="space-y-2">
      {d.checks.length > 0 && (
        <ul className="space-y-1 text-sm" aria-label="Kiểm tra số liệu">
          {d.checks.map(c => (
            <li key={c.label} className="flex items-start gap-2">
              {c.ok ? <CheckCircle2 aria-hidden className="mt-0.5 h-4 w-4 shrink-0 text-success" /> : <XCircle aria-hidden className="mt-0.5 h-4 w-4 shrink-0 text-danger" />}
              <span><span className="sr-only">{c.ok ? 'Đạt: ' : 'Không đạt: '}</span>{c.label} – {c.detail}</span>
            </li>
          ))}
        </ul>
      )}
      {d.warnings.map((w, i) => <Alert key={i} tone="warning">{w}</Alert>)}
    </div>
  );
}

function Registers({ d }: { d: TaxReturnDetail }) {
  if (d.return.formCode !== '01/GTGT') return null;
  return (
    <div className="grid gap-4 xl:grid-cols-2">
      <Card>
        <CardHeader title="Bán ra theo thuế suất" subtitle="Hóa đơn bán ra đã phát hành trong kỳ (cùng số với bảng kê hóa đơn bán ra)."
          actions={<Link to={`/ar-invoices/vat-register?from=${d.return.periodFrom}&to=${d.return.periodTo}`} className="text-sm text-primary hover:underline">Bảng kê chi tiết</Link>} />
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Bán ra theo thuế suất</caption>
            <thead className="bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Thuế suất</th>
              <th scope="col" className="px-3 py-2 text-right">Số hóa đơn</th><th scope="col" className="px-3 py-2 text-right">Giá trị</th><th scope="col" className="px-3 py-2 text-right">Thuế</th></tr></thead>
            <tbody>
              {d.outputs.length === 0 && <tr><td colSpan={4} className="px-3 py-4 text-center text-ink-muted">Không có hóa đơn bán ra trong kỳ.</td></tr>}
              {d.outputs.map(o => (
                <tr key={o.vatRateCode} className="border-t border-line"><th scope="row" className="px-3 py-1 text-left font-normal">{/^\d+$/.test(o.vatRateCode) ? `${o.vatRateCode}%` : o.vatRateCode}</th>
                  <td className="px-3 py-1 text-right tabular-nums">{o.invoices}</td><td className="px-3 py-1 text-right tabular-nums">{fmtNumber(o.amount)}</td>
                  <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(o.vatAmount)}</td></tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
      <Card>
        <CardHeader title={`Chứng từ có thuế GTGT đầu vào (${d.inputs.length}${d.inputsTruncated ? '+' : ''})`} subtitle="Bút toán trong sổ cái ghi vào TK 133 trong kỳ, với giá trị chưa thuế của chứng từ gốc." />
        <div className="max-h-96 overflow-auto">
          <table className="w-full min-w-[560px] text-sm">
            <caption className="sr-only">Chứng từ có thuế GTGT đầu vào</caption>
            <thead className="sticky top-0 bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2">Chứng từ / người bán</th>
              <th scope="col" className="px-3 py-2 text-right">Giá trị</th><th scope="col" className="px-3 py-2 text-right">Thuế</th></tr></thead>
            <tbody>
              {d.inputs.length === 0 && <tr><td colSpan={4} className="px-3 py-4 text-center text-ink-muted">Không có thuế đầu vào trong kỳ.</td></tr>}
              {d.inputs.map(i => (
                <tr key={i.entryId} className="border-t border-line">
                  <td className="whitespace-nowrap px-3 py-1">{fmtDate(i.entryDate)}</td>
                  <td className="px-3 py-1"><Link to={`/gl/journal/${i.entryId}`} className="text-primary hover:underline">{i.sourceNo ?? i.entryNo}</Link>
                    <span className="ml-1 text-xs text-ink-muted">{i.sourceType ? taxSourceLabel[i.sourceType] ?? i.sourceType : 'Bút toán thủ công'}{i.kind === 'REVERSAL' ? ' · đảo' : ''}</span>
                    {i.partnerName && <p className="text-xs text-ink-muted">{i.partnerName}{i.partnerTaxCode ? ` · MST ${i.partnerTaxCode}` : ''}</p>}</td>
                  <td className="px-3 py-1 text-right tabular-nums">{i.value == null ? '—' : fmtNumber(i.value)}</td>
                  <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(i.vat)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Card>
    </div>
  );
}

/** 01/KHBS: what the supplement changes against the return already filed. */
function AmendmentTable({ d, print }: { d: TaxReturnDetail; print?: boolean }) {
  const a = d.amendment;
  if (!a) return null;
  const cell = print ? 'border border-black px-2 py-0.5' : 'px-3 py-1';
  return (
    <div className="space-y-2">
      <table className={cx('w-full text-sm', print && 'border-collapse text-[12px]')}>
        <caption className={print ? 'mb-1 text-left font-semibold' : 'sr-only'}>Các chỉ tiêu điều chỉnh</caption>
        <thead className={print ? '' : 'bg-slate-50 text-left text-xs text-ink-muted'}>
          <tr><th scope="col" className={cx(cell, 'text-left')}>Chỉ tiêu điều chỉnh</th><th scope="col" className={cx(cell, 'w-14 text-center')}>Mã</th>
            <th scope="col" className={cx(cell, 'text-right')}>Số đã kê khai</th><th scope="col" className={cx(cell, 'text-right')}>Số điều chỉnh</th>
            <th scope="col" className={cx(cell, 'text-right')}>Chênh lệch</th></tr>
        </thead>
        <tbody>
          {a.lines.length === 0 && <tr><td colSpan={5} className={cx(cell, 'text-center text-ink-muted')}>Không có chỉ tiêu nào thay đổi.</td></tr>}
          {a.lines.map(l => (
            <tr key={l.code} className={print ? '' : 'border-t border-line'}>
              <th scope="row" className={cx(cell, 'text-left font-normal')}>{l.label}</th><td className={cx(cell, 'text-center')}>[{l.code}]</td>
              <td className={cx(cell, 'text-right tabular-nums')}>{fmtNumber(l.declared)}</td><td className={cx(cell, 'text-right tabular-nums')}>{fmtNumber(l.adjusted)}</td>
              <td className={cx(cell, 'text-right font-medium tabular-nums')}>{l.difference > 0 ? '+' : ''}{fmtNumber(l.difference)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <dl className="grid gap-x-6 gap-y-1 text-sm sm:grid-cols-2">
        <div className="flex justify-between gap-3"><dt>Số thuế phải nộp tăng</dt><dd className="font-semibold tabular-nums">{fmtMoney(a.payableIncrease)}</dd></div>
        <div className="flex justify-between gap-3"><dt>Số thuế phải nộp giảm</dt><dd className="font-semibold tabular-nums">{fmtMoney(a.payableDecrease)}</dd></div>
        {d.return.formCode === '01/GTGT' && <div className="flex justify-between gap-3"><dt>Thay đổi số chuyển kỳ sau [43]</dt><dd className="tabular-nums">{fmtMoney(a.carryForwardChange)}</dd></div>}
        {a.deadline && <div className="flex justify-between gap-3"><dt>Hạn nộp tờ khai kỳ này</dt><dd>{fmtDate(a.deadline)}</dd></div>}
        <div className="flex justify-between gap-3"><dt>Tiền chậm nộp ước tính ({a.lateDays} ngày, đến {fmtDate(a.interestUntil)})</dt>
          <dd className="font-semibold tabular-nums">{fmtMoney(a.lateInterestEstimate)}</dd></div>
      </dl>
      <p className={cx('text-xs', print ? 'italic' : 'text-ink-muted')}>{a.note}</p>
    </div>
  );
}

/** Phụ lục giảm thuế GTGT: sales lines at 8 % (value, reduction = 2 % of the value). */
function ReliefTable({ d }: { d: TaxReturnDetail }) {
  if (d.return.formCode !== '01/GTGT' || d.relief.length === 0) return null;
  const total = reliefTotal(d);
  return (
    <Card>
      <CardHeader title={`Phụ lục giảm thuế GTGT (${d.relief.length}${d.reliefTruncated ? '+' : ''} dòng hóa đơn)`}
        subtitle="Hóa đơn bán ra áp dụng thuế suất 8% (giảm từ 10%): thuế được giảm = 2% giá trị chưa thuế. Kế toán kiểm tra mặt hàng có thuộc diện được giảm theo nghị định đang áp dụng."
        actions={<Button variant="secondary" size="sm" icon={<Download className="h-4 w-4" />} onClick={() => saveCsv(reliefCsv(d), `PL-giam-thue_${taxFileName(d)}`)}>Tải CSV</Button>} />
      <div className="max-h-96 overflow-auto">
        <table className="w-full min-w-[640px] text-sm">
          <caption className="sr-only">Phụ lục giảm thuế GTGT</caption>
          <thead className="sticky top-0 bg-slate-50 text-left text-xs text-ink-muted"><tr><th scope="col" className="px-3 py-2">Hóa đơn</th>
            <th scope="col" className="px-3 py-2">Hàng hóa, dịch vụ</th><th scope="col" className="px-3 py-2 text-right">Giá trị chưa thuế</th>
            <th scope="col" className="px-3 py-2 text-right">Thuế 8%</th><th scope="col" className="px-3 py-2 text-right">Thuế được giảm</th></tr></thead>
          <tbody>
            {d.relief.map((x, i) => (
              <tr key={`${x.invoiceId}-${i}`} className="border-t border-line">
                <td className="whitespace-nowrap px-3 py-1">{x.invoiceSeries ? `${x.invoiceSeries}-` : ''}{x.invoiceNo ?? '—'}<p className="text-xs text-ink-muted">{fmtDate(x.invoiceDate)}{x.partnerName ? ` · ${x.partnerName}` : ''}</p></td>
                <td className="px-3 py-1">{x.description}</td>
                <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(x.amount)}</td>
                <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(x.vatAmount)}</td>
                <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(x.reduced)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot><tr className="border-t border-line font-semibold"><th scope="row" colSpan={2} className="px-3 py-1 text-left">Tổng cộng</th>
            <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(total.amount)}</td><td />
            <td className="px-3 py-1 text-right tabular-nums">{fmtNumber(total.reduced)}</td></tr></tfoot>
        </table>
      </div>
    </Card>
  );
}

export function TaxReturnDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['tax-return', id], queryFn: () => taxApi.get(id), enabled: id > 0 });
  const d = q.data;
  const [edits, setEdits] = useState<Record<string, string>>({});
  const [rate, setRate] = useState('');
  const [note, setNote] = useState('');
  const [dirty, setDirty] = useState(false);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [finalizing, setFinalizing] = useState(false);
  const [cancelling, setCancelling] = useState(false);

  useEffect(() => {
    if (!d || dirty) return;
    setEdits(initialEdits(d.lines)); setRate(d.return.taxRate == null ? '' : String(d.return.taxRate)); setNote(d.return.note ?? '');
  }, [d, dirty]);

  if (q.isLoading) return <PageLoader />;
  if (q.error || !d) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const r = d.return;
  const refresh = (x: TaxReturnDetail) => { qc.setQueryData(['tax-return', id], x); qc.invalidateQueries({ queryKey: ['tax-returns'] }); setDirty(false); };

  const save = async () => {
    const { values, invalid } = typedValues(d.lines, edits);
    if (invalid) { setErr(`Chỉ tiêu [${invalid}]: nhập số đồng nguyên không âm (để trống để dùng số tính).`); return; }
    const taxRate = r.formCode === '01/GTGT' ? null : parseNumber(rate);
    if (r.formCode !== '01/GTGT' && (taxRate === null || taxRate < 0 || taxRate > 50)) { setErr('Thuế suất từ 0 đến 50%.'); return; }
    setBusy(true); setErr(undefined);
    try {
      refresh(await taxApi.update(id, { values, taxRate, note: note.trim() || null, rowVersion: r.rowVersion }));
      toast.success('Đã lưu và tính lại tờ khai.');
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const supplement = async () => {
    setBusy(true); setErr(undefined);
    try {
      const x = await taxApi.create({ formCode: r.formCode, periodKind: r.periodKind, year: r.periodYear, periodNo: r.periodNo, supplement: true });
      qc.invalidateQueries({ queryKey: ['tax-returns'] });
      toast.success(`Đã lập tờ khai bổ sung lần ${x.return.supplementNo}.`);
      nav(`/gl/tax-returns/${x.return.id}`);
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const payLabel = r.formCode === '01/GTGT' ? 'Thuế GTGT còn phải nộp [40]' : r.formCode === 'TNDN_Q' ? 'Số tạm nộp quý này' : 'Thuế TNDN còn phải nộp';
  const carryLabel = r.formCode === '01/GTGT' ? 'Chuyển kỳ sau [43]' : r.formCode === '03/TNDN' ? 'Nộp thừa' : null;
  const payable = d.live ? d.lines.find(l => l.code === ({ '01/GTGT': '40', TNDN_Q: 'T10', '03/TNDN': 'X6' } as const)[r.formCode])?.amount ?? 0 : r.payableAmount;
  const carry = d.live ? d.lines.find(l => l.code === ({ '01/GTGT': '43', TNDN_Q: '', '03/TNDN': 'X7' } as const)[r.formCode])?.amount ?? 0 : r.carryForwardAmount;

  return (
    <>
      <PageHeader title={`${d.title}${r.supplementNo ? ` – bổ sung lần ${r.supplementNo}` : ''}`} subtitle={`${d.periodLabel} (${fmtDate(r.periodFrom)} – ${fmtDate(r.periodTo)}) · ${d.companyName}${d.taxCode ? ` · MST ${d.taxCode}` : ''}`}
        actions={<div className="flex flex-wrap gap-2">
          <Link to="/gl/tax-returns" className="inline-flex items-center rounded-md border border-line bg-surface px-3 py-2 text-sm font-medium hover:bg-slate-50">Danh sách</Link>
          <Button variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => saveCsv(taxCsv(d), taxFileName(d))}>Tải CSV</Button>
          <Link to={`/print/gl/tax-returns/${id}`} target="_blank" rel="noopener"
            className="inline-flex items-center gap-2 rounded-md border border-line bg-surface px-3 py-2 text-sm font-medium hover:bg-slate-50">
            <Printer aria-hidden className="h-4 w-4" />In<span className="sr-only"> (mở tab mới)</span></Link>
        </div>} />
      <div className="space-y-4">
        <Card>
          <CardBody>
            <div className="flex flex-wrap items-center gap-3">
              <LabelBadge map={taxStatus} status={r.status} dot />
              {r.finalizedAt && <span className="text-sm text-ink-muted">Chốt {fmtDateTime(r.finalizedAt)}{r.finalizedByName ? ` bởi ${r.finalizedByName}` : ''}</span>}
              {r.cancelReason && <span className="text-sm text-ink-muted">Hủy: {r.cancelReason}</span>}
              {d.live && <span className="text-sm text-ink-muted">Bản nháp: số liệu tính lại theo dữ liệu hiện tại mỗi lần mở.</span>}
            </div>
            <dl className="mt-3 grid gap-3 sm:grid-cols-3">
              <div className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{payLabel}</dt><dd className="text-lg font-semibold tabular-nums">{fmtMoney(payable)}</dd></div>
              {carryLabel && <div className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{carryLabel}</dt><dd className="text-lg font-semibold tabular-nums">{fmtMoney(carry)}</dd></div>}
              {r.taxRate != null && <div className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">Thuế suất</dt><dd className="text-lg font-semibold tabular-nums">{fmtNumber(r.taxRate)}%</dd></div>}
            </dl>
            <div className="mt-3"><Checks d={d} /></div>
          </CardBody>
        </Card>

        <Card>
          <CardHeader title="Chỉ tiêu tờ khai" subtitle={d.canManage ? 'Ô nhập: chỉ tiêu kế toán khai hoặc điều chỉnh. Bấm “Lưu và tính lại” để cập nhật các chỉ tiêu tính.' : undefined} />
          <div className="overflow-x-auto">
            <LinesTable lines={d.lines} edits={edits} editable={d.canManage} setEdit={(c, v) => { setEdits(e => ({ ...e, [c]: v })); setDirty(true); }} />
          </div>
          {d.canManage && (
            <CardBody className="border-t border-line">
              <div className="grid gap-3 sm:grid-cols-3">
                {r.formCode !== '01/GTGT' && (
                  <Field label="Thuế suất (%)" hint="Phổ thông 20%; 15%/17% cho doanh nghiệp doanh thu nhỏ">
                    <Input inputMode="decimal" list="tax-rates-d" value={rate} onChange={e => { setRate(e.target.value); setDirty(true); }} />
                  </Field>
                )}
                <Field label="Ghi chú" className="sm:col-span-2"><Textarea rows={2} maxLength={500} value={note} onChange={e => { setNote(e.target.value); setDirty(true); }} /></Field>
              </div>
              <datalist id="tax-rates-d">{rateOptions.map(x => <option key={x} value={x} />)}</datalist>
              {err && <Alert tone="danger" className="mt-3">{err}</Alert>}
              {dirty && <Alert tone="info" className="mt-3">Có thay đổi chưa lưu: bấm “Lưu và tính lại” trước khi chốt.</Alert>}
              <div className="mt-3 flex flex-wrap gap-2">
                <Button icon={<Save className="h-4 w-4" />} loading={busy} onClick={save}>Lưu và tính lại</Button>
                {d.canFinalize && <Button variant="success" icon={<Lock className="h-4 w-4" />} disabled={dirty || busy} onClick={() => setFinalizing(true)}>Chốt tờ khai</Button>}
                {!d.canFinalize && <p className="self-center text-sm text-ink-muted">Chốt được sau khi kỳ tính thuế kết thúc.</p>}
                {d.canCancel && <Button variant="secondary" disabled={busy} onClick={() => setCancelling(true)}>Hủy bản nháp</Button>}
              </div>
            </CardBody>
          )}
          {!d.canManage && (d.canSupplement || d.canCancel) && (
            <CardBody className="border-t border-line">
              {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
              <div className="flex flex-wrap gap-2">
                {d.canSupplement && <Button icon={<FilePlus2 className="h-4 w-4" />} loading={busy} onClick={supplement}>Lập tờ khai bổ sung</Button>}
                {d.canCancel && <Button variant="secondary" disabled={busy} onClick={() => setCancelling(true)}>Hủy tờ khai đã chốt</Button>}
              </div>
              <p className="mt-2 text-sm text-ink-muted">Tờ khai bổ sung lấy lại các chỉ tiêu đã nhập tay và tính theo dữ liệu hiện tại. Hủy tờ khai đã chốt chỉ dùng khi chốt nhầm và chưa nộp.</p>
            </CardBody>
          )}
        </Card>

        {d.amendment && (
          <Card>
            <CardHeader title="Giải trình khai bổ sung (01/KHBS)"
              subtitle={`So với tờ khai đã chốt ${d.amendment.previousSupplementNo ? `bổ sung lần ${d.amendment.previousSupplementNo}` : 'lần đầu'}${d.live ? ' – theo số liệu hiện tại của bản nháp' : ''}.`}
              actions={<Link to={`/gl/tax-returns/${d.amendment.previousId}`} className="text-sm text-primary hover:underline">Xem tờ khai trước</Link>} />
            <CardBody><AmendmentTable d={d} /></CardBody>
          </Card>
        )}
        <Registers d={d} />
        <ReliefTable d={d} />
      </div>
      <ConfirmDialog open={finalizing} title="Chốt tờ khai" confirmLabel="Chốt tờ khai" tone="success"
        message={`Tính lại lần cuối theo dữ liệu hiện tại rồi giữ nguyên số liệu ${d.title} – ${d.periodLabel}. Sau khi chốt không sửa được; sai sót xử lý bằng tờ khai bổ sung.`}
        onClose={() => setFinalizing(false)}
        onConfirm={async () => { refresh(await taxApi.finalize(id)); toast.success('Đã chốt tờ khai.'); }} />
      <ConfirmDialog open={cancelling} title="Hủy tờ khai" confirmLabel="Hủy tờ khai" tone="danger" requireReason reasonLabel="Lý do hủy"
        message={r.status === 'FINAL' ? 'Tờ khai đã chốt sẽ chuyển sang “Đã hủy” (vẫn lưu để tra cứu). Chỉ hủy khi chốt nhầm và chưa nộp cho cơ quan thuế.' : 'Bản nháp sẽ chuyển sang “Đã hủy” (vẫn lưu để tra cứu).'}
        onClose={() => setCancelling(false)}
        onConfirm={async reason => { refresh(await taxApi.cancel(id, reason)); toast.success('Đã hủy tờ khai.'); }} />
    </>
  );
}

// ---------------------------------------------------------------- print

function PrintShell({ children }: { children: ReactNode }) {
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[210mm] p-[10mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        {children}
      </div>
    </div>
  );
}

export function TaxReturnPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['tax-return', id], queryFn: () => taxApi.get(id), enabled: id > 0 });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const d = q.data;
  const r = d.return;
  return (
    <PrintShell>
      {r.status !== 'FINAL' && <p className="mb-3 border border-black p-2 text-center font-semibold">{r.status === 'DRAFT' ? 'BẢN NHÁP – CHƯA CHỐT' : 'TỜ KHAI ĐÃ HỦY'}</p>}
      <div className="text-center">
        <p className="font-semibold">CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</p>
        <p className="font-semibold underline">Độc lập – Tự do – Hạnh phúc</p>
        <h1 className="mt-4 text-lg font-bold uppercase">{d.title}</h1>
        <p>Kỳ tính thuế: {d.periodLabel} ({fmtDate(r.periodFrom)} – {fmtDate(r.periodTo)})</p>
        <p>{r.supplementNo ? `Bổ sung lần thứ: ${r.supplementNo}` : '[X] Lần đầu'}</p>
      </div>
      <div className="mt-4 space-y-0.5">
        <p>Tên người nộp thuế: <strong>{d.companyName}</strong></p>
        <p>Mã số thuế: {d.taxCode ?? '……………'}</p>
        {d.address && <p>Địa chỉ: {d.address}</p>}
      </div>
      <p className="mt-2 text-right text-xs italic">Đơn vị tiền: đồng Việt Nam</p>
      <div className="mt-1"><LinesTable lines={d.lines} print /></div>
      {d.amendment && <div className="mt-4 break-inside-avoid"><p className="mb-1 font-semibold">GIẢI TRÌNH KHAI BỔ SUNG, ĐIỀU CHỈNH</p><AmendmentTable d={d} print /></div>}
      <p className="mt-3 text-xs italic">Bảng lập từ dữ liệu Conbase để kế toán nhập vào phần mềm HTKK / Thuế điện tử, ký số và nộp. Không phải tờ khai nộp trực tiếp cho cơ quan thuế.</p>
      <div className="mt-8 grid grid-cols-2 text-center">
        <div><p className="font-semibold">Người lập</p><p className="text-xs italic">(Ký, họ tên)</p></div>
        <div><p className="italic">…………, ngày …… tháng …… năm ……</p><p className="font-semibold">Người nộp thuế hoặc đại diện hợp pháp</p><p className="text-xs italic">(Ký, họ tên, đóng dấu)</p></div>
      </div>
    </PrintShell>
  );
}
