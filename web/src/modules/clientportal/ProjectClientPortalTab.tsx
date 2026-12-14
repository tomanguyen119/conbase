import { useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Eye, KeyRound, Plus, RefreshCw, Send, UserPlus, UserX } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast,
} from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { portalAdminApi } from '../../services/clientPortalApi';
import { P } from '../../types/permissions';
import type {
  AccessDto, ApprovalInput, CandidateDto, ClientUserCreated, PasswordResetResult, PortalAdminDto, PublicationListItem, ReportInput, ReportListItem,
} from '../../types/clientportal';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { ActivityList, ApprovalDetail, NewThreadDialog, ReportView, ThreadView } from './ClientViews';
import { errText } from './util';
import {
  accessRoleLabel, approvalStatus, docCategoryLabel, itemTypeLabel, label, publicationStatus, reportStatus, reportTypeLabel, requestTypeLabel,
  threadKindLabel, threadStatus,
} from './labels';

/**
 * Project tab "Cổng CĐT": the contractor decides what the investor sees. Nothing reaches the portal unless it is published here
 * (documents, photos, issues, BIM models, reports) or a section is switched on (progress, milestones, acceptances, finance).
 */
export function ProjectClientPortalTab({ projectId }: { projectId: number }) {
  const [sub, setSub] = useState('setup');
  const q = useQuery({ queryKey: ['cpt-admin', projectId], queryFn: () => portalAdminApi.get(projectId) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  return (
    <div className="space-y-4" data-testid="project-client-portal">
      {!d.investorPartnerId && <Alert tone="warning">Dự án chưa có chủ đầu tư. Hãy chọn chủ đầu tư cho dự án trước khi mở cổng thông tin.</Alert>}
      {d.investorPartnerId && !d.setting.isEnabled && <Alert tone="info">Cổng chủ đầu tư của dự án đang tắt – tài khoản chủ đầu tư chưa xem được dự án này.</Alert>}
      <Tabs idPrefix="cptadm" value={sub} onChange={setSub} items={[
        { key: 'setup', label: 'Cấu hình & tài khoản' }, { key: 'content', label: 'Nội dung công bố', count: d.publications || undefined },
        { key: 'reports', label: 'Báo cáo' }, { key: 'approvals', label: 'Phê duyệt', count: d.pendingApprovals || undefined },
        { key: 'threads', label: 'Trao đổi', count: d.openThreads || undefined }, { key: 'activity', label: 'Lịch sử' },
      ]} />
      <div role="tabpanel" id={`cptadm-panel-${sub}`} aria-labelledby={`cptadm-${sub}`}>
        {sub === 'setup' && <SetupPanel d={d} />}
        {sub === 'content' && <ContentPanel projectId={projectId} />}
        {sub === 'reports' && <ReportsPanel projectId={projectId} />}
        {sub === 'approvals' && <ApprovalsPanel projectId={projectId} />}
        {sub === 'threads' && <ThreadsPanel projectId={projectId} />}
        {sub === 'activity' && <ActivityPanel projectId={projectId} />}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ setup: settings + accounts
function SetupPanel({ d }: { d: PortalAdminDto }) {
  const qc = useQueryClient();
  const pid = d.projectId;
  const canManage = useCan(P.cpt.manage);
  const [s, setS] = useState(d.setting);
  const [saving, setSaving] = useState(false);
  const [create, setCreate] = useState(false);
  const [grant, setGrant] = useState(false);
  const [edit, setEdit] = useState<AccessDto | null>(null);
  const [revoke, setRevoke] = useState<AccessDto | null>(null);
  const [deactivate, setDeactivate] = useState<AccessDto | null>(null);
  const [secret, setSecret] = useState<{ userName: string; password: string } | null>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['cpt-admin', pid] });
  const save = async () => {
    setSaving(true);
    try {
      const r = await portalAdminApi.saveSetting(pid, { isEnabled: s.isEnabled, showProgress: s.showProgress, showMilestones: s.showMilestones,
        showAcceptances: s.showAcceptances, showFinance: s.showFinance, welcomeNote: s.welcomeNote?.trim() || null });
      qc.setQueryData(['cpt-admin', pid], r); toast.success('Đã lưu cấu hình cổng chủ đầu tư.');
    } catch (e) { toast.error(errText(e)); } finally { setSaving(false); }
  };
  const reset = async (a: AccessDto) => {
    try { const r: PasswordResetResult = await portalAdminApi.resetPassword(pid, a.userId); setSecret({ userName: r.userName, password: r.temporaryPassword }); }
    catch (e) { toast.error(errText(e)); }
  };
  const active = d.accesses.filter(a => a.status === 'ACTIVE');
  const grantable = d.organizationUsers.filter(u => u.status === 'ACTIVE' && !active.some(a => a.userId === u.id));
  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(0,22rem)_1fr]">
      <Card>
        <CardHeader title="Cấu hình" subtitle={d.investorName ? `Chủ đầu tư: ${d.investorName}` : undefined} />
        <CardBody className="space-y-3">
          <Checkbox label="Mở cổng thông tin cho chủ đầu tư" checked={s.isEnabled} disabled={!canManage} onChange={v => setS({ ...s, isEnabled: v })} />
          <fieldset className="space-y-2 rounded-lg border border-line p-3">
            <legend className="px-1 text-sm font-medium">Mục hiển thị trực tiếp</legend>
            <Checkbox label="Tiến độ đã xác nhận (kế hoạch – thực tế)" checked={s.showProgress} disabled={!canManage} onChange={v => setS({ ...s, showProgress: v })} />
            <Checkbox label="Mốc tiến độ" checked={s.showMilestones} disabled={!canManage} onChange={v => setS({ ...s, showMilestones: v })} />
            <Checkbox label="Nghiệm thu với chủ đầu tư" checked={s.showAcceptances} disabled={!canManage} onChange={v => setS({ ...s, showAcceptances: v })} />
            <Checkbox label="Hợp đồng & thanh toán (phía doanh thu)" checked={s.showFinance} disabled={!canManage} onChange={v => setS({ ...s, showFinance: v })} />
            <p className="text-xs text-ink-muted">Không bao giờ hiển thị giá vốn, ngân sách, lợi nhuận, giá mua, nhà cung cấp hay thầu phụ.</p>
          </fieldset>
          <Field label="Lời chào trên cổng"><Textarea value={s.welcomeNote ?? ''} disabled={!canManage} maxLength={1000} rows={3} onChange={e => setS({ ...s, welcomeNote: e.target.value })} /></Field>
          {canManage && <Button onClick={save} loading={saving}>Lưu cấu hình</Button>}
          {d.setting.updatedAt && <p className="text-xs text-ink-muted">Cập nhật {fmtDateTime(d.setting.updatedAt)}{d.setting.updatedByName ? ` – ${d.setting.updatedByName}` : ''}</p>}
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Tài khoản chủ đầu tư" subtitle="Mỗi tài khoản chỉ xem các dự án được cấp quyền, trong thời hạn cấp."
          actions={canManage && d.investorPartnerId && <>
            {grantable.length > 0 && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setGrant(true)}>Cấp quyền tài khoản có sẵn</Button>}
            <Button size="sm" icon={<UserPlus className="h-4 w-4" />} onClick={() => setCreate(true)}>Tạo tài khoản</Button></>} />
        {d.accesses.length === 0 ? <EmptyState title="Chưa có tài khoản chủ đầu tư nào" /> : (
          <ul className="divide-y divide-line" data-testid="cpt-accesses">{d.accesses.map(a => (
            <li key={a.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
              <span className="min-w-0"><span className="block font-medium">{a.fullName} <span className="font-normal text-ink-muted">({a.userName})</span></span>
                <span className="text-xs text-ink-muted">{accessRoleLabel[a.accessRole] ?? a.accessRole}{a.canViewFinance ? ' · xem tài chính' : ''}
                  {a.validTo ? ` · đến ${fmtDate(a.validTo)}` : ''} · đăng nhập gần nhất {fmtDateTime(a.lastLoginAt)}</span>
                {a.status === 'REVOKED' && <span className="block text-xs text-danger">Đã thu hồi {fmtDate(a.revokedAt)}: {a.revokeReason}</span>}</span>
              <span className="flex flex-wrap items-center gap-2">
                {a.userStatus !== 'ACTIVE' && <Badge tone="neutral">Tài khoản đã khóa</Badge>}
                <Badge tone={a.status === 'ACTIVE' ? 'success' : 'neutral'}>{a.status === 'ACTIVE' ? 'Đang có quyền' : 'Đã thu hồi'}</Badge>
                {canManage && a.status === 'ACTIVE' && <>
                  <Button size="sm" variant="ghost" onClick={() => setEdit(a)}>Sửa quyền</Button>
                  <Button size="sm" variant="ghost" icon={<KeyRound className="h-4 w-4" />} onClick={() => reset(a)}>Đặt lại mật khẩu</Button>
                  <Button size="sm" variant="ghost" onClick={() => setRevoke(a)}>Thu hồi</Button>
                  {a.userStatus === 'ACTIVE' && <Button size="sm" variant="ghost" icon={<UserX className="h-4 w-4" />} onClick={() => setDeactivate(a)}>Khóa tài khoản</Button>}
                </>}
              </span>
            </li>))}</ul>)}
      </Card>
      {create && <AccessDialog mode="create" onClose={() => setCreate(false)} onSave={async v => {
        const r: ClientUserCreated = await portalAdminApi.createUser(pid, { userName: v.userName!, fullName: v.fullName!, email: v.email!, phone: v.phone || null,
          accessRole: v.accessRole, canViewFinance: v.canViewFinance, validTo: v.validTo || null });
        setCreate(false); refresh(); setSecret({ userName: r.userName, password: r.temporaryPassword });
      }} />}
      {grant && <AccessDialog mode="grant" users={grantable.map(u => ({ id: u.id, label: `${u.fullName} (${u.userName})` }))} onClose={() => setGrant(false)} onSave={async v => {
        await portalAdminApi.grant(pid, { userId: v.userId!, accessRole: v.accessRole, canViewFinance: v.canViewFinance, validFrom: v.validFrom || null, validTo: v.validTo || null });
        setGrant(false); refresh(); toast.success('Đã cấp quyền.');
      }} />}
      {edit && <AccessDialog mode="edit" initial={edit} onClose={() => setEdit(null)} onSave={async v => {
        await portalAdminApi.updateAccess(pid, edit.id, { accessRole: v.accessRole, canViewFinance: v.canViewFinance, validFrom: v.validFrom || null, validTo: v.validTo || null });
        setEdit(null); refresh(); toast.success('Đã cập nhật quyền.');
      }} />}
      <ConfirmDialog open={!!revoke} title="Thu hồi quyền xem dự án" message={`Tài khoản ${revoke?.userName} sẽ không còn xem được dự án này.`} confirmLabel="Thu hồi" tone="danger"
        requireReason onClose={() => setRevoke(null)} onConfirm={async r => { await portalAdminApi.revoke(pid, revoke!.id, r); refresh(); toast.success('Đã thu hồi quyền.'); }} />
      <ConfirmDialog open={!!deactivate} title="Khóa tài khoản chủ đầu tư" message={`Khóa tài khoản ${deactivate?.userName}: tài khoản không đăng nhập được và mọi quyền xem dự án bị thu hồi.`}
        confirmLabel="Khóa tài khoản" tone="danger" requireReason onClose={() => setDeactivate(null)}
        onConfirm={async r => { qc.setQueryData(['cpt-admin', pid], await portalAdminApi.deactivate(pid, deactivate!.userId, r)); toast.success('Đã khóa tài khoản.'); }} />
      {secret && (
        <Modal open onClose={() => setSecret(null)} title="Mật khẩu tạm thời" footer={<Button onClick={() => setSecret(null)}>Đã ghi nhận</Button>}>
          <div className="space-y-3 text-sm" data-testid="cpt-temp-password">
            <p>Tài khoản <strong>{secret.userName}</strong>. Mật khẩu tạm thời chỉ hiển thị một lần; người dùng phải đổi mật khẩu ở lần đăng nhập đầu tiên.</p>
            <p className="rounded-lg bg-canvas px-3 py-2 font-mono text-base" aria-label="Mật khẩu tạm thời">{secret.password}</p>
            <p className="text-ink-muted">Hãy gửi mật khẩu qua kênh an toàn, tách riêng với tên đăng nhập.</p>
          </div>
        </Modal>)}
    </div>
  );
}

interface AccessForm { userName?: string; fullName?: string; email?: string; phone?: string; userId?: number; accessRole: string; canViewFinance: boolean; validFrom?: string; validTo?: string }

function AccessDialog({ mode, initial, users, onClose, onSave }: {
  mode: 'create' | 'grant' | 'edit'; initial?: AccessDto; users?: { id: number; label: string }[]; onClose: () => void; onSave: (v: AccessForm) => Promise<unknown>;
}) {
  const [v, setV] = useState<AccessForm>({ accessRole: initial?.accessRole ?? 'VIEWER', canViewFinance: initial?.canViewFinance ?? false,
    validFrom: initial?.validFrom ?? '', validTo: initial?.validTo ?? '', userId: users?.[0]?.id });
  const [err, setErr] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const x: Record<string, string> = {};
    if (mode === 'create') {
      if (!v.userName?.trim() || !/^[A-Za-z0-9._-]{3,50}$/.test(v.userName.trim())) x.userName = 'Tên đăng nhập 3–50 ký tự: chữ, số, dấu chấm, gạch.';
      if (!v.fullName?.trim()) x.fullName = 'Nhập họ tên.';
      if (!v.email?.trim() || !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(v.email.trim())) x.email = 'Email không hợp lệ.';
    }
    if (mode === 'grant' && !v.userId) x.userId = 'Chọn tài khoản.';
    if (v.validFrom && v.validTo && v.validTo < v.validFrom) x.validTo = 'Ngày kết thúc phải sau ngày bắt đầu.';
    setErr(x);
    if (Object.keys(x).length) return;
    setBusy(true);
    try { await onSave({ ...v, userName: v.userName?.trim(), fullName: v.fullName?.trim(), email: v.email?.trim() }); }
    catch (ex) { setErr({ form: errText(ex) }); } finally { setBusy(false); }
  };
  const title = mode === 'create' ? 'Tạo tài khoản chủ đầu tư' : mode === 'grant' ? 'Cấp quyền xem dự án' : 'Sửa quyền';
  return (
    <Modal open onClose={onClose} title={title} footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-access" loading={busy}>Lưu</Button></>}>
      <form id="cpt-access" onSubmit={submit} className="space-y-4" noValidate>
        {err.form && <Alert tone="danger">{err.form}</Alert>}
        {mode === 'create' && <>
          <Field label="Tên đăng nhập" required error={err.userName}><Input value={v.userName ?? ''} onChange={e => setV({ ...v, userName: e.target.value })} autoComplete="off" /></Field>
          <Field label="Họ tên" required error={err.fullName}><Input value={v.fullName ?? ''} onChange={e => setV({ ...v, fullName: e.target.value })} /></Field>
          <Field label="Email" required error={err.email}><Input type="email" value={v.email ?? ''} onChange={e => setV({ ...v, email: e.target.value })} /></Field>
          <Field label="Điện thoại"><Input value={v.phone ?? ''} onChange={e => setV({ ...v, phone: e.target.value })} /></Field>
        </>}
        {mode === 'grant' && <Field label="Tài khoản của chủ đầu tư" required error={err.userId}>
          <Select value={v.userId ?? ''} onChange={e => setV({ ...v, userId: Number(e.target.value) || undefined })}>
            {users?.map(u => <option key={u.id} value={u.id}>{u.label}</option>)}</Select></Field>}
        <Field label="Vai trò"><Select value={v.accessRole} onChange={e => setV({ ...v, accessRole: e.target.value })}>
          {Object.entries(accessRoleLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
        <Checkbox label="Được xem hợp đồng & thanh toán (khi mục tài chính được bật)" checked={v.canViewFinance} onChange={c => setV({ ...v, canViewFinance: c })} />
        <div className="grid gap-3 sm:grid-cols-2">
          {mode !== 'create' && <Field label="Hiệu lực từ"><Input type="date" value={v.validFrom ?? ''} onChange={e => setV({ ...v, validFrom: e.target.value })} /></Field>}
          <Field label="Hiệu lực đến" error={err.validTo}><Input type="date" value={v.validTo ?? ''} onChange={e => setV({ ...v, validTo: e.target.value })} /></Field>
        </div>
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ publications
function ContentPanel({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canPublish = useCan(P.cpt.publish);
  const [itemType, setItemType] = useState('');
  const [status, setStatus] = useState('ACTIVE');
  const [publish, setPublish] = useState(false);
  const [withdraw, setWithdraw] = useState<PublicationListItem | null>(null);
  const q = useQuery({ queryKey: ['cpt-pubs', projectId, itemType, status], queryFn: () => portalAdminApi.publications(projectId, { itemType: itemType || undefined, status: status || undefined, pageSize: 200 }) });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['cpt-pubs', projectId] }); qc.invalidateQueries({ queryKey: ['cpt-admin', projectId] }); };
  const newVersion = async (p: PublicationListItem) => {
    try { await portalAdminApi.publishVersion(projectId, p.id); toast.success(`Đã công bố phiên bản ${p.sourceCurrentVersion}.`); refresh(); } catch (e) { toast.error(errText(e)); }
  };
  return (
    <Card>
      <CardHeader title="Nội dung đã công bố cho chủ đầu tư" subtitle="Tài liệu nội bộ, bản mật, hồ sơ đấu thầu, NCC/thầu phụ không bao giờ có trong danh sách chọn."
        actions={canPublish && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setPublish(true)}>Công bố</Button>} />
      <div className="flex flex-wrap gap-3 px-4 pb-3 sm:px-5">
        <Field label="Loại"><Select value={itemType} onChange={e => setItemType(e.target.value)}><option value="">Tất cả</option>
          {Object.entries(itemTypeLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
        <Field label="Trạng thái"><Select value={status} onChange={e => setStatus(e.target.value)}><option value="">Tất cả</option>
          {Object.entries(publicationStatus).map(([k, l]) => <option key={k} value={k}>{l.label}</option>)}</Select></Field>
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} /> : !q.data.items.length ? <EmptyState title="Chưa công bố nội dung nào" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-publications">{q.data.items.map(p => {
          const behind = p.itemType === 'DOCUMENT' && p.sourceCurrentVersion != null && (p.latestVersionNo ?? 0) < p.sourceCurrentVersion;
          return (
            <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
              <span className="min-w-0"><span className="block font-medium">{p.title}</span>
                <span className="text-xs text-ink-muted">{label(itemTypeLabel, p.itemType)}{p.itemType === 'DOCUMENT' ? ` · ${label(docCategoryLabel, p.category)}` : ''}
                  {p.sourceNo ? ` · ${p.sourceNo}` : ''}{p.latestVersionNo ? ` · đã công bố phiên bản ${p.latestVersionNo}` : ''}{p.origin === 'CLIENT' ? ' · do CĐT gửi' : ''} · {fmtDateTime(p.publishedAt)}</span>
                {p.withdrawReason && <span className="block text-xs text-ink-muted">Thu hồi: {p.withdrawReason}</span>}</span>
              <span className="flex flex-wrap items-center gap-2">
                {behind && <Badge tone="warning">Có phiên bản {p.sourceCurrentVersion} chưa công bố</Badge>}
                <LabelBadge map={publicationStatus} status={p.status} />
                {canPublish && p.status === 'ACTIVE' && behind && <Button size="sm" variant="secondary" icon={<RefreshCw className="h-4 w-4" />} onClick={() => newVersion(p)}>Công bố phiên bản mới</Button>}
                {canPublish && p.status === 'ACTIVE' && <Button size="sm" variant="ghost" onClick={() => setWithdraw(p)}>Thu hồi</Button>}
              </span>
            </li>);
        })}</ul>)}
      {publish && <PublishDialog projectId={projectId} onClose={() => setPublish(false)} onDone={() => { setPublish(false); refresh(); }} />}
      <ConfirmDialog open={!!withdraw} title="Thu hồi nội dung" message={`“${withdraw?.title}” sẽ không còn hiển thị trên cổng chủ đầu tư. Lịch sử công bố vẫn được giữ.`}
        confirmLabel="Thu hồi" tone="danger" requireReason onClose={() => setWithdraw(null)}
        onConfirm={async r => { await portalAdminApi.withdraw(projectId, withdraw!.id, r); refresh(); toast.success('Đã thu hồi.'); }} />
    </Card>
  );
}

function PublishDialog({ projectId, onClose, onDone }: { projectId: number; onClose: () => void; onDone: () => void }) {
  const [itemType, setItemType] = useState('DOCUMENT');
  const [search, setSearch] = useState('');
  const [pick, setPick] = useState<CandidateDto | null>(null);
  const [category, setCategory] = useState('DESIGN');
  const [title, setTitle] = useState('');
  const [note, setNote] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const c = useQuery({ queryKey: ['cpt-candidates', projectId, itemType, search], queryFn: () => portalAdminApi.candidates(projectId, itemType, search || undefined) });
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!pick) { setErr('Chọn nội dung cần công bố.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await portalAdminApi.publish(projectId, { itemType, sourceId: pick.sourceId, category: itemType === 'DOCUMENT' ? category : null, title: title.trim() || null, note: note.trim() || null });
      toast.success('Đã công bố cho chủ đầu tư.'); onDone();
    } catch (ex) { setErr(errText(ex)); } finally { setBusy(false); }
  };
  return (
    <Modal open size="lg" onClose={onClose} title="Công bố cho chủ đầu tư"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-publish" loading={busy}>Công bố</Button></>}>
      <form id="cpt-publish" onSubmit={submit} className="space-y-4" noValidate>
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Loại nội dung"><Select value={itemType} onChange={e => { setItemType(e.target.value); setPick(null); }}>
            {Object.entries(itemTypeLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
          <Field label="Tìm"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Số hoặc tên" /></Field>
        </div>
        <fieldset>
          <legend className="mb-2 text-sm font-medium">Chọn nội dung (chỉ hiện nội dung được phép công bố)</legend>
          {c.isLoading ? <PageLoader /> : c.error ? <ErrorState error={c.error} /> : !c.data?.length ? <p className="text-sm text-ink-muted">Không có nội dung phù hợp chưa công bố.</p> : (
            <ul className="max-h-64 space-y-1 overflow-y-auto" data-testid="cpt-candidates">{c.data.map(x => (
              <li key={x.sourceId}><label className="flex cursor-pointer items-start gap-2 rounded-lg border border-line px-3 py-2 text-sm has-[:checked]:border-primary has-[:checked]:bg-primary/5">
                <input type="radio" name="cpt-candidate" className="mt-1" checked={pick?.sourceId === x.sourceId} onChange={() => { setPick(x); if (!title) setTitle(''); }} />
                <span><span className="block font-medium">{x.label}</span><span className="text-xs text-ink-muted">{x.detail}{x.date ? ` · ${fmtDate(x.date)}` : ''}
                  {x.currentVersion ? ` · phiên bản ${x.currentVersion}` : ''}</span></span></label></li>))}</ul>)}
        </fieldset>
        {itemType === 'DOCUMENT' && <Field label="Nhóm tài liệu trên cổng" required><Select value={category} onChange={e => setCategory(e.target.value)}>
          {Object.entries(docCategoryLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>}
        <Field label="Tiêu đề hiển thị" hint="Để trống: dùng tên gốc."><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={300} /></Field>
        <Field label="Ghi chú cho chủ đầu tư"><Textarea value={note} onChange={e => setNote(e.target.value)} rows={2} maxLength={1000} /></Field>
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ reports
function ReportsPanel({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canPublish = useCan(P.cpt.publish);
  const [form, setForm] = useState<{ edit?: ReportListItem } | null>(null);
  const [view, setView] = useState<number | null>(null);
  const [withdraw, setWithdraw] = useState<ReportListItem | null>(null);
  const q = useQuery({ queryKey: ['cpt-adm-reports', projectId], queryFn: () => portalAdminApi.reports(projectId) });
  const r = useQuery({ queryKey: ['cpt-adm-report', projectId, view], queryFn: () => portalAdminApi.report(projectId, view!), enabled: view != null });
  const refresh = () => qc.invalidateQueries({ queryKey: ['cpt-adm-reports', projectId] });
  const publish = async (x: ReportListItem) => {
    try { await portalAdminApi.publishReport(projectId, x.id); toast.success('Đã công bố báo cáo.'); refresh(); } catch (e) { toast.error(errText(e)); }
  };
  return (
    <Card>
      <CardHeader title="Báo cáo tuần / tháng cho chủ đầu tư" subtitle="Số liệu tiến độ, mốc, nghiệm thu được chốt khi công bố."
        actions={canPublish && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setForm({})}>Lập báo cáo</Button>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Chưa có báo cáo" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-adm-reports">{q.data.map(x => (
          <li key={x.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
            <span className="min-w-0"><span className="block font-medium">{x.title}</span>
              <span className="text-xs text-ink-muted">{x.reportNo} · {label(reportTypeLabel, x.reportType)} · {fmtDate(x.periodFrom)} – {fmtDate(x.periodTo)}</span></span>
            <span className="flex flex-wrap items-center gap-2">
              <LabelBadge map={reportStatus} status={x.status} />
              <Button size="sm" variant="ghost" icon={<Eye className="h-4 w-4" />} onClick={() => setView(x.id)}>Xem</Button>
              {canPublish && x.status === 'DRAFT' && <><Button size="sm" variant="ghost" onClick={() => setForm({ edit: x })}>Sửa</Button>
                <Button size="sm" variant="secondary" onClick={() => publish(x)}>Công bố</Button></>}
              {canPublish && x.status === 'PUBLISHED' && <Button size="sm" variant="ghost" onClick={() => setWithdraw(x)}>Thu hồi</Button>}
            </span>
          </li>))}</ul>)}
      {form && <ReportDialog projectId={projectId} edit={form.edit} onClose={() => setForm(null)} onDone={() => { setForm(null); refresh(); }} />}
      {view != null && <Modal open size="lg" onClose={() => setView(null)} title={r.data?.header.title ?? 'Báo cáo'}>
        {r.isLoading ? <PageLoader /> : r.error || !r.data ? <ErrorState error={r.error} /> : <ReportView r={r.data} />}</Modal>}
      <ConfirmDialog open={!!withdraw} title="Thu hồi báo cáo" message="Báo cáo sẽ không còn hiển thị trên cổng chủ đầu tư." confirmLabel="Thu hồi" tone="danger" requireReason
        onClose={() => setWithdraw(null)} onConfirm={async rs => { await portalAdminApi.withdrawReport(projectId, withdraw!.id, rs); refresh(); toast.success('Đã thu hồi báo cáo.'); }} />
    </Card>
  );
}

function ReportDialog({ projectId, edit, onClose, onDone }: { projectId: number; edit?: ReportListItem; onClose: () => void; onDone: () => void }) {
  const existing = useQuery({ queryKey: ['cpt-adm-report', projectId, edit?.id], queryFn: () => portalAdminApi.report(projectId, edit!.id), enabled: !!edit });
  const [v, setV] = useState<ReportInput | null>(edit ? null : { reportType: 'WEEKLY', periodFrom: '', periodTo: '', title: '', summary: '', nextSteps: '' });
  const [err, setErr] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  if (edit && !v && existing.data) {
    const h = existing.data.header;
    setV({ reportType: h.reportType, periodFrom: h.periodFrom, periodTo: h.periodTo, title: h.title, summary: existing.data.summary, nextSteps: existing.data.nextSteps ?? '' });
  }
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!v) return;
    const x: Record<string, string> = {};
    if (!v.periodFrom) x.periodFrom = 'Chọn ngày bắt đầu kỳ.';
    if (!v.periodTo) x.periodTo = 'Chọn ngày kết thúc kỳ.';
    else if (v.periodFrom && v.periodTo < v.periodFrom) x.periodTo = 'Ngày kết thúc phải sau ngày bắt đầu.';
    if (!v.title.trim()) x.title = 'Nhập tiêu đề.';
    if (!v.summary.trim()) x.summary = 'Nhập tóm tắt.';
    setErr(x);
    if (Object.keys(x).length) return;
    setBusy(true);
    const body = { ...v, title: v.title.trim(), summary: v.summary.trim(), nextSteps: v.nextSteps?.trim() || null };
    try { if (edit) await portalAdminApi.updateReport(projectId, edit.id, body); else await portalAdminApi.createReport(projectId, body); toast.success('Đã lưu bản nháp báo cáo.'); onDone(); }
    catch (ex) { setErr({ form: errText(ex) }); } finally { setBusy(false); }
  };
  return (
    <Modal open size="lg" onClose={onClose} title={edit ? 'Sửa báo cáo' : 'Lập báo cáo cho chủ đầu tư'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-report-form" loading={busy} disabled={!v}>Lưu nháp</Button></>}>
      {!v ? <PageLoader /> : (
        <form id="cpt-report-form" onSubmit={submit} className="space-y-4" noValidate>
          {err.form && <Alert tone="danger">{err.form}</Alert>}
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Loại"><Select value={v.reportType} onChange={e => setV({ ...v, reportType: e.target.value })}>
              {Object.entries(reportTypeLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
            <Field label="Từ ngày" required error={err.periodFrom}><Input type="date" value={v.periodFrom} onChange={e => setV({ ...v, periodFrom: e.target.value })} /></Field>
            <Field label="Đến ngày" required error={err.periodTo}><Input type="date" value={v.periodTo} onChange={e => setV({ ...v, periodTo: e.target.value })} /></Field>
          </div>
          <Field label="Tiêu đề" required error={err.title}><Input value={v.title} onChange={e => setV({ ...v, title: e.target.value })} maxLength={300} /></Field>
          <Field label="Tóm tắt" required error={err.summary}><Textarea value={v.summary} onChange={e => setV({ ...v, summary: e.target.value })} rows={5} maxLength={8000} /></Field>
          <Field label="Kế hoạch kỳ tới"><Textarea value={v.nextSteps ?? ''} onChange={e => setV({ ...v, nextSteps: e.target.value })} rows={3} maxLength={4000} /></Field>
          <p className="text-xs text-ink-muted">Tuần: tối đa 14 ngày; tháng: tối đa 63 ngày. Số liệu tiến độ được lấy tự động từ dữ liệu đã xác nhận.</p>
        </form>)}
    </Modal>
  );
}

// ------------------------------------------------------------------ approvals
function ApprovalsPanel({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canSubmit = useCan(P.cpt.approvalSubmit);
  const [status, setStatus] = useState('');
  const [open, setOpen] = useState<number | null>(null);
  const [create, setCreate] = useState(false);
  const [resubmit, setResubmit] = useState(false);
  const [cancel, setCancel] = useState(false);
  const q = useQuery({ queryKey: ['cpt-adm-approvals', projectId, status], queryFn: () => portalAdminApi.approvals(projectId, status || undefined) });
  const a = useQuery({ queryKey: ['cpt-adm-approval', projectId, open], queryFn: () => portalAdminApi.approval(projectId, open!), enabled: open != null });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['cpt-adm-approvals', projectId] }); qc.invalidateQueries({ queryKey: ['cpt-adm-approval', projectId] }); qc.invalidateQueries({ queryKey: ['cpt-admin', projectId] }); };
  const st = a.data?.header.status;
  return (
    <Card>
      <CardHeader title="Yêu cầu phê duyệt gửi chủ đầu tư" subtitle="Chủ đầu tư quyết định trên cổng, có xác thực lại mật khẩu; nhà thầu không thể duyệt thay."
        actions={canSubmit && <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => setCreate(true)}>Trình phê duyệt</Button>} />
      <div className="px-4 pb-3 sm:px-5"><Field label="Trạng thái"><Select value={status} onChange={e => setStatus(e.target.value)}><option value="">Tất cả</option>
        {Object.entries(approvalStatus).map(([k, l]) => <option key={k} value={k}>{l.label}</option>)}</Select></Field></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Chưa có yêu cầu phê duyệt" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-adm-approvals">{q.data.map(x => (
          <li key={x.id}><button type="button" className="flex w-full flex-wrap items-center justify-between gap-2 px-4 py-3 text-left text-sm hover:bg-canvas sm:px-5" onClick={() => setOpen(x.id)}>
            <span className="min-w-0"><span className="block font-medium">{x.title}</span>
              <span className="text-xs text-ink-muted">{x.approvalNo} · {label(requestTypeLabel, x.requestType)} · Lần {x.round} · {x.documents} tài liệu{x.decidedByName ? ` · ${x.decidedByName}` : ''}</span></span>
            <LabelBadge map={approvalStatus} status={x.status} />
          </button></li>))}</ul>)}
      {open != null && (
        <Modal open size="lg" onClose={() => setOpen(null)} title={a.data?.header.title ?? 'Yêu cầu phê duyệt'}
          footer={canSubmit && a.data && <>
            {(st === 'NEEDS_INFO' || st === 'REJECTED') && <Button onClick={() => setResubmit(true)}>Trình lại</Button>}
            {(st === 'PENDING' || st === 'NEEDS_INFO') && <Button variant="secondary" onClick={() => setCancel(true)}>Hủy yêu cầu</Button>}
          </>}>
          {a.isLoading ? <PageLoader /> : a.error || !a.data ? <ErrorState error={a.error} /> : <ApprovalDetail a={a.data} />}
        </Modal>)}
      {create && <SubmitApprovalDialog projectId={projectId} onClose={() => setCreate(false)} onDone={() => { setCreate(false); refresh(); }} />}
      <ConfirmDialog open={resubmit} title="Trình lại" message="Trình lại với các tài liệu đang công bố (phiên bản mới nhất)." confirmLabel="Trình lại" requireReason reasonLabel="Nội dung đã bổ sung / chỉnh sửa"
        onClose={() => setResubmit(false)} onConfirm={async c => { await portalAdminApi.resubmit(projectId, open!, c); refresh(); toast.success('Đã trình lại.'); }} />
      <ConfirmDialog open={cancel} title="Hủy yêu cầu phê duyệt" message="Chủ đầu tư sẽ không còn quyết định được yêu cầu này." confirmLabel="Hủy yêu cầu" tone="danger" requireReason
        onClose={() => setCancel(false)} onConfirm={async r => { await portalAdminApi.cancel(projectId, open!, r); refresh(); toast.success('Đã hủy yêu cầu.'); }} />
    </Card>
  );
}

function SubmitApprovalDialog({ projectId, onClose, onDone }: { projectId: number; onClose: () => void; onDone: () => void }) {
  const [v, setV] = useState<ApprovalInput>({ requestType: 'DESIGN', title: '', description: '', dueDate: '', publicationIds: [], milestoneId: null });
  const [err, setErr] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const isMs = v.requestType === 'MILESTONE';
  const docs = useQuery({ queryKey: ['cpt-pubs', projectId, 'DOCUMENT', 'ACTIVE', 'pick'], queryFn: () => portalAdminApi.publications(projectId, { itemType: 'DOCUMENT', status: 'ACTIVE', pageSize: 200 }), enabled: !isMs });
  const ms = useQuery({ queryKey: ['cpt-adm-milestones', projectId], queryFn: () => portalAdminApi.milestones(projectId), enabled: isMs });
  const toggle = (id: number) => setV(x => ({ ...x, publicationIds: x.publicationIds?.includes(id) ? x.publicationIds.filter(i => i !== id) : [...(x.publicationIds ?? []), id] }));
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const x: Record<string, string> = {};
    if (!v.title.trim()) x.title = 'Nhập tiêu đề.';
    if (isMs && !v.milestoneId) x.milestone = 'Chọn mốc cần xác nhận.';
    if (!isMs && !v.publicationIds?.length) x.docs = 'Chọn ít nhất một tài liệu đã công bố.';
    setErr(x);
    if (Object.keys(x).length) return;
    setBusy(true);
    try {
      await portalAdminApi.submit(projectId, { requestType: v.requestType, title: v.title.trim(), description: v.description?.trim() || null, dueDate: v.dueDate || null,
        milestoneId: isMs ? v.milestoneId : null, publicationIds: isMs ? [] : v.publicationIds });
      toast.success('Đã trình chủ đầu tư phê duyệt.'); onDone();
    } catch (ex) { setErr({ form: errText(ex) }); } finally { setBusy(false); }
  };
  return (
    <Modal open size="lg" onClose={onClose} title="Trình chủ đầu tư phê duyệt"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-submit" loading={busy}>Trình</Button></>}>
      <form id="cpt-submit" onSubmit={submit} className="space-y-4" noValidate>
        {err.form && <Alert tone="danger">{err.form}</Alert>}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Loại yêu cầu"><Select value={v.requestType} onChange={e => setV({ ...v, requestType: e.target.value })}>
            {Object.entries(requestTypeLabel).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
          <Field label="Hạn phản hồi"><Input type="date" value={v.dueDate ?? ''} onChange={e => setV({ ...v, dueDate: e.target.value })} /></Field>
        </div>
        <Field label="Tiêu đề" required error={err.title}><Input value={v.title} onChange={e => setV({ ...v, title: e.target.value })} maxLength={300} /></Field>
        <Field label="Mô tả"><Textarea value={v.description ?? ''} onChange={e => setV({ ...v, description: e.target.value })} rows={3} maxLength={4000} /></Field>
        {isMs ? (
          <Field label="Mốc cần xác nhận" required error={err.milestone}>
            <Select value={v.milestoneId ?? ''} onChange={e => setV({ ...v, milestoneId: Number(e.target.value) || null })}>
              <option value="">Chọn mốc…</option>
              {ms.data?.filter(m => m.status !== 'CANCELLED').map(m => <option key={m.id} value={m.id}>{m.name} · {fmtDate(m.plannedDate)}</option>)}</Select></Field>
        ) : (
          <fieldset>
            <legend className="mb-2 text-sm font-medium">Tài liệu đã công bố kèm theo <span className="text-danger">*</span></legend>
            {err.docs && <p className="mb-2 text-sm text-danger" role="alert">{err.docs}</p>}
            {docs.isLoading ? <PageLoader /> : !docs.data?.items.length ? <p className="text-sm text-ink-muted">Chưa có tài liệu nào được công bố. Hãy công bố tài liệu ở mục “Nội dung công bố” trước.</p> : (
              <ul className="max-h-60 space-y-1 overflow-y-auto">{docs.data.items.map(p => (
                <li key={p.id}><label className="flex cursor-pointer items-center gap-2 rounded-lg border border-line px-3 py-2 text-sm">
                  <input type="checkbox" checked={!!v.publicationIds?.includes(p.id)} onChange={() => toggle(p.id)} />
                  <span>{p.title} <span className="text-xs text-ink-muted">{p.sourceNo} · phiên bản {p.latestVersionNo}</span></span></label></li>))}</ul>)}
          </fieldset>)}
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ threads + activity
function ThreadsPanel({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canReply = useCan(P.cpt.publish);
  const [status, setStatus] = useState('');
  const [open, setOpen] = useState<number | null>(null);
  const [create, setCreate] = useState(false);
  const q = useQuery({ queryKey: ['cpt-adm-threads', projectId, status], queryFn: () => portalAdminApi.threads(projectId, status || undefined) });
  const t = useQuery({ queryKey: ['cpt-adm-thread', projectId, open], queryFn: () => portalAdminApi.thread(projectId, open!), enabled: open != null });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['cpt-adm-threads', projectId] }); qc.invalidateQueries({ queryKey: ['cpt-admin', projectId] }); };
  return (
    <Card>
      <CardHeader title="Trao đổi với chủ đầu tư" actions={canReply && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreate(true)}>Tạo trao đổi</Button>} />
      <div className="px-4 pb-3 sm:px-5"><Field label="Trạng thái"><Select value={status} onChange={e => setStatus(e.target.value)}><option value="">Tất cả</option>
        {Object.entries(threadStatus).map(([k, l]) => <option key={k} value={k}>{l.label}</option>)}</Select></Field></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Chưa có trao đổi" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-adm-threads">{q.data.map(x => (
          <li key={x.id}><button type="button" className="flex w-full flex-wrap items-center justify-between gap-2 px-4 py-3 text-left text-sm hover:bg-canvas sm:px-5" onClick={() => setOpen(x.id)}>
            <span className="min-w-0"><span className="block font-medium">{x.subject}</span>
              <span className="text-xs text-ink-muted">{label(threadKindLabel, x.kind)} · {x.createdSide === 'CLIENT' ? 'CĐT tạo' : 'Nhà thầu tạo'}{x.createdByName ? ` – ${x.createdByName}` : ''} · {x.messages} tin · {fmtDateTime(x.lastMessageAt)}</span></span>
            <LabelBadge map={threadStatus} status={x.status} />
          </button></li>))}</ul>)}
      {open != null && <Modal open size="lg" onClose={() => setOpen(null)} title={t.data?.header.subject ?? 'Trao đổi'}>
        {t.isLoading ? <PageLoader /> : t.error || !t.data ? <ErrorState error={t.error} /> : (
          <ThreadView t={t.data} canReply={canReply}
            onReply={async b => { qc.setQueryData(['cpt-adm-thread', projectId, open], await portalAdminApi.reply(projectId, open, b)); refresh(); }}
            onClose={async () => { qc.setQueryData(['cpt-adm-thread', projectId, open], await portalAdminApi.closeThread(projectId, open)); refresh(); }} />)}
      </Modal>}
      {create && <NewThreadDialog open onClose={() => setCreate(false)} onSubmit={async i => { const r = await portalAdminApi.createThread(projectId, i); setCreate(false); refresh(); setOpen(r.header.id); }} />}
    </Card>
  );
}

function ActivityPanel({ projectId }: { projectId: number }) {
  const [page, setPage] = useState(1);
  const q = useQuery({ queryKey: ['cpt-adm-activity', projectId, page], queryFn: () => portalAdminApi.activity(projectId, { page, pageSize: 50 }) });
  return (
    <Card>
      <CardHeader title="Lịch sử hoạt động trên cổng" subtitle="Hoạt động của chủ đầu tư và nhà thầu trên cổng của dự án." />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} /> : <>
        <ActivityList items={q.data.items} />
        {q.data.total > 50 && <div className="flex justify-end gap-2 px-4 py-3">
          <Button size="sm" variant="secondary" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Trước</Button>
          <Button size="sm" variant="secondary" disabled={page * 50 >= q.data.total} onClick={() => setPage(p => p + 1)}>Sau</Button></div>}
      </>}
    </Card>
  );
}
