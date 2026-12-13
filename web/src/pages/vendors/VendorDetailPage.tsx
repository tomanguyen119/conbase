import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { MaterialPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { vendorApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { VendorDetail } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtDateTime, fmtNumber, parseNumber } from '../../utils/format';
import { LegalDocsCard, ProfileCard } from '../../modules/vendors/VendorPanels';

function MaterialDialog({ partnerId, open, onClose, onSaved }: { partnerId: number; open: boolean; onClose: () => void; onSaved: (v: VendorDetail) => void }) {
  const [f, setF] = useState({ materialId: null as number | null, label: null as string | null, code: '', lead: '', moq: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!f.materialId) { setErrs({ materialId: 'Chọn vật tư.' }); return; }
    setBusy(true); setErrs({});
    try {
      onSaved(await vendorApi.addMaterial(partnerId, { materialId: f.materialId, vendorMaterialCode: f.code.trim() || null, leadTimeDays: f.lead ? Number(f.lead) : null, minOrderQty: parseNumber(f.moq) }));
      toast.success('Đã thêm mặt hàng.'); setF({ materialId: null, label: null, code: '', lead: '', moq: '' }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm mặt hàng cung cấp" size="md" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Vật tư" required error={errs.materialId} className="sm:col-span-2"><MaterialPicker value={f.materialId} valueLabel={f.label} onChange={(id, l) => setF({ ...f, materialId: id, label: l })} /></Field>
        <Field label="Mã hàng của NCC" error={errs.vendorMaterialCode}><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Thời gian giao (ngày)" error={errs.leadTimeDays}><Input inputMode="numeric" value={f.lead} onChange={e => setF({ ...f, lead: e.target.value })} /></Field>
        <Field label="Số lượng đặt tối thiểu" error={errs.minOrderQty}><Input inputMode="decimal" value={f.moq} onChange={e => setF({ ...f, moq: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export default function VendorDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.sup.manage);
  const canApprove = useCan(P.sup.approve);
  const q = useQuery({ queryKey: ['vendor', id], queryFn: () => vendorApi.get(id) });
  const [matOpen, setMatOpen] = useState(false);
  const [decision, setDecision] = useState<null | 'APPROVED' | 'REJECTED' | 'SUSPENDED'>(null);
  useCrumb(`/vendors/${id}`, q.data?.partnerCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const v = q.data;
  const set = (d: VendorDetail) => { qc.setQueryData(['vendor', id], d); qc.invalidateQueries({ queryKey: ['vendors'] }); };
  const status = v.profile?.approvalStatus ?? 'NONE';
  const label = { APPROVED: 'Phê duyệt', REJECTED: 'Từ chối', SUSPENDED: 'Tạm ngưng' } as const;
  return (
    <>
      <PageHeader title={v.partnerName}
        meta={<><Badge>{v.partnerCode}</Badge>{v.isSupplier && <Badge tone="info">Nhà cung cấp</Badge>}{v.isSubcontractor && <Badge tone="primary">Thầu phụ</Badge>}{v.partnerStatus !== 'ACTIVE' && <Badge tone="danger">{v.partnerStatus}</Badge>}</>}
        actions={<>
          <Link to={`/partners/${v.partnerId}`} className="text-sm font-medium text-primary hover:underline">Hồ sơ đối tác</Link>
          {canApprove && v.profile && status !== 'APPROVED' && <Button variant="success" onClick={() => setDecision('APPROVED')}>Phê duyệt</Button>}
          {canApprove && v.profile && status === 'PENDING' && <Button variant="secondary" onClick={() => setDecision('REJECTED')}>Từ chối</Button>}
          {canApprove && status === 'APPROVED' && <Button variant="danger" onClick={() => setDecision('SUSPENDED')}>Tạm ngưng</Button>}
        </>} />
      {!v.profile && <Alert tone="info" className="mb-4">Đơn vị chưa có hồ sơ năng lực. Cập nhật hồ sơ để gửi phê duyệt.</Alert>}
      {status === 'SUSPENDED' && <Alert tone="danger" className="mb-4">Nhà cung cấp đang bị tạm ngưng – không thể mời báo giá.</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <div className="space-y-4 xl:col-span-2">
          <ProfileCard v={v} onSave={canManage ? async i => set(await vendorApi.saveProfile(id, i)) : undefined} />
          <LegalDocsCard docs={v.legalDocuments}
            onAdd={canManage ? async i => set(await vendorApi.addLegal(id, i)) : undefined}
            onVerify={canApprove ? async d => set(await vendorApi.verifyLegal(id, d)) : undefined}
            onRemove={canManage ? async d => set(await vendorApi.removeLegal(id, d)) : undefined} />
          <Card>
            <CardHeader title="Mặt hàng cung cấp" actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setMatOpen(true)}>Thêm</Button>} />
            {v.materials.length === 0 ? <EmptyState title="Chưa có mặt hàng" /> : (
              <ul className="divide-y divide-line">{v.materials.map(m => (
                <li key={m.id} className="flex items-center gap-3 px-4 py-3">
                  <div className="min-w-0 flex-1">
                    <Link to={`/materials/${m.materialId}`} className="text-sm font-medium hover:text-primary"><span className="font-mono">{m.materialCode}</span> – {m.materialName}</Link>
                    <p className="text-xs text-ink-muted">{[m.baseUomCode, m.vendorMaterialCode && `Mã NCC ${m.vendorMaterialCode}`, m.leadTimeDays != null && `Giao ${m.leadTimeDays} ngày`, m.minOrderQty != null && `MOQ ${fmtNumber(m.minOrderQty)}`].filter(Boolean).join(' · ')}</p>
                  </div>
                  {canManage && <IconButton label={`Bỏ ${m.materialName}`} onClick={() => vendorApi.removeMaterial(id, m.id).then(set, toast.error)}><X className="h-4 w-4" /></IconButton>}
                </li>))}</ul>
            )}
          </Card>
        </div>
        <div className="space-y-4">
          <Card>
            <CardHeader title="Thông tin liên hệ" />
            <CardBody><dl className="space-y-3 text-sm">
              <div><dt className="text-ink-muted">Mã số thuế</dt><dd className="font-medium">{v.taxCode ?? '—'}</dd></div>
              <div><dt className="text-ink-muted">Email nhận lời mời</dt><dd className="font-medium">{v.email ?? <span className="text-danger">Chưa có – không mời báo giá được</span>}</dd></div>
              <div><dt className="text-ink-muted">Điện thoại</dt><dd className="font-medium">{v.phone ?? '—'}</dd></div>
              <div><dt className="text-ink-muted">Địa chỉ</dt><dd>{v.address ?? '—'}</dd></div>
            </dl></CardBody>
          </Card>
          <Card>
            <CardHeader title="Tài khoản cổng NCC" subtitle="Chỉ thấy RFQ được mời và báo giá của chính mình." />
            {v.portalUsers.length === 0 ? <EmptyState title="Chưa có tài khoản" description="Tạo khi duyệt hồ sơ đăng ký." /> : (
              <ul className="divide-y divide-line">{v.portalUsers.map(u => (
                <li key={u.id} className="px-4 py-3 text-sm"><p className="font-medium">{u.fullName} <span className="font-mono text-xs text-ink-muted">({u.userName})</span></p>
                  <p className="text-xs text-ink-muted">{u.email} · {u.status} · lần cuối {fmtDateTime(u.lastLoginAt)}</p></li>))}</ul>
            )}
          </Card>
        </div>
      </div>
      <MaterialDialog partnerId={id} open={matOpen} onClose={() => setMatOpen(false)} onSaved={set} />
      <ConfirmDialog open={!!decision} onClose={() => setDecision(null)} title={decision ? `${label[decision]} nhà cung cấp` : ''} confirmLabel={decision ? label[decision] : ''}
        tone={decision === 'APPROVED' ? 'success' : 'danger'} requireReason={decision !== 'APPROVED'}
        message={decision === 'APPROVED' ? 'Nhà cung cấp đã duyệt mới được mời tham gia báo giá.' : 'Nhà cung cấp sẽ không được mời vào các phiên báo giá mới.'}
        onConfirm={async r => { set(await vendorApi.setApproval(id, decision!, r || null)); toast.success('Đã cập nhật phê duyệt.'); }} />
    </>
  );
}
