import { useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { BadgeCheck, Edit3, Plus, Power, Trash2, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { PartnerPicker } from '../../components/PartnerPicker';
import { useCan } from '../../hooks/usePermission';
import { materialApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { MaterialDetail } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { materialCodeType, materialStatus, priceSource } from '../../utils/labels';
import { MaterialFormDialog } from './MaterialFormDialog';
import { UomConversionCard } from './UomConversionCard';

function CodeDialog({ m, open, onClose }: { m: MaterialDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const [f, setF] = useState({ codeType: 'INTERNATIONAL', code: '', systemId: '', partnerId: null as number | null, partnerName: null as string | null, manufacturerId: '', note: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await materialApi.addCode(m.id, {
        codeType: f.codeType, code: f.code.trim(), note: f.note.trim() || null,
        classificationSystemId: f.codeType === 'INTERNATIONAL' && f.systemId ? Number(f.systemId) : null,
        partnerId: f.codeType === 'SUPPLIER' ? f.partnerId : null,
        manufacturerId: f.codeType === 'MANUFACTURER' && f.manufacturerId ? Number(f.manufacturerId) : null,
      });
      qc.invalidateQueries({ queryKey: ['material', m.id] }); toast.success('Đã thêm mã. Mã quốc tế cần người khác xác minh.');
      setF(s => ({ ...s, code: '', note: '' })); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const sys = cat.data?.classificationSystems.find(s => String(s.id) === f.systemId);
  const hint: Record<string, string> = { UNSPSC: '8 chữ số, VD 30103601', MASTERFORMAT: "'NN NN NN', VD 03 21 00", OMNICLASS: "'NN-NN NN NN', VD 23-13 35 11", UNICLASS: "'Pr_NN_NN_NN_NN'" };
  return (
    <Modal open={open} onClose={onClose} title="Thêm mã cho vật tư" size="md"
      description="Mã quốc tế phải đúng cấu trúc của hệ thống phân loại và chỉ được coi là đáng tin sau khi một người khác xác minh."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Loại mã" required error={errs.codeType}>
          <Select value={f.codeType} onChange={e => setF({ ...f, codeType: e.target.value })}>{Object.entries(materialCodeType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        </Field>
        {f.codeType === 'INTERNATIONAL' && (
          <Field label="Hệ thống phân loại" required error={errs.classificationSystemId}>
            <Select value={f.systemId} onChange={e => setF({ ...f, systemId: e.target.value })}>
              <option value="">— Chọn —</option>{cat.data?.classificationSystems.map(s => <option key={s.id} value={s.id}>{s.systemCode} — {s.systemName}{s.edition ? ` (${s.edition})` : ''}</option>)}
            </Select>
          </Field>
        )}
        {f.codeType === 'SUPPLIER' && (
          <Field label="Nhà cung cấp" required error={errs.partnerId}>
            <PartnerPicker role="SUPPLIER" value={f.partnerId} valueLabel={f.partnerName} onChange={(id, l) => setF({ ...f, partnerId: id, partnerName: l })} />
          </Field>
        )}
        {f.codeType === 'MANUFACTURER' && (
          <Field label="Nhà sản xuất" required error={errs.manufacturerId}>
            <Select value={f.manufacturerId} onChange={e => setF({ ...f, manufacturerId: e.target.value })}>
              <option value="">— Chọn —</option>{cat.data?.manufacturers.map(x => <option key={x.id} value={x.id}>{x.manufacturerName}</option>)}
            </Select>
          </Field>
        )}
        <Field label="Mã" required error={errs.code} hint={sys ? hint[sys.systemCode] : undefined}><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} className="font-mono" /></Field>
        <Field label="Ghi chú / nguồn tham chiếu" error={errs.note}><Input value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function PriceDialog({ m, open, onClose }: { m: MaterialDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const cat = useQuery({ queryKey: ['material-catalog'], queryFn: materialApi.catalog, staleTime: 300_000, enabled: open });
  const today = new Date().toISOString().slice(0, 10);
  const [f, setF] = useState({ partnerId: null as number | null, partnerName: null as string | null, uomId: String(m.baseUomId), unitPrice: '', priceDate: today, sourceType: 'MARKET' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    const price = parseNumber(f.unitPrice);
    if (price == null || price <= 0) { setErrs({ unitPrice: 'Nhập đơn giá hợp lệ.' }); return; }
    setBusy(true); setErrs({});
    try {
      await materialApi.addPrice(m.id, { partnerId: f.partnerId, uomId: Number(f.uomId), unitPrice: price, currencyCode: 'VND', priceDate: f.priceDate, projectId: null, sourceType: f.sourceType });
      qc.invalidateQueries({ queryKey: ['material', m.id] }); qc.invalidateQueries({ queryKey: ['materials'] }); toast.success('Đã ghi nhận giá tham khảo.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Ghi nhận giá tham khảo" size="sm" description="Giá từ báo giá được chọn được hệ thống tự ghi khi phê duyệt. Ở đây chỉ nhập giá thủ công/thị trường."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Nguồn giá"><Select value={f.sourceType} onChange={e => setF({ ...f, sourceType: e.target.value })}><option value="MARKET">Giá thị trường</option><option value="MANUAL">Nhập tay</option></Select></Field>
        <Field label="Đơn giá (VND)" required error={errs.unitPrice}><Input inputMode="decimal" value={f.unitPrice} onChange={e => setF({ ...f, unitPrice: e.target.value })} /></Field>
        <Field label="Đơn vị tính" error={errs.uomId}><Select value={f.uomId} onChange={e => setF({ ...f, uomId: e.target.value })}>{cat.data?.uoms.map(u => <option key={u.id} value={u.id}>{u.uomCode}</option>)}</Select></Field>
        <Field label="Ngày giá" error={errs.priceDate}><Input type="date" value={f.priceDate} max={today} onChange={e => setF({ ...f, priceDate: e.target.value })} /></Field>
        <Field label="Nhà cung cấp (nếu có)" error={errs.partnerId}><PartnerPicker role="SUPPLIER" value={f.partnerId} valueLabel={f.partnerName} onChange={(id, l) => setF({ ...f, partnerId: id, partnerName: l })} /></Field>
      </div>
    </Modal>
  );
}

export default function MaterialDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const me = useAuth(s => s.me);
  const canManage = useCan(P.mat.manage);
  const canVerify = useCan(P.mat.verifyCode);
  const q = useQuery({ queryKey: ['material', id], queryFn: () => materialApi.get(id) });
  const [edit, setEdit] = useState(false);
  const [codeOpen, setCodeOpen] = useState(false);
  const [priceOpen, setPriceOpen] = useState(false);
  const [confirm, setConfirm] = useState<null | 'delete' | 'ACTIVE' | 'INACTIVE'>(null);
  const [removeCode, setRemoveCode] = useState<number | null>(null);
  useCrumb(`/materials/${id}`, q.data?.materialCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const m = q.data;
  const refresh = (d?: MaterialDetail) => { if (d) qc.setQueryData(['material', id], d); qc.invalidateQueries({ queryKey: ['materials'] }); };
  const st = materialStatus[m.status];
  const row = (l: string, v: React.ReactNode) => <div><dt className="text-sm text-ink-muted">{l}</dt><dd className="mt-0.5 text-sm font-medium">{v || '—'}</dd></div>;
  const verify = async (codeId: number) => { try { refresh(await materialApi.verifyCode(id, codeId)); toast.success('Đã xác minh mã.'); } catch (e) { toast.error(e); } };
  return (
    <>
      <PageHeader title={m.materialName} meta={<><Badge>{m.materialCode}</Badge><Badge tone={st?.tone} dot>{st?.label ?? m.status}</Badge><Badge tone="neutral">{m.baseUomCode}</Badge></>}
        actions={canManage && <>
          {m.status === 'DRAFT' && <Button variant="danger" icon={<Trash2 className="h-4 w-4" />} onClick={() => setConfirm('delete')}>Xóa</Button>}
          {m.status !== 'ACTIVE' && <Button variant="secondary" icon={<Power className="h-4 w-4" />} onClick={() => setConfirm('ACTIVE')}>Kích hoạt</Button>}
          {m.status === 'ACTIVE' && <Button variant="secondary" icon={<Power className="h-4 w-4" />} onClick={() => setConfirm('INACTIVE')}>Ngừng dùng</Button>}
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>
        </>} />
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin vật tư" />
          <CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {row('Danh mục', m.categoryName)}{row('Nhóm', m.groupName)}{row('Quy cách', m.specification)}
            {row('Nhãn hiệu', m.brandName)}{row('Nhà sản xuất', m.manufacturerName)}{row('Xuất xứ', m.originCountryName)}
            {row('Tên tiếng Anh', m.englishName)}{row('Quản lý', [m.isStockItem && 'Tồn kho', m.trackLot && 'Lô', m.trackSerial && 'Serial'].filter(Boolean).join(', '))}{row('Ngày tạo', fmtDateTime(m.createdAt))}
            {m.standardDescription && <div className="col-span-full">{row('Mô tả chuẩn', <span className="whitespace-pre-line font-normal">{m.standardDescription}</span>)}</div>}
            {m.technicalSpecification && <div className="col-span-full">{row('Thông số kỹ thuật', <span className="whitespace-pre-line font-normal">{m.technicalSpecification}</span>)}</div>}
          </dl></CardBody>
        </Card>
        <Card>
          <CardHeader title="Nhà cung cấp" subtitle="Danh mục hàng của NCC đã duyệt" />
          {m.vendors.length === 0 ? <EmptyState title="Chưa có NCC đăng ký mặt hàng này" /> : (
            <ul className="divide-y divide-line">{m.vendors.map(v => (
              <li key={v.partnerId} className="px-4 py-3 text-sm">
                <p className="font-medium">{v.partnerName}</p>
                <p className="text-xs text-ink-muted">{[v.vendorMaterialCode && `Mã NCC ${v.vendorMaterialCode}`, v.leadTimeDays != null && `Giao ${v.leadTimeDays} ngày`, v.minOrderQty != null && `MOQ ${fmtNumber(v.minOrderQty)}`].filter(Boolean).join(' · ') || '—'}</p>
              </li>))}</ul>
          )}
        </Card>
        <Card className="xl:col-span-3">
          <CardHeader title="Mã ánh xạ" subtitle="Mã công ty, nhà sản xuất, nhà cung cấp và mã phân loại quốc tế (UNSPSC, MasterFormat, OmniClass, Uniclass)."
            actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setCodeOpen(true)}>Thêm mã</Button>} />
          {m.codes.length === 0 ? <EmptyState title="Chưa có mã ánh xạ" description="Vật tư chưa được ánh xạ sang hệ thống phân loại quốc tế nào." /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Mã ánh xạ</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Loại</th><th className="px-4 py-2">Mã</th><th className="px-4 py-2">Thuộc</th><th className="px-4 py-2">Xác minh</th><th className="px-4 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
              <tbody className="divide-y divide-line">{m.codes.map(c => (
                <tr key={c.id}>
                  <td className="px-4 py-2">{materialCodeType[c.codeType] ?? c.codeType}</td>
                  <td className="px-4 py-2 font-mono">{c.code}</td>
                  <td className="px-4 py-2">{c.systemName ?? c.partnerName ?? c.manufacturerName ?? c.companyName ?? '—'}{c.note && <p className="text-xs text-ink-muted">{c.note}</p>}</td>
                  <td className="px-4 py-2">{c.codeType !== 'INTERNATIONAL' ? <span className="text-xs text-ink-muted">Không áp dụng</span>
                    : c.isVerified ? <Badge tone="success"><BadgeCheck className="h-3.5 w-3.5" aria-hidden />{c.verifiedByName} · {fmtDate(c.verifiedAt)}</Badge>
                    : <Badge tone="warning">Chưa xác minh</Badge>}</td>
                  <td className="whitespace-nowrap px-4 py-2 text-right">
                    {c.codeType === 'INTERNATIONAL' && !c.isVerified && canVerify && c.createdBy !== me?.userId && <Button size="sm" variant="secondary" onClick={() => verify(c.id)}>Xác minh</Button>}
                    {canManage && (!c.isVerified || canVerify) && <IconButton label={`Xóa mã ${c.code}`} onClick={() => setRemoveCode(c.id)}><X className="h-4 w-4" /></IconButton>}
                  </td>
                </tr>))}</tbody>
            </table></div>
          )}
        </Card>
        <UomConversionCard m={m} canManage={canManage} />
        <Card className="xl:col-span-3">
          <CardHeader title="Lịch sử giá" subtitle="Giá trúng chọn từ báo giá được ghi tự động khi phê duyệt; giá thị trường nhập tay để tham khảo."
            actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setPriceOpen(true)}>Ghi giá</Button>} />
          {m.prices.length === 0 ? <EmptyState title="Chưa có giá" /> : (
            <div className="overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Lịch sử giá</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Ngày</th><th className="px-4 py-2 text-right">Đơn giá</th><th className="px-4 py-2">ĐVT</th><th className="px-4 py-2">Nhà cung cấp</th><th className="px-4 py-2">Nguồn</th><th className="px-4 py-2">Dự án</th></tr></thead>
              <tbody className="divide-y divide-line">{m.prices.map(p => (
                <tr key={p.id}><td className="px-4 py-2">{fmtDate(p.priceDate)}</td><td className="px-4 py-2 text-right tabular-nums">{fmtMoney(p.unitPrice, p.currencyCode)}</td><td className="px-4 py-2">{p.uomCode}</td>
                  <td className="px-4 py-2">{p.partnerName ?? '—'}</td><td className="px-4 py-2">{priceSource[p.sourceType] ?? p.sourceType}</td><td className="px-4 py-2">{p.projectCode ?? '—'}</td></tr>))}</tbody>
            </table></div>
          )}
        </Card>
      </div>
      <MaterialFormDialog open={edit} onClose={() => setEdit(false)} material={m} onSaved={d => refresh(d)} />
      <CodeDialog m={m} open={codeOpen} onClose={() => setCodeOpen(false)} />
      <PriceDialog m={m} open={priceOpen} onClose={() => setPriceOpen(false)} />
      <ConfirmDialog open={confirm === 'delete'} onClose={() => setConfirm(null)} title="Xóa vật tư nháp" message="Chỉ xóa được vật tư nháp chưa được dùng ở bất kỳ chứng từ nào." confirmLabel="Xóa" tone="danger"
        onConfirm={async () => { await materialApi.remove(id); qc.invalidateQueries({ queryKey: ['materials'] }); toast.success('Đã xóa vật tư.'); nav('/materials', { replace: true }); }} />
      <ConfirmDialog open={confirm === 'ACTIVE' || confirm === 'INACTIVE'} onClose={() => setConfirm(null)}
        title={confirm === 'ACTIVE' ? 'Kích hoạt vật tư' : 'Ngừng dùng vật tư'} confirmLabel={confirm === 'ACTIVE' ? 'Kích hoạt' : 'Ngừng dùng'}
        message={confirm === 'ACTIVE' ? 'Sau khi kích hoạt, mã vật tư và đơn vị tính cơ sở không thể thay đổi.' : 'Vật tư ngừng dùng không thể chọn cho yêu cầu báo giá, BOQ mới. Dữ liệu lịch sử giữ nguyên.'}
        onConfirm={async () => { refresh(await materialApi.setStatus(id, confirm!)); toast.success('Đã cập nhật trạng thái.'); }} />
      <ConfirmDialog open={removeCode != null} onClose={() => setRemoveCode(null)} title="Xóa mã ánh xạ" message="Xóa mã này khỏi vật tư? Thao tác được ghi nhật ký." confirmLabel="Xóa" tone="danger"
        onConfirm={async () => { refresh(await materialApi.removeCode(id, removeCode!)); toast.success('Đã xóa mã.'); }} />
    </>
  );
}
