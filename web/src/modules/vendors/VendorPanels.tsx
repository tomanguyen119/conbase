import { useLayoutEffect, useState } from 'react';
import { BadgeCheck, Edit3, Plus, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, Field, IconButton, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import type { LegalDocumentDto, LegalDocumentInput, VendorDetail, VendorProfileInput } from '../../types/commercial';
import { fmtCompactMoney, fmtDate, parseNumber } from '../../utils/format';
import { approvalStatus, legalDocType } from '../../utils/labels';

const daysTo = (d: string | null) => (d ? Math.ceil((new Date(`${d}T00:00:00`).getTime() - new Date(new Date().toDateString()).getTime()) / 86_400_000) : null);

export function ExpiryBadge({ date }: { date: string | null }) {
  const d = daysTo(date);
  if (d == null) return <span className="text-xs text-ink-muted">Không thời hạn</span>;
  if (d < 0) return <Badge tone="danger">Hết hạn {fmtDate(date)}</Badge>;
  if (d <= 30) return <Badge tone="warning">Còn {d} ngày</Badge>;
  return <span className="text-sm">{fmtDate(date)}</span>;
}

function ProfileDialog({ v, open, onClose, onSave }: { v: VendorDetail; open: boolean; onClose: () => void; onSave: (i: VendorProfileInput) => Promise<unknown> }) {
  const p = v.profile;
  const init = () => ({
    establishedYear: p?.establishedYear?.toString() ?? '', charterCapital: p?.charterCapital?.toString() ?? '', employeeCount: p?.employeeCount?.toString() ?? '',
    supplyCapacity: p?.supplyCapacity ?? '', serviceAreas: p?.serviceAreas ?? '', certifications: p?.certifications ?? '',
  });
  const [f, setF] = useState(init);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useLayoutEffect(() => { if (open) { setF(init()); setErrs({}); } }, [open]);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await onSave({
        establishedYear: f.establishedYear ? Number(f.establishedYear) : null, charterCapital: parseNumber(f.charterCapital), employeeCount: f.employeeCount ? Number(f.employeeCount) : null,
        supplyCapacity: f.supplyCapacity.trim() || null, serviceAreas: f.serviceAreas.trim() || null, certifications: f.certifications.trim() || null, rowVersion: p?.rowVersion ?? null,
      });
      toast.success('Đã lưu hồ sơ năng lực.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Hồ sơ năng lực" size="lg" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-3">
        <Field label="Năm thành lập" error={errs.establishedYear}><Input inputMode="numeric" value={f.establishedYear} onChange={e => setF({ ...f, establishedYear: e.target.value })} /></Field>
        <Field label="Vốn điều lệ (VND)" error={errs.charterCapital}><Input inputMode="decimal" value={f.charterCapital} onChange={e => setF({ ...f, charterCapital: e.target.value })} /></Field>
        <Field label="Số nhân sự" error={errs.employeeCount}><Input inputMode="numeric" value={f.employeeCount} onChange={e => setF({ ...f, employeeCount: e.target.value })} /></Field>
        <Field label="Năng lực cung ứng" className="sm:col-span-3" error={errs.supplyCapacity}><Textarea value={f.supplyCapacity} onChange={e => setF({ ...f, supplyCapacity: e.target.value })} /></Field>
        <Field label="Khu vực phục vụ" className="sm:col-span-3" error={errs.serviceAreas}><Input value={f.serviceAreas} onChange={e => setF({ ...f, serviceAreas: e.target.value })} placeholder="VD: TP.HCM, Bình Dương, Đồng Nai" /></Field>
        <Field label="Chứng chỉ" className="sm:col-span-3" error={errs.certifications}><Input value={f.certifications} onChange={e => setF({ ...f, certifications: e.target.value })} placeholder="VD: ISO 9001:2015" /></Field>
      </div>
    </Modal>
  );
}

export function ProfileCard({ v, onSave }: { v: VendorDetail; onSave?: (i: VendorProfileInput) => Promise<unknown> }) {
  const [open, setOpen] = useState(false);
  const p = v.profile;
  const row = (l: string, val: React.ReactNode) => <div><dt className="text-sm text-ink-muted">{l}</dt><dd className="mt-0.5 text-sm font-medium">{val || '—'}</dd></div>;
  const st = approvalStatus[p?.approvalStatus ?? 'NONE'];
  return (
    <Card>
      <CardHeader title="Hồ sơ năng lực" subtitle={<span className="inline-flex items-center gap-2">Phê duyệt: <Badge tone={st?.tone}>{st?.label}</Badge>{p?.approvedByName && <span className="text-xs">{p.approvedByName} · {fmtDate(p.approvedAt)}</span>}</span>}
        actions={onSave && <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setOpen(true)}>Cập nhật</Button>} />
      <CardBody><dl className="grid gap-4 sm:grid-cols-3">
        {row('Năm thành lập', p?.establishedYear)}{row('Vốn điều lệ', p?.charterCapital != null ? fmtCompactMoney(p.charterCapital) : null)}{row('Nhân sự', p?.employeeCount)}
        <div className="sm:col-span-3">{row('Năng lực cung ứng', p?.supplyCapacity && <span className="whitespace-pre-line font-normal">{p.supplyCapacity}</span>)}</div>
        {row('Khu vực phục vụ', p?.serviceAreas)}{row('Chứng chỉ', p?.certifications)}
      </dl></CardBody>
      {onSave && <ProfileDialog v={v} open={open} onClose={() => setOpen(false)} onSave={onSave} />}
    </Card>
  );
}

/** A file the user may attach to a legal document (for portal users: files they uploaded themselves). */
export interface AttachmentOption { id: number; label: string }

function LegalDialog({ open, onClose, onAdd, attachments }: { open: boolean; onClose: () => void; onAdd: (i: LegalDocumentInput) => Promise<unknown>; attachments?: AttachmentOption[] }) {
  const [f, setF] = useState({ docType: 'BUSINESS_LICENSE', docNo: '', issueDate: '', expiryDate: '', documentId: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await onAdd({ docType: f.docType, docNo: f.docNo.trim() || null, issueDate: f.issueDate || null, expiryDate: f.expiryDate || null, documentId: f.documentId ? Number(f.documentId) : null });
      toast.success('Đã thêm giấy tờ – chờ bên mua xác minh.'); setF({ docType: 'BUSINESS_LICENSE', docNo: '', issueDate: '', expiryDate: '', documentId: '' }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm giấy tờ pháp lý" size="sm" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Loại giấy tờ" required error={errs.docType}><Select value={f.docType} onChange={e => setF({ ...f, docType: e.target.value })}>{Object.entries(legalDocType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Số hiệu" error={errs.docNo}><Input value={f.docNo} onChange={e => setF({ ...f, docNo: e.target.value })} /></Field>
        <Field label="Ngày cấp" error={errs.issueDate}><Input type="date" value={f.issueDate} onChange={e => setF({ ...f, issueDate: e.target.value })} /></Field>
        <Field label="Ngày hết hạn" error={errs.expiryDate}><Input type="date" value={f.expiryDate} onChange={e => setF({ ...f, expiryDate: e.target.value })} /></Field>
        {attachments && (
          <Field label="Bản scan đính kèm" error={errs.documentId} hint={attachments.length ? undefined : 'Tải tệp lên ở mục “Tài liệu” trước, rồi chọn tại đây.'}>
            <Select value={f.documentId} onChange={e => setF({ ...f, documentId: e.target.value })}>
              <option value="">— Không đính kèm —</option>{attachments.map(a => <option key={a.id} value={a.id}>{a.label}</option>)}
            </Select>
          </Field>)}
      </div>
    </Modal>
  );
}

export function LegalDocsCard({ docs, onAdd, onVerify, onRemove, attachments }: {
  docs: LegalDocumentDto[]; onAdd?: (i: LegalDocumentInput) => Promise<unknown>; onVerify?: (id: number) => Promise<unknown>; onRemove?: (id: number) => Promise<unknown>; attachments?: AttachmentOption[];
}) {
  const [open, setOpen] = useState(false);
  const act = (fn: () => Promise<unknown>, ok: string) => fn().then(() => toast.success(ok), toast.error);
  return (
    <Card>
      <CardHeader title="Giấy tờ pháp lý" subtitle="Hệ thống cảnh báo trước 30 ngày khi giấy tờ sắp hết hạn."
        actions={onAdd && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm</Button>} />
      {docs.length === 0 ? <EmptyState title="Chưa có giấy tờ" /> : (
        <ul className="divide-y divide-line">{docs.map(d => (
          <li key={d.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1">
              <p className="text-sm font-medium">{legalDocType[d.docType] ?? d.docType}{d.docNo && <span className="font-normal text-ink-muted"> · Số {d.docNo}</span>}</p>
              <p className="text-xs text-ink-muted">Cấp {fmtDate(d.issueDate)}{d.verifiedAt ? ` · Xác minh bởi ${d.verifiedByName} ${fmtDate(d.verifiedAt)}` : ''}</p>
            </div>
            <ExpiryBadge date={d.expiryDate} />
            {d.verifiedAt ? <Badge tone="success"><BadgeCheck className="h-3.5 w-3.5" aria-hidden />Đã xác minh</Badge> : <Badge tone="warning">Chưa xác minh</Badge>}
            {!d.verifiedAt && onVerify && <Button size="sm" variant="secondary" onClick={() => act(() => onVerify(d.id), 'Đã xác minh giấy tờ.')}>Xác minh</Button>}
            {!d.verifiedAt && onRemove && <IconButton label="Xóa giấy tờ" onClick={() => act(() => onRemove(d.id), 'Đã xóa.')}><X className="h-4 w-4" /></IconButton>}
          </li>))}</ul>
      )}
      {onAdd && <LegalDialog open={open} onClose={() => setOpen(false)} onAdd={onAdd} attachments={attachments} />}
    </Card>
  );
}
