import { useEffect, useState, type FormEvent } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { Save, Search, ShieldCheck } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, ErrorState, Field, Input, Select, Skeleton, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { HttpError } from '../../services/http';
import { securityAdminApi } from '../../services/securityApi';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { P } from '../../types/permissions';
import { fmtDateTime } from '../../utils/format';
import type { TenantSecurityPolicy, UserMfaStatus } from '../../types/security';
import { useStepUp } from './stepUp';

const cancelled = (e: unknown) => e instanceof HttpError && e.error.code === 'STEP_UP_CANCELLED';

/** Quản trị doanh nghiệp → Chính sách bảo mật. The tenant is always the administrator's own (taken from the token server-side). */
export default function SecurityPolicyPage() {
  const canPolicy = useCan(P.sec.policyManage);
  const canIncident = useCan(P.sec.incidentManage);
  const canWatermark = useCan(P.sec.watermarkManage); // Watermark (V090)
  return (
    <>
      <PageHeader title="Chính sách bảo mật" subtitle="Xác thực hai lớp, phiên đăng nhập, thiết bị và giới hạn truy cập của doanh nghiệp."
        actions={canWatermark ? <Link to="/settings/security/watermark" className="inline-flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50">Cấu hình watermark</Link> : undefined} />
      <div className="space-y-4">
        {canPolicy && <PolicyForm />}
        {(canPolicy || canIncident) && <UsersMfa canIncident={canIncident} />}
      </div>
    </>
  );
}

function PolicyForm() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['sec-admin', 'policy'], queryFn: securityAdminApi.policy });
  const [p, setP] = useState<TenantSecurityPolicy | null>(null);
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const { run, dialog } = useStepUp(true);
  useEffect(() => { if (q.data) setP(q.data); }, [q.data]);
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!p) return <Skeleton className="h-96" />;
  const set = <K extends keyof TenantSecurityPolicy>(k: K, v: TenantSecurityPolicy[K]) => setP({ ...p, [k]: v });
  const num = (k: 'trustedDeviceDays' | 'sessionMaxHours' | 'idleTimeoutMinutes' | 'maxSessionsPerUser' | 'passwordMinLength') => ({
    type: 'number' as const, inputMode: 'numeric' as const, value: String(p[k]), invalid: !!fe[k],
    onChange: (e: React.ChangeEvent<HTMLInputElement>) => set(k, Number(e.target.value || 0)),
  });
  const save = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true); setErr(undefined); setFe({});
    try {
      const saved = await run(() => securityAdminApi.savePolicy(p));
      setP(saved); qc.setQueryData(['sec-admin', 'policy'], saved);
      toast.success('Đã lưu chính sách bảo mật.');
    } catch (x) {
      if (cancelled(x)) return;
      if (x instanceof HttpError) { setErr(x.message); setFe(x.fieldErrors); } else setErr('Không lưu được.');
    } finally { setBusy(false); }
  };
  return (
    <>
    {dialog}
    <form onSubmit={save} noValidate>
      <Card>
        <CardHeader title="Chính sách doanh nghiệp" subtitle={p.updatedAt ? `Cập nhật ${fmtDateTime(p.updatedAt)}` : 'Đang dùng giá trị mặc định'}
          actions={<Button type="submit" loading={busy} icon={<Save className="h-4 w-4" />}>Lưu chính sách</Button>} />
        <CardBody className="space-y-6">
          {err && <Alert tone="danger">{err}</Alert>}
          <fieldset className="space-y-3">
            <legend className="text-sm font-semibold">Xác thực hai lớp</legend>
            <Field label="Chế độ" error={fe.mfaMode} className="max-w-sm">
              <Select value={p.mfaMode} onChange={e => set('mfaMode', e.target.value as TenantSecurityPolicy['mfaMode'])}>
                <option value="OPTIONAL">Tùy chọn (bắt buộc theo nhóm bên dưới)</option>
                <option value="REQUIRED">Bắt buộc với mọi người dùng</option>
              </Select>
            </Field>
            {p.mfaMode === 'OPTIONAL' && (
              <div className="grid gap-2 sm:grid-cols-3">
                <Checkbox label="Bắt buộc với quản trị viên" checked={p.mfaForAdmins} onChange={v => set('mfaForAdmins', v)} />
                <Checkbox label="Bắt buộc với người duyệt / chi tiền" checked={p.mfaForFinance} onChange={v => set('mfaForFinance', v)} />
                <Checkbox label="Bắt buộc với dữ liệu nhạy cảm" checked={p.mfaForSensitive} onChange={v => set('mfaForSensitive', v)} />
              </div>
            )}
            <Checkbox label="Hỏi mã qua email khi đăng nhập từ thiết bị mới (với người chưa bật 2 lớp)" checked={p.mfaOnNewDevice} onChange={v => set('mfaOnNewDevice', v)} />
            <Alert tone="info">Người dùng chưa thiết lập sẽ được yêu cầu thiết lập ngay ở lần đăng nhập kế tiếp; trước khi hoàn tất chỉ truy cập được trang Bảo mật. Phiên hiện có không bị ngắt.</Alert>
          </fieldset>
          <fieldset className="space-y-3">
            <legend className="text-sm font-semibold">Phương thức đăng nhập</legend>
            <div className="grid gap-2 sm:grid-cols-3">
              <Checkbox label="Cho phép đăng nhập bằng mã QR" checked={p.qrLoginEnabled} onChange={v => set('qrLoginEnabled', v)} />
              <Checkbox label="Cho phép passkey" checked={p.passkeyEnabled} onChange={v => set('passkeyEnabled', v)} />
              <Checkbox label="Cho phép mã qua email" checked={p.emailOtpEnabled} onChange={v => set('emailOtpEnabled', v)} />
            </div>
          </fieldset>
          <fieldset className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <legend className="mb-1 text-sm font-semibold sm:col-span-2 lg:col-span-3">Phiên & thiết bị</legend>
            <Field label="Thời hạn tối đa của phiên (giờ)" error={fe.sessionMaxHours} hint="1–720"><Input {...num('sessionMaxHours')} /></Field>
            <Field label="Tự đăng xuất khi không hoạt động (phút)" error={fe.idleTimeoutMinutes} hint="0 = tắt, hoặc 15–1440"><Input {...num('idleTimeoutMinutes')} /></Field>
            <Field label="Số phiên tối đa mỗi người" error={fe.maxSessionsPerUser} hint="0 = không giới hạn; vượt quá sẽ kết thúc phiên cũ nhất"><Input {...num('maxSessionsPerUser')} /></Field>
            <Field label="Tin cậy thiết bị (ngày)" error={fe.trustedDeviceDays} hint="0 = luôn hỏi lại, tối đa 90"><Input {...num('trustedDeviceDays')} /></Field>
            <Field label="Độ dài mật khẩu tối thiểu" error={fe.passwordMinLength} hint="10–64, áp dụng khi đổi / đặt lại"><Input {...num('passwordMinLength')} /></Field>
            <div className="flex items-end"><Checkbox label="Cảnh báo khi đăng nhập từ thiết bị mới" checked={p.alertOnNewDevice} onChange={v => set('alertOnNewDevice', v)} /></div>
            <div className="flex items-end"><Checkbox label="Xuất dữ liệu (Excel/CSV) phải xác nhận lại danh tính" checked={p.exportRequiresStepUp} onChange={v => set('exportRequiresStepUp', v)} /></div>
          </fieldset>
          <fieldset className="space-y-3">
            <legend className="text-sm font-semibold">Giới hạn địa chỉ IP</legend>
            <Field label="Danh sách IP / dải CIDR được phép" error={fe.ipAllowlist} hint="Mỗi dòng hoặc cách nhau bởi dấu phẩy, VD: 203.0.113.0/24. Để trống = không giới hạn. Phải chứa IP hiện tại của bạn.">
              <Textarea rows={3} className="font-mono text-sm" value={p.ipAllowlist ?? ''} onChange={e => set('ipAllowlist', e.target.value || null)} />
            </Field>
          </fieldset>
        </CardBody>
      </Card>
    </form>
    </>
  );
}

function UsersMfa({ canIncident }: { canIncident: boolean }) {
  const qc = useQueryClient();
  const meId = useAuth(s => s.me?.userId);
  const [search, setSearch] = useState('');
  const [term, setTerm] = useState('');
  const q = useQuery({ queryKey: ['sec-admin', 'users', term], queryFn: () => securityAdminApi.users(term || undefined) });
  const [act, setAct] = useState<null | { kind: 'reset' | 'revoke'; user: UserMfaStatus }>(null);
  const { run, dialog } = useStepUp(true);
  const doIt = async () => {
    if (!act) return;
    try {
      if (act.kind === 'reset') { await run(() => securityAdminApi.resetMfa(act.user.userId)); toast.success(`Đã đặt lại xác thực 2 lớp cho ${act.user.userName}.`); }
      else { const n = await securityAdminApi.revokeSessions(act.user.userId); toast.success(`Đã kết thúc ${n} phiên của ${act.user.userName}.`); }
      await qc.invalidateQueries({ queryKey: ['sec-admin', 'users'] });
    } catch (x) { if (!cancelled(x)) toast.error(x instanceof HttpError ? x.message : 'Không thực hiện được.'); }
  };
  return (
    <Card>
      {dialog}
      <CardHeader title="Trạng thái xác thực của người dùng" subtitle="Chỉ hiển thị trạng thái – không bao giờ hiển thị khóa, mã hay passkey." />
      <CardBody className="space-y-3">
        <form className="flex max-w-md gap-2" role="search" onSubmit={e => { e.preventDefault(); setTerm(search.trim()); }}>
          <Input aria-label="Tìm người dùng" value={search} onChange={e => setSearch(e.target.value)} placeholder="Tên đăng nhập hoặc họ tên" />
          <Button type="submit" variant="secondary" icon={<Search className="h-4 w-4" />}>Tìm</Button>
        </form>
        {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-40" /> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Trạng thái xác thực hai lớp của người dùng</caption>
              <thead>
                <tr className="border-b border-line text-left text-xs text-ink-muted">
                  <th scope="col" className="py-2 pr-3">Người dùng</th><th scope="col" className="pr-3">Phương thức</th>
                  <th scope="col" className="pr-3">Phiên</th><th scope="col" className="pr-3">Đăng nhập gần nhất</th>
                  {canIncident && <th scope="col" className="pr-3"><span className="sr-only">Thao tác</span></th>}
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {q.data.map(u => {
                  const none = !u.totpEnabled && !u.emailOtpEnabled && u.passkeyCount === 0;
                  return (
                    <tr key={u.userId}>
                      <td className="py-2 pr-3"><span className="font-medium">{u.fullName}</span><span className="block text-xs text-ink-muted">{u.userName}{u.isTenantAdmin ? ' · quản trị' : ''}</span></td>
                      <td className="pr-3">
                        <span className="flex flex-wrap gap-1">
                          {none && <Badge tone="warning">Chưa bật</Badge>}
                          {u.totpEnabled && <Badge tone="success">Ứng dụng</Badge>}
                          {u.emailOtpEnabled && <Badge tone="info">Email</Badge>}
                          {u.passkeyCount > 0 && <Badge tone="success"><ShieldCheck className="h-3 w-3" aria-hidden />{u.passkeyCount} passkey</Badge>}
                        </span>
                      </td>
                      <td className="pr-3 tabular-nums">{u.activeSessions}</td>
                      <td className="pr-3 whitespace-nowrap">{u.lastLoginAt ? fmtDateTime(u.lastLoginAt) : '—'}</td>
                      {canIncident && (
                        <td className="py-1 pr-3 text-right whitespace-nowrap">
                          {u.userId !== meId && <>
                            <Button size="sm" variant="ghost" disabled={u.activeSessions === 0} onClick={() => setAct({ kind: 'revoke', user: u })}>Kết thúc phiên</Button>
                            <Button size="sm" variant="ghost" className="text-danger" disabled={none} onClick={() => setAct({ kind: 'reset', user: u })}>Đặt lại 2 lớp</Button>
                          </>}
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </CardBody>
      <ConfirmDialog open={!!act} tone="danger"
        title={act?.kind === 'reset' ? 'Đặt lại xác thực hai lớp?' : 'Kết thúc mọi phiên?'}
        message={act?.kind === 'reset'
          ? `Xóa ứng dụng xác thực, mã email, passkey và mã khôi phục của ${act?.user.userName}, đồng thời kết thúc mọi phiên. Chỉ làm khi đã xác minh danh tính người dùng qua kênh khác.`
          : `${act?.user.userName} sẽ phải đăng nhập lại trên mọi thiết bị.`}
        confirmLabel={act?.kind === 'reset' ? 'Đặt lại' : 'Kết thúc phiên'}
        onClose={() => setAct(null)} onConfirm={doIt} />
    </Card>
  );
}
