import { useLayoutEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { Alert, Button, Field, IconButton, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { MaterialPicker, ProjectPicker, type MaterialPick } from '../../components/EntityPicker';
import { materialApi, rfqApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { RfqDetail } from '../../types/commercial';
import { parseNumber } from '../../utils/format';
import { rfqType } from '../../utils/labels';

interface Line { key: number; materialId: number | null; materialLabel: string | null; description: string; specification: string; uomId: string; quantity: string }
let seq = 0;
const blank = (): Line => ({ key: ++seq, materialId: null, materialLabel: null, description: '', specification: '', uomId: '', quantity: '' });
/** ISO (UTC) → value for <input type="datetime-local"> in the user's local time. */
const toLocalInput = (iso: string) => { const d = new Date(iso); return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16); };

export function RfqFormDialog({ open, onClose, rfq, projectId, onSaved }: { open: boolean; onClose: () => void; rfq?: RfqDetail; projectId?: number; onSaved: (r: RfqDetail) => void }) {
  const qc = useQueryClient();
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const [f, setF] = useState({ projectId: null as number | null, projectLabel: null as string | null, title: '', rfqType: 'MATERIAL', deadline: '', deliveryLocation: '', terms: '' });
  const [lines, setLines] = useState<Line[]>([blank()]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    if (rfq) {
      setF({ projectId: rfq.projectId, projectLabel: `${rfq.projectCode} – ${rfq.projectName}`, title: rfq.title, rfqType: rfq.rfqType, deadline: toLocalInput(rfq.deadlineAt), deliveryLocation: rfq.deliveryLocation ?? '', terms: rfq.terms ?? '' });
      setLines(rfq.lines.map(l => ({ key: ++seq, materialId: l.materialId, materialLabel: l.materialId ? `${l.materialCode} – ${l.description}` : null, description: l.description, specification: l.specification ?? '', uomId: String(l.uomId), quantity: String(l.quantity) })));
    } else {
      const d = new Date(Date.now() + 3 * 86_400_000); d.setHours(17, 0, 0, 0);
      setF({ projectId: projectId ?? null, projectLabel: null, title: '', rfqType: 'MATERIAL', deadline: toLocalInput(d.toISOString()), deliveryLocation: '', terms: '' });
      setLines([blank()]);
    }
  }, [open, rfq, projectId]);
  const setLine = (key: number, patch: Partial<Line>) => setLines(ls => ls.map(l => (l.key === key ? { ...l, ...patch } : l)));

  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.projectId) fe.projectId = 'Chọn dự án.';
    if (!f.title.trim()) fe.title = 'Nhập tiêu đề.';
    if (!f.deadline) fe.deadlineAt = 'Chọn hạn nộp.';
    lines.forEach((l, i) => {
      if (!(parseNumber(l.quantity)! > 0)) fe[`lines[${i}].quantity`] = 'Số lượng > 0';
      if (!l.materialId && !l.description.trim()) fe[`lines[${i}].description`] = 'Chọn vật tư hoặc nhập mô tả';
      if (!l.materialId && !l.uomId) fe[`lines[${i}].uomId`] = 'Chọn ĐVT';
    });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        projectId: f.projectId!, title: f.title.trim(), rfqType: f.rfqType, deadlineAt: new Date(f.deadline).toISOString(), currencyCode: 'VND',
        deliveryLocation: f.deliveryLocation.trim() || null, terms: f.terms.trim() || null, rowVersion: rfq?.rowVersion ?? null,
        lines: lines.map(l => ({ materialId: l.materialId, description: l.description.trim() || null, specification: l.specification.trim() || null, uomId: l.uomId ? Number(l.uomId) : null, quantity: parseNumber(l.quantity)! })),
      };
      const saved = rfq ? await rfqApi.update(rfq.id, body) : await rfqApi.create(body);
      qc.invalidateQueries({ queryKey: ['rfqs'] }); toast.success(rfq ? 'Đã cập nhật yêu cầu báo giá.' : `Đã tạo ${saved.rfqNo}.`); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={rfq ? `Sửa ${rfq.rfqNo}` : 'Tạo yêu cầu báo giá'}
      description="Phiên báo giá được niêm phong: không ai (kể cả nội bộ) xem được giá trước khi người có quyền mở thầu sau hạn nộp."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Dự án" required error={errs.projectId} className="sm:col-span-2">
          <ProjectPicker openOnly value={f.projectId} valueLabel={f.projectLabel} onChange={(id, l) => setF({ ...f, projectId: id, projectLabel: l })} />
        </Field>
        <Field label="Tiêu đề" required error={errs.title} className="sm:col-span-2"><Input value={f.title} onChange={e => setF({ ...f, title: e.target.value })} maxLength={300} /></Field>
        <Field label="Loại" error={errs.rfqType}><Select value={f.rfqType} onChange={e => setF({ ...f, rfqType: e.target.value })}>{Object.entries(rfqType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Hạn nộp báo giá" required error={errs.deadlineAt}><Input type="datetime-local" value={f.deadline} onChange={e => setF({ ...f, deadline: e.target.value })} /></Field>
        <Field label="Địa điểm giao hàng" error={errs.deliveryLocation} className="sm:col-span-2"><Input value={f.deliveryLocation} onChange={e => setF({ ...f, deliveryLocation: e.target.value })} /></Field>
        <Field label="Điều kiện / yêu cầu" error={errs.terms} className="sm:col-span-2"><Textarea value={f.terms} onChange={e => setF({ ...f, terms: e.target.value })} /></Field>
      </div>
      <div className="mt-5">
        <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Danh mục hàng ({lines.length})</h3>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, blank()])}>Thêm dòng</Button></div>
        {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
        <ol className="space-y-3">{lines.map((l, i) => (
          <li key={l.key} className="rounded-lg border border-line p-3">
            <div className="grid gap-3 sm:grid-cols-12">
              <Field label={`Dòng ${i + 1} – vật tư`} className="sm:col-span-6" error={errs[`lines[${i}].materialId`]}>
                <MaterialPicker value={l.materialId} valueLabel={l.materialLabel} onChange={(id, label, item) => {
                  const m = item?.extra as MaterialPick | undefined;
                  setLine(l.key, { materialId: id, materialLabel: label, description: m?.materialName ?? l.description, uomId: m ? String(cat.data?.uoms.find(u => u.uomCode === m.baseUomCode)?.id ?? '') : l.uomId });
                }} />
              </Field>
              <Field label="Mô tả" className="sm:col-span-6" error={errs[`lines[${i}].description`]}><Input value={l.description} onChange={e => setLine(l.key, { description: e.target.value })} placeholder="Bắt buộc nếu không chọn vật tư" /></Field>
              <Field label="Quy cách yêu cầu" className="sm:col-span-5" error={errs[`lines[${i}].specification`]}><Input value={l.specification} onChange={e => setLine(l.key, { specification: e.target.value })} /></Field>
              <Field label="ĐVT" className="sm:col-span-3" error={errs[`lines[${i}].uomId`]}>
                <Select value={l.uomId} onChange={e => setLine(l.key, { uomId: e.target.value })}><option value="">—</option>{cat.data?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode}</option>)}</Select>
              </Field>
              <Field label="Số lượng" className="sm:col-span-3" error={errs[`lines[${i}].quantity`]}><Input inputMode="decimal" value={l.quantity} onChange={e => setLine(l.key, { quantity: e.target.value })} /></Field>
              <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa dòng ${i + 1}`} disabled={lines.length === 1} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
            </div>
          </li>))}</ol>
      </div>
    </Modal>
  );
}
