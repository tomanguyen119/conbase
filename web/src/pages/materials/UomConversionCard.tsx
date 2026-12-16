import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, Field, IconButton, Input, Modal, Select, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { materialApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { MaterialDetail, UomConversionDto } from '../../types/commercial';
import { fmtNumber, parseNumber } from '../../utils/format';

/** V070: units the material may be ordered in (purchase orders, quotations) and how many base units each holds. */
export function UomConversionCard({ m, canManage }: { m: MaterialDetail; canManage: boolean }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['uom-conversions', m.id], queryFn: () => materialApi.conversions(m.id) });
  const [open, setOpen] = useState(false);
  const [remove, setRemove] = useState<UomConversionDto | null>(null);
  const rows = q.data ?? [];
  return (
    <Card className="xl:col-span-3">
      <CardHeader title="Quy đổi đơn vị" subtitle={`Đặt hàng / báo giá theo đơn vị khác ${m.baseUomCode}: khi nhập kho, số lượng được quy đổi về ${m.baseUomCode}. Tấn ↔ kg, m³ ↔ lít có sẵn, không cần khai báo.`}
        actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm quy đổi</Button>} />
      {rows.length === 0 ? <EmptyState title="Chưa khai báo quy đổi" description="Vật tư chỉ đặt hàng theo đơn vị cơ sở (trừ các cặp có sẵn)." /> : (
        <ul className="divide-y divide-line">{rows.map(c => (
          <li key={c.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
            <span className="flex-1 tabular-nums">1 {c.fromUomCode} = {fmtNumber(c.factor)} {c.toUomCode}</span>
            {c.materialId == null ? <Badge tone="neutral">Dùng chung mọi vật tư</Badge> : <Badge tone="info">Riêng vật tư này</Badge>}
            {canManage && <IconButton label={`Xóa quy đổi ${c.fromUomCode} sang ${c.toUomCode}`} onClick={() => setRemove(c)}><X className="h-4 w-4" /></IconButton>}
          </li>))}</ul>
      )}
      <ConversionDialog m={m} open={open} onClose={() => setOpen(false)} />
      <ConfirmDialog open={remove != null} onClose={() => setRemove(null)} title="Xóa quy đổi đơn vị"
        message={remove?.materialId == null ? 'Quy đổi dùng chung cho mọi vật tư – xóa sẽ ảnh hưởng các vật tư khác. Đơn hàng và phiếu kho đã lập giữ nguyên hệ số cũ.' : 'Đơn hàng và phiếu kho đã lập giữ nguyên hệ số cũ.'}
        confirmLabel="Xóa" tone="danger"
        onConfirm={async () => { await materialApi.removeConversion(remove!.id); qc.invalidateQueries({ queryKey: ['uom-conversions'] }); toast.success('Đã xóa quy đổi.'); }} />
    </Card>
  );
}

function ConversionDialog({ m, open, onClose }: { m: MaterialDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const [f, setF] = useState({ fromUomId: '', factor: '', shared: false });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const from = cat.data?.uoms.find(u => String(u.id) === f.fromUomId);
  const save = async () => {
    const factor = parseNumber(f.factor);
    const fe: Record<string, string> = {};
    if (!f.fromUomId) fe.fromUomId = 'Chọn đơn vị.';
    if (factor == null || factor <= 0) fe.factor = 'Nhập hệ số > 0.';
    if (Object.keys(fe).length) { setErrs(fe); return; }
    setBusy(true); setErrs({});
    try {
      await materialApi.createConversion({ materialId: f.shared ? null : m.id, fromUomId: Number(f.fromUomId), toUomId: m.baseUomId, factor: factor! });
      qc.invalidateQueries({ queryKey: ['uom-conversions'] }); toast.success('Đã thêm quy đổi.'); setF({ fromUomId: '', factor: '', shared: false }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm quy đổi đơn vị" size="sm" description={`Một đơn vị đặt hàng bằng bao nhiêu ${m.baseUomCode}.`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Đơn vị đặt hàng" required error={errs.fromUomId}>
          <Select value={f.fromUomId} onChange={e => setF({ ...f, fromUomId: e.target.value })}>
            <option value="">— Chọn —</option>
            {cat.data?.uoms.filter(u => u.id !== m.baseUomId).map(u => <option key={u.id} value={u.id}>{u.uomCode} – {u.uomName}</option>)}
          </Select></Field>
        <Field label={`Số ${m.baseUomCode} trong 1 ${from?.uomCode ?? 'đơn vị'}`} required error={errs.factor} hint="Tối đa 6 chữ số thập phân.">
          <Input inputMode="decimal" value={f.factor} onChange={e => setF({ ...f, factor: e.target.value })} /></Field>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.shared} onChange={e => setF({ ...f, shared: e.target.checked })} />
          Dùng chung cho mọi vật tư có đơn vị cơ sở {m.baseUomCode}</label>
      </div>
    </Modal>
  );
}
