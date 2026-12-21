import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Eye, FileBarChart } from 'lucide-react';
import { Alert, Badge, Button, Field, Input, Modal, PageLoader, Select, cx, toast } from '../../design-system';
import { estimateApi } from '../../services/commercialApi';
import { analysisApi, calcTemplateApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import type { BoqDetail, EstimateDto } from '../../types/commercial';
import type { CalcVariableDto, EstimateCalcInput, EstimateCalcPreview } from '../../types/estimation';
import { fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { estimateType } from '../../utils/labels';

/** Lines whose formula reads RATE take a rate (%) for the calculation. */
export const usesRate = (formula: string) => /\bRATE\b/i.test(formula);

/**
 * The body sent to the server, or the field errors. A cost summary template declared by the enterprise must be chosen (Q5): no rate is prefilled or
 * assumed here – a rate left empty is the template's own, a line without one is refused by the server (RATE_MISSING).
 */
export function estimateBody(boqId: number, estimateType: string, templateId: number | null, rateLines: { lineCode: string }[],
  rates: Record<string, string>, variables: Pick<CalcVariableDto, 'variableCode' | 'variableName' | 'valueKind' | 'isRequired'>[] = [],
  values: Record<string, string> = {}): { body: EstimateCalcInput | null; errors: Record<string, string> } {
  if (templateId == null) return { body: null, errors: { calcTemplateId: 'Chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo.' } };
  const r: Record<string, number> = {};
  const bad: Record<string, string> = {};
  for (const l of rateLines) {
    const t = (rates[l.lineCode] ?? '').trim();
    if (!t) continue;
    const v = parseNumber(t);
    if (v == null) bad[`rates.${l.lineCode}`] = 'Tỷ lệ không phải là số.'; else r[l.lineCode] = v;
  }
  // D4-01: the inputs the template declares – nothing is prefilled; a required one left empty is refused here (and on the server)
  const vals: Record<string, number> = {};
  for (const v of variables) {
    const t = (values[v.variableCode] ?? '').trim();
    if (!t) { if (v.isRequired || v.valueKind === 'INDEX') bad[`values.${v.variableCode}`] = `Nhập ${v.variableName.toLowerCase()}.`; continue; }
    const n = parseNumber(t);
    if (n == null) bad[`values.${v.variableCode}`] = 'Giá trị không phải là số.';
    else if (v.valueKind === 'INDEX' ? n <= 0 : n < 0) bad[`values.${v.variableCode}`] = v.valueKind === 'INDEX' ? 'Chỉ số giá phải lớn hơn 0.' : 'Giá trị không được âm.';
    else vals[v.variableCode] = n;
  }
  if (Object.keys(bad).length) return { body: null, errors: bad };
  return { body: { boqId, estimateType, overheadPct: 0, profitPct: 0, vatPct: 0, calcTemplateId: templateId, rates: Object.keys(r).length ? r : null,
    ...(variables.length ? { values: vals } : {}) }, errors: {} };
}

/** Đơn vị nhập của biến đầu vào. */
export const variableKindLabel: Record<string, string> = { AMOUNT: 'Số tiền', INDEX: 'Chỉ số giá', PERCENT: 'Tỷ lệ %', NUMBER: 'Số' };

/**
 * Lập dự toán từ BOQ (docs/19 §5.7): an active cost summary template declared by the enterprise (required – the former prefilled 6,5 / 5,5 / 8 %
 * are gone), whose rates can be filled or overridden for this estimate. The preview is computed on the server from the saved BOQ, next to the latest
 * estimate.
 */
export function EstimateCalcDialog({ boq, open, onClose }: { boq: BoqDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ estimateType: boq.tenderPackageId ? 'TENDER' : 'BUDGET', templateId: '' });
  const [rates, setRates] = useState<Record<string, string>>({});
  const [values, setValues] = useState<Record<string, string>>({});
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [pv, setPv] = useState<EstimateCalcPreview | null>(null);
  const list = useQuery({ queryKey: ['calc-templates-active'], queryFn: () => calcTemplateApi.list({ status: 'ACTIVE', pageSize: 200 }), enabled: open });
  const tid = f.templateId ? Number(f.templateId) : null;
  const tpl = useQuery({ queryKey: ['calc-template', tid], queryFn: () => calcTemplateApi.get(tid!), enabled: open && tid != null });
  const templates = (list.data?.items ?? []).filter(t => !t.isCompat);
  const rateLines = tid != null ? (tpl.data?.lines ?? []).filter(l => usesRate(l.formula)) : [];
  const variables = tid != null ? (tpl.data?.variables ?? []) : [];

  const body = (): EstimateCalcInput | null => {
    const { body: b, errors } = estimateBody(boq.id, f.estimateType, tid, rateLines, rates, variables, values);
    if (!b) { setErrs(errors); return null; }
    return b;
  };
  const fail = (e: unknown) => { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); };
  const preview = async () => {
    const b = body(); if (!b) return;
    setBusy(true); setErrs({});
    try { setPv(await analysisApi.calculatePreview(boq.id, b)); } catch (e) { setPv(null); fail(e); } finally { setBusy(false); }
  };
  const save = async () => {
    const b = body(); if (!b) return;
    setBusy(true); setErrs({});
    try {
      await estimateApi.create(b);
      qc.invalidateQueries({ queryKey: ['boq', boq.id] }); toast.success('Đã lập dự toán – chờ người khác phê duyệt.'); onClose();
    } catch (e) { fail(e); } finally { setBusy(false); }
  };
  const change = (patch: Partial<typeof f>) => { setF({ ...f, ...patch }); setPv(null); };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Lập dự toán từ BOQ"
      description="Chọn mẫu tổng hợp kinh phí do doanh nghiệp khai báo; tỷ lệ lấy theo mẫu hoặc nhập cho lần tính này. Kết quả do máy chủ tính từ BOQ đã lưu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        <Button variant="secondary" icon={<Eye className="h-4 w-4" />} loading={busy && !pv} onClick={preview}>Xem trước</Button>
        <Button loading={busy} onClick={save}>Lập dự toán</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại dự toán" error={errs.estimateType}><Select value={f.estimateType} onChange={e => change({ estimateType: e.target.value })}>
          {Object.entries(estimateType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Mẫu tổng hợp kinh phí" required error={errs.calcTemplateId}><Select value={f.templateId} onChange={e => { change({ templateId: e.target.value }); setRates({}); setValues({}); }}>
          <option value="">— Chọn mẫu —</option>
          {templates.map(t => <option key={t.id} value={t.id}>{t.templateCode} v{t.versionNo} – {t.templateName}</option>)}</Select></Field>
        {list.isSuccess && templates.length === 0 && <Alert tone="warning" className="sm:col-span-2">Chưa có mẫu tổng hợp kinh phí đang áp dụng – khai báo mẫu (danh mục Mẫu tổng hợp kinh phí) trước khi lập dự toán.</Alert>}
        {tid == null ? null : tpl.isLoading ? <PageLoader /> : rateLines.map(l => (
          <Field key={l.lineCode} label={`${l.lineName} (%)`} error={errs[`rates.${l.lineCode}`]}
            hint={l.ratePct == null ? 'Mẫu chưa có tỷ lệ – bắt buộc nhập.' : `Mẫu: ${fmtNumber(l.ratePct)}% – để trống để dùng tỷ lệ của mẫu.`}>
            <Input inputMode="decimal" value={rates[l.lineCode] ?? ''} placeholder={l.ratePct == null ? '' : String(l.ratePct).replace('.', ',')}
              onChange={e => { setRates({ ...rates, [l.lineCode]: e.target.value }); setPv(null); }} />
          </Field>))}
        {tid != null && !tpl.isLoading && variables.map(v => (
          <Field key={`v-${v.variableCode}`} label={`${v.variableName} (${variableKindLabel[v.valueKind] ?? v.valueKind})`} required={v.isRequired || v.valueKind === 'INDEX'}
            error={errs[`values.${v.variableCode}`]} hint={v.note ?? (v.isRequired || v.valueKind === 'INDEX' ? 'Doanh nghiệp nhập – bắt buộc.' : 'Để trống nếu không có (tính là 0).')}>
            <Input inputMode="decimal" aria-label={v.variableName} value={values[v.variableCode] ?? ''}
              onChange={e => { setValues({ ...values, [v.variableCode]: e.target.value }); setPv(null); }} />
          </Field>))}
      </div>
      {pv ? <CalcPreviewTable pv={pv} currency={boq.currencyCode} /> : (
        <p className="mt-4 rounded-lg bg-slate-50 p-3 text-sm text-ink-muted">Chi phí trực tiếp {fmtMoney(boq.totalAmount, boq.currencyCode)} · bấm “Xem trước” để xem bảng tổng hợp kinh phí và so với dự toán gần nhất.</p>
      )}
    </Modal>
  );
}

function CalcPreviewTable({ pv, currency }: { pv: EstimateCalcPreview; currency: string }) {
  const hasBefore = pv.lines.some(l => l.before != null);
  return (
    <div className="mt-4">
      <p className="mb-2 text-sm">Mẫu <b>{pv.templateName}</b>{pv.isCompat && <Badge tone="neutral" className="ml-1">tương thích</Badge>}
        {pv.previousEstimateNo && <> · so với <b>{pv.previousEstimateNo}</b>{pv.previousIsStale && <Badge tone="warning" className="ml-1">lập trên nội dung BOQ cũ</Badge>}</>}</p>
      <p className="mb-2 text-xs text-ink-muted">Đầu vào: {Object.entries(pv.inputs).map(([k, v]) => `${k} ${fmtNumber(v)}`).join(' · ')}</p>
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <caption className="sr-only">Bảng tổng hợp kinh phí xem trước</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className="px-2 py-2">Khoản</th><th className="px-2 py-2">Công thức</th><th className="px-2 py-2 text-right">Tỷ lệ</th><th className="px-2 py-2 text-right">Giá trị</th>
            {hasBefore && <><th className="px-2 py-2 text-right">Trước</th><th className="px-2 py-2 text-right">Chênh lệch</th></>}</tr></thead>
          <tbody className="divide-y divide-line">{pv.lines.filter(l => l.isVisible).map(l => (
            <tr key={l.lineCode}>
              <td className="px-2 py-1"><span className="font-mono text-xs">{l.lineCode}</span> {l.lineName}</td>
              <td className="px-2 py-1 font-mono text-xs">{l.formula}</td>
              <td className="px-2 py-1 text-right tabular-nums">{l.ratePct == null ? '' : `${fmtNumber(l.ratePct)}%`}</td>
              <td className="px-2 py-1 text-right tabular-nums">{fmtNumber(l.amount)}</td>
              {hasBefore && <><td className="px-2 py-1 text-right tabular-nums text-ink-muted">{l.before == null ? '—' : fmtNumber(l.before)}</td>
                <td className={cx('px-2 py-1 text-right tabular-nums', (l.delta ?? 0) > 0 ? 'text-danger' : (l.delta ?? 0) < 0 ? 'text-emerald-700' : '')}>{l.delta == null ? '—' : fmtNumber(l.delta)}</td></>}
            </tr>))}</tbody>
          <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={3} className="px-2 py-2 text-right">Tổng dự toán</td>
            <td className="px-2 py-2 text-right tabular-nums">{fmtMoney(pv.total, currency)}</td>
            {hasBefore && <><td className="px-2 py-2 text-right tabular-nums text-ink-muted">{pv.previousTotal == null ? '—' : fmtNumber(pv.previousTotal)}</td>
              <td className="px-2 py-2 text-right tabular-nums">{pv.previousTotal == null ? '—' : fmtNumber(pv.total - pv.previousTotal)}</td></>}</tr></tfoot>
        </table>
      </div>
    </div>
  );
}

/** Bảng tổng hợp kinh phí of one estimate, and its comparison with another estimate of the same BOQ family. */
export function EstimateCostDialog({ estimate, others, currency, onClose }: { estimate: EstimateDto; others: EstimateDto[]; currency: string; onClose: () => void }) {
  const [otherId, setOtherId] = useState('');
  const lines = useQuery({ queryKey: ['estimate-cost-lines', estimate.id], queryFn: () => estimateApi.costLines(estimate.id) });
  const cmp = useQuery({ queryKey: ['estimate-compare', estimate.id, otherId], queryFn: () => estimateApi.compare(estimate.id, Number(otherId)), enabled: !!otherId });
  const s = lines.data;
  return (
    <Modal open onClose={onClose} size="lg" title={`Tổng hợp kinh phí · ${estimate.estimateNo}`}
      description={s ? `Mẫu: ${s.templateName}${s.isLegacy ? ' – dự toán lập trước khi có mẫu, các khoản được dựng lại theo công thức tương thích.' : ''}` : undefined}
      footer={<><Link to={`/estimates/${estimate.id}`} className="inline-flex h-9 items-center gap-1.5 rounded-lg px-3 text-sm font-medium text-primary hover:bg-primary/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-primary/40">
        <FileBarChart className="h-4 w-4" aria-hidden />Báo cáo, tài nguyên &amp; xuất file</Link>
        <Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      {lines.isLoading || !s ? (lines.error ? <Alert tone="danger">{lines.error instanceof Error ? lines.error.message : String(lines.error)}</Alert> : <PageLoader />) : (
        <>
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <caption className="sr-only">Các khoản chi phí của dự toán</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-2 py-2">Khoản</th><th className="px-2 py-2">Công thức</th><th className="px-2 py-2 text-right">Tỷ lệ</th><th className="px-2 py-2 text-right">Giá trị</th></tr></thead>
              <tbody className="divide-y divide-line">{s.lines.filter(l => l.isVisible).map(l => (
                <tr key={l.lineCode}><td className="px-2 py-1"><span className="font-mono text-xs">{l.lineCode}</span> {l.lineName}</td><td className="px-2 py-1 font-mono text-xs">{l.formula}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{l.ratePct == null ? '' : `${fmtNumber(l.ratePct)}%`}</td><td className="px-2 py-1 text-right tabular-nums">{fmtNumber(l.amount)}</td></tr>))}</tbody>
              <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={3} className="px-2 py-2 text-right">Tổng dự toán</td><td className="px-2 py-2 text-right tabular-nums">{fmtMoney(s.total, currency)}</td></tr></tfoot>
            </table>
          </div>
          {others.length > 0 && <div className="mt-4">
            <Field label="So sánh với dự toán"><Select value={otherId} onChange={e => setOtherId(e.target.value)}>
              <option value="">— Chọn —</option>{others.map(o => <option key={o.id} value={o.id}>{o.estimateNo} · {fmtNumber(o.totalAmount)}</option>)}</Select></Field>
            {cmp.error && <Alert tone="danger" className="mt-2">{cmp.error instanceof Error ? cmp.error.message : String(cmp.error)}</Alert>}
            {cmp.data && <div className="mt-2 overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">So sánh hai dự toán theo khoản</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-2 py-2">Khoản</th><th className="px-2 py-2 text-right">{cmp.data.a.estimateNo}</th>
                <th className="px-2 py-2 text-right">{cmp.data.b.estimateNo}</th><th className="px-2 py-2 text-right">Chênh lệch</th></tr></thead>
              <tbody className="divide-y divide-line">{cmp.data.lines.map(l => (
                <tr key={l.lineCode}><td className="px-2 py-1"><span className="font-mono text-xs">{l.lineCode}</span> {l.lineName}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{l.amountA == null ? '—' : fmtNumber(l.amountA)}{l.rateA != null && <span className="block text-xs text-ink-muted">{fmtNumber(l.rateA)}%</span>}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{l.amountB == null ? '—' : fmtNumber(l.amountB)}{l.rateB != null && <span className="block text-xs text-ink-muted">{fmtNumber(l.rateB)}%</span>}</td>
                  <td className={cx('px-2 py-1 text-right tabular-nums', l.delta > 0 ? 'text-danger' : l.delta < 0 ? 'text-emerald-700' : '')}>{fmtNumber(l.delta)}</td></tr>))}</tbody>
              <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={3} className="px-2 py-2 text-right">Chênh lệch tổng (B − A)</td><td className="px-2 py-2 text-right tabular-nums">{fmtNumber(cmp.data.deltaTotal)}</td></tr></tfoot>
            </table></div>}
          </div>}
        </>
      )}
    </Modal>
  );
}
