import { useState, type FormEvent, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import {
  AlertTriangle, Fingerprint, History, KeyRound, LaptopMinimal, LifeBuoy, LogOut, Mail, MonitorSmartphone, ScanLine, ShieldAlert, ShieldCheck, Smartphone, Trash2,
} from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, ErrorState, Field, Input, Skeleton, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { QrCode } from '../../components/QrCode';
import { HttpError } from '../../services/http';
import { securityApi } from '../../services/securityApi';
import { createCredential, passkeyError, passkeySupported } from '../../services/webauthn';
import { useAuth } from '../../stores/authStore';
// Watermark (V090): link for administrators
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { fmtDateTime } from '../../utils/format';
import type { SecurityOverview, TotpSetupResponse } from '../../types/security';
import { RecoveryCodesDialog } from './RecoveryCodesDialog';
import { useStepUp } from './stepUp';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : e instanceof Error ? e.message : 'Đã xảy ra lỗi.');
const cancelled = (e: unknown) => e instanceof HttpError && e.error.code === 'STEP_UP_CANCELLED';
const report = (e: unknown) => { if (!cancelled(e)) toast.error(errText(e)); };

const METHOD_LABEL: Record<string, string> = {
  PASSWORD: 'Mật khẩu', PASSKEY: 'Passkey', QR: 'Mã QR', TOTP: 'Ứng dụng xác thực', EMAIL: 'Mã qua email', RECOVERY: 'Mã khôi phục', TRUSTED_DEVICE: 'Thiết bị tin cậy',
};
const RISK_TONE: Record<string, 'neutral' | 'info' | 'warning' | 'danger'> = { LOW: 'neutral', MEDIUM: 'warning', HIGH: 'danger', CRITICAL: 'danger' };

/** Cài đặt → Bảo mật: second factors, passkeys, recovery codes, sessions, devices, sign-in history and alerts of the signed-in user. */
export default function SecurityCenterPage() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'overview';
  const ov = useQuery({ queryKey: ['sec', 'overview'], queryFn: securityApi.overview });
  const me = useAuth(s => s.me);
  const canWatermark = useCan(P.sec.watermarkManage); // Watermark (V090)
  return (
    <>
      <PageHeader title="Bảo mật tài khoản" subtitle="Xác thực hai lớp, passkey, phiên đăng nhập và thiết bị của bạn."
        actions={canWatermark ? <Link to="/settings/security/watermark" className="inline-flex h-10 items-center gap-2 rounded-lg px-4 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50">Watermark</Link> : undefined} />
      {me?.mfaEnrollRequired && (
        <Alert tone="warning" className="mb-4">
          Doanh nghiệp yêu cầu xác thực hai lớp. Hãy thiết lập ứng dụng xác thực, mã qua email hoặc passkey để tiếp tục sử dụng hệ thống.
        </Alert>
      )}
      <div className="mb-4">
        <Tabs idPrefix="sec" value={tab} onChange={k => setSp({ tab: k }, { replace: true })} items={[
          { key: 'overview', label: 'Tổng quan' },
          { key: 'mfa', label: 'Xác thực 2 lớp & passkey' },
          { key: 'sessions', label: 'Phiên & thiết bị', count: ov.data?.activeSessions },
          { key: 'history', label: 'Lịch sử đăng nhập' },
          { key: 'alerts', label: 'Cảnh báo', count: ov.data?.openAlerts || undefined },
        ]} />
      </div>
      <div role="tabpanel" id={`sec-panel-${tab}`} aria-labelledby={`sec-${tab}`}>
        {ov.isError ? <ErrorState error={ov.error} onRetry={() => ov.refetch()} />
          : !ov.data ? <Skeleton className="h-40" />
          : tab === 'mfa' ? <MfaPanel ov={ov.data} />
          : tab === 'sessions' ? <SessionsPanel />
          : tab === 'history' ? <HistoryPanel />
          : tab === 'alerts' ? <AlertsPanel />
          : <OverviewPanel ov={ov.data} go={k => setSp({ tab: k }, { replace: true })} />}
      </div>
    </>
  );
}

function OverviewPanel({ ov, go }: { ov: SecurityOverview; go: (tab: string) => void }) {
  const mfaOn = ov.totpEnabled || ov.emailOtpEnabled || ov.passkeyCount > 0;
  const checks: { ok: boolean; label: string; action: ReactNode }[] = [
    { ok: mfaOn, label: 'Bật xác thực hai lớp', action: <Button size="sm" variant="secondary" onClick={() => go('mfa')}>Thiết lập</Button> },
    { ok: !mfaOn || ov.recoveryCodesRemaining >= 3, label: 'Còn đủ mã khôi phục (≥ 3)', action: <Button size="sm" variant="secondary" onClick={() => go('mfa')}>Quản lý</Button> },
    { ok: ov.openAlerts === 0, label: 'Không có cảnh báo bảo mật chưa xử lý', action: <Button size="sm" variant="secondary" onClick={() => go('alerts')}>Xem</Button> },
  ];
  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <StatCard label="Xác thực hai lớp" value={mfaOn ? 'Đang bật' : 'Chưa bật'} tone={mfaOn ? 'success' : 'warning'} icon={<ShieldCheck className="h-5 w-5" />} />
        <StatCard label="Passkey" value={ov.passkeyCount} tone="info" icon={<Fingerprint className="h-5 w-5" />} />
        <StatCard label="Phiên đang hoạt động" value={ov.activeSessions} tone="primary" icon={<MonitorSmartphone className="h-5 w-5" />} />
        <StatCard label="Cảnh báo chưa xử lý" value={ov.openAlerts} tone={ov.openAlerts ? 'danger' : 'success'} icon={<ShieldAlert className="h-5 w-5" />} />
      </div>
      <Card>
        <CardHeader title="Kiểm tra nhanh" subtitle={ov.mfaRequiredByPolicy ? 'Chính sách doanh nghiệp bắt buộc xác thực hai lớp với tài khoản của bạn.' : undefined} />
        <CardBody>
          <ul className="divide-y divide-line">
            {checks.map(c => (
              <li key={c.label} className="flex items-center justify-between gap-3 py-3">
                <span className="flex items-center gap-2 text-sm">
                  {c.ok ? <ShieldCheck className="h-4 w-4 text-success" aria-hidden /> : <AlertTriangle className="h-4 w-4 text-warning" aria-hidden />}
                  {c.label}<span className="sr-only">{c.ok ? ': đạt' : ': chưa đạt'}</span>
                </span>
                {!c.ok && c.action}
              </li>
            ))}
          </ul>
        </CardBody>
      </Card>
      {ov.qrLoginEnabled && (
        <Card>
          <CardBody className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <span><span className="block font-medium">Đăng nhập máy tính bằng mã QR</span><span className="block text-sm text-ink-muted">Quét mã trên trang đăng nhập của máy tính bằng điện thoại này – không cần gõ mật khẩu trên máy tính.</span></span>
            <Link to="/qr/scan" className="inline-flex h-10 shrink-0 items-center gap-2 rounded-md px-4 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50"><ScanLine className="h-4 w-4" aria-hidden />Quét mã QR</Link>
          </CardBody>
        </Card>
      )}
    </div>
  );
}

// ---------------------------------------------------------------- second factors

function MfaPanel({ ov }: { ov: SecurityOverview }) {
  const qc = useQueryClient();
  const { run, dialog } = useStepUp(ov.totpEnabled);
  const [codes, setCodes] = useState<string[] | null>(null);
  const changed = async (recovery?: string[] | null) => {
    if (recovery?.length) setCodes(recovery);
    await qc.invalidateQueries({ queryKey: ['sec'] });
    // the enrolment gate lifts as soon as one factor exists
    if (useAuth.getState().me?.mfaEnrollRequired) await useAuth.getState().reloadMe().catch(() => undefined);
  };
  const factors = (ov.totpEnabled ? 1 : 0) + (ov.emailOtpEnabled ? 1 : 0) + ov.passkeyCount;
  const lastFactorLocked = ov.mfaRequiredByPolicy && factors <= 1;
  return (
    <div className="grid gap-4 xl:grid-cols-2">
      {dialog}
      <RecoveryCodesDialog codes={codes} onClose={() => setCodes(null)} />
      <TotpCard ov={ov} run={run} changed={changed} locked={lastFactorLocked} />
      {ov.emailOtpAllowed && <EmailOtpCard ov={ov} run={run} changed={changed} locked={lastFactorLocked} />}
      {ov.passkeyEnabled && <PasskeysCard run={run} changed={changed} locked={lastFactorLocked} />}
      <Card>
        <CardHeader title="Mã khôi phục" subtitle="Dùng một lần khi mất thiết bị xác thực." />
        <CardBody className="space-y-3">
          <p className="text-sm">Còn lại <strong>{ov.recoveryCodesRemaining}</strong> mã chưa dùng.</p>
          {ov.recoveryCodesRemaining < 3 && factors > 0 && <Alert tone="warning">Sắp hết mã khôi phục – hãy tạo bộ mã mới.</Alert>}
          <Button variant="secondary" icon={<LifeBuoy className="h-4 w-4" />} disabled={factors === 0}
            onClick={() => run(securityApi.regenerateRecoveryCodes).then(r => changed(r.codes)).catch(report)}>Tạo bộ mã mới</Button>
          <p className="text-xs text-ink-muted">Tạo bộ mã mới sẽ vô hiệu hóa toàn bộ mã cũ.</p>
        </CardBody>
      </Card>
    </div>
  );
}

type Run = <T>(fn: () => Promise<T>) => Promise<T>;
type FactorProps = { run: Run; changed: (codes?: string[] | null) => Promise<void>; locked: boolean };
const lockedHint = 'Không thể tắt phương thức cuối cùng khi doanh nghiệp bắt buộc xác thực hai lớp.';

function TotpCard({ ov, run, changed, locked }: FactorProps & { ov: SecurityOverview }) {
  const [setup, setSetup] = useState<TotpSetupResponse | null>(null);
  const [code, setCode] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [confirmOff, setConfirmOff] = useState(false);
  const start = () => { setBusy(true); run(securityApi.totpSetup).then(s => { setSetup(s); setCode(''); setErr(undefined); }).catch(report).finally(() => setBusy(false)); };
  const confirm = async (e: FormEvent) => {
    e.preventDefault();
    if (!/^\d{6}$/.test(code)) { setErr('Nhập mã 6 chữ số từ ứng dụng.'); return; }
    setBusy(true);
    try {
      const r = await securityApi.totpConfirm(code);
      setSetup(null); setCode(''); // the secret is never shown again
      toast.success('Đã bật ứng dụng xác thực.');
      await changed(r.recoveryCodes);
    } catch (x) { setErr(x instanceof HttpError ? (Object.values(x.fieldErrors)[0] ?? x.message) : errText(x)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Ứng dụng xác thực (TOTP)" subtitle="Google Authenticator, Microsoft Authenticator, 1Password…"
        actions={<Badge tone={ov.totpEnabled ? 'success' : 'neutral'} dot>{ov.totpEnabled ? 'Đang bật' : 'Chưa bật'}</Badge>} />
      <CardBody className="space-y-3">
        {setup ? (
          <form onSubmit={confirm} noValidate className="space-y-4">
            <ol className="list-decimal space-y-1 pl-5 text-sm">
              <li>Mở ứng dụng xác thực và quét mã QR bên dưới.</li>
              <li>Nhập mã 6 chữ số ứng dụng hiển thị để hoàn tất.</li>
            </ol>
            <div className="flex flex-col items-start gap-4 sm:flex-row sm:items-center">
              <QrCode value={setup.otpAuthUri} size={176} label="Mã QR thiết lập ứng dụng xác thực" />
              <div className="min-w-0 text-sm">
                <p className="text-ink-muted">Không quét được? Nhập khóa thủ công:</p>
                <p className="mt-1 break-all rounded-md bg-slate-100 px-2 py-1 font-mono text-xs tracking-wider" aria-label="Khóa thiết lập">{setup.secret.replace(/(.{4})/g, '$1 ').trim()}</p>
                <p className="mt-1 text-xs text-ink-muted">Hiệu lực đến {fmtDateTime(setup.expiresAt)}. Khóa không được hiển thị lại sau khi thiết lập.</p>
              </div>
            </div>
            {err && <Alert tone="danger">{err}</Alert>}
            <Field label="Mã xác thực" required>
              <Input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e => setCode(e.target.value.replace(/\D/g, ''))} className="max-w-[12rem] font-mono tracking-widest" />
            </Field>
            <div className="flex gap-2"><Button type="submit" loading={busy}>Xác nhận & bật</Button><Button variant="ghost" onClick={() => setSetup(null)}>Hủy</Button></div>
          </form>
        ) : ov.totpEnabled ? (
          <>
            <p className="text-sm text-ink-muted">Mỗi lần đăng nhập trên thiết bị mới, nhập mã từ ứng dụng.</p>
            <Button variant="secondary" className="text-danger" disabled={locked} title={locked ? lockedHint : undefined} onClick={() => setConfirmOff(true)}>Tắt ứng dụng xác thực</Button>
            {locked && <p className="text-xs text-ink-muted">{lockedHint}</p>}
          </>
        ) : (
          <Button icon={<Smartphone className="h-4 w-4" />} loading={busy} onClick={start}>Thiết lập ứng dụng xác thực</Button>
        )}
      </CardBody>
      <ConfirmDialog open={confirmOff} title="Tắt ứng dụng xác thực?" message="Tài khoản sẽ kém an toàn hơn. Bạn có thể bật lại bất cứ lúc nào." confirmLabel="Tắt" tone="danger"
        onClose={() => setConfirmOff(false)}
        onConfirm={() => run(securityApi.totpDisable).then(() => { toast.success('Đã tắt ứng dụng xác thực.'); return changed(); }).catch(report)} />
    </Card>
  );
}

function EmailOtpCard({ ov, run, changed, locked }: FactorProps & { ov: SecurityOverview }) {
  const [requestId, setRequestId] = useState<string | null>(null);
  const [code, setCode] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [confirmOff, setConfirmOff] = useState(false);
  const start = () => { setBusy(true); run(securityApi.emailOtpStart).then(r => { setRequestId(r.requestId); setCode(''); setErr(undefined); toast.info(`Đã gửi mã tới ${ov.email ?? 'email của bạn'}.`); }).catch(report).finally(() => setBusy(false)); };
  const confirm = async (e: FormEvent) => {
    e.preventDefault();
    if (!requestId || !/^\d{6}$/.test(code)) { setErr('Nhập mã 6 chữ số trong email.'); return; }
    setBusy(true);
    try {
      const r = await securityApi.emailOtpConfirm(requestId, code);
      setRequestId(null); setCode('');
      toast.success('Đã bật mã xác thực qua email.');
      await changed(r.recoveryCodes);
    } catch (x) { setErr(x instanceof HttpError ? (Object.values(x.fieldErrors)[0] ?? x.message) : errText(x)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Mã qua email" subtitle={ov.email ?? 'Tài khoản chưa có email'}
        actions={<Badge tone={ov.emailOtpEnabled ? 'success' : 'neutral'} dot>{ov.emailOtpEnabled ? 'Đang bật' : 'Chưa bật'}</Badge>} />
      <CardBody className="space-y-3">
        {requestId ? (
          <form onSubmit={confirm} noValidate className="space-y-3">
            {err && <Alert tone="danger">{err}</Alert>}
            <Field label="Mã trong email" required hint="Mã có hiệu lực 10 phút.">
              <Input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e => setCode(e.target.value.replace(/\D/g, ''))} className="max-w-[12rem] font-mono tracking-widest" />
            </Field>
            <div className="flex gap-2"><Button type="submit" loading={busy}>Xác nhận & bật</Button><Button variant="ghost" onClick={() => setRequestId(null)}>Hủy</Button></div>
          </form>
        ) : ov.emailOtpEnabled ? (
          <>
            <Button variant="secondary" className="text-danger" disabled={locked} title={locked ? lockedHint : undefined} onClick={() => setConfirmOff(true)}>Tắt mã qua email</Button>
            {locked && <p className="text-xs text-ink-muted">{lockedHint}</p>}
          </>
        ) : (
          <Button variant="secondary" icon={<Mail className="h-4 w-4" />} loading={busy} disabled={!ov.email} onClick={start}>Bật mã qua email</Button>
        )}
        <p className="text-xs text-ink-muted">Kém an toàn hơn ứng dụng xác thực hoặc passkey – nên dùng làm phương án dự phòng.</p>
      </CardBody>
      <ConfirmDialog open={confirmOff} title="Tắt mã qua email?" message="Bạn sẽ không thể nhận mã đăng nhập qua email." confirmLabel="Tắt" tone="danger"
        onClose={() => setConfirmOff(false)}
        onConfirm={() => run(securityApi.emailOtpDisable).then(() => { toast.success('Đã tắt mã qua email.'); return changed(); }).catch(report)} />
    </Card>
  );
}

function PasskeysCard({ run, changed, locked }: FactorProps) {
  const q = useQuery({ queryKey: ['sec', 'passkeys'], queryFn: securityApi.passkeys });
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [remove, setRemove] = useState<number | null>(null);
  const supported = passkeySupported();
  const add = async () => {
    setBusy(true);
    try {
      const options = await run(securityApi.passkeyRegisterOptions);
      const att = await createCredential(options, name.trim() || 'Passkey');
      const r = await securityApi.passkeyRegister(att);
      setName('');
      toast.success('Đã thêm passkey.');
      await changed(r.recoveryCodes);
    } catch (e) { if (!cancelled(e)) toast.error(e instanceof HttpError ? e.message : passkeyError(e)); } finally { setBusy(false); }
  };
  const lastOne = locked && (q.data?.length ?? 0) <= 1;
  return (
    <Card>
      <CardHeader title="Passkey" subtitle="Đăng nhập bằng vân tay, khuôn mặt hoặc khóa bảo mật – không cần mật khẩu, chống lừa đảo." />
      <CardBody className="space-y-3">
        {!supported && <Alert tone="info">Trình duyệt hoặc kết nối hiện tại không hỗ trợ passkey (cần HTTPS).</Alert>}
        {q.data && q.data.length > 0 && (
          <ul className="divide-y divide-line rounded-md border border-line">
            {q.data.map(p => (
              <li key={p.id} className="flex items-center justify-between gap-3 px-3 py-2">
                <span className="min-w-0">
                  <span className="block truncate text-sm font-medium">{p.name}</span>
                  <span className="block text-xs text-ink-muted">Tạo {fmtDateTime(p.createdAt)} · {p.lastUsedAt ? `dùng gần nhất ${fmtDateTime(p.lastUsedAt)}` : 'chưa dùng'}</span>
                </span>
                <Button size="sm" variant="ghost" className="text-danger" disabled={lastOne} aria-label={`Xóa passkey ${p.name}`} icon={<Trash2 className="h-4 w-4" />} onClick={() => setRemove(p.id)} />
              </li>
            ))}
          </ul>
        )}
        {supported && (
          <div className="flex flex-wrap items-end gap-2">
            <Field label="Tên gợi nhớ" className="min-w-[12rem] flex-1"><Input value={name} maxLength={100} onChange={e => setName(e.target.value)} placeholder="VD: Laptop công ty" /></Field>
            <Button icon={<Fingerprint className="h-4 w-4" />} loading={busy} onClick={add}>Thêm passkey</Button>
          </div>
        )}
      </CardBody>
      <ConfirmDialog open={remove != null} title="Xóa passkey?" message="Thiết bị này sẽ không còn đăng nhập được bằng passkey." confirmLabel="Xóa" tone="danger"
        onClose={() => setRemove(null)}
        onConfirm={() => run(() => securityApi.passkeyDelete(remove!)).then(() => { toast.success('Đã xóa passkey.'); return changed(); }).catch(report)} />
    </Card>
  );
}

// ---------------------------------------------------------------- sessions & devices

function SessionsPanel() {
  const qc = useQueryClient();
  const sessions = useQuery({ queryKey: ['sec', 'sessions'], queryFn: securityApi.sessions });
  const devices = useQuery({ queryKey: ['sec', 'devices'], queryFn: securityApi.devices });
  const [confirm, setConfirm] = useState<null | { title: string; message: string; label: string; act: () => Promise<unknown> }>(null);
  const refresh = () => qc.invalidateQueries({ queryKey: ['sec'] });
  const logout = useAuth(s => s.reset);
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Phiên đăng nhập" subtitle="Mỗi phiên là một lần đăng nhập trên một trình duyệt hoặc ứng dụng."
          actions={<Button size="sm" variant="secondary" icon={<LogOut className="h-4 w-4" />} onClick={() => setConfirm({
            title: 'Đăng xuất mọi thiết bị khác?', message: 'Tất cả phiên khác sẽ kết thúc ngay. Phiên hiện tại vẫn giữ.', label: 'Đăng xuất thiết bị khác',
            act: () => securityApi.revokeOtherSessions().then(n => { toast.success(`Đã kết thúc ${n} phiên.`); return refresh(); }),
          })}>Đăng xuất thiết bị khác</Button>} />
        <CardBody>
          {sessions.isError ? <ErrorState error={sessions.error} onRetry={() => sessions.refetch()} /> : !sessions.data ? <Skeleton className="h-24" /> : (
            <ul className="divide-y divide-line">
              {sessions.data.map(s => (
                <li key={s.sessionId} className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:justify-between">
                  <span className="flex min-w-0 items-start gap-3">
                    <LaptopMinimal className="mt-0.5 h-5 w-5 shrink-0 text-ink-muted" aria-hidden />
                    <span className="min-w-0">
                      <span className="flex flex-wrap items-center gap-2 text-sm font-medium">{s.deviceName ?? 'Thiết bị không xác định'}{s.isCurrent && <Badge tone="success">Phiên này</Badge>}</span>
                      <span className="block text-xs text-ink-muted">
                        {METHOD_LABEL[s.authMethod] ?? s.authMethod}{s.mfaMethod ? ` + ${METHOD_LABEL[s.mfaMethod] ?? s.mfaMethod}` : ''} · IP {s.ipAddress ?? '—'} · hoạt động {fmtDateTime(s.lastSeenAt)} · hết hạn {fmtDateTime(s.expiresAt)}
                      </span>
                    </span>
                  </span>
                  <Button size="sm" variant="ghost" className="self-start text-danger sm:self-auto" onClick={() => setConfirm({
                    title: s.isCurrent ? 'Đăng xuất phiên này?' : 'Kết thúc phiên?', message: `${s.deviceName ?? 'Thiết bị'} – IP ${s.ipAddress ?? '—'}`, label: 'Kết thúc phiên',
                    act: () => securityApi.revokeSession(s.sessionId).then(() => { if (s.isCurrent) logout(); else { toast.success('Đã kết thúc phiên.'); return refresh(); } }),
                  })}>Kết thúc</Button>
                </li>
              ))}
            </ul>
          )}
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Thiết bị đã đăng nhập" subtitle="Thiết bị tin cậy được bỏ qua bước xác thực hai lớp đến hết hạn. Địa chỉ IP và trình duyệt chỉ để tham khảo." />
        <CardBody>
          {devices.isError ? <ErrorState error={devices.error} onRetry={() => devices.refetch()} /> : !devices.data ? <Skeleton className="h-24" /> : devices.data.length === 0
            ? <p className="text-sm text-ink-muted">Chưa có thiết bị nào.</p> : (
            <ul className="divide-y divide-line">
              {devices.data.map(d => (
                <li key={d.id} className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:justify-between">
                  <span className="min-w-0">
                    <span className="flex flex-wrap items-center gap-2 text-sm font-medium">
                      {d.deviceName ?? 'Thiết bị'}{d.isCurrent && <Badge tone="success">Thiết bị này</Badge>}
                      {d.trustedUntil && new Date(d.trustedUntil) > new Date() && <Badge tone="info">Tin cậy đến {fmtDateTime(d.trustedUntil)}</Badge>}
                    </span>
                    <span className="block text-xs text-ink-muted">Lần đầu {fmtDateTime(d.firstSeenAt)} · gần nhất {fmtDateTime(d.lastSeenAt)} · IP {d.lastIp ?? '—'} · {d.activeSessions} phiên</span>
                  </span>
                  <span className="flex gap-1 self-start sm:self-auto">
                    {d.trustedUntil && <Button size="sm" variant="ghost" onClick={() => securityApi.untrustDevice(d.id).then(() => { toast.success('Đã bỏ tin cậy thiết bị.'); return refresh(); }).catch(report)}>Bỏ tin cậy</Button>}
                    <Button size="sm" variant="ghost" className="text-danger" onClick={() => setConfirm({
                      title: 'Xóa thiết bị?', message: 'Mọi phiên trên thiết bị này sẽ kết thúc và lần đăng nhập sau được coi là thiết bị mới.', label: 'Xóa thiết bị',
                      act: () => securityApi.removeDevice(d.id).then(() => { if (d.isCurrent) logout(); else { toast.success('Đã xóa thiết bị.'); return refresh(); } }),
                    })}>Xóa</Button>
                  </span>
                </li>
              ))}
            </ul>
          )}
        </CardBody>
      </Card>
      <ConfirmDialog open={!!confirm} title={confirm?.title ?? ''} message={confirm?.message ?? ''} confirmLabel={confirm?.label ?? ''} tone="danger"
        onClose={() => setConfirm(null)} onConfirm={() => (confirm ? confirm.act().catch(report) : Promise.resolve())} />
    </div>
  );
}

// ---------------------------------------------------------------- history & alerts

function HistoryPanel() {
  const logins = useQuery({ queryKey: ['sec', 'history'], queryFn: securityApi.loginHistory });
  const events = useQuery({ queryKey: ['sec', 'events'], queryFn: securityApi.events });
  return (
    <div className="grid gap-4 xl:grid-cols-2">
      <Card>
        <CardHeader title="Lần đăng nhập gần đây" />
        <CardBody className="overflow-x-auto">
          {logins.isError ? <ErrorState error={logins.error} /> : !logins.data ? <Skeleton className="h-24" /> : (
            <table className="w-full text-sm">
              <caption className="sr-only">Lịch sử đăng nhập</caption>
              <thead><tr className="text-left text-xs text-ink-muted"><th scope="col" className="py-2 pr-3">Thời gian</th><th scope="col" className="pr-3">Kết quả</th><th scope="col">IP</th></tr></thead>
              <tbody className="divide-y divide-line">
                {logins.data.map((l, i) => (
                  <tr key={i}>
                    <td className="py-2 pr-3 whitespace-nowrap">{fmtDateTime(l.createdAt)}</td>
                    <td className="pr-3">{l.isSuccess ? <Badge tone="success">Thành công</Badge> : <Badge tone="danger">{l.failureReason ?? 'Thất bại'}</Badge>}</td>
                    <td className="font-mono text-xs">{l.ipAddress ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Sự kiện bảo mật" subtitle="Không chứa mật khẩu, mã hoặc token." />
        <CardBody>
          {events.isError ? <ErrorState error={events.error} /> : !events.data ? <Skeleton className="h-24" /> : events.data.length === 0 ? <p className="text-sm text-ink-muted">Chưa có sự kiện.</p> : (
            <ul className="divide-y divide-line">
              {events.data.map((e, i) => (
                <li key={i} className="flex items-start justify-between gap-3 py-2 text-sm">
                  <span className="min-w-0"><span className="block font-mono text-xs">{e.eventType}</span><span className="block text-xs text-ink-muted">{fmtDateTime(e.createdAt)} · IP {e.ipAddress ?? '—'}{e.detail ? ` · ${e.detail}` : ''}</span></span>
                  <Badge tone={RISK_TONE[e.riskLevel] ?? 'neutral'}>{e.result}</Badge>
                </li>
              ))}
            </ul>
          )}
        </CardBody>
      </Card>
    </div>
  );
}

function AlertsPanel() {
  const q = useQuery({ queryKey: ['sec', 'alerts'], queryFn: securityApi.alerts });
  return (
    <Card>
      <CardHeader title="Cảnh báo bảo mật" subtitle="Nếu bạn không nhận ra hoạt động, hãy đổi mật khẩu và kết thúc các phiên lạ ngay." />
      <CardBody>
        {q.isError ? <ErrorState error={q.error} /> : !q.data ? <Skeleton className="h-24" /> : q.data.length === 0 ? <p className="text-sm text-ink-muted">Không có cảnh báo.</p> : (
          <ul className="divide-y divide-line">
            {q.data.map(a => (
              <li key={a.id} className="flex items-start gap-3 py-3">
                <History className="mt-0.5 h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
                <span className="min-w-0 flex-1">
                  <span className="flex flex-wrap items-center gap-2 text-sm font-medium">{a.title}<Badge tone={RISK_TONE[a.severity] ?? 'neutral'}>{a.severity}</Badge>{a.status !== 'OPEN' && <Badge>{a.status}</Badge>}</span>
                  <span className="block text-xs text-ink-muted">{fmtDateTime(a.createdAt)}{a.detail ? ` · ${a.detail}` : ''}</span>
                </span>
              </li>
            ))}
          </ul>
        )}
        <p className="mt-3 flex items-center gap-1 text-xs text-ink-muted"><KeyRound className="h-3 w-3" aria-hidden />Cảnh báo được gửi kèm thông báo trong hệ thống.</p>
      </CardBody>
    </Card>
  );
}
