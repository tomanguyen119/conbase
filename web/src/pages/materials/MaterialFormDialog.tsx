import { useLayoutEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle } from 'lucide-react';
import { Alert, Button, Checkbox, Field, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { useDebounce } from '../../hooks/useDebounce';
import { materialApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { MaterialDetail, MaterialInput } from '../../types/commercial';

const empty = (): MaterialInput => ({
  materialCode: null, materialName: '', englishName: null, categoryId: 0, groupId: null, specification: null, brandId: null, manufacturerId: null,
  originCountryId: null, baseUomId: 0, standardDescription: null, technicalSpecification: null, isStockItem: true, trackLot: false, trackSerial: false, rowVersion: null,
});
const fromDetail = (m: MaterialDetail): MaterialInput => ({
  materialCode: m.materialCode, materialName: m.materialName, englishName: m.englishName, categoryId: m.categoryId, groupId: m.groupId, specification: m.specification,
  brandId: m.brandId, manufacturerId: m.manufacturerId, originCountryId: m.originCountryId, baseUomId: m.baseUomId, standardDescription: m.standardDescription,
  technicalSpecification: m.technicalSpecification, isStockItem: m.isStockItem, trackLot: m.trackLot, trackSerial: m.trackSerial, rowVersion: m.rowVersion,
});
const num = (v: string) => (v ? Number(v) : null);

/** Create / edit a material. Shows likely duplicates while typing; the server refuses exact duplicates (409). */
export function MaterialFormDialog({ open, onClose, material, onSaved }: { open: boolean; onClose: () => void; material?: MaterialDetail; onSaved: (m: MaterialDetail) => void }) {
  const qc = useQueryClient();
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const [f, setF] = useState<MaterialInput>(empty);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF(material ? fromDetail(material) : empty()); setErrs({}); setErr(undefined); } }, [open, material]);
  const locked = !!material && material.status !== 'DRAFT'; // code and base unit are fixed once the material is in use

  const name = useDebounce(f.materialName.trim(), 400);
  const spec = useDebounce(f.specification ?? '', 400);
  const dups = useQuery({
    queryKey: ['material-dups', name, spec, f.brandId, f.baseUomId, material?.id],
    enabled: open && name.length >= 3,
    queryFn: () => materialApi.duplicates({ name, specification: spec || null, brandId: f.brandId, baseUomId: f.baseUomId || null, excludeId: material?.id ?? null }),
  });

  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.materialName.trim()) fe.materialName = 'Nhập tên vật tư.';
    if (!f.categoryId) fe.categoryId = 'Chọn danh mục.';
    if (!f.baseUomId) fe.baseUomId = 'Chọn đơn vị tính cơ sở.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true); setErr(undefined);
    try {
      const body = { ...f, materialName: f.materialName.trim(), materialCode: f.materialCode?.trim() || null };
      const saved = material ? await materialApi.update(material.id, body) : await materialApi.create(body);
      qc.invalidateQueries({ queryKey: ['materials'] }); qc.invalidateQueries({ queryKey: ['material-catalog'] });
      toast.success(material ? 'Đã cập nhật vật tư.' : `Đã tạo vật tư ${saved.materialCode}.`);
      onSaved(saved); onClose();
    } catch (e) {
      if (e instanceof HttpError) { setErrs(e.fieldErrors); setErr(e.message); } else setErr(String(e));
    } finally { setBusy(false); }
  };

  const c = cat.data;
  const groups = c?.groups.filter(g => g.categoryId === f.categoryId) ?? [];
  const set = (patch: Partial<MaterialInput>) => setF(s => ({ ...s, ...patch }));
  return (
    <Modal open={open} onClose={onClose} size="xl" title={material ? `Sửa vật tư ${material.materialCode}` : 'Thêm vật tư'}
      description="Một vật tư = tên + quy cách + nhãn hiệu + đơn vị cơ sở. Hệ thống tự phát hiện trùng lặp không phân biệt hoa thường, dấu tiếng Việt và ký tự đặc biệt."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {!!dups.data?.length && (
        <Alert tone={dups.data.some(d => d.exactMatch) ? 'danger' : 'warning'} className="mb-3">
          <p className="flex items-center gap-1.5 font-medium"><AlertTriangle className="h-4 w-4" aria-hidden />{dups.data.some(d => d.exactMatch) ? 'Vật tư này đã tồn tại:' : 'Có vật tư tương tự – kiểm tra trước khi tạo mới:'}</p>
          <ul className="mt-1 list-disc pl-5">{dups.data.slice(0, 5).map(d => <li key={d.id}><span className="font-mono">{d.materialCode}</span> – {d.materialName}{d.specification ? ` · ${d.specification}` : ''}{d.brandName ? ` · ${d.brandName}` : ''} ({d.baseUomCode})</li>)}</ul>
        </Alert>
      )}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tên vật tư" required error={errs.materialName} className="sm:col-span-2"><Input value={f.materialName} onChange={e => set({ materialName: e.target.value })} maxLength={300} /></Field>
        <Field label="Mã vật tư" hint={locked ? 'Không đổi được sau khi đã kích hoạt.' : 'Để trống để hệ thống tự sinh theo danh mục.'} error={errs.materialCode}>
          <Input value={f.materialCode ?? ''} disabled={locked} onChange={e => set({ materialCode: e.target.value.toUpperCase() })} maxLength={50} />
        </Field>
        <Field label="Tên tiếng Anh" error={errs.englishName}><Input value={f.englishName ?? ''} onChange={e => set({ englishName: e.target.value || null })} /></Field>
        <Field label="Danh mục" required error={errs.categoryId}>
          <Select value={f.categoryId || ''} onChange={e => set({ categoryId: Number(e.target.value) || 0, groupId: null })}>
            <option value="">— Chọn —</option>{c?.categories.map(x => <option key={x.id} value={x.id}>{x.categoryCode} – {x.categoryName}</option>)}
          </Select>
        </Field>
        <Field label="Nhóm" error={errs.groupId}>
          <Select value={f.groupId ?? ''} disabled={!groups.length} onChange={e => set({ groupId: num(e.target.value) })}>
            <option value="">— Không —</option>{groups.map(x => <option key={x.id} value={x.id}>{x.groupCode} – {x.groupName}</option>)}
          </Select>
        </Field>
        <Field label="Quy cách / mác" error={errs.specification}><Input value={f.specification ?? ''} onChange={e => set({ specification: e.target.value || null })} placeholder="VD: CB300-V, D10" /></Field>
        <Field label="Đơn vị tính cơ sở" required error={errs.baseUomId} hint={locked ? 'Không đổi được sau khi đã kích hoạt.' : undefined}>
          <Select value={f.baseUomId || ''} disabled={locked} onChange={e => set({ baseUomId: Number(e.target.value) || 0 })}>
            <option value="">— Chọn —</option>{c?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode} – {u.uomName}</option>)}
          </Select>
        </Field>
        <Field label="Nhãn hiệu" error={errs.brandId}>
          <Select value={f.brandId ?? ''} onChange={e => set({ brandId: num(e.target.value) })}>
            <option value="">— Không —</option>{c?.brands.map(b => <option key={b.id} value={b.id}>{b.brandName}{b.manufacturerName ? ` (${b.manufacturerName})` : ''}</option>)}
          </Select>
        </Field>
        <Field label="Nhà sản xuất" error={errs.manufacturerId}>
          <Select value={f.manufacturerId ?? ''} onChange={e => set({ manufacturerId: num(e.target.value) })}>
            <option value="">— Không —</option>{c?.manufacturers.map(m => <option key={m.id} value={m.id}>{m.manufacturerName}</option>)}
          </Select>
        </Field>
        <Field label="Xuất xứ" error={errs.originCountryId}>
          <Select value={f.originCountryId ?? ''} onChange={e => set({ originCountryId: num(e.target.value) })}>
            <option value="">— Không —</option>{c?.countries.map(x => <option key={x.id} value={x.id}>{x.countryName}</option>)}
          </Select>
        </Field>
        <Field label="Mô tả chuẩn" className="sm:col-span-2" error={errs.standardDescription}><Textarea value={f.standardDescription ?? ''} onChange={e => set({ standardDescription: e.target.value || null })} /></Field>
        <Field label="Thông số kỹ thuật" className="sm:col-span-2" error={errs.technicalSpecification}><Textarea value={f.technicalSpecification ?? ''} onChange={e => set({ technicalSpecification: e.target.value || null })} /></Field>
        <div className="flex flex-wrap gap-6 sm:col-span-2">
          <Checkbox label="Quản lý tồn kho" checked={f.isStockItem} onChange={v => set({ isStockItem: v })} />
          <Checkbox label="Theo dõi lô" checked={f.trackLot} onChange={v => set({ trackLot: v })} />
          <Checkbox label="Theo dõi số serial" checked={f.trackSerial} onChange={v => set({ trackSerial: v })} />
        </div>
      </div>
    </Modal>
  );
}
