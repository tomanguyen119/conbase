import { useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Edit3, Plus, X, Star } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { partnerApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import { partnerStatus as statusLabel } from '../../utils/labels';
import { PartnerRoleBadges } from '../../components/PartnerRoleBadges';

function ContactDialog({ partnerId, open, onClose }: { partnerId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ fullName: '', position: '', phone: '', email: '', isPrimary: false });
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!f.fullName.trim()) { setErr('Nhập họ tên.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await partnerApi.addContact(partnerId, { fullName: f.fullName.trim(), position: f.position || null, phone: f.phone || null, email: f.email || null, isPrimary: f.isPrimary });
      qc.invalidateQueries({ queryKey: ['partner', partnerId] }); toast.success('Đã thêm người liên hệ.'); setF({ fullName: '', position: '', phone: '', email: '', isPrimary: false }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm người liên hệ" size="sm" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4">
        <Field label="Họ tên" required><Input value={f.fullName} onChange={e => setF({ ...f, fullName: e.target.value })} /></Field>
        <Field label="Chức vụ"><Input value={f.position} onChange={e => setF({ ...f, position: e.target.value })} /></Field>
        <Field label="Điện thoại"><Input type="tel" value={f.phone} onChange={e => setF({ ...f, phone: e.target.value })} /></Field>
        <Field label="Email"><Input type="email" value={f.email} onChange={e => setF({ ...f, email: e.target.value })} /></Field>
        <Checkbox label="Liên hệ chính" checked={f.isPrimary} onChange={v => setF({ ...f, isPrimary: v })} />
      </div>
    </Modal>
  );
}

function BankDialog({ partnerId, open, onClose }: { partnerId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ bankName: '', bankBranch: '', accountNo: '', accountName: '', isDefault: false });
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!f.bankName.trim() || !f.accountNo.trim() || !f.accountName.trim()) { setErr('Nhập ngân hàng, số tài khoản và tên chủ tài khoản.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await partnerApi.addBank(partnerId, { bankName: f.bankName.trim(), bankBranch: f.bankBranch || null, accountNo: f.accountNo.trim(), accountName: f.accountName.trim(), isDefault: f.isDefault });
      qc.invalidateQueries({ queryKey: ['partner', partnerId] }); toast.success('Đã thêm tài khoản ngân hàng.'); setF({ bankName: '', bankBranch: '', accountNo: '', accountName: '', isDefault: false }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm tài khoản ngân hàng" size="sm" description="Tài khoản thụ hưởng dùng cho kế hoạch thanh toán. Thay đổi được ghi nhật ký kiểm toán."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4">
        <Field label="Ngân hàng" required><Input value={f.bankName} onChange={e => setF({ ...f, bankName: e.target.value })} /></Field>
        <Field label="Chi nhánh"><Input value={f.bankBranch} onChange={e => setF({ ...f, bankBranch: e.target.value })} /></Field>
        <Field label="Số tài khoản" required><Input inputMode="numeric" value={f.accountNo} onChange={e => setF({ ...f, accountNo: e.target.value })} /></Field>
        <Field label="Tên chủ tài khoản" required><Input value={f.accountName} onChange={e => setF({ ...f, accountName: e.target.value.toUpperCase() })} /></Field>
        <Checkbox label="Tài khoản mặc định" checked={f.isDefault} onChange={v => setF({ ...f, isDefault: v })} />
      </div>
    </Modal>
  );
}

export default function PartnerDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.core.partnerManage);
  const q = useQuery({ queryKey: ['partner', id], queryFn: () => partnerApi.get(id) });
  const [contactOpen, setContactOpen] = useState(false);
  const [bankOpen, setBankOpen] = useState(false);
  const [removeContact, setRemoveContact] = useState<number | null>(null);
  useCrumb(`/partners/${id}`, q.data?.partnerCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const p = q.data;
  const row = (l: string, v: React.ReactNode) => <div><dt className="text-sm text-ink-muted">{l}</dt><dd className="mt-0.5 text-sm font-medium">{v || '—'}</dd></div>;
  return (
    <>
      <PageHeader title={p.partnerName} meta={<><Badge>{p.partnerCode}</Badge><Badge tone={p.status === 'ACTIVE' ? 'success' : p.status === 'BLACKLISTED' ? 'danger' : 'neutral'}>{statusLabel[p.status] ?? p.status}</Badge><PartnerRoleBadges p={p} /></>}
        actions={canManage && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/partners/${id}/edit`)}>Sửa</Button>} />
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin pháp nhân" />
          <CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {row('Loại', p.partnerType === 'INDIVIDUAL' ? 'Cá nhân' : 'Tổ chức')}{row('Mã số thuế', p.taxCode)}{row('Tên viết tắt', p.shortName)}
            {row('Người đại diện', p.legalRepresentative)}{row('Điện thoại', p.phone)}{row('Email', p.email)}
            {row('Website', p.website)}<div className="sm:col-span-2">{row('Địa chỉ', p.address)}</div>
            {p.note && <div className="col-span-full">{row('Ghi chú', <span className="whitespace-pre-line font-normal">{p.note}</span>)}</div>}
          </dl></CardBody>
        </Card>
        <div className="space-y-4">
          <Card>
            <CardHeader title="Người liên hệ" actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setContactOpen(true)}>Thêm</Button>} />
            {p.contacts.length === 0 ? <EmptyState title="Chưa có người liên hệ" /> : (
              <ul className="divide-y divide-line">{p.contacts.map(c => (
                <li key={c.id} className="flex items-start gap-2 px-4 py-3">
                  <div className="min-w-0 flex-1">
                    <p className="flex items-center gap-1.5 text-sm font-medium">{c.fullName}{c.isPrimary && <Star className="h-3.5 w-3.5 fill-warning text-warning" aria-label="Liên hệ chính" />}</p>
                    <p className="text-xs text-ink-muted">{[c.position, c.phone, c.email].filter(Boolean).join(' · ')}</p>
                  </div>
                  {canManage && <IconButton label={`Xóa ${c.fullName}`} onClick={() => setRemoveContact(c.id)}><X className="h-4 w-4" /></IconButton>}
                </li>))}
              </ul>
            )}
          </Card>
          <Card>
            <CardHeader title="Tài khoản ngân hàng" actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setBankOpen(true)}>Thêm</Button>} />
            {p.bankAccounts.length === 0 ? <EmptyState title="Chưa có tài khoản" /> : (
              <ul className="divide-y divide-line">{p.bankAccounts.map(b => (
                <li key={b.id} className="px-4 py-3">
                  <p className="flex items-center gap-2 text-sm font-medium">{b.bankName}{b.isDefault && <Badge tone="primary">Mặc định</Badge>}</p>
                  <p className="font-mono text-sm tabular-nums">{b.accountNo}</p>
                  <p className="text-xs text-ink-muted">{b.accountName}{b.bankBranch ? ` · ${b.bankBranch}` : ''}</p>
                </li>))}
              </ul>
            )}
          </Card>
        </div>
      </div>
      <ContactDialog partnerId={id} open={contactOpen} onClose={() => setContactOpen(false)} />
      <BankDialog partnerId={id} open={bankOpen} onClose={() => setBankOpen(false)} />
      <ConfirmDialog open={removeContact != null} onClose={() => setRemoveContact(null)} title="Xóa người liên hệ" message="Xóa người liên hệ này khỏi đối tác?" confirmLabel="Xóa" tone="danger"
        onConfirm={async () => { await partnerApi.removeContact(id, removeContact!); qc.invalidateQueries({ queryKey: ['partner', id] }); toast.success('Đã xóa.'); }} />
    </>
  );
}
