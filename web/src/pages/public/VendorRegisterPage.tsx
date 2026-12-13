import { useEffect, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { CheckCircle2 } from 'lucide-react';
import { Alert, Button, Card, CardBody, Field, Input, Select, Textarea } from '../../design-system';
import { vendorApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import type { VendorRegistrationReceipt } from '../../types/commercial';
import { vendorType } from '../../utils/labels';

const TENANT_KEY = 'conbase.tenant';

/** Public self-registration for suppliers / subcontractors. Creates only a registration request; a buyer reviews it before any account exists. */
export default function VendorRegisterPage() {
  useEffect(() => { document.title = 'Đăng ký nhà cung cấp · CONBASE'; }, []);
  const [f, setF] = useState({ tenantCode: localStorage.getItem(TENANT_KEY) ?? '', companyName: '', taxCode: '', email: '', phone: '', address: '', vendorType: 'SUPPLIER', description: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState<VendorRegistrationReceipt | null>(null);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const fe: Record<string, string> = {};
    if (!f.tenantCode.trim()) fe.tenantCode = 'Nhập mã doanh nghiệp bên mua.';
    if (!f.companyName.trim()) fe.companyName = 'Nhập tên đơn vị.';
    if (!/^\d{10}(-\d{3})?$/.test(f.taxCode.trim())) fe.taxCode = 'Mã số thuế gồm 10 chữ số (hoặc 10 số + "-" + 3 số với chi nhánh).';
    if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email.trim())) fe.email = 'Email không hợp lệ.';
    setErrs(fe); setErr(undefined);
    if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      setDone(await vendorApi.register({
        tenantCode: f.tenantCode.trim(), companyName: f.companyName.trim(), taxCode: f.taxCode.trim(), email: f.email.trim(), phone: f.phone.trim() || null,
        address: f.address.trim() || null, vendorType: f.vendorType, description: f.description.trim() || null,
      }));
    } catch (x) { if (x instanceof HttpError) { setErrs(x.fieldErrors); setErr(x.message); } else setErr(String(x)); } finally { setBusy(false); }
  };
  return (
    <div className="min-h-screen bg-canvas px-4 py-8 sm:py-12">
      <main className="mx-auto max-w-2xl">
        <div className="mb-6 flex items-center gap-2.5">
          <svg viewBox="0 0 32 32" className="h-9 w-9" aria-hidden><rect width="32" height="32" rx="8" fill="#2563EB" /><path d="M9 22V12l7-4 7 4v10h-4v-6h-6v6z" fill="#fff" /></svg>
          <span className="text-xl font-bold tracking-tight text-navy">CONBASE</span>
        </div>
        <h1 className="text-2xl font-semibold text-ink">Đăng ký nhà cung cấp / thầu phụ</h1>
        <p className="mt-1 text-sm text-ink-muted">Hồ sơ được bộ phận mua hàng xét duyệt. Khi được duyệt, bạn nhận tài khoản cổng nhà cung cấp để nhận yêu cầu và gửi báo giá trực tuyến.</p>
        <Card className="mt-6">
          <CardBody>
            {done ? (
              <div className="py-6 text-center" role="status">
                <CheckCircle2 className="mx-auto h-12 w-12 text-success" aria-hidden />
                <p className="mt-3 text-lg font-semibold">Đã gửi hồ sơ</p>
                <p className="mt-1 text-sm text-ink-muted">Số hồ sơ: <span className="font-mono font-medium text-ink">{done.registrationNo}</span></p>
                <p className="mt-3 text-sm">{done.message}</p>
                <Link to="/login" className="mt-6 inline-block text-sm font-medium text-primary hover:underline">Về trang đăng nhập</Link>
              </div>
            ) : (
              <form onSubmit={submit} noValidate className="grid gap-4 sm:grid-cols-2">
                {err && <Alert tone="danger" className="sm:col-span-2">{err}</Alert>}
                <Field label="Mã doanh nghiệp bên mua" required error={errs.tenantCode} hint="Do bên mua cung cấp."><Input value={f.tenantCode} onChange={e => setF({ ...f, tenantCode: e.target.value })} autoComplete="off" /></Field>
                <Field label="Loại" error={errs.vendorType}><Select value={f.vendorType} onChange={e => setF({ ...f, vendorType: e.target.value })}>{Object.entries(vendorType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
                <Field label="Tên đơn vị" required error={errs.companyName} className="sm:col-span-2"><Input value={f.companyName} onChange={e => setF({ ...f, companyName: e.target.value })} autoComplete="organization" /></Field>
                <Field label="Mã số thuế" required error={errs.taxCode}><Input inputMode="numeric" value={f.taxCode} onChange={e => setF({ ...f, taxCode: e.target.value })} /></Field>
                <Field label="Email" required error={errs.email} hint="Nhận lời mời báo giá và thông tin tài khoản."><Input type="email" value={f.email} onChange={e => setF({ ...f, email: e.target.value })} autoComplete="email" /></Field>
                <Field label="Điện thoại" error={errs.phone}><Input type="tel" value={f.phone} onChange={e => setF({ ...f, phone: e.target.value })} autoComplete="tel" /></Field>
                <Field label="Địa chỉ" error={errs.address}><Input value={f.address} onChange={e => setF({ ...f, address: e.target.value })} autoComplete="street-address" /></Field>
                <Field label="Giới thiệu năng lực / mặt hàng" error={errs.description} className="sm:col-span-2"><Textarea rows={4} value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
                <div className="flex items-center justify-between gap-3 sm:col-span-2">
                  <Link to="/login" className="text-sm text-primary hover:underline">Đã có tài khoản? Đăng nhập</Link>
                  <Button type="submit" loading={busy}>Gửi hồ sơ</Button>
                </div>
              </form>
            )}
          </CardBody>
        </Card>
      </main>
    </div>
  );
}
