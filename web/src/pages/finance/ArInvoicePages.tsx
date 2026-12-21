import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { Ban, BookCheck, Edit3, FileClock, FilePlus2, FileSpreadsheet, FileText, Percent, Plus, Receipt, Replace, SlidersHorizontal, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { ProjectPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { Can } from '../../components/Can';
import { useListState } from '../../hooks/useListState';
import { useCan } from '../../hooks/usePermission';
import { Info, today } from '../../modules/purchasing/shared';
import { Figures, Money } from '../../modules/finance/shared';
import { useFinAction } from '../../modules/finance/hooks';
import {
  arInvoiceFormErrors, emptyLine, headroom, invoiceLabel, lineAmount, linesBody, lineTotals, lineVat, MAX_LINES, netOf, rateCodeOf, VAT_CODES, vatOf,
  type ArDocKind, type ArInvoiceForm, type ArKind, type ArLineForm,
} from '../../modules/finance/arInvoices';
import { arInvoiceApi, claimApi } from '../../services/financeApi';
import { contractApi } from '../../services/procurementApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ArInvoiceDetail, ArInvoiceLineDto, ArInvoiceListItem, UninvoicedClaim } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { arInvoiceDocKind, arInvoiceKind, arInvoiceStatus, receivableStatus, vatRateCode } from '../../utils/labels';
import { ProcessMapButton, DocumentTraceButton } from '../../modules/processCenter/ProcessButtons';

const INVOICEABLE_CONTRACT = ['ACTIVE', 'SUSPENDED', 'COMPLETED', 'LIQUIDATED', 'TERMINATED'];
const INVOICEABLE_CLAIM = ['SUBMITTED', 'CERTIFIED'];

// ------------------------------------------------------------------ form
const emptyForm = (kind: ArKind = 'CONTRACT'): ArInvoiceForm => ({
  kind, docKind: 'ORIGINAL', projectId: null, partnerId: null, contractId: null, claimId: null, series: '', no: '', date: today(), due: '', desc: '',
  lines: [emptyLine()], reason: '', agreement: '',
});

const toLineForm = (l: ArInvoiceLineDto): ArLineForm => ({
  desc: l.description, uom: l.uomName ?? '', qty: l.quantity != null ? String(l.quantity) : '', price: l.unitPrice != null ? String(l.unitPrice) : '',
  amount: String(l.amount), rate: l.vatRateCode, vat: l.vatRateCode === 'KHAC' ? String(l.vatAmount) : '',
});

/** Lines of the invoice: VAT computed for 5 / 8 / 10 %, typed for KHAC; amount = quantity × price when both are typed. */
function LinesEditor({ lines, adjustment, errs, onChange }: {
  lines: ArLineForm[]; adjustment: boolean; errs: Record<string, string>; onChange: (lines: ArLineForm[], clear: string[]) => void;
}) {
  const setLine = (i: number, p: Partial<ArLineForm>, keys: string[]) =>
    onChange(lines.map((l, j) => (j === i ? { ...l, ...p } : l)), [...keys.map(k => `lines.${i}.${k}`), 'lines']);
  const t = lineTotals(lines);
  return (
    <div className="space-y-3 sm:col-span-2">
      <div className="flex items-center justify-between gap-2">
        <h3 className="text-sm font-medium">Hàng hóa, dịch vụ{adjustment && <span className="font-normal text-ink-muted"> – số âm là điều chỉnh giảm</span>}</h3>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={lines.length >= MAX_LINES}
          onClick={() => onChange([...lines, emptyLine(lines[lines.length - 1]?.rate ?? '10')], ['lines'])}>Thêm dòng</Button>
      </div>
      {errs.lines && <p role="alert" className="text-sm font-medium text-danger">{errs.lines}</p>}
      {lines.map((l, i) => {
        const e = (k: string) => errs[`lines.${i}.${k}`];
        const computed = l.qty.trim() !== '' && l.price.trim() !== '';
        const amount = lineAmount(l);
        const vat = lineVat(l);
        return (
          <fieldset key={i} className="rounded-lg border border-line p-3">
            <legend className="px-1 text-sm font-medium">Dòng {i + 1}</legend>
            <div className="grid gap-3 sm:grid-cols-6">
              <Field label="Tên hàng hóa, dịch vụ" required error={e('description')} className="sm:col-span-4">
                <Input value={l.desc} maxLength={500} onChange={x => setLine(i, { desc: x.target.value }, ['description'])} />
              </Field>
              <Field label="Đơn vị tính" error={e('uomName')} className="sm:col-span-2">
                <Input value={l.uom} maxLength={50} onChange={x => setLine(i, { uom: x.target.value }, ['uomName'])} />
              </Field>
              <Field label="Số lượng" error={e('quantity')}>
                <Input inputMode="decimal" value={l.qty} onChange={x => setLine(i, { qty: x.target.value }, ['quantity', 'amount'])} />
              </Field>
              <Field label="Đơn giá" error={e('unitPrice')} className="sm:col-span-2">
                <Input inputMode="decimal" value={l.price} onChange={x => setLine(i, { price: x.target.value }, ['unitPrice', 'amount'])} />
              </Field>
              <Field label="Thành tiền" required error={e('amount')} className="sm:col-span-3" hint={computed ? 'Số lượng × đơn giá' : undefined}>
                <Input inputMode="numeric" value={computed ? (amount != null ? String(amount) : '') : l.amount} readOnly={computed}
                  onChange={x => setLine(i, { amount: x.target.value }, ['amount', 'vatAmount'])} />
              </Field>
              <Field label="Thuế suất" className="sm:col-span-3">
                <Select value={l.rate} onChange={x => setLine(i, { rate: x.target.value }, ['vatAmount'])}>
                  {VAT_CODES.map(c => <option key={c} value={c}>{vatRateCode[c]}</option>)}
                </Select>
              </Field>
              <Field label="Tiền thuế" error={e('vatAmount')} className="sm:col-span-2" hint={l.rate === 'KHAC' ? undefined : 'Tính theo thuế suất'}>
                <Input inputMode="numeric" value={l.rate === 'KHAC' ? l.vat : (vat != null ? String(vat) : '')} readOnly={l.rate !== 'KHAC'}
                  onChange={x => setLine(i, { vat: x.target.value }, ['vatAmount'])} />
              </Field>
              <div className="flex items-end justify-end">
                <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} disabled={lines.length === 1} aria-label={`Xóa dòng ${i + 1}`}
                  onClick={() => onChange(lines.filter((_, j) => j !== i), ['lines'])}>Xóa</Button>
              </div>
            </div>
          </fieldset>
        );
      })}
      <dl className="grid gap-1 rounded-lg bg-surface-muted p-3 text-sm sm:grid-cols-3" aria-live="polite">
        <div><dt className="text-ink-muted">Tiền hàng (chưa VAT)</dt><dd className="font-medium tabular-nums">{fmtMoney(t.subtotal)}</dd></div>
        <div><dt className="text-ink-muted">Tiền thuế GTGT</dt><dd className="font-medium tabular-nums">{fmtMoney(t.vat)}</dd></div>
        <div><dt className="text-ink-muted">Tổng thanh toán</dt><dd className="font-semibold tabular-nums">{fmtMoney(t.total)}</dd></div>
      </dl>
    </div>
  );
}

/**
 * New / edit invoice. With `derive`, a draft adjustment or replacement of a posted invoice: customer, project, contract and claim are the original's;
 * a replacement starts from the original's lines, an adjustment from one empty line.
 */
function ArInvoiceFormDialog({ open, onClose, initial, prefill, derive, onSaved }: {
  open: boolean; onClose: () => void; initial?: ArInvoiceDetail; prefill?: UninvoicedClaim | null;
  derive?: { kind: 'ADJUSTMENT' | 'REPLACEMENT'; original: ArInvoiceDetail } | null; onSaved?: (x: ArInvoiceDetail) => void;
}) {
  const [f, setF] = useState<ArInvoiceForm>(emptyForm);
  const [labels, setLabels] = useState<{ project: string | null; partner: string | null; contract?: string | null; claim?: string | null }>({ project: null, partner: null });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const a = useFinAction(onClose);
  const origin = derive?.original ?? null;
  const docKind: ArDocKind = derive?.kind ?? (initial?.invoiceKind as ArDocKind | undefined) ?? 'ORIGINAL';
  const derived = docKind !== 'ORIGINAL';
  const originalLabel = origin ? invoiceLabel(origin.invoiceSeries, origin.invoiceNo)
    : initial?.originalNo ? invoiceLabel(initial.originalSeries, initial.originalNo) : null;
  const originalDate = origin?.invoiceDate ?? initial?.originalDate ?? null;
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined); setErrs({});
    if (initial) {
      setF({ kind: initial.contractId ? 'CONTRACT' : 'OTHER', docKind, projectId: initial.projectId, partnerId: initial.partnerId, contractId: initial.contractId,
        claimId: initial.paymentClaimId, series: initial.invoiceSeries ?? '', no: initial.invoiceNo, date: initial.invoiceDate, due: initial.dueDate ?? '',
        desc: initial.description ?? '', lines: initial.lines.length ? initial.lines.map(toLineForm) : [emptyLine()],
        reason: initial.adjustmentReason ?? '', agreement: initial.agreementRef ?? '' });
      setLabels({ project: `${initial.projectCode} – ${initial.projectName}`, partner: initial.partnerName, contract: initial.contractNo, claim: initial.claimNo });
    } else if (origin) {
      setF({ kind: origin.contractId ? 'CONTRACT' : 'OTHER', docKind, projectId: origin.projectId, partnerId: origin.partnerId, contractId: origin.contractId,
        claimId: origin.paymentClaimId, series: origin.invoiceSeries ?? '', no: '', date: today(), due: '', desc: origin.description ?? '',
        lines: docKind === 'REPLACEMENT' && origin.lines.length ? origin.lines.map(toLineForm) : [emptyLine(origin.lines[0]?.vatRateCode ?? '10')],
        reason: '', agreement: '' });
      setLabels({ project: `${origin.projectCode} – ${origin.projectName}`, partner: origin.partnerName, contract: origin.contractNo, claim: origin.claimNo });
    } else if (prefill) {
      const rate = rateCodeOf(prefill.remaining, vatOf(prefill.remaining, prefill.vatRate));
      setF({ ...emptyForm('CONTRACT'), projectId: prefill.projectId, partnerId: prefill.partnerId, contractId: prefill.contractId, claimId: prefill.claimId,
        desc: `Giá trị khối lượng hoàn thành đợt ${prefill.periodNo} – HĐ ${prefill.contractNo}`,
        lines: [{ ...emptyLine(rate), desc: `Giá trị khối lượng hoàn thành đợt ${prefill.periodNo} – HĐ ${prefill.contractNo}`, amount: String(prefill.remaining),
          vat: rate === 'KHAC' ? String(vatOf(prefill.remaining, prefill.vatRate)) : '' }] });
      setLabels({ project: prefill.projectCode, partner: prefill.partnerName, contract: `${prefill.contractNo} – ${prefill.partnerName}`, claim: `${prefill.claimNo} – đợt ${prefill.periodNo}` });
    } else {
      setF(emptyForm()); setLabels({ project: null, partner: null });
    }
  }, [open, initial, prefill, origin]); // eslint-disable-line react-hooks/exhaustive-deps

  /** Edits a field and clears the errors of what was edited (and the general message). */
  const set = (p: Partial<ArInvoiceForm>, errKeys: string[] = []) => {
    setF(x => ({ ...x, ...p }));
    setErrs(e => Object.fromEntries(Object.entries(e).filter(([k]) => !errKeys.includes(k))));
  };
  const editable = open && !derived;
  const contracts = useQuery({
    queryKey: ['contracts', 'ar-invoice', f.projectId], enabled: editable && f.kind === 'CONTRACT' && !!f.projectId,
    queryFn: () => contractApi.list({ projectId: f.projectId!, direction: 'REVENUE', pageSize: 100 }),
  });
  const claims = useQuery({
    queryKey: ['claims', 'ar-invoice', f.contractId], enabled: editable && f.kind === 'CONTRACT' && !!f.contractId,
    queryFn: () => claimApi.list({ contractId: f.contractId!, direction: 'RECEIVABLE', pageSize: 100 }),
  });
  const contractOptions = (contracts.data?.items ?? []).filter(c => INVOICEABLE_CONTRACT.includes(c.status) || c.id === f.contractId);
  const claimOptions = (claims.data?.items ?? []).filter(c => INVOICEABLE_CLAIM.includes(c.status) || c.id === f.claimId);
  // the preselected contract / claim (edit or "invoice this claim") stays shown while the lists load
  const pinContract = f.contractId != null && !contractOptions.some(c => c.id === f.contractId) && labels.contract;
  const pinClaim = f.claimId != null && !claimOptions.some(c => c.id === f.claimId) && labels.claim;

  const save = () => {
    const fe = arInvoiceFormErrors({ ...f, docKind }, today(), originalDate);
    setErrs(fe);
    if (Object.keys(fe).length) return;
    const t = lineTotals(f.lines);
    const body = {
      projectId: f.projectId!, partnerId: f.partnerId!, contractId: f.kind === 'CONTRACT' ? f.contractId : null, paymentClaimId: f.kind === 'CONTRACT' ? f.claimId : null,
      invoiceSeries: f.series.trim() || null, invoiceNo: f.no.trim(), invoiceDate: f.date, subtotalAmount: t.subtotal, vatAmount: t.vat, dueDate: f.due || null,
      description: f.desc.trim() || null, rowVersion: initial?.rowVersion ?? null, lines: linesBody(f.lines),
      adjustmentReason: derived ? f.reason.trim() : null, agreementRef: derived ? f.agreement.trim() || null : null,
    };
    const call = initial ? arInvoiceApi.update(initial.id, body)
      : origin && docKind === 'ADJUSTMENT' ? arInvoiceApi.adjust(origin.id, body)
        : origin ? arInvoiceApi.replace(origin.id, body) : arInvoiceApi.create(body);
    const done = initial ? 'Đã cập nhật hóa đơn.' : docKind === 'ADJUSTMENT' ? 'Đã lập hóa đơn điều chỉnh nháp.' : docKind === 'REPLACEMENT' ? 'Đã lập hóa đơn thay thế nháp.' : 'Đã lập hóa đơn nháp.';
    void a.run(() => call, done).then(x => x && onSaved?.(x));
  };
  const title = initial ? `Sửa ${arInvoiceDocKind[docKind].toLowerCase()} ${invoiceLabel(initial.invoiceSeries, initial.invoiceNo)}`
    : docKind === 'ADJUSTMENT' ? `Lập hóa đơn điều chỉnh cho ${originalLabel}` : docKind === 'REPLACEMENT' ? `Lập hóa đơn thay thế cho ${originalLabel}` : 'Lập hóa đơn bán ra';
  const description = docKind === 'ADJUSTMENT'
    ? 'Nhập phần chênh lệch: số dương là điều chỉnh tăng, số âm là điều chỉnh giảm. Khách hàng, dự án, hợp đồng theo hóa đơn gốc.'
    : docKind === 'REPLACEMENT'
      ? 'Hóa đơn thay thế mang đầy đủ nội dung đúng. Khi ghi sổ, hóa đơn gốc chuyển sang "Đã bị thay thế"; với bán hàng khác, công nợ và doanh thu của hóa đơn gốc được hủy / đảo.'
      : 'Hóa đơn theo hợp đồng chủ đầu tư không tạo thêm công nợ (công nợ đã có từ hồ sơ thanh toán, tạm ứng) và không vượt giá trị hồ sơ / hợp đồng. Hóa đơn bán hàng, dịch vụ khác tạo công nợ phải thu khi ghi sổ.';
  return (
    <Modal open={open} onClose={onClose} size="xl" title={title} description={description}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy bỏ</Button><Button loading={a.busy} onClick={save}>Lưu nháp</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        {derived ? (
          <dl className="grid gap-3 rounded-lg bg-surface-muted p-3 text-sm sm:col-span-2 sm:grid-cols-2">
            <Info label={docKind === 'ADJUSTMENT' ? 'Điều chỉnh cho hóa đơn' : 'Thay thế cho hóa đơn'}>{originalLabel}{originalDate ? ` ngày ${fmtDate(originalDate)}` : ''}</Info>
            <Info label="Khách hàng">{labels.partner}</Info>
            <Info label="Dự án">{labels.project}</Info>
            <Info label="Hợp đồng">{labels.contract ?? 'Bán hàng, dịch vụ khác'}{labels.claim ? ` · ${labels.claim}` : ''}</Info>
          </dl>
        ) : (
          <>
            <fieldset className="sm:col-span-2">
              <legend className="mb-2 text-sm font-medium">Loại hóa đơn</legend>
              <div className="flex flex-wrap gap-4 text-sm">
                {(['CONTRACT', 'OTHER'] as const).map(k => (
                  <label key={k} className="flex min-h-11 items-center gap-2">
                    <input type="radio" name="ar-kind" checked={f.kind === k} disabled={!!initial}
                      onChange={() => { set({ kind: k, contractId: null, claimId: null, partnerId: null }, ['contractId', 'partnerId', 'paymentClaimId']); setLabels(l => ({ ...l, partner: null })); }} />
                    {arInvoiceKind[k]}
                  </label>
                ))}
              </div>
            </fieldset>
            <Field label="Dự án" required error={errs.projectId}>
              <ProjectPicker value={f.projectId} valueLabel={labels.project} invalid={!!errs.projectId}
                onChange={(id, l) => { set({ projectId: id, contractId: null, claimId: null, ...(f.kind === 'CONTRACT' ? { partnerId: null } : {}) }, ['projectId', 'contractId']); setLabels(x => ({ ...x, project: l, ...(f.kind === 'CONTRACT' ? { partner: null } : {}) })); }} />
            </Field>
            {f.kind === 'CONTRACT' ? (
              <Field label="Hợp đồng chủ đầu tư" required error={errs.contractId} hint={labels.partner ? `Khách hàng: ${labels.partner}` : undefined}>
                <Select value={f.contractId ?? ''} disabled={!f.projectId} invalid={!!errs.contractId}
                  onChange={e => {
                    const c = contractOptions.find(x => x.id === Number(e.target.value));
                    set({ contractId: c?.id ?? null, partnerId: c?.partnerId ?? null, claimId: null }, ['contractId', 'partnerId', 'paymentClaimId']);
                    setLabels(x => ({ ...x, partner: c?.partnerName ?? null, contract: c ? `${c.contractNo} – ${c.partnerName}` : null, claim: null }));
                  }}>
                  <option value="">{contracts.isFetching ? 'Đang tải…' : '— Chọn hợp đồng —'}</option>
                  {pinContract && <option value={f.contractId!}>{pinContract}</option>}
                  {contractOptions.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.partnerName} · {fmtCompactMoney(c.currentValue)}</option>)}
                </Select>
              </Field>
            ) : (
              <Field label="Khách hàng" required error={errs.partnerId}>
                <PartnerPicker role="CUSTOMER" value={f.partnerId} valueLabel={labels.partner} invalid={!!errs.partnerId}
                  onChange={(id, l) => { set({ partnerId: id }, ['partnerId']); setLabels(x => ({ ...x, partner: l })); }} />
              </Field>
            )}
            {f.kind === 'CONTRACT' && (
              <Field label="Hồ sơ thanh toán" className="sm:col-span-2" error={errs.paymentClaimId}
                hint="Tùy chọn. Chọn hồ sơ để theo dõi phần đã xuất hóa đơn của từng đợt; tổng tiền hàng của các hóa đơn không vượt giá trị khối lượng của hồ sơ.">
                <Select value={f.claimId ?? ''} disabled={!f.contractId} onChange={e => set({ claimId: e.target.value ? Number(e.target.value) : null }, ['paymentClaimId'])}>
                  <option value="">— Không theo hồ sơ (tạm ứng, quyết toán…) —</option>
                  {pinClaim && <option value={f.claimId!}>{pinClaim}</option>}
                  {claimOptions.map(c => <option key={c.id} value={c.id}>{c.claimNo} – đợt {c.periodNo} – giá trị {fmtMoney(c.grossAmount)} chưa VAT</option>)}
                </Select>
              </Field>
            )}
          </>
        )}
        <Field label="Ký hiệu hóa đơn" error={errs.invoiceSeries} hint="VD: 1C26TAA"><Input value={f.series} maxLength={20} invalid={!!errs.invoiceSeries} onChange={e => set({ series: e.target.value }, ['invoiceSeries', 'invoiceNo'])} /></Field>
        <Field label="Số hóa đơn" required error={errs.invoiceNo}><Input value={f.no} maxLength={50} invalid={!!errs.invoiceNo} onChange={e => set({ no: e.target.value }, ['invoiceNo'])} /></Field>
        <Field label="Ngày hóa đơn" required error={errs.invoiceDate}><Input type="date" max={today()} min={originalDate ?? undefined} value={f.date} invalid={!!errs.invoiceDate} onChange={e => set({ date: e.target.value }, ['invoiceDate', 'dueDate'])} /></Field>
        <Field label="Hạn thanh toán" error={errs.dueDate} hint={f.kind === 'OTHER' ? 'Hạn của công nợ phải thu; mặc định 30 ngày' : 'Để tham khảo; hạn thu theo hồ sơ thanh toán'}>
          <Input type="date" min={f.date || undefined} value={f.due} invalid={!!errs.dueDate} onChange={e => set({ due: e.target.value }, ['dueDate'])} />
        </Field>
        {derived && <>
          <Field label={docKind === 'ADJUSTMENT' ? 'Lý do điều chỉnh' : 'Lý do thay thế'} required error={errs.adjustmentReason}>
            <Input value={f.reason} maxLength={1000} invalid={!!errs.adjustmentReason} onChange={e => set({ reason: e.target.value }, ['adjustmentReason'])} />
          </Field>
          <Field label="Văn bản thỏa thuận với người mua" error={errs.agreementRef} hint="Số / ngày biên bản điều chỉnh, thay thế (nếu có)">
            <Input value={f.agreement} maxLength={200} onChange={e => set({ agreement: e.target.value }, ['agreementRef'])} />
          </Field>
        </>}
        <LinesEditor lines={f.lines} adjustment={docKind === 'ADJUSTMENT'} errs={errs}
          onChange={(lines, clear) => set({ lines }, clear)} />
        <Field label="Diễn giải" className="sm:col-span-2" error={errs.description}><Textarea value={f.desc} maxLength={1000} onChange={e => set({ desc: e.target.value }, ['description'])} /></Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
function UninvoicedCard({ projectId, canManage, onInvoice }: { projectId?: number; canManage: boolean; onInvoice: (c: UninvoicedClaim) => void }) {
  const q = useQuery({ queryKey: ['ar-invoices', 'uninvoiced', projectId], queryFn: () => arInvoiceApi.uninvoiced(projectId) });
  if (!q.data?.length) return null;
  return (
    <Card className="mb-4">
      <CardHeader title="Hồ sơ đã được chủ đầu tư xác nhận, chưa xuất đủ hóa đơn" subtitle="Giá trị khối lượng (chưa VAT) trừ tiền hàng của các hóa đơn đã ghi sổ cho hồ sơ." />
      <ul className="divide-y divide-line">
        {q.data.map(c => (
          <li key={c.claimId} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
            <div className="min-w-0">
              <p className="font-medium"><Link to={`/payment-claims/${c.claimId}`} className="text-primary hover:underline">{c.claimNo}</Link> · đợt {c.periodNo} · HĐ {c.contractNo}</p>
              <p className="truncate text-ink-muted">{c.partnerName} · {c.projectCode}{c.certifiedDate ? ` · xác nhận ${fmtDate(c.certifiedDate)}` : ''}</p>
            </div>
            <div className="flex items-center gap-3">
              <div className="text-right"><p className="tabular-nums font-medium">{fmtMoney(c.remaining)}</p>
                <p className="text-xs text-ink-muted">còn phải xuất / {fmtMoney(c.grossAmount)}</p></div>
              {canManage && <Button size="sm" variant="secondary" icon={<FilePlus2 className="h-4 w-4" />} onClick={() => onInvoice(c)}
                aria-label={`Lập hóa đơn cho hồ sơ ${c.claimNo}`}>Lập hóa đơn</Button>}
            </div>
          </li>
        ))}
      </ul>
    </Card>
  );
}

export default function ArInvoiceListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['ar-invoices', params], queryFn: () => arInvoiceApi.list(params), placeholderData: keepPreviousData });
  const filter = { projectId: params.projectId, kind: params.kind, from: params.from, to: params.to, partnerId: params.partnerId };
  const sum = useQuery({ queryKey: ['ar-invoices', 'summary', filter], queryFn: () => arInvoiceApi.summary(filter), placeholderData: keepPreviousData });
  const [dlg, setDlg] = useState<{ prefill: UninvoicedClaim | null } | null>(null);
  const canManage = useCan(P.fin.receivableManage);
  const projectId = params.projectId ? Number(params.projectId) : undefined;
  const columns: Column<ArInvoiceListItem>[] = [
    { key: 'no', header: 'Hóa đơn', sortKey: 'invoiceNo', cell: r => <div><p className="font-medium text-primary">{invoiceLabel(r.invoiceSeries, r.invoiceNo)}</p>
      <p className="text-xs text-ink-muted">{fmtDate(r.invoiceDate)}{r.invoiceKind !== 'ORIGINAL' ? ` · ${arInvoiceDocKind[r.invoiceKind]}` : ''}</p></div> },
    { key: 'cus', header: 'Khách hàng', sortKey: 'partnerName', cell: r => <div className="max-w-xs"><p className="truncate">{r.partnerName}</p>
      <p className="truncate text-xs text-ink-muted">{r.projectCode}{r.contractNo ? ` · HĐ ${r.contractNo}` : ' · Bán khác'}{r.claimNo ? ` · ${r.claimNo}` : ''}</p></div> },
    { key: 'sub', header: 'Tiền hàng', align: 'right', cell: r => <Money v={r.subtotalAmount} />, hideBelow: 'lg' },
    { key: 'vat', header: 'VAT', align: 'right', cell: r => <Money v={r.vatAmount} />, hideBelow: 'lg' },
    { key: 'total', header: 'Tổng tiền', sortKey: 'totalAmount', align: 'right', cell: r => <Money v={r.totalAmount} /> },
    { key: 'rc', header: 'Công nợ', cell: r => r.receivableNo ?? (r.contractId ? <span className="text-ink-muted">Theo hợp đồng</span> : '—'), hideBelow: 'xl' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => <LabelBadge map={arInvoiceStatus} status={r.status} dot /> },
  ];
  const s = sum.data;
  return (
    <>
      <PageHeader title="Hóa đơn bán ra"
        subtitle="Hóa đơn GTGT xuất cho chủ đầu tư và khách hàng. Hóa đơn theo hợp đồng chủ đầu tư chỉ ghi nhận VAT đầu ra và phần đã xuất hóa đơn – công nợ phải thu đã có từ hồ sơ thanh toán. Hóa đơn bán hàng, dịch vụ khác tạo công nợ phải thu khi ghi sổ."
        actions={<><ProcessMapButton module="acceptance" />{<>
          <Button variant="secondary" icon={<FileSpreadsheet className="h-4 w-4" />} onClick={() => nav('/ar-invoices/vat-register')}>Bảng kê thuế GTGT đầu ra</Button>
          <Can perm={P.fin.receivableManage}><Button icon={<FilePlus2 className="h-4 w-4" />} onClick={() => setDlg({ prefill: null })}>Lập hóa đơn</Button></Can>
        </>}</>} />
      {s && (
        <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Tiền hàng đã ghi sổ" value={fmtCompactMoney(s.postedSubtotal)} hint={`${s.posted.toLocaleString('vi-VN')} hóa đơn · ${fmtMoney(s.postedSubtotal)}`} icon={<Receipt className="h-5 w-5" />} />
          <StatCard label="Thuế GTGT đầu ra" value={fmtCompactMoney(s.postedVat)} hint={fmtMoney(s.postedVat)} icon={<Percent className="h-5 w-5" />} tone="info" />
          <StatCard label="Hóa đơn nháp" value={s.drafts.toLocaleString('vi-VN')} hint="Chưa ghi sổ" icon={<FileClock className="h-5 w-5" />} tone={s.drafts ? 'warning' : 'success'} />
          <StatCard label="Chưa xuất hóa đơn" value={fmtCompactMoney(s.uninvoicedAmount)} hint={`${s.uninvoicedClaims} hồ sơ đã xác nhận · ${fmtMoney(s.uninvoicedAmount)}`}
            icon={<FileText className="h-5 w-5" />} tone={s.uninvoicedClaims ? 'warning' : 'success'} />
        </div>
      )}
      <UninvoicedCard projectId={projectId} canManage={canManage} onInvoice={c => setDlg({ prefill: c })} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm số hóa đơn, khách hàng, hợp đồng, hồ sơ…" label="Tìm hóa đơn bán ra" />
          <Select aria-label="Lọc theo loại hóa đơn" value={(params.kind as string) ?? ''} onChange={e => update({ kind: e.target.value })} className="lg:w-56">
            <option value="">Mọi loại</option>{Object.entries(arInvoiceKind).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
          </Select>
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-40">
            <option value="">Mọi trạng thái</option>{Object.entries(arInvoiceStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày hóa đơn" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày hóa đơn" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
          {q.data && <p className="text-sm text-ink-muted lg:ml-auto">{q.data.total.toLocaleString('vi-VN')} hóa đơn</p>}
        </div>
        <DataTable caption="Danh sách hóa đơn bán ra" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/ar-invoices/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<Receipt className="h-6 w-6" />} title="Chưa có hóa đơn bán ra" />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{invoiceLabel(r.invoiceSeries, r.invoiceNo)}</p><LabelBadge map={arInvoiceStatus} status={r.status} /></div>
              <p className="truncate text-sm">{r.partnerName}</p>
              <p className="truncate text-xs text-ink-muted">{fmtDate(r.invoiceDate)}{r.invoiceKind !== 'ORIGINAL' ? ` · ${arInvoiceDocKind[r.invoiceKind]}` : ''} · {r.projectCode}{r.contractNo ? ` · HĐ ${r.contractNo}` : ' · Bán khác'}</p>
              <p className="text-sm"><Money v={r.totalAmount} /></p>
            </div>
          )} />
      </Card>
      <ArInvoiceFormDialog open={!!dlg} prefill={dlg?.prefill} onClose={() => setDlg(null)} onSaved={x => nav(`/ar-invoices/${x.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
function LinesCard({ i }: { i: ArInvoiceDetail }) {
  return (
    <Card className="mt-4">
      <CardHeader title="Hàng hóa, dịch vụ" subtitle={i.invoiceKind === 'ADJUSTMENT' ? 'Số âm là điều chỉnh giảm.' : undefined} />
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">Dòng hàng của hóa đơn</caption>
          <thead className="bg-surface-muted text-left text-xs uppercase text-ink-muted">
            <tr><th scope="col" className="px-4 py-2">STT</th><th scope="col" className="px-4 py-2">Tên hàng hóa, dịch vụ</th>
              <th scope="col" className="hidden px-4 py-2 md:table-cell">ĐVT</th><th scope="col" className="hidden px-4 py-2 text-right md:table-cell">Số lượng</th>
              <th scope="col" className="hidden px-4 py-2 text-right md:table-cell">Đơn giá</th><th scope="col" className="px-4 py-2 text-right">Thành tiền</th>
              <th scope="col" className="px-4 py-2">Thuế suất</th><th scope="col" className="px-4 py-2 text-right">Tiền thuế</th></tr>
          </thead>
          <tbody className="divide-y divide-line">
            {i.lines.map(l => (
              <tr key={l.id}>
                <td className="px-4 py-2 tabular-nums">{l.lineNo}</td><td className="px-4 py-2">{l.description}</td>
                <td className="hidden px-4 py-2 md:table-cell">{l.uomName}</td>
                <td className="hidden px-4 py-2 text-right tabular-nums md:table-cell">{l.quantity != null ? l.quantity.toLocaleString('vi-VN') : ''}</td>
                <td className="hidden px-4 py-2 text-right tabular-nums md:table-cell">{l.unitPrice != null ? l.unitPrice.toLocaleString('vi-VN') : ''}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.amount)}</td>
                <td className="px-4 py-2">{l.vatRateCode === 'KHAC' ? 'Khác' : vatRateCode[l.vatRateCode]?.replace(/ \(.*\)$/, '') ?? l.vatRateCode}</td>
                <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(l.vatAmount)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Card>
  );
}

function RelatedCard({ i }: { i: ArInvoiceDetail }) {
  if (!i.related.length) return null;
  const net = netOf(i);
  return (
    <Card className="mt-4">
      <CardHeader title="Hóa đơn điều chỉnh / thay thế" subtitle={net.adjustments
        ? `Sau ${net.adjustments} hóa đơn điều chỉnh đã ghi sổ: tiền hàng ${fmtMoney(net.subtotal)}, thuế ${fmtMoney(net.vat)}, tổng ${fmtMoney(net.total)}.` : undefined} />
      <ul className="divide-y divide-line">
        {i.related.map(r => (
          <li key={r.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm sm:px-6">
            <div className="min-w-0">
              <p className="font-medium"><Link to={`/ar-invoices/${r.id}`} className="text-primary hover:underline">{invoiceLabel(r.invoiceSeries, r.invoiceNo)}</Link>
                {' · '}{arInvoiceDocKind[r.invoiceKind]} · {fmtDate(r.invoiceDate)}</p>
              {r.adjustmentReason && <p className="truncate text-ink-muted">{r.adjustmentReason}</p>}
            </div>
            <div className="flex items-center gap-3"><span className="whitespace-nowrap tabular-nums">{fmtMoney(r.totalAmount)}</span>
              <LabelBadge map={arInvoiceStatus} status={r.status} /></div>
          </li>
        ))}
      </ul>
    </Card>
  );
}

export function ArInvoiceDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['ar-invoice', id], queryFn: () => arInvoiceApi.get(id) });
  const [dlg, setDlg] = useState<null | 'edit' | 'post' | 'cancel' | 'ADJUSTMENT' | 'REPLACEMENT'>(null);
  const act = useFinAction();
  const label = q.data ? invoiceLabel(q.data.invoiceSeries, q.data.invoiceNo) : undefined;
  useCrumb(`/ar-invoices/${id}`, label);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const i = q.data;
  const byContract = i.contractId != null;
  const room = headroom(i);
  const kind = i.invoiceKind as ArDocKind;
  const postedAdjustments = i.related.some(r => r.invoiceKind === 'ADJUSTMENT' && r.status === 'POSTED');
  const openReplacement = i.related.some(r => r.invoiceKind === 'REPLACEMENT' && r.status !== 'CANCELLED');
  const cancellable = i.status === 'DRAFT'
    || (i.status === 'POSTED' && kind !== 'REPLACEMENT' && !postedAdjustments && (byContract || !i.receivableReceived));
  const derivable = i.status === 'POSTED' && kind !== 'ADJUSTMENT';
  const replaceable = derivable && !postedAdjustments && !openReplacement;
  const originalLabel = i.originalNo ? invoiceLabel(i.originalSeries, i.originalNo) : null;
  const derivedDialog = dlg === 'ADJUSTMENT' || dlg === 'REPLACEMENT' ? { kind: dlg, original: i } : null;
  return (
    <>
      <PageHeader title={`${kind === 'ORIGINAL' ? 'Hóa đơn bán ra' : arInvoiceDocKind[kind]} ${label}`}
        meta={<><LabelBadge map={arInvoiceStatus} status={i.status} dot /><Badge>{arInvoiceKind[byContract ? 'CONTRACT' : 'OTHER']}</Badge></>}
        subtitle={<>{i.partnerName}{i.partnerTaxCode ? ` · MST ${i.partnerTaxCode}` : ''} · Dự án <Link to={`/projects/${i.projectId}`} className="text-primary hover:underline">{i.projectCode}</Link>
          {i.contractId && <> · HĐ <Link to={`/contracts/${i.contractId}`} className="text-primary hover:underline">{i.contractNo}</Link></>}</>}
        actions={<><DocumentTraceButton type="AR_INVOICE" id={id} />{i.canManage && <>
          {i.status === 'DRAFT' && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button icon={<BookCheck className="h-4 w-4" />} onClick={() => setDlg('post')}>Ghi sổ</Button></>}
          {derivable && <Button variant="secondary" icon={<SlidersHorizontal className="h-4 w-4" />} onClick={() => setDlg('ADJUSTMENT')}>Lập HĐ điều chỉnh</Button>}
          {replaceable && <Button variant="secondary" icon={<Replace className="h-4 w-4" />} onClick={() => setDlg('REPLACEMENT')}>Lập HĐ thay thế</Button>}
          {cancellable && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy hóa đơn</Button>}
        </>}</>} />
      {act.err && <Alert tone="danger" className="mb-4">{act.err}</Alert>}
      {i.status === 'CANCELLED' && <Alert tone="info" className="mb-4">Hóa đơn đã hủy{i.cancelReason ? `: ${i.cancelReason}` : '.'} Số hóa đơn không được dùng lại.</Alert>}
      {i.status === 'REPLACED' && (() => {
        const by = i.related.find(r => r.invoiceKind === 'REPLACEMENT' && r.status === 'POSTED');
        return <Alert tone="warning" className="mb-4">Hóa đơn đã bị thay thế{by ? <> bởi <Link to={`/ar-invoices/${by.id}`} className="font-medium underline">{invoiceLabel(by.invoiceSeries, by.invoiceNo)}</Link></> : ''}. Không còn được tính vào doanh thu, công nợ và bảng kê thuế.</Alert>;
      })()}
      {originalLabel && (
        <Alert tone="info" className="mb-4">
          {kind === 'ADJUSTMENT' ? 'Điều chỉnh cho' : 'Thay thế cho'} hóa đơn <Link to={`/ar-invoices/${i.originalInvoiceId}`} className="font-medium underline">{originalLabel}</Link>
          {i.originalDate ? ` ngày ${fmtDate(i.originalDate)}` : ''}. Lý do: {i.adjustmentReason}{i.agreementRef ? ` · Thỏa thuận: ${i.agreementRef}` : ''}
        </Alert>
      )}
      {i.status === 'POSTED' && !byContract && !!i.receivableReceived && kind !== 'REPLACEMENT' && (
        <Alert tone="info" className="mb-4">Công nợ của hóa đơn đã thu {fmtMoney(i.receivableReceived)} – không hủy hoặc thay thế được. Dùng hóa đơn điều chỉnh để sửa số tiền.</Alert>
      )}
      {i.status === 'POSTED' && postedAdjustments && (
        <Alert tone="info" className="mb-4">Hóa đơn đã có hóa đơn điều chỉnh ghi sổ – không hủy hoặc thay thế được; tiếp tục điều chỉnh nếu cần.</Alert>
      )}
      <div className="grid gap-4 lg:grid-cols-3">
        <Card><CardHeader title="Số tiền" /><CardBody>
          <Figures rows={[{ label: 'Tiền hàng (chưa VAT)', value: i.subtotalAmount }, { label: 'Thuế GTGT', value: i.vatAmount }, { label: 'Tổng thanh toán', value: i.totalAmount, strong: true }]} />
        </CardBody></Card>
        <Card className="lg:col-span-2"><CardBody><dl className="grid gap-4 sm:grid-cols-2">
          <Info label="Ngày hóa đơn">{fmtDate(i.invoiceDate)}</Info>
          <Info label="Hạn thanh toán">{fmtDate(i.dueDate)}</Info>
          <Info label="Hồ sơ thanh toán">{i.paymentClaimId ? <Link to={`/payment-claims/${i.paymentClaimId}`} className="text-primary hover:underline">{i.claimNo} – đợt {i.claimPeriodNo}</Link> : null}</Info>
          <Info label="Công nợ phải thu">{i.receivableId
            ? <span className="flex flex-wrap items-center gap-2"><Link to={`/receivables/${i.receivableId}`} className="text-primary hover:underline">{i.receivableNo}</Link>
              {i.receivableStatus && <LabelBadge map={receivableStatus} status={i.receivableStatus} />}</span>
            : byContract ? 'Theo hồ sơ thanh toán / tạm ứng của hợp đồng (không tạo thêm)'
              : kind === 'ADJUSTMENT' && i.totalAmount < 0 ? 'Giảm công nợ của hóa đơn gốc khi ghi sổ' : 'Tạo khi ghi sổ'}</Info>
          <Info label="Diễn giải">{i.description}</Info>
          <Info label="Người lập">{i.createdByName} · {fmtDateTime(i.createdAt)}</Info>
          {i.postedAt && <Info label="Ghi sổ">{i.postedByName} · {fmtDateTime(i.postedAt)}</Info>}
        </dl></CardBody></Card>
      </div>
      <LinesCard i={i} />
      <RelatedCard i={i} />
      {byContract && (
        <Card className="mt-4"><CardHeader title="Giá trị được xuất hóa đơn" subtitle="Tiền hàng chưa VAT; hóa đơn khác đã ghi sổ (không tính hóa đơn này)." /><CardBody>
          <div className="grid gap-6 sm:grid-cols-2">
            <Figures rows={[{ label: `Giá trị hợp đồng ${i.contractNo}`, value: i.contractValue }, { label: 'Đã xuất hóa đơn', value: i.contractInvoiced },
              { label: 'Còn được xuất', value: room.contract, strong: true }]} />
            {i.paymentClaimId && <Figures rows={[{ label: `Giá trị khối lượng ${i.claimNo}`, value: i.claimGross }, { label: 'Đã xuất hóa đơn', value: i.claimInvoiced },
              { label: 'Còn được xuất', value: room.claim, strong: true }]} />}
          </div>
        </CardBody></Card>
      )}
      <ArInvoiceFormDialog open={dlg === 'edit'} onClose={() => setDlg(null)} initial={i} />
      <ArInvoiceFormDialog open={!!derivedDialog} onClose={() => setDlg(null)} derive={derivedDialog} onSaved={x => nav(`/ar-invoices/${x.id}`)} />
      <ConfirmDialog open={dlg === 'post'} title="Ghi sổ hóa đơn bán ra" confirmLabel="Ghi sổ" onClose={() => setDlg(null)}
        message={postMessage(i)}
        onConfirm={() => arInvoiceApi.post(i.id).then(() => act.run(async () => null, 'Đã ghi sổ hóa đơn.'))} />
      <ConfirmDialog open={dlg === 'cancel'} title="Hủy hóa đơn bán ra" tone="danger" confirmLabel="Hủy hóa đơn" requireReason onClose={() => setDlg(null)}
        message={i.status === 'POSTED' && !byContract
          ? (kind === 'ADJUSTMENT' && i.totalAmount < 0 ? 'Công nợ của hóa đơn gốc được khôi phục và doanh thu điều chỉnh được đảo.'
            : 'Công nợ phải thu của hóa đơn bị hủy và doanh thu được đảo. Số hóa đơn vẫn giữ, không dùng lại.')
          : 'Số hóa đơn vẫn giữ, không dùng lại. Việc hủy hóa đơn điện tử với cơ quan thuế thực hiện ngoài hệ thống.'}
        onConfirm={r => arInvoiceApi.cancel(i.id, r).then(() => act.run(async () => null, 'Đã hủy hóa đơn.'))} />
    </>
  );
}

function postMessage(i: ArInvoiceDetail) {
  const byContract = i.contractId != null;
  const orig = i.originalNo ? invoiceLabel(i.originalSeries, i.originalNo) : '';
  if (i.invoiceKind === 'REPLACEMENT')
    return `Hóa đơn ${orig} chuyển sang "Đã bị thay thế".` + (byContract ? ' Không tạo thêm công nợ.'
      : ` Công nợ và doanh thu của ${orig} được hủy / đảo; tạo công nợ ${fmtMoney(i.totalAmount)} và doanh thu ${fmtMoney(i.subtotalAmount)} mới.`);
  if (i.invoiceKind === 'ADJUSTMENT')
    return byContract ? `Ghi nhận điều chỉnh ${fmtMoney(i.subtotalAmount)} tiền hàng cho hóa đơn ${orig}. Không thay đổi công nợ của hợp đồng.`
      : i.totalAmount < 0 ? `Giảm công nợ của hóa đơn ${orig} ${fmtMoney(-i.totalAmount)} (không thấp hơn số đã thu) và ghi giảm doanh thu ${fmtMoney(-i.subtotalAmount)}.`
        : `Tạo công nợ phải thu ${fmtMoney(i.totalAmount)} và ghi tăng doanh thu ${fmtMoney(i.subtotalAmount)}.`;
  return byContract
    ? 'Ghi nhận thuế GTGT đầu ra và phần đã xuất hóa đơn của hợp đồng. Không tạo thêm công nợ phải thu. Tổng hóa đơn không được vượt giá trị hồ sơ / hợp đồng.'
    : `Tạo công nợ phải thu ${fmtMoney(i.totalAmount)} và ghi doanh thu ${fmtMoney(i.subtotalAmount)} cho dự án.`;
}
