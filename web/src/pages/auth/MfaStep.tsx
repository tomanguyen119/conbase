import { useState, type FormEvent } from 'react';
import { Fingerprint, KeyRound, LifeBuoy, Mail, Smartphone } from 'lucide-react';
import { Alert, Button, Checkbox, Field, Input } from '../../design-system';
import { HttpError } from '../../services/http';
import { signInApi } from '../../services/securityApi';
import { getAssertion, passkeyError, passkeySupported } from '../../services/webauthn';
import type { LoginResponse, MfaMethod } from '../../types/security';

const LABEL: Record<MfaMethod, string> = { TOTP: 'Ứng dụng xác thực', EMAIL: 'Mã qua email', PASSKEY: 'Passkey', RECOVERY: 'Mã khôi phục' };
const ICON: Record<MfaMethod, typeof KeyRound> = { TOTP: Smartphone, EMAIL: Mail, PASSKEY: Fingerprint, RECOVERY: LifeBuoy };

/** Second step of a password sign-in. The challenge token is short-lived and limited in attempts on the server. */
export function MfaStep({ challenge, onDone, onCancel }: { challenge: LoginResponse; onDone: (r: LoginResponse) => Promise<void>; onCancel: () => void }) {
  const methods = (challenge.mfaMethods ?? []).filter(m => m !== 'PASSKEY' || passkeySupported());
  const [method, setMethod] = useState<MfaMethod>(methods[0] ?? 'RECOVERY');
  const [code, setCode] = useState('');
  const [remember, setRemember] = useState(false);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [sent, setSent] = useState(false);
  const token = challenge.mfaToken ?? '';

  const fail = (x: unknown) => {
    if (x instanceof HttpError && x.status === 401) { setErr(`${x.message} Vui lòng đăng nhập lại.`); return; }
    setErr(x instanceof HttpError ? (Object.values(x.fieldErrors)[0] ?? x.message) : 'Không kết nối được máy chủ.');
  };

  const verify = async (e?: FormEvent) => {
    e?.preventDefault();
    setErr(undefined);
    if (method !== 'PASSKEY' && !code.trim()) { setErr('Nhập mã xác thực.'); return; }
    setBusy(true);
    try {
      if (method === 'PASSKEY') {
        const assertion = await getAssertion(await signInApi.mfaPasskeyOptions(token));
        await onDone(await signInApi.verifyMfa({ mfaToken: token, method, passkey: assertion, rememberDevice: remember }));
      } else {
        await onDone(await signInApi.verifyMfa({ mfaToken: token, method, code: code.trim(), rememberDevice: remember }));
      }
    } catch (x) { if (method === 'PASSKEY' && !(x instanceof HttpError)) setErr(passkeyError(x)); else fail(x); setCode(''); } finally { setBusy(false); }
  };

  const sendEmail = async () => {
    setErr(undefined); setBusy(true);
    try { await signInApi.sendMfaEmail(token); setSent(true); } catch (x) { fail(x); } finally { setBusy(false); }
  };

  return (
    <div className="mt-6 space-y-4">
      {err && <Alert tone="danger">{err}</Alert>}
      {methods.length > 1 && (
        <fieldset>
          <legend className="mb-2 text-sm font-medium">Phương thức xác thực</legend>
          <div className="grid grid-cols-2 gap-2">
            {methods.map(m => {
              const Icon = ICON[m];
              return (
                <button key={m} type="button" aria-pressed={method === m} onClick={() => { setMethod(m); setCode(''); setErr(undefined); }}
                  className={`flex min-h-[44px] items-center gap-2 rounded-md border px-3 py-2 text-left text-sm ${method === m ? 'border-primary bg-primary-soft text-primary' : 'border-line hover:bg-slate-50'}`}>
                  <Icon className="h-4 w-4 shrink-0" aria-hidden />{LABEL[m]}
                </button>
              );
            })}
          </div>
        </fieldset>
      )}
      <form onSubmit={verify} noValidate className="space-y-4">
        {method === 'TOTP' && (
          <Field label="Mã 6 số từ ứng dụng xác thực" required>
            <Input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e => setCode(e.target.value.replace(/\D/g, ''))} autoFocus className="font-mono tracking-widest" />
          </Field>
        )}
        {method === 'EMAIL' && (
          <>
            <p className="text-sm text-ink-muted">Mã sẽ được gửi tới {challenge.emailHint ?? 'email của bạn'}.</p>
            <Button variant="secondary" loading={busy && !sent} onClick={sendEmail}>{sent ? 'Gửi lại mã' : 'Gửi mã qua email'}</Button>
            {sent && (
              <Field label="Mã trong email" required>
                <Input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e => setCode(e.target.value.replace(/\D/g, ''))} autoFocus className="font-mono tracking-widest" />
              </Field>
            )}
          </>
        )}
        {method === 'RECOVERY' && (
          <Field label="Mã khôi phục" required hint="Mỗi mã chỉ dùng được một lần.">
            <Input autoComplete="off" spellCheck={false} maxLength={20} value={code} onChange={e => setCode(e.target.value)} autoFocus className="font-mono uppercase tracking-wider" />
          </Field>
        )}
        {method === 'PASSKEY' && <p className="text-sm text-ink-muted">Dùng vân tay, khuôn mặt hoặc khóa bảo mật đã đăng ký.</p>}
        {method !== 'RECOVERY' && <Checkbox label="Tin cậy thiết bị này (không hỏi lại trong thời gian doanh nghiệp cho phép)" checked={remember} onChange={setRemember} />}
        {(method !== 'EMAIL' || sent) && (
          <Button type="submit" size="lg" block loading={busy} icon={method === 'PASSKEY' ? <Fingerprint className="h-4 w-4" /> : <KeyRound className="h-4 w-4" />}>
            {method === 'PASSKEY' ? 'Xác thực bằng passkey' : 'Xác nhận'}
          </Button>
        )}
      </form>
      <Button variant="ghost" block onClick={onCancel}>Quay lại đăng nhập</Button>
    </div>
  );
}
