import { useState, type FormEvent } from 'react';
import { Link, Navigate, useLocation, useNavigate } from 'react-router-dom';
import { Eye, EyeOff, LockKeyhole } from 'lucide-react';
import { Alert, Button, Field, Input } from '../../design-system';
import { useAuth } from '../../stores/authStore';
import { HttpError } from '../../services/http';

const TENANT_KEY = 'conbase.tenant';

export default function LoginPage() {
  const { status, login } = useAuth();
  const nav = useNavigate();
  const loc = useLocation();
  const [tenant, setTenant] = useState(() => localStorage.getItem(TENANT_KEY) ?? '');
  const [user, setUser] = useState('');
  const [password, setPassword] = useState('');
  const [show, setShow] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const [fieldErr, setFieldErr] = useState<Record<string, string>>({});

  if (status === 'authenticated') return <Navigate to={(loc.state as { from?: string })?.from ?? '/'} replace />;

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
      await login(tenant, user, password);
      localStorage.setItem(TENANT_KEY, tenant.trim());
      nav((loc.state as { from?: string })?.from ?? '/', { replace: true });
    } catch (err) {
      setError(err instanceof HttpError ? err.message : 'Không kết nối được máy chủ. Vui lòng thử lại.');
      if (err instanceof HttpError) setFieldErr(err.fieldErrors);
    } finally { setBusy(false); }
  };

  return (
    <div className="grid min-h-screen lg:grid-cols-[1fr_minmax(480px,560px)]">
      <section className="relative hidden overflow-hidden bg-navy p-12 text-white lg:flex lg:flex-col lg:justify-between">
        <div className="flex items-center gap-3">
          <svg viewBox="0 0 32 32" className="h-10 w-10" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
          <span className="text-2xl font-bold tracking-tight">CONBASE</span>
        </div>
        <div className="max-w-lg">
          <h1 className="text-4xl font-semibold leading-tight">Nền tảng quản trị doanh nghiệp xây dựng</h1>
          <p className="mt-4 text-lg text-slate-300">Một nguồn dữ liệu duy nhất cho dự án, hợp đồng, mua hàng, kho, nghiệm thu, tài chính và dòng tiền.</p>
          <ul className="mt-8 grid grid-cols-2 gap-3 text-sm text-slate-300">
            {['Dự án là trung tâm dữ liệu', 'Phê duyệt nhiều cấp', 'Phân quyền theo phạm vi dữ liệu', 'Nhật ký kiểm toán đầy đủ'].map(t => (
              <li key={t} className="flex items-center gap-2"><span className="h-1.5 w-1.5 rounded-full bg-primary" aria-hidden />{t}</li>
            ))}
          </ul>
        </div>
        <p className="text-sm text-slate-500">© {new Date().getFullYear()} CONBASE ERP</p>
        <svg className="pointer-events-none absolute -bottom-24 -right-24 h-96 w-96 text-white/5" viewBox="0 0 200 200" aria-hidden><path fill="currentColor" d="M20 180V80l80-50 80 50v100h-50v-60H70v60z" /></svg>
      </section>

      <section className="flex items-center justify-center bg-canvas px-4 py-10 sm:px-8">
        <div className="w-full max-w-md">
          <div className="mb-8 flex items-center gap-3 lg:hidden">
            <svg viewBox="0 0 32 32" className="h-10 w-10" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
            <span className="text-2xl font-bold tracking-tight text-navy">CONBASE</span>
          </div>
          <div className="rounded-card border border-line bg-surface p-6 shadow-card sm:p-8">
            <h2 className="text-2xl font-semibold text-ink">Đăng nhập</h2>
            <p className="mt-1 text-sm text-ink-muted">Sử dụng tài khoản được quản trị viên cấp.</p>
            {error && <Alert tone="danger" className="mt-5">{error}</Alert>}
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
            </form>
            <p className="mt-6 text-xs text-ink-muted">Tài khoản bị khóa tạm thời sau 5 lần nhập sai mật khẩu. Liên hệ quản trị viên nếu quên mật khẩu.</p>
            <p className="mt-3 border-t border-line pt-3 text-sm text-ink-muted">Nhà cung cấp / thầu phụ chưa có tài khoản? <Link to="/vendor-registration" className="font-medium text-primary hover:underline">Đăng ký hồ sơ</Link></p>
          </div>
        </div>
      </section>
    </div>
  );
}
