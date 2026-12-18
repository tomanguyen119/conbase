import { useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { KeyRound, Lock, Plus, Trash2, Unlock, UserPlus } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { adminApi, projectApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { useBranches } from '../../hooks/useLookups';
import type { UserListItem } from '../../types/api';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { checkPassword } from '../../utils/validation';
import { scopeLabels } from '../../utils/labels';


function CreateUserDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const me = useAuth(s => s.me)!;
  const qc = useQueryClient();
  const init = { userName: '', fullName: '', email: '', phone: '', password: '', hr: '', companyIds: me.companies.filter(c => c.isDefault).map(c => c.id) };
  const [f, setF] = useState(init);
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const save = async () => {
    const er: Record<string, string> = {};
    if (!/^[A-Za-z0-9_.@-]{3,100}$/.test(f.userName)) er.userName = 'Tên đăng nhập 3–100 ký tự (chữ, số, _ . @ -).';
    if (!f.fullName.trim()) er.fullName = 'Nhập họ tên.';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email)) er.email = 'Email không hợp lệ.';
    const pe = checkPassword(f.password); if (pe) er.password = pe;
    if (!f.companyIds.length) er.companyIds = 'Chọn ít nhất một công ty.';
    setErrors(er); setErr(undefined); if (Object.keys(er).length) return;
    setBusy(true);
    try {
      await adminApi.createUser({ userName: f.userName, fullName: f.fullName.trim(), email: f.email.trim(), phone: f.phone || null, password: f.password, userType: 'INTERNAL', partnerId: null, departmentId: null, hrOnlineEmployeeRef: f.hr || null, companyIds: f.companyIds });
      qc.invalidateQueries({ queryKey: ['users'] }); toast.success('Đã tạo người dùng. Người dùng phải đổi mật khẩu ở lần đăng nhập đầu.'); setF(init); onClose();
    } catch (x) { if (x instanceof HttpError) { setErrors(x.fieldErrors); setErr(x.message); } else setErr(String(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Thêm người dùng nội bộ" description="Hồ sơ nhân sự, lương, bảo hiểm được quản lý ở HrOnline – chỉ liên kết mã nhân viên."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Tạo</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tên đăng nhập" required error={errors.userName}><Input autoComplete="off" value={f.userName} onChange={e => setF({ ...f, userName: e.target.value })} /></Field>
        <Field label="Họ tên" required error={errors.fullName}><Input value={f.fullName} onChange={e => setF({ ...f, fullName: e.target.value })} /></Field>
        <Field label="Email" required error={errors.email}><Input type="email" value={f.email} onChange={e => setF({ ...f, email: e.target.value })} /></Field>
        <Field label="Điện thoại" error={errors.phone}><Input type="tel" value={f.phone} onChange={e => setF({ ...f, phone: e.target.value })} /></Field>
        <Field label="Mật khẩu tạm" required error={errors.password} hint="≥10 ký tự, có hoa, thường, số, ký tự đặc biệt."><Input type="password" autoComplete="new-password" value={f.password} onChange={e => setF({ ...f, password: e.target.value })} /></Field>
        <Field label="Mã nhân viên HrOnline" error={errors.hrOnlineEmployeeRef}><Input value={f.hr} onChange={e => setF({ ...f, hr: e.target.value })} /></Field>
      </div>
      <fieldset className="mt-4">
        <legend className="text-sm font-medium">Công ty được truy cập <span className="text-danger">*</span></legend>
        {me.companies.map(c => <div key={c.id}><Checkbox label={c.companyName} checked={f.companyIds.includes(c.id)} onChange={v => setF({ ...f, companyIds: v ? [...f.companyIds, c.id] : f.companyIds.filter(x => x !== c.id) })} /></div>)}
        {errors.companyIds && <p role="alert" className="text-xs font-medium text-danger">{errors.companyIds}</p>}
      </fieldset>
    </Modal>
  );
}

function AssignRoleDialog({ userId, open, onClose }: { userId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const me = useAuth(s => s.me)!;
  const roles = useQuery({ queryKey: ['roles'], queryFn: adminApi.roles, enabled: open });
  const [f, setF] = useState({ roleId: '', scopeType: 'COMPANY', target: '', validFrom: '', validTo: '' });
  const branches = useBranches(open && f.scopeType === 'BRANCH');
  const depts = useQuery({ queryKey: ['departments'], queryFn: adminApi.departments, enabled: open && f.scopeType === 'DEPARTMENT' });
  const projects = useQuery({ queryKey: ['projects-pick'], queryFn: () => projectApi.list({ pageSize: 200, sort: 'projectCode' }), enabled: open && f.scopeType === 'PROJECT' });
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const needsTarget = ['COMPANY', 'BRANCH', 'DEPARTMENT', 'PROJECT'].includes(f.scopeType);
  const options: { id: number; label: string }[] =
    f.scopeType === 'COMPANY' ? me.companies.map(c => ({ id: c.id, label: c.companyName }))
      : f.scopeType === 'BRANCH' ? (branches.data ?? []).map(b => ({ id: b.id, label: b.branchName }))
        : f.scopeType === 'DEPARTMENT' ? (depts.data ?? []).map(d => ({ id: d.id, label: d.departmentName }))
          : f.scopeType === 'PROJECT' ? (projects.data?.items ?? []).map(p => ({ id: p.id, label: `${p.projectCode} – ${p.projectName}` })) : [];
  const save = async () => {
    if (!f.roleId) { setErr('Chọn vai trò.'); return; }
    if (needsTarget && !f.target) { setErr('Chọn đối tượng phạm vi.'); return; }
    const t = f.target ? Number(f.target) : null;
    setBusy(true); setErr(undefined);
    try {
      await adminApi.assignRole(userId, { roleId: Number(f.roleId), scopeType: f.scopeType, companyId: f.scopeType === 'COMPANY' ? t : null, branchId: f.scopeType === 'BRANCH' ? t : null,
        departmentId: f.scopeType === 'DEPARTMENT' ? t : null, projectId: f.scopeType === 'PROJECT' ? t : null, validFrom: f.validFrom || null, validTo: f.validTo || null });
      qc.invalidateQueries({ queryKey: ['user', userId] }); qc.invalidateQueries({ queryKey: ['roles'] }); toast.success('Đã gán vai trò.'); onClose();
    } catch (x) { setErr(x instanceof HttpError ? x.message : String(x)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Gán vai trò" size="sm" description="Quyền = vai trò × phạm vi dữ liệu. Có hiệu lực ngay ở mọi API."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Gán</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4">
        <Field label="Vai trò" required><Select value={f.roleId} onChange={e => setF({ ...f, roleId: e.target.value })}><option value="">— Chọn —</option>{roles.data?.map(r => <option key={r.id} value={r.id}>{r.roleName}</option>)}</Select></Field>
        <Field label="Phạm vi dữ liệu" required><Select value={f.scopeType} onChange={e => setF({ ...f, scopeType: e.target.value, target: '' })}>{Object.entries(scopeLabels).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {needsTarget && <Field label={scopeLabels[f.scopeType]} required><Select value={f.target} onChange={e => setF({ ...f, target: e.target.value })}><option value="">— Chọn —</option>{options.map(o => <option key={o.id} value={o.id}>{o.label}</option>)}</Select></Field>}
        <div className="grid grid-cols-2 gap-3">
          <Field label="Hiệu lực từ"><Input type="date" value={f.validFrom} onChange={e => setF({ ...f, validFrom: e.target.value })} /></Field>
          <Field label="Đến"><Input type="date" value={f.validTo} onChange={e => setF({ ...f, validTo: e.target.value })} /></Field>
        </div>
      </div>
    </Modal>
  );
}

function UserDialog({ id, onClose }: { id: number | null; onClose: () => void }) {
  const qc = useQueryClient();
  const meId = useAuth(s => s.me?.userId);
  const canManage = useCan(P.core.userManage);
  const canRoles = useCan(P.core.roleManage);
  const q = useQuery({ queryKey: ['user', id], queryFn: () => adminApi.user(id!), enabled: !!id });
  const [assign, setAssign] = useState(false);
  const [removeId, setRemoveId] = useState<number | null>(null);
  const [lock, setLock] = useState(false);
  const [reset, setReset] = useState(false);
  const [pw, setPw] = useState(''); const [pwErr, setPwErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const u = q.data;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['user', id] }); qc.invalidateQueries({ queryKey: ['users'] }); };
  const hidden = assign || removeId != null || lock || reset;
  return (
    <>
      <Modal open={!!id && !hidden} onClose={onClose} size="lg" title={u?.fullName ?? 'Người dùng'} description={u ? `${u.userName} · ${u.email}` : undefined}
        footer={u && canManage && u.id !== meId && <>
          <Button variant="secondary" icon={<KeyRound className="h-4 w-4" />} onClick={() => setReset(true)}>Đặt lại mật khẩu</Button>
          <Button variant={u.isLocked ? 'success' : 'danger'} icon={u.isLocked ? <Unlock className="h-4 w-4" /> : <Lock className="h-4 w-4" />} onClick={() => setLock(true)}>{u.isLocked ? 'Mở khóa' : 'Khóa tài khoản'}</Button>
        </>}>
        {q.isLoading && <PageLoader />}{q.error && <ErrorState error={q.error} />}
        {u && (
          <div className="space-y-5">
            <div className="flex flex-wrap gap-2">
              <Badge tone={u.status === 'ACTIVE' ? 'success' : 'neutral'}>{u.status === 'ACTIVE' ? 'Hoạt động' : 'Ngừng'}</Badge>
              {u.isLocked && <Badge tone="danger">Đang khóa</Badge>}{u.isTenantAdmin && <Badge tone="primary">Quản trị DN</Badge>}{u.mustChangePassword && <Badge tone="warning">Phải đổi mật khẩu</Badge>}
              {u.hrOnlineEmployeeRef && <Badge>HrOnline: {u.hrOnlineEmployeeRef}</Badge>}
            </div>
            <div>
              <div className="mb-2 flex items-center justify-between"><h3 className="text-sm font-semibold">Vai trò & phạm vi dữ liệu</h3>{canRoles && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setAssign(true)}>Gán vai trò</Button>}</div>
              {u.roles.length === 0 ? <p className="rounded-lg border border-dashed border-line p-4 text-center text-sm text-ink-muted">Chưa có vai trò – người dùng không truy cập được dữ liệu nghiệp vụ.</p> : (
                <ul className="divide-y divide-line rounded-lg border border-line">
                  {u.roles.map(r => (
                    <li key={r.id} className="flex items-center gap-3 px-3 py-2.5">
                      <div className="min-w-0 flex-1">
                        <p className="text-sm font-medium">{r.roleName}</p>
                        <p className="text-xs text-ink-muted">{scopeLabels[r.scopeType] ?? r.scopeType}{r.scopeLabel ? `: ${r.scopeLabel}` : ''}{r.validFrom || r.validTo ? ` · ${fmtDate(r.validFrom)} → ${fmtDate(r.validTo)}` : ''}</p>
                      </div>
                      {canRoles && <IconButton label={`Gỡ vai trò ${r.roleName}`} onClick={() => setRemoveId(r.id)}><Trash2 className="h-4 w-4" /></IconButton>}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </div>
        )}
      </Modal>
      {id && <AssignRoleDialog userId={id} open={assign} onClose={() => setAssign(false)} />}
      <ConfirmDialog open={removeId != null} onClose={() => setRemoveId(null)} title="Gỡ vai trò" message="Quyền tương ứng sẽ bị thu hồi ngay lập tức." confirmLabel="Gỡ" tone="danger"
        onConfirm={async () => { await adminApi.removeAssignment(removeId!); refresh(); toast.success('Đã gỡ vai trò.'); }} />
      {u && <ConfirmDialog open={lock} onClose={() => setLock(false)} title={u.isLocked ? 'Mở khóa tài khoản' : 'Khóa tài khoản'} confirmLabel={u.isLocked ? 'Mở khóa' : 'Khóa'} tone={u.isLocked ? 'success' : 'danger'}
        message={u.isLocked ? `Cho phép ${u.fullName} đăng nhập lại.` : `${u.fullName} sẽ bị đăng xuất khỏi mọi thiết bị và không thể đăng nhập.`}
        onConfirm={async () => { await (u.isLocked ? adminApi.unlockUser(u.id) : adminApi.lockUser(u.id)); refresh(); toast.success('Đã cập nhật.'); }} />}
      <Modal open={reset} onClose={() => setReset(false)} title="Đặt lại mật khẩu" size="sm" description="Người dùng phải đổi mật khẩu ở lần đăng nhập tiếp theo; mọi phiên hiện tại bị thu hồi."
        footer={<><Button variant="secondary" onClick={() => setReset(false)}>Hủy</Button><Button loading={busy} onClick={async () => {
          const pe = checkPassword(pw); if (pe) { setPwErr(pe); return; }
          setBusy(true); try { await adminApi.resetPassword(id!, pw); toast.success('Đã đặt lại mật khẩu.'); setPw(''); setPwErr(undefined); setReset(false); refresh(); } catch (x) { setPwErr(x instanceof Error ? x.message : String(x)); } finally { setBusy(false); }
        }}>Đặt lại</Button></>}>
        <Field label="Mật khẩu tạm mới" required error={pwErr}><Input type="password" autoComplete="new-password" value={pw} onChange={e => setPw(e.target.value)} /></Field>
      </Modal>
    </>
  );
}

export default function UsersPage() {
  const { params, update, toggleSort } = useListState({ sort: 'fullName' });
  const q = useQuery({ queryKey: ['users', params], queryFn: () => adminApi.users(params), placeholderData: keepPreviousData });
  const [create, setCreate] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const columns: Column<UserListItem>[] = [
    { key: 'name', header: 'Họ tên', sortKey: 'fullName', cell: r => <div><p className="font-medium">{r.fullName}</p><p className="text-xs text-ink-muted">{r.userName}</p></div> },
    { key: 'email', header: 'Email', sortKey: 'email', cell: r => r.email },
    { key: 'dept', header: 'Phòng ban', cell: r => r.departmentName ?? '—', hideBelow: 'xl' },
    { key: 'type', header: 'Loại', cell: r => <Badge>{r.userType === 'INTERNAL' ? 'Nội bộ' : r.userType === 'SUPPLIER' ? 'Nhà cung cấp' : 'Thầu phụ'}</Badge> },
    { key: 'login', header: 'Đăng nhập gần nhất', sortKey: 'lastLoginAt', cell: r => fmtDateTime(r.lastLoginAt), hideBelow: 'xl' },
    { key: 'st', header: 'Trạng thái', sortKey: 'status', cell: r => r.isLocked ? <Badge tone="danger">Đang khóa</Badge> : <Badge tone={r.status === 'ACTIVE' ? 'success' : 'neutral'}>{r.status === 'ACTIVE' ? 'Hoạt động' : 'Ngừng'}</Badge> },
  ];
  return (
    <>
      <PageHeader title="Người dùng" subtitle="Tài khoản truy cập ConBase. Nhân sự/lương/bảo hiểm thuộc HrOnline."
        actions={<Can perm={P.core.userManage}><Button icon={<UserPlus className="h-4 w-4" />} onClick={() => setCreate(true)}>Thêm người dùng</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 sm:flex-row">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo tên, tên đăng nhập, email…" label="Tìm người dùng" />
          <Select aria-label="Lọc trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="sm:w-44"><option value="">Mọi trạng thái</option><option value="ACTIVE">Hoạt động</option><option value="INACTIVE">Ngừng</option></Select>
        </div>
        <DataTable caption="Danh sách người dùng" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => setOpenId(r.id)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => <div className="flex items-center justify-between gap-2"><div className="min-w-0"><p className="truncate font-medium">{r.fullName}</p><p className="truncate text-xs text-ink-muted">{r.userName} · {r.email}</p></div>{r.isLocked ? <Badge tone="danger">Khóa</Badge> : <Badge tone="success">Hoạt động</Badge>}</div>} />
      </Card>
      <CreateUserDialog open={create} onClose={() => setCreate(false)} />
      <UserDialog id={openId} onClose={() => setOpenId(null)} />
    </>
  );
}
