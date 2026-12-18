import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Alert, Button, Field, Input, Modal } from '../../design-system';
import { HttpError, setStepUpHandler, type StepUpRequest } from '../../services/http';
import { securityApi } from '../../services/securityApi';

/**
 * Sensitive security changes need a recent re-authentication (server: STEP_UP_REQUIRED, 5 minutes). `run` performs the action;
 * when the server asks for it, the user re-enters the password or an authenticator code, then the action is retried once.
 */
export function useStepUp(canUseCode: boolean) {
  const [open, setOpen] = useState(false);
  const pending = useRef<{ fn: () => Promise<unknown>; resolve: (v: unknown) => void; reject: (e: unknown) => void } | null>(null);

  const run = useCallback(<T,>(fn: () => Promise<T>): Promise<T> => fn().catch(e => {
    if (!(e instanceof HttpError) || e.error.code !== 'STEP_UP_REQUIRED') throw e;
    return new Promise<T>((resolve, reject) => {
      pending.current = { fn, resolve: v => resolve(v as T), reject };
      setOpen(true);
    });
  }), []);

  const close = () => {
    setOpen(false);
    pending.current?.reject(new HttpError(403, { code: 'STEP_UP_CANCELLED', message: 'Đã hủy xác nhận.' }));
    pending.current = null;
  };

  const confirmed = async () => {
    const p = pending.current; pending.current = null; setOpen(false);
    if (!p) return;
    try { p.resolve(await p.fn()); } catch (e) { p.reject(e); }
  };

  const dialog = <StepUpDialog open={open} canUseCode={canUseCode} onClose={close} onConfirmed={confirmed} />;
  return { run, dialog };
}

/**
 * App-wide step-up prompt used by `withStepUp` (exports guarded by the tenant policy). Mounted once inside the signed-in layout.
 */
export function GlobalStepUp() {
  const [open, setOpen] = useState(false);
  const [req, setReq] = useState<StepUpRequest>({});
  const pending = useRef<((ok: boolean) => void) | null>(null);
  useEffect(() => {
    setStepUpHandler(r => new Promise<boolean>(resolve => {
      pending.current?.(false);
      pending.current = resolve;
      setReq(r ?? {});
      setOpen(true);
    }));
    return () => { setStepUpHandler(null); pending.current?.(false); pending.current = null; };
  }, []);
  const finish = (ok: boolean) => { setOpen(false); const r = pending.current; pending.current = null; r?.(ok); };
  // the export policy needs a second factor: only the authenticator code counts (a password step-up is refused again by the server)
  return <StepUpDialog key={req.secondFactor ? 'mfa' : 'pwd'} open={open} canUseCode secondFactor={req.secondFactor} reason={req.reason}
    onClose={() => finish(false)} onConfirmed={() => finish(true)} />;
}

function StepUpDialog({ open, canUseCode, secondFactor, reason, onClose, onConfirmed }: {
  open: boolean; canUseCode: boolean; secondFactor?: boolean; reason?: string; onClose: () => void; onConfirmed: () => void;
}) {
  const [mode, setMode] = useState<'password' | 'code'>(secondFactor ? 'code' : 'password');
  const [value, setValue] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const reset = () => { setValue(''); setErr(undefined); setBusy(false); };
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    e.stopPropagation(); // the dialog is portalled, but React still bubbles submit to an enclosing form of the caller
    if (!value.trim()) { setErr(mode === 'password' ? 'Nhập mật khẩu.' : 'Nhập mã xác thực.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await securityApi.stepUp(mode === 'password' ? { password: value } : { code: value.trim() });
      reset(); onConfirmed();
    } catch (x) { setErr(x instanceof HttpError ? (Object.values(x.fieldErrors)[0] ?? x.message) : 'Không xác nhận được.'); setBusy(false); }
  };
  return (
    <Modal open={open} onClose={() => { reset(); onClose(); }} size="sm" title={secondFactor ? 'Xác thực hai lớp trước khi xuất' : 'Xác nhận lại danh tính'}
      description={secondFactor ? 'Chính sách xuất tài liệu yêu cầu mã từ ứng dụng xác thực trong vòng 5 phút gần nhất.' : 'Thao tác nhạy cảm cần xác nhận trong vòng 5 phút gần nhất.'}>
      <form onSubmit={submit} noValidate className="space-y-4">
        {secondFactor && reason && !err && <Alert tone="info">{reason}</Alert>}
        {err && <Alert tone="danger">{err}</Alert>}
        {mode === 'password'
          ? <Field label="Mật khẩu hiện tại" required><Input type="password" autoComplete="current-password" value={value} onChange={e => setValue(e.target.value)} autoFocus /></Field>
          : <Field label="Mã từ ứng dụng xác thực" required><Input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={value} onChange={e => setValue(e.target.value.replace(/\D/g, ''))} autoFocus /></Field>}
        <div className="flex flex-wrap items-center justify-between gap-2">
          {canUseCode && !secondFactor
            ? <button type="button" className="text-sm font-medium text-primary hover:underline" onClick={() => { setMode(m => (m === 'password' ? 'code' : 'password')); setValue(''); setErr(undefined); }}>
                {mode === 'password' ? 'Dùng mã ứng dụng xác thực' : 'Dùng mật khẩu'}
              </button>
            : <span />}
          <Button type="submit" loading={busy} icon={<ShieldCheck className="h-4 w-4" />}>Xác nhận</Button>
        </div>
      </form>
    </Modal>
  );
}
