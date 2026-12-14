import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { Eye, EyeOff, Fingerprint, LockKeyhole } from 'lucide-react';
import { Alert, Button, Field, Input, Tabs } from '../../design-system';
import { useAuth } from '../../stores/authStore';
import { HttpError } from '../../services/http';
import { signInApi } from '../../services/securityApi';
import { getAssertion, passkeyError, passkeySupported } from '../../services/webauthn';
import type { LoginResponse } from '../../types/security';
import { MfaStep } from './MfaStep';
import { QrLoginPanel } from './QrLoginPanel';

const TENANT_KEY = 'conbase.tenant';
type Mode = 'password' | 'qr' | 'passkey';

export function AuthShell({ title, subtitle, children }: { title: string; subtitle?: ReactNode; children: ReactNode }) {
  return (
    <div className="grid min-h-screen lg:grid-cols-[1fr_minmax(480px,560px)]">
      <section className="relative hidden overflow-hidden bg-navy p-12 text-white lg:flex lg:flex-col lg:justify-between">
        <div className="flex items-center gap-3">
          <svg viewBox="0 0 32 32" className="h-10 w-10" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
          <span className="text-2xl font-bold tracking-tight">CONBASE</span>
        </div>
        <div className="max-w-lg">
          <p className="text-4xl font-semibold leading-tight">Nền tảng quản trị doanh nghiệp xây dựng</p>
          <p className="mt-4 text-lg text-slate-300">Một nguồn dữ liệu duy nhất cho dự án, hợp đồng, mua hàng, kho, nghiệm thu, tài chính và dòng tiền.</p>
          <ul className="mt-8 grid grid-cols-2 gap-3 text-sm text-slate-300">
            {['Dự án là trung tâm dữ liệu', 'Phê duyệt nhiều cấp', 'Phân quyền theo phạm vi dữ liệu', 'Nhật ký kiểm toán đầy đủ'].map(t => (
              <li key={t} className="flex items-center gap-2"><span className="h-1.5 w-1.5 rounded-full bg-primary" aria-hidden />{t}</li>
            ))}
          </ul>
        </div>
        <p className="text-sm text-slate-400">© {new Date().getFullYear()} CONBASE ERP</p>
        <svg className="pointer-events-none absolute -bottom-24 -right-24 h-96 w-96 text-white/5" viewBox="0 0 200 200" aria-hidden><path fill="currentColor" d="M20 180V80l80-50 80 50v100h-50v-60H70v60z" /></svg>
      </section>
      <main className="flex items-center justify-center bg-canvas px-4 py-10 sm:px-8">
        <div className="w-full max-w-md">
          <div className="mb-8 flex items-center gap-3 lg:hidden">
            <svg viewBox="0 0 32 32" className="h-10 w-10" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
            <span className="text-2xl font-bold tracking-tight text-navy">CONBASE</span>
          </div>
          <div className="rounded-card border border-line bg-surface p-6 shadow-card sm:p-8">
            <h1 className="text-2xl font-semibold text-ink">{title}</h1>
            {subtitle && <p className="mt-1 text-sm text-ink-muted">{subtitle}</p>}
            {children}
          </div>
        </div>
      </main>
    </div>
  );
}

export default function LoginPage() {
  const { status, login, finish } = useAuth();
  const nav = useNavigate();
  const loc = useLocation();
  const from = (loc.state as { from?: string })?.from ?? '/';
  const [mode, setMode] = useState<Mode>('password');
  const [tenant, setTenant] = useState(() => localStorage.getItem(TENANT_KEY) ?? '');
  const [user, setUser] = useState('');
  const [password, setPassword] = useState('');
  const [show, setShow] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [fieldErr, setFieldErr] = useState<Record<string, string>>({});
  const [challenge, setChallenge] = useState<LoginResponse | null>(null);

  if (status === 'authenticated') return <Navigate to={from} replace />;

  const done = async (r: LoginResponse) => {
    if (r.mfaRequired) { setChallenge(r); setPassword(''); return; }
    if (tenant.trim()) localStorage.setItem(TENANT_KEY, tenant.trim());
    if (await finish(r)) nav(from, { replace: true });
  };
  const fail = (err: unknown) => {
    setError(err instanceof HttpError ? err.message : 'Không kết nối được máy chủ. Vui lòng thử lại.');
    if (err instanceof HttpError) setFieldErr(err.fieldErrors);
  };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const fe: Record<string, string> = {};
    if (!tenant.trim()) fe.tenantCode = 'Nhập mã doanh nghiệp.';
    if (!user.trim()) fe.userName = 'Nhập tên đăng nhập.';
    if (!password) fe.password = 'Nhập mật khẩu.';
    setFieldErr(fe); setError(undefined);
    if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const r = await login(tenant, user, password);
      if (r.mfaRequired) { setChallenge(r); setPassword(''); }
      else { localStorage.setItem(TENANT_KEY, tenant.trim()); nav(from, { replace: true }); }
    } catch (err) { fail(err); } finally { setBusy(false); }
  };

  const passkey = async () => {
    setError(undefined); setBusy(true);
    try {
      const options = await signInApi.passkeyOptions(tenant.trim() || undefined);
      const assertion = await getAssertion(options);
      await done(await signInApi.passkeyLogin(tenant.trim() || undefined, assertion));
    } catch (err) { if (err instanceof HttpError) fail(err); else setError(passkeyError(err)); } finally { setBusy(false); }
  };

  if (challenge) {
    return (
      <AuthShell title="Xác thực hai lớp" subtitle="Xác nhận thêm một bước để hoàn tất đăng nhập.">
        <MfaStep challenge={challenge} onDone={done} onCancel={() => setChallenge(null)} />
      </AuthShell>
    );
  }

  return (
    <AuthShell title="Đăng nhập" subtitle="Sử dụng tài khoản được quản trị viên cấp.">
      <div className="mt-5">
        <Tabs idPrefix="login" value={mode} onChange={k => { setMode(k as Mode); setError(undefined); }}
          items={[{ key: 'password', label: 'Tài khoản & mật khẩu' }, { key: 'qr', label: 'Mã QR' }, { key: 'passkey', label: 'Passkey' }]} />
      </div>
      {error && <Alert tone="danger" className="mt-5">{error}</Alert>}
      <div role="tabpanel" id={`login-panel-${mode}`} aria-labelledby={`login-${mode}`}>
        {mode === 'password' && (
          <form onSubmit={submit} className="mt-6 space-y-4" noValidate>
            <Field label="Mã doanh nghiệp" required error={fieldErr.tenantCode}>
              <Input autoComplete="organization" value={tenant} onChange={e => setTenant(e.target.value)} placeholder="VD: DEMO" />
            </Field>
            <Field label="Tên đăng nhập" required error={fieldErr.userName}>
              <Input autoComplete="username" value={user} onChange={e => setUser(e.target.value)} autoFocus={!!tenant} />
            </Field>
            <Field label="Mật khẩu" required error={fieldErr.password}>
              <div className="relative">
                <Input type={show ? 'text' : 'password'} autoComplete="current-password" value={password} onChange={e => setPassword(e.target.value)} className="pr-11" invalid={!!fieldErr.password} />
                <button type="button" onClick={() => setShow(s => !s)} aria-label={show ? 'Ẩn mật khẩu' : 'Hiện mật khẩu'}
                  className="absolute inset-y-0 right-0 flex w-11 items-center justify-center text-ink-muted hover:text-ink">{show ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}</button>
              </div>
            </Field>
            <Button type="submit" size="lg" block loading={busy} icon={<LockKeyhole className="h-4 w-4" />}>Đăng nhập</Button>
            <p className="text-right text-sm"><Link to="/forgot-password" className="font-medium text-primary hover:underline">Quên mật khẩu?</Link></p>
          </form>
        )}
        {mode === 'qr' && <QrLoginPanel tenantCode={tenant.trim() || undefined} onDone={done} onError={setError} />}
        {mode === 'passkey' && (
          <div className="mt-6 space-y-4">
            <p className="text-sm text-ink-muted">Dùng vân tay, khuôn mặt, mã PIN thiết bị hoặc khóa bảo mật đã đăng ký trong mục Bảo mật tài khoản.</p>
            {!passkeySupported() && <Alert tone="info">Trình duyệt hoặc kết nối hiện tại không hỗ trợ passkey (cần HTTPS).</Alert>}
            <Field label="Mã doanh nghiệp" hint="Không bắt buộc – giúp kiểm tra đúng doanh nghiệp.">
              <Input autoComplete="organization" value={tenant} onChange={e => setTenant(e.target.value)} placeholder="VD: DEMO" />
            </Field>
            <Button size="lg" block loading={busy} disabled={!passkeySupported()} icon={<Fingerprint className="h-4 w-4" />} onClick={passkey}>Đăng nhập bằng passkey</Button>
          </div>
        )}
      </div>
      <p className="mt-6 text-xs text-ink-muted">Nhập sai nhiều lần, tài khoản sẽ tạm khóa trong ít phút. Không bao giờ chia sẻ mã xác thực hoặc quét mã QR do người khác gửi.</p>
      <p className="mt-3 border-t border-line pt-3 text-sm text-ink-muted">Nhà cung cấp / thầu phụ chưa có tài khoản? <Link to="/vendor-registration" className="font-medium text-primary hover:underline">Đăng ký hồ sơ</Link></p>
    </AuthShell>
  );
}
