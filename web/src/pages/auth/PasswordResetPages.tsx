import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { KeyRound, Send } from 'lucide-react';
import { Alert, Button, Field, Input, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { signInApi } from '../../services/securityApi';
import { checkPassword } from '../../utils/validation';
import { AuthShell } from './LoginPage';

/** Always answers the same way, whether or not the account exists (no account enumeration). */
export function ForgotPasswordPage() {
  const [tenant, setTenant] = useState(() => localStorage.getItem('conbase.tenant') ?? '');
  const [who, setWho] = useState('');
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState(false);
  const [err, setErr] = useState<string>();
  const [fe, setFe] = useState<Record<string, string>>({});
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const f: Record<string, string> = {};
    if (!tenant.trim()) f.tenantCode = 'Nhập mã doanh nghiệp.';
    if (!who.trim()) f.userNameOrEmail = 'Nhập tên đăng nhập hoặc email.';
    setFe(f); setErr(undefined);
    if (Object.keys(f).length) return;
    setBusy(true);
    try { await signInApi.forgotPassword(tenant.trim(), who.trim()); setSent(true); }
    catch (x) { setErr(x instanceof HttpError ? x.message : 'Không kết nối được máy chủ.'); if (x instanceof HttpError) setFe(x.fieldErrors); } finally { setBusy(false); }
  };
  return (
    <AuthShell title="Quên mật khẩu" subtitle="Nhận liên kết đặt lại mật khẩu qua email đã đăng ký.">
      {sent ? (
        <Alert tone="success" className="mt-6">
          Nếu thông tin khớp với một tài khoản đang hoạt động, email hướng dẫn đã được gửi. Liên kết có hiệu lực 30 phút và chỉ dùng một lần.
        </Alert>
      ) : (
        <form onSubmit={submit} noValidate className="mt-6 space-y-4">
          {err && <Alert tone="danger">{err}</Alert>}
          <Field label="Mã doanh nghiệp" required error={fe.tenantCode}><Input autoComplete="organization" value={tenant} onChange={e => setTenant(e.target.value)} /></Field>
          <Field label="Tên đăng nhập hoặc email" required error={fe.userNameOrEmail}><Input autoComplete="username" value={who} onChange={e => setWho(e.target.value)} autoFocus /></Field>
          <Button type="submit" size="lg" block loading={busy} icon={<Send className="h-4 w-4" />}>Gửi liên kết</Button>
        </form>
      )}
      <p className="mt-6 text-sm"><Link to="/login" className="font-medium text-primary hover:underline">Quay lại đăng nhập</Link></p>
    </AuthShell>
  );
}

/** The token arrives in the URL fragment (#t=…), which browsers never send to servers; it is removed from the address bar at once. */
export function ResetPasswordPage() {
  const nav = useNavigate();
  const token = useRef<string | null>(null);
  const [ready, setReady] = useState(false);
  const [pw, setPw] = useState('');
  const [again, setAgain] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [fe, setFe] = useState<Record<string, string>>({});
  useEffect(() => {
    if (token.current == null) {
      const m = /(?:^|[#&])t=([A-Za-z0-9_-]{20,200})/.exec(window.location.hash);
      token.current = m ? m[1] : '';
      if (window.location.hash) window.history.replaceState(window.history.state, '', window.location.pathname);
    }
    setReady(true);
  }, []);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const f: Record<string, string> = {};
    const pe = checkPassword(pw); if (pe) f.newPassword = pe;
    if (pw !== again) f.confirm = 'Mật khẩu nhập lại không khớp.';
    setFe(f); setErr(undefined);
    if (Object.keys(f).length || !token.current) return;
    setBusy(true);
    try {
      await signInApi.resetPassword(token.current, pw);
      token.current = '';
      toast.success('Đã đặt lại mật khẩu. Mọi phiên đăng nhập cũ đã kết thúc.');
      nav('/login', { replace: true });
    } catch (x) { setErr(x instanceof HttpError ? x.message : 'Không kết nối được máy chủ.'); if (x instanceof HttpError) setFe(x.fieldErrors); } finally { setBusy(false); }
  };
  return (
    <AuthShell title="Đặt lại mật khẩu">
      {ready && !token.current ? (
        <Alert tone="danger" className="mt-6">Liên kết không hợp lệ hoặc đã được sử dụng. <Link to="/forgot-password" className="font-medium underline">Yêu cầu liên kết mới</Link>.</Alert>
      ) : (
        <form onSubmit={submit} noValidate className="mt-6 space-y-4">
          {err && <Alert tone="danger">{err}</Alert>}
          <Field label="Mật khẩu mới" required error={fe.newPassword} hint="≥ 10 ký tự, gồm chữ hoa, chữ thường, số và ký tự đặc biệt.">
            <Input type="password" autoComplete="new-password" value={pw} onChange={e => setPw(e.target.value)} autoFocus />
          </Field>
          <Field label="Nhập lại mật khẩu mới" required error={fe.confirm}><Input type="password" autoComplete="new-password" value={again} onChange={e => setAgain(e.target.value)} /></Field>
          <Button type="submit" size="lg" block loading={busy} icon={<KeyRound className="h-4 w-4" />}>Đặt lại mật khẩu</Button>
        </form>
      )}
      <p className="mt-6 text-sm"><Link to="/login" className="font-medium text-primary hover:underline">Quay lại đăng nhập</Link></p>
    </AuthShell>
  );
}
