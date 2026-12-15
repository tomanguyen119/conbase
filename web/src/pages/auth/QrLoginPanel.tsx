import { useCallback, useEffect, useRef, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { Alert, Button, Spinner } from '../../design-system';
import { QrCode } from '../../components/QrCode';
import { HttpError } from '../../services/http';
import { signInApi } from '../../services/securityApi';
import type { LoginResponse, QrStartResponse, QrStatus } from '../../types/security';
import { qrLoginLink } from '../security/qrLink';

const POLL_MS = 2000;
const END: Partial<Record<QrStatus, string>> = {
  REJECTED: 'Yêu cầu đã bị từ chối trên điện thoại.',
  EXPIRED: 'Mã QR đã hết hạn.',
  CANCELLED: 'Đã hủy mã QR.',
  CONSUMED: 'Mã QR đã được sử dụng.',
};

/**
 * Desktop side of QR sign-in. The QR holds only a one-time code (no token); this browser alone holds the poll secret that
 * collects the session after the signed-in phone approves with the matching number.
 */
export function QrLoginPanel({ tenantCode, onDone, onError }: { tenantCode?: string; onDone: (r: LoginResponse) => Promise<void>; onError: (m: string | undefined) => void }) {
  const [qr, setQr] = useState<QrStartResponse | null>(null);
  const [status, setStatus] = useState<QrStatus | 'STARTING'>('STARTING');
  const [left, setLeft] = useState(0);
  const live = useRef<string | null>(null); // poll secret of the code on screen
  const finish = useRef(onDone);
  finish.current = onDone;
  const active = status === 'PENDING' || status === 'SCANNED';

  /** A code that arrives after its panel was torn down (React StrictMode re-mount, tenant changed mid-request) is cancelled, never shown. */
  const start = useCallback(async (disposed?: () => boolean) => {
    onError(undefined); setStatus('STARTING'); setQr(null);
    try {
      const r = await signInApi.qrStart(tenantCode);
      if (disposed?.()) { void signInApi.qrCancel(r.pollSecret).catch(() => undefined); return; }
      live.current = r.pollSecret; setQr(r); setStatus('PENDING'); setLeft(r.expiresInSeconds);
    } catch (e) { onError(e instanceof HttpError ? e.message : 'Không tạo được mã QR.'); setStatus('EXPIRED'); }
  }, [tenantCode, onError]);

  useEffect(() => {
    let disposed = false;
    void start(() => disposed);
    return () => { disposed = true; const s = live.current; live.current = null; if (s) void signInApi.qrCancel(s).catch(() => undefined); };
  }, [start]);

  useEffect(() => {
    if (!qr || !active) return;
    const deadline = Date.now() + qr.expiresInSeconds * 1000;
    const tick = setInterval(() => setLeft(Math.max(0, Math.round((deadline - Date.now()) / 1000))), 1000);
    let stop = false;
    const poll = async () => {
      if (stop || live.current !== qr.pollSecret) return;
      try {
        const r = await signInApi.qrPoll(qr.pollSecret);
        if (stop) return;
        if (r.login) { live.current = null; stop = true; await finish.current(r.login); return; } // the poll that collects the session consumes the request (CONSUMED)
        setStatus(r.status);
        if (END[r.status]) { live.current = null; return; }
      } catch (e) {
        if (e instanceof HttpError && e.status === 401) { live.current = null; setStatus('EXPIRED'); return; }
      }
      if (!stop) timer = setTimeout(poll, POLL_MS);
    };
    let timer = setTimeout(poll, POLL_MS);
    return () => { stop = true; clearTimeout(timer); clearInterval(tick); };
  }, [qr, active]);

  const link = qr ? qrLoginLink(window.location.origin, qr.code) : '';
  const ended = END[status as QrStatus];
  return (
    <div className="mt-6 space-y-4">
      <ol className="list-decimal space-y-1 pl-5 text-sm text-ink-muted">
        <li>Trên điện thoại đã đăng nhập CONBASE, mở <strong>Menu → Quét QR đăng nhập máy tính</strong> (hoặc dùng camera của điện thoại) và quét mã.</li>
        <li>Kiểm tra thông tin và chọn đúng số hiển thị bên dưới.</li>
      </ol>
      <div className="flex flex-col items-center gap-3">
        {status === 'STARTING' ? <div className="flex h-52 w-52 items-center justify-center"><Spinner /></div>
          : ended || !qr ? (
            <>
              <Alert tone="info" className="w-full">{ended ?? 'Không tạo được mã QR.'}</Alert>
              <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} onClick={() => void start()}>Tạo mã mới</Button>
            </>
          ) : (
            <>
              <div className={status === 'SCANNED' ? 'opacity-40' : undefined}><QrCode value={link} label="Mã QR đăng nhập – quét bằng điện thoại đã đăng nhập CONBASE" /></div>
              <p className="text-center text-sm">
                Số xác nhận: <span className="ml-1 rounded-md bg-navy px-3 py-1 text-2xl font-bold tabular-nums text-white" aria-label={`Số xác nhận ${qr.matchNumber}`}>{qr.matchNumber}</span>
              </p>
              <p className="text-sm text-ink-muted" role="status" aria-live="polite">
                {status === 'SCANNED' ? 'Đã quét – hãy chọn số trên điện thoại.' : `Hết hạn sau ${left} giây.`}
              </p>
            </>
          )}
      </div>
    </div>
  );
}
