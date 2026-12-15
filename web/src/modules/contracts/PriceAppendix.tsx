import { useLayoutEffect, useState } from 'react';
import { Ban, Edit3, Plus, Send, Trash2 } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, Field, IconButton, Input, Modal, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { MaterialPicker } from '../../components/EntityPicker';
import { ApprovalCard, Info } from '../purchasing/shared';
import { contractApi } from '../../services/procurementApi';
import { HttpError } from '../../services/http';
import type { ContractDetail, PriceAppendixDetail, PriceAppendixInput } from '../../types/procurement';
import { fmtDate, fmtMoney, fmtNumber, fmtPercent, parseNumber } from '../../utils/format';
import { appendixStatus } from '../../utils/labels';
import { today } from '../purchasing/shared';


type Row = { key: number; materialId: number | null; label: string; uom: string; unitPrice: string; vatRate: string; maxQuantity: string; note: string };
let seq = 0;
const blank = (): Row => ({ key: ++seq, materialId: null, label: '', uom: '', unitPrice: '', vatRate: '', maxQuantity: '', note: '' });

/**
 * Price-adjustment appendix of a framework contract: new prices (and new materials) from an effective date, optionally a later expiry and a new ceiling.
 * Choosing a material already on the list fills in its current price so only the change needs typing.
 */
export function PriceAppendixDialog({ contract, appendix, open, onClose, onSaved }: {
  contract: ContractDetail; appendix?: PriceAppendixDetail; open: boolean; onClose: () => void; onSaved: (a: PriceAppendixDetail) => void;
}) {
  const [f, setF] = useState({ signedDate: '', effectiveDate: '', newExpiryDate: '', newCeiling: '', description: '' });
  const [rows, setRows] = useState<Row[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (appendix) {
      setF({ signedDate: appendix.signedDate ?? '', effectiveDate: appendix.effectiveDate ?? '', newExpiryDate: appendix.newExpiryDate ?? '',
        newCeiling: appendix.newCeiling != null ? String(appendix.newCeiling) : '', description: appendix.description ?? '' });
      setRows(appendix.items.map(x => ({ key: ++seq, materialId: x.materialId, label: `${x.materialCode} – ${x.materialName}`, uom: x.uomCode, unitPrice: String(x.unitPrice),
        vatRate: String(x.vatRate), maxQuantity: x.maxQuantity != null ? String(x.maxQuantity) : '', note: x.note ?? '' })));
    } else { setF({ signedDate: today(), effectiveDate: today(), newExpiryDate: '', newCeiling: '', description: '' }); setRows([blank()]); }
  }, [open, appendix]);

  const current = (materialId: number | null) => contract.priceItems?.find(p => p.materialId === materialId);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.effectiveDate) fe.effectiveDate = 'Nhập ngày áp dụng giá mới.';
    const filled = rows.filter(r => r.materialId || r.unitPrice);
    filled.forEach((r, i) => { if (!r.materialId) fe[`items[${i}].materialId`] = 'Chọn vật tư'; if (parseNumber(r.unitPrice) == null) fe[`items[${i}].unitPrice`] = 'Nhập đơn giá'; });
    if (filled.length === 0 && !f.newExpiryDate && !f.newCeiling) fe._ = 'Phụ lục phải điều chỉnh ít nhất một đơn giá, thời hạn hoặc hạn mức.';
    if (Object.keys(fe).length) { setErrs(fe); return; }
    setBusy(true); setErrs({});
    try {
      const body: PriceAppendixInput = {
        signedDate: f.signedDate || null, effectiveDate: f.effectiveDate || null, newExpiryDate: f.newExpiryDate || null, newCeiling: parseNumber(f.newCeiling),
        description: f.description.trim() || null, rowVersion: appendix?.rowVersion ?? null,
        items: filled.map(r => ({ materialId: r.materialId!, unitPrice: parseNumber(r.unitPrice) ?? 0, vatRate: parseNumber(r.vatRate) ?? 0, maxQuantity: parseNumber(r.maxQuantity), note: r.note.trim() || null })),
      };
      const saved = appendix ? await contractApi.updatePriceAppendix(appendix.id, body) : await contractApi.createPriceAppendix(contract.id, body);
      toast.success(appendix ? 'Đã cập nhật phụ lục.' : `Đã tạo phụ lục ${saved.appendixNo}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={onClose} size="xl" title={appendix ? `Sửa phụ lục ${appendix.appendixNo}` : `Lập phụ lục điều chỉnh giá – HĐ ${contract.contractNo}`}
      description="Giá mới áp dụng cho đơn hàng có ngày đặt từ ngày áp dụng, sau khi phụ lục được duyệt. Đơn đã duyệt giữ nguyên giá; đơn nháp lấy giá mới khi lưu lại."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-6">
        <Field label="Ngày ký" className="sm:col-span-2" error={errs.signedDate}><Input type="date" value={f.signedDate} onChange={e => setF({ ...f, signedDate: e.target.value })} /></Field>
        <Field label="Ngày áp dụng giá mới" required className="sm:col-span-2" error={errs.effectiveDate}><Input type="date" value={f.effectiveDate} onChange={e => setF({ ...f, effectiveDate: e.target.value })} /></Field>
        <Field label="Ngày hết hạn mới" className="sm:col-span-2" hint={`Hiện tại: ${fmtDate(contract.expiryDate) || 'không thời hạn'}`} error={errs.newExpiryDate}>
          <Input type="date" value={f.newExpiryDate} onChange={e => setF({ ...f, newExpiryDate: e.target.value })} /></Field>
        <Field label="Hạn mức mới (chưa VAT)" className="sm:col-span-2" hint={contract.frameworkCeiling != null ? `Hiện tại: ${fmtMoney(contract.frameworkCeiling, contract.currencyCode)}` : 'Hiện không giới hạn'} error={errs.newCeiling}>
          <Input inputMode="decimal" value={f.newCeiling} onChange={e => setF({ ...f, newCeiling: e.target.value })} /></Field>
        <Field label="Nội dung / căn cứ điều chỉnh" className="sm:col-span-4" error={errs.description}><Textarea rows={2} maxLength={2000} value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
      <div className="mb-2 mt-4 flex items-center justify-between"><h3 className="text-sm font-semibold">Đơn giá điều chỉnh</h3>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setRows(rs => [...rs, blank()])}>Thêm vật tư</Button></div>
      {errs.items && <Alert tone="danger" className="mb-2">{errs.items}</Alert>}
      <ol className="space-y-2">{rows.map((r, i) => {
        const upd = (p: Partial<Row>) => setRows(rs => rs.map(x => (x.key === r.key ? { ...x, ...p } : x)));
        const cur = current(r.materialId);
        return (
          <li key={r.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
            <Field label={`Vật tư ${i + 1}`} className="sm:col-span-4" error={errs[`items[${i}].materialId`]}
              hint={r.materialId ? (cur ? `Giá đang áp dụng ${fmtMoney(cur.unitPrice, contract.currencyCode)} · VAT ${fmtNumber(cur.vatRate)}%` : 'Vật tư mới bổ sung vào bảng giá') : undefined}>
              <MaterialPicker value={r.materialId} valueLabel={r.label} onChange={(id, l, it) => {
                const c = current(id);
                upd({ materialId: id, label: l ?? '', uom: c?.uomCode ?? (it?.extra as { baseUomCode?: string } | undefined)?.baseUomCode ?? '',
                  unitPrice: r.unitPrice || (c ? String(c.unitPrice) : ''), vatRate: r.vatRate || (c ? String(c.vatRate) : String(contract.vatRate)),
                  maxQuantity: r.maxQuantity || (c?.maxQuantity != null ? String(c.maxQuantity) : '') });
              }} />
            </Field>
            <Field label={`Đơn giá mới${r.uom ? ` / ${r.uom}` : ''}`} className="sm:col-span-2" error={errs[`items[${i}].unitPrice`]}><Input inputMode="decimal" value={r.unitPrice} onChange={e => upd({ unitPrice: e.target.value })} /></Field>
            <Field label="VAT (%)" className="sm:col-span-1" error={errs[`items[${i}].vatRate`]}><Input inputMode="decimal" value={r.vatRate} onChange={e => upd({ vatRate: e.target.value })} /></Field>
            <Field label="KL tối đa" className="sm:col-span-2" error={errs[`items[${i}].maxQuantity`]}><Input inputMode="decimal" value={r.maxQuantity} onChange={e => upd({ maxQuantity: e.target.value })} /></Field>
            <Field label="Ghi chú" className="sm:col-span-2" error={errs[`items[${i}].note`]}><Input value={r.note} maxLength={500} onChange={e => upd({ note: e.target.value })} /></Field>
            <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa vật tư ${i + 1}`} onClick={() => setRows(rs => rs.filter(x => x.key !== r.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
          </li>);
      })}</ol>
    </Modal>
  );
}

/** One price appendix: old → new prices, terms changed, actions by status and its approval. */
export function PriceAppendixView({ a, contract, canManage, onChanged }: { a: PriceAppendixDetail; contract: ContractDetail; canManage: boolean; onChanged: (a: PriceAppendixDetail) => void }) {
  const [dlg, setDlg] = useState<'edit' | 'submit' | 'cancel' | null>(null);
  const draft = a.status === 'DRAFT';
  // once approved the contract already carries the new terms: show them, not "x → x"
  const applied = a.status === 'APPROVED';
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title={<span className="flex items-center gap-2">Phụ lục {a.appendixNo}<LabelBadge map={appendixStatus} status={a.status} /></span>}
          subtitle={a.description ?? undefined}
          actions={canManage && draft && <>
            <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>
            <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Trình duyệt</Button>
            <Button size="sm" variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button></>} />
        <CardBody>
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Info label="Ngày ký">{fmtDate(a.signedDate)}</Info>
            <Info label="Áp dụng từ">{fmtDate(a.effectiveDate)}</Info>
            <Info label="Thời hạn">{a.newExpiryDate ? <>{applied ? 'Đến' : <>{fmtDate(a.contractExpiryDate)} →</>} <b>{fmtDate(a.newExpiryDate)}</b></> : 'Không đổi'}</Info>
            <Info label="Hạn mức">{a.newCeiling != null ? <>{applied ? 'Thành' : <>{a.contractCeiling != null ? fmtMoney(a.contractCeiling, a.currencyCode) : 'Không giới hạn'} →</>} <b>{fmtMoney(a.newCeiling, a.currencyCode)}</b></> : 'Không đổi'}</Info>
            {a.cancelReason && <Info label="Lý do hủy">{a.cancelReason}</Info>}
            <Info label="Người lập">{a.createdByName}</Info>
          </dl>
        </CardBody>
        {a.items.length > 0 && (
          <div className="relative overflow-x-auto border-t border-line"><table className="w-full text-left text-sm">
            <caption className="sr-only">Đơn giá điều chỉnh của phụ lục {a.appendixNo}</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2 text-right">Giá cũ</th><th className="px-4 py-2 text-right">Giá mới</th>
              <th className="px-4 py-2 text-right">Chênh lệch</th><th className="px-4 py-2 text-right">VAT</th><th className="px-4 py-2 text-right">KL tối đa</th><th className="px-4 py-2 text-right">Đã đặt</th><th className="px-4 py-2">Ghi chú</th></tr></thead>
            <tbody className="divide-y divide-line">{a.items.map(x => {
              const diff = x.oldUnitPrice != null ? x.unitPrice - x.oldUnitPrice : null;
              return (
                <tr key={x.id}><td className="px-4 py-2"><span className="font-mono text-xs">{x.materialCode}</span> {x.materialName}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{x.oldUnitPrice != null ? fmtMoney(x.oldUnitPrice, a.currencyCode) : <span className="text-ink-muted">Mới bổ sung</span>}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right font-medium tabular-nums">{fmtMoney(x.unitPrice, a.currencyCode)} / {x.uomCode}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{diff == null ? '—' : <>{diff > 0 ? '+' : ''}{fmtMoney(diff, a.currencyCode)}{x.oldUnitPrice ? ` (${fmtPercent((diff / x.oldUnitPrice) * 100)})` : ''}</>}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{x.oldVatRate != null && x.oldVatRate !== x.vatRate ? `${fmtNumber(x.oldVatRate)}% → ` : ''}{fmtNumber(x.vatRate)}%</td>
                  <td className="px-4 py-2 text-right tabular-nums">{x.maxQuantity != null ? fmtNumber(x.maxQuantity) : '—'}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(x.orderedQuantity)}</td>
                  <td className="px-4 py-2 text-xs">{x.note}</td></tr>);
            })}</tbody>
          </table></div>)}
      </Card>
      {(a.workflowInstanceId || a.status !== 'DRAFT') && <ApprovalCard type="CONTRACT_APPENDIX" id={a.id} title={`Phê duyệt phụ lục ${a.appendixNo}`} />}
      <PriceAppendixDialog contract={contract} appendix={a} open={dlg === 'edit'} onClose={() => setDlg(null)} onSaved={onChanged} />
      <ConfirmDialog open={dlg === 'submit'} onClose={() => setDlg(null)} title={`Trình duyệt phụ lục ${a.appendixNo}`} confirmLabel="Trình duyệt"
        message="Phụ lục được gửi theo quy trình CONTRACT_APPENDIX. Khi được duyệt, đơn giá mới áp dụng cho đơn hàng đặt từ ngày áp dụng; thời hạn và hạn mức hợp đồng được cập nhật."
        onConfirm={async () => { onChanged(await contractApi.submitPriceAppendix(a.id)); toast.success('Đã trình duyệt phụ lục.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title={`Hủy phụ lục ${a.appendixNo}`} confirmLabel="Hủy phụ lục" tone="danger" requireReason
        message="Phụ lục nháp bị hủy không còn hiệu lực. Thao tác được ghi nhật ký."
        onConfirm={async r => { onChanged(await contractApi.cancelPriceAppendix(a.id, r ?? '')); toast.success('Đã hủy phụ lục.'); }} />
    </div>
  );
}
