import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { KeyRound, LogOut, ShieldCheck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Field, Input, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { CompanySwitcher } from '../../layouts/Header';
import { authApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { initials } from '../../utils/format';
import { checkPassword } from '../../utils/validation';
import { NotificationSettings } from '../../modules/push/NotificationSettings';

export function ChangePasswordForm() {
  const reset = useAuth(s => s.reset);
  const nav = useNavigate();
  const [cur, setCur] = useState(''); const [next, setNext] = useState(''); const [confirm, setConfirm] = useState('');
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const er: Record<string, string> = {};
    if (!cur) er.currentPassword = 'Nhập mật khẩu hiện tại.';
    const pe = checkPassword(next); if (pe) er.newPassword = pe;
    if (next !== confirm) er.confirm = 'Mật khẩu nhập lại không khớp.';
    setErrors(er); setErr(undefined);
    if (Object.keys(er).length) return;
    setBusy(true);
    try { await authApi.changePassword(cur, next); toast.success('Đã đổi mật khẩu. Mọi phiên đăng nhập đã bị thu hồi – vui lòng đăng nhập lại.'); reset(); nav('/login', { replace: true }); }
    catch (x) { if (x instanceof HttpError) { setErrors(x.fieldErrors); setErr(x.message); } else setErr(String(x)); } finally { setBusy(false); }
  };
  return (
    <form onSubmit={submit} noValidate className="grid max-w-md gap-4">
      {err && <Alert tone="danger">{err}</Alert>}
      <Field label="Mật khẩu hiện tại" required error={errors.currentPassword}><Input type="password" autoComplete="current-password" value={cur} onChange={e => setCur(e.target.value)} /></Field>
      <Field label="Mật khẩu mới" required error={errors.newPassword} hint="≥ 10 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt."><Input type="password" autoComplete="new-password" value={next} onChange={e => setNext(e.target.value)} /></Field>
      <Field label="Nhập lại mật khẩu mới" required error={errors.confirm}><Input type="password" autoComplete="new-password" value={confirm} onChange={e => setConfirm(e.target.value)} /></Field>
      <div><Button type="submit" loading={busy} icon={<KeyRound className="h-4 w-4" />}>Đổi mật khẩu</Button></div>
    </form>
  );
}

/** Entry to Cài đặt → Bảo mật from each account page. */
export function SecurityLinkCard({ to, className }: { to: string; className?: string }) {
  return (
    <Card className={className}>
      <CardBody className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <span><span className="block font-medium">Bảo mật & đăng nhập</span><span className="block text-sm text-ink-muted">Xác thực hai lớp, passkey, phiên đăng nhập và thiết bị.</span></span>
        <Link to={to} className="inline-flex h-10 items-center gap-2 rounded-md px-4 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50"><ShieldCheck className="h-4 w-4" aria-hidden />Mở trang bảo mật</Link>
      </CardBody>
    </Card>
  );
}

export default function MePage() {
  const { me, logout, reloadMe } = useAuth();
  const nav = useNavigate();
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'profile';
  if (!me) return null;
  const modules = [...new Set(me.permissions.map(p => p.split('.')[0]))];
  return (
    <>
      <PageHeader title="Cá nhân" />
      <Card className="mb-4">
        <CardBody className="flex flex-col gap-4 sm:flex-row sm:items-center">
          <span className="flex h-14 w-14 items-center justify-center rounded-full bg-navy text-lg font-semibold text-white" aria-hidden>{initials(me.fullName)}</span>
          <div className="min-w-0 flex-1">
            <p className="text-lg font-semibold">{me.fullName}</p>
            <p className="text-sm text-ink-muted">{me.userName} · {me.email} · Doanh nghiệp {me.tenantCode}</p>
            <div className="mt-1 flex gap-2">{me.isTenantAdmin && <Badge tone="primary">Quản trị doanh nghiệp</Badge>}<Badge>{me.userType}</Badge></div>
          </div>
          <Button variant="secondary" className="text-danger" icon={<LogOut className="h-4 w-4" />} onClick={async () => { await logout(); nav('/login', { replace: true }); }}>Đăng xuất</Button>
        </CardBody>
      </Card>
      <div className="mb-4"><Tabs idPrefix="me" value={tab} onChange={k => setSp({ tab: k }, { replace: true })} items={[{ key: 'profile', label: 'Công ty & quyền' }, { key: 'password', label: 'Đổi mật khẩu' }, { key: 'notifications', label: 'Thông báo' }]} /></div>
      {tab === 'profile' ? (
        <div className="grid gap-4 lg:grid-cols-2">
          <Card>
            <CardHeader title="Công ty đang làm việc" subtitle="Dữ liệu hiển thị theo công ty được chọn." />
            <CardBody className="space-y-3">
              <CompanySwitcher />
              <ul className="text-sm text-ink-muted">{me.companies.map(c => <li key={c.id}>{c.companyCode} – {c.companyName}{c.isDefault ? ' (mặc định)' : ''}</li>)}</ul>
            </CardBody>
          </Card>
          <SecurityLinkCard to="/settings/security" className="lg:col-span-2" />
          <Card>
            <CardHeader title="Quyền của tôi" subtitle={`${me.permissions.length} quyền thuộc ${modules.length} phân hệ`} actions={<Button size="sm" variant="ghost" onClick={() => reloadMe().then(() => toast.success('Đã tải lại quyền.'))}>Tải lại</Button>} />
            <CardBody>
              <ul className="flex flex-wrap gap-1.5">{me.permissions.map(p => <li key={p}><Badge tone="neutral" className="font-mono"><ShieldCheck className="h-3 w-3" aria-hidden />{p}</Badge></li>)}</ul>
            </CardBody>
          </Card>
        </div>
      ) : tab === 'notifications' ? <NotificationSettings /> : <Card><CardBody><ChangePasswordForm /></CardBody></Card>}
    </>
  );
}
