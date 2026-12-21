import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Calculator, Plus, RefreshCw, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Field, IconButton, Input, Modal, PageLoader, toast } from '../../../design-system';
import { estLibraryApi } from '../../../services/estLibraryApi';
import { HttpError } from '../../../services/http';
import type { PriceBuildUpDto, PriceSetDto } from '../../../types/estLibrary';
import { fmtDateTime, fmtMoney, fmtNumber } from '../../../utils/format';
import { errText, LegalDocSelect, ResourcePicker } from './LibraryShared';
import { buildUpAllowed, emptyBuildUp, fromBuildUp, newCrew, toBuildUpInput, type BuildUpForm } from './priceBuildUpModel';

/**
 * Giá ca máy và đơn giá nhân công tính từ số liệu của doanh nghiệp (D4-01): nguyên giá, khấu hao, sửa chữa, nhiên liệu, thợ điều khiển, chi phí khác
 * cho một ca máy; lương đầu vào × hệ số cấp bậc + phụ cấp cho một ngày công. Máy chủ tính và ghi giá vào bộ giá (kỳ giá của bộ); không có giá trị nào
 * điền sẵn.
 */
export function PriceBuildUpCard({ set, canManage }: { set: PriceSetDto; canManage: boolean }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['est-priceset', set.id, 'build-ups'], queryFn: () => estLibraryApi.buildUps(set.id) });
  const [form, setForm] = useState<BuildUpForm | null>(null);
  const [editing, setEditing] = useState(false);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const allowed = buildUpAllowed(set);
  const editable = canManage && allowed;
  const rows = q.data ?? [];
  if (!allowed && rows.length === 0 && !q.isLoading) return null;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['est-priceset', set.id] }); qc.invalidateQueries({ queryKey: ['est-pricesets'] }); };
  const open = (f: BuildUpForm, edit: boolean) => { setForm(f); setEditing(edit); setErrs({}); setErr(undefined); };
  const save = async () => {
    if (!form) return;
    const { input, errors } = toBuildUpInput(form);
    if (!input) { setErrs(errors); return; }
    setBusy(true); setErrs({}); setErr(undefined);
    try { await estLibraryApi.saveBuildUp(set.id, form.resourceId!, input); toast.success('Đã tính và ghi giá vào bộ giá.'); setForm(null); refresh(); }
    catch (e) { if (e instanceof HttpError) setErrs(e.fieldErrors); setErr(errText(e)); } finally { setBusy(false); }
  };
  const remove = async (b: PriceBuildUpDto) => {
    setBusy(true);
    try { await estLibraryApi.deleteBuildUp(set.id, b.resourceId); toast.success('Đã xóa bảng tính – đơn giá trong bộ giá giữ nguyên.'); refresh(); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  const recompute = async () => {
    setBusy(true);
    try { await estLibraryApi.recomputeBuildUps(set.id); toast.success('Đã tính lại theo giá hiện tại của bộ giá.'); refresh(); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  const stale = rows.filter(r => r.stale).length;
  const F = (k: keyof BuildUpForm, label: string, hint?: string, required = false) => (
    <Field label={label} hint={hint} required={required} error={errs[k as string]}>
      <Input inputMode="decimal" value={form![k] as string} disabled={!editable} onChange={e => setForm({ ...form!, [k]: e.target.value })} />
    </Field>
  );
  return (
    <Card className="mt-4">
      <CardHeader title="Giá ca máy và đơn giá nhân công tính từ số liệu doanh nghiệp"
        subtitle="Máy chủ tính giá theo số liệu doanh nghiệp nhập và ghi vào bộ giá này (áp dụng theo kỳ giá của bộ). Giá nhiên liệu và nhân công điều khiển lấy trong cùng bộ giá."
        actions={editable && <div className="flex flex-wrap gap-2">
          {rows.length > 0 && <Button size="sm" variant="secondary" icon={<RefreshCw className="h-4 w-4" />} loading={busy} onClick={recompute}>Tính lại</Button>}
          <Button size="sm" variant="secondary" icon={<Calculator className="h-4 w-4" />} onClick={() => open(emptyBuildUp('MACHINE'), false)}>Tính giá ca máy</Button>
          <Button size="sm" variant="secondary" icon={<Calculator className="h-4 w-4" />} onClick={() => open(emptyBuildUp('LABOR'), false)}>Tính đơn giá nhân công</Button>
        </div>} />
      {!allowed && <Alert tone="info" className="mx-4 mb-3">Chỉ bộ giá doanh nghiệp / nội bộ dự án ở trạng thái nháp, có ngày bắt đầu kỳ giá mới tính được giá ca máy, nhân công.</Alert>}
      {stale > 0 && <Alert tone="warning" className="mx-4 mb-3">{stale} bảng tính không còn khớp với giá trong bộ – bấm “Tính lại” trước khi phát hành.</Alert>}
      {q.isLoading ? <PageLoader /> : rows.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted">Chưa có bảng tính nào.</p> : (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[860px] text-left text-sm">
            <caption className="sr-only">Bảng tính giá ca máy và đơn giá nhân công</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              <th className="px-2 py-2">Tài nguyên</th><th className="px-2 py-2">Loại</th><th className="px-2 py-2 text-right">Khấu hao</th><th className="px-2 py-2 text-right">Sửa chữa</th>
              <th className="px-2 py-2 text-right">Nhiên liệu</th><th className="px-2 py-2 text-right">Thợ điều khiển</th><th className="px-2 py-2 text-right">Khác</th>
              <th className="px-2 py-2 text-right">Giá tính</th><th className="px-2 py-2">Tính lúc</th>{editable && <th className="px-2 py-2"><span className="sr-only">Thao tác</span></th>}</tr></thead>
            <tbody className="divide-y divide-line">{rows.map(b => {
              const part = (v: number | null) => (b.kind === 'MACHINE' && v != null ? fmtNumber(v) : '');
              return (
                <tr key={b.id} className={editable ? 'cursor-pointer hover:bg-slate-50' : undefined} onClick={editable ? () => open(fromBuildUp(b), true) : undefined}>
                  <td className="px-2 py-1"><span className="font-mono text-xs">{b.resourceCode}</span> {b.resourceName}
                    {b.stale && <span title={b.staleReason ?? undefined}><Badge tone="warning" className="ml-1">cần tính lại</Badge></span>}</td>
                  <td className="px-2 py-1">{b.kind === 'MACHINE' ? 'Ca máy' : 'Nhân công'}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{part(b.depreciationCost)}</td><td className="px-2 py-1 text-right tabular-nums">{part(b.repairCost)}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{part(b.fuelCost)}</td><td className="px-2 py-1 text-right tabular-nums">{part(b.operatorCost)}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{part(b.otherCost)}</td>
                  <td className="px-2 py-1 text-right font-medium tabular-nums">{fmtMoney(b.unitPrice, set.currencyCode)}
                    {b.currentPrice != null && b.currentPrice !== b.unitPrice && <span className="block text-xs text-warning">trong bộ: {fmtNumber(b.currentPrice)}</span>}</td>
                  <td className="px-2 py-1 text-xs text-ink-muted">{fmtDateTime(b.computedAt)}</td>
                  {editable && <td className="px-2 py-1" onClick={e => e.stopPropagation()}><IconButton label={`Xóa bảng tính ${b.resourceName}`} onClick={() => remove(b)}><Trash2 className="h-4 w-4" /></IconButton></td>}
                </tr>);
            })}</tbody>
          </table>
        </div>)}

      {form && <Modal open onClose={() => !busy && setForm(null)} size="lg" title={form.kind === 'MACHINE' ? 'Tính giá ca máy' : 'Tính đơn giá nhân công'}
        description="Nhập số liệu của doanh nghiệp – hệ thống không điền sẵn tỷ lệ, hệ số hay mức lương. Giá tính được ghi vào bộ giá này."
        footer={<><Button variant="secondary" onClick={() => setForm(null)} disabled={busy}>Hủy</Button><Button loading={busy} onClick={save}>Tính và lưu</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={form.kind === 'MACHINE' ? 'Máy thi công' : 'Loại nhân công (cấp bậc)'} required error={errs.resourceId ?? errs.kind} className="sm:col-span-2">
            {editing ? <Input value={form.resourceLabel ?? ''} readOnly />
              : <ResourcePicker type={form.kind === 'MACHINE' ? 'EQUIPMENT' : 'LABOR'} value={form.resourceId} valueLabel={form.resourceLabel}
                  onChange={(id, label) => setForm({ ...form, resourceId: id, resourceLabel: label })} />}</Field>
          {form.kind === 'MACHINE' ? <>
            {F('originalPrice', 'Nguyên giá máy (đồng)', undefined, true)}
            {F('salvageValue', 'Giá trị thu hồi (đồng)', 'Để trống nếu không có.')}
            {F('depreciationPct', 'Tỷ lệ khấu hao năm (%)', undefined, true)}
            {F('repairPct', 'Tỷ lệ chi phí sửa chữa năm (%)', undefined, true)}
            {F('otherPct', 'Tỷ lệ chi phí khác năm (%)', undefined, true)}
            {F('shiftsPerYear', 'Số ca làm việc trong năm', undefined, true)}
            {F('fuelAuxCoef', 'Hệ số nhiên liệu phụ', 'Bắt buộc khi máy có khai báo nhiên liệu/ca trong danh mục tài nguyên; giá nhiên liệu lấy trong bộ giá này.')}
            <div className="sm:col-span-2">
              <p className="mb-1 text-sm font-medium">Thợ điều khiển máy (đơn giá lấy trong bộ giá này)</p>
              {errs.crew && <p className="text-xs text-danger" role="alert">{errs.crew}</p>}
              {form.crew.map((c, i) => (
                <div key={c.k} className="mb-2 flex items-start gap-2">
                  <div className="flex-1"><ResourcePicker type="LABOR" value={c.laborResourceId} valueLabel={c.label} invalid={!!errs[`crew[${i}].laborResourceId`]}
                    onChange={(id, label) => setForm({ ...form, crew: form.crew.map((x, k) => (k === i ? { ...x, laborResourceId: id, label } : x)) })} />
                    {errs[`crew[${i}].laborResourceId`] && <p className="text-xs text-danger" role="alert">{errs[`crew[${i}].laborResourceId`]}</p>}</div>
                  <div className="w-28"><Input aria-label={`Số người/ca thợ ${i + 1}`} inputMode="decimal" placeholder="người/ca" value={c.quantity}
                    onChange={e => setForm({ ...form, crew: form.crew.map((x, k) => (k === i ? { ...x, quantity: e.target.value } : x)) })} />
                    {errs[`crew[${i}].quantity`] && <p className="text-xs text-danger" role="alert">{errs[`crew[${i}].quantity`]}</p>}</div>
                  <IconButton label={`Bỏ thợ ${i + 1}`} onClick={() => setForm({ ...form, crew: form.crew.filter((_, k) => k !== i) })}><Trash2 className="h-4 w-4" /></IconButton>
                </div>))}
              <Button size="sm" variant="ghost" icon={<Plus className="h-4 w-4" />} onClick={() => setForm({ ...form, crew: [...form.crew, newCrew()] })}>Thêm thợ điều khiển</Button>
            </div>
          </> : <>
            {F('baseWage', 'Mức lương đầu vào (đồng/tháng)', undefined, true)}
            {F('gradeCoef', 'Hệ số lương cấp bậc', undefined, true)}
            {F('allowancePct', 'Phụ cấp (% lương cấp bậc)', 'Để trống nếu không có.')}
            {F('allowanceAmount', 'Phụ cấp (đồng/tháng)', 'Để trống nếu không có.')}
            {F('workingDays', 'Số ngày công trong tháng', undefined, true)}
          </>}
          <Field label="Văn bản căn cứ" error={errs.legalDocumentId}><LegalDocSelect value={form.legalDocumentId} onChange={v => setForm({ ...form, legalDocumentId: v })} /></Field>
          <Field label="Ghi chú" error={errs.note}><Input value={form.note} maxLength={500} onChange={e => setForm({ ...form, note: e.target.value })} /></Field>
        </div>
      </Modal>}
    </Card>
  );
}
