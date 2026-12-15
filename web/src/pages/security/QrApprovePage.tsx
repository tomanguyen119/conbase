import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { CheckCircle2, MonitorSmartphone, ScanLine, ShieldX, XCircle } from 'lucide-react';
import { Alert, Button, Card, CardBody, PageLoader } from '../../design-system';
import { HttpError } from '../../services/http';
import { securityApi } from '../../services/securityApi';
import { fmtDateTime } from '../../utils/format';
import type { QrScanResponse } from '../../types/security';
import { codeFromHash } from './qrLink';

/** Reads the one-time code from the URL fragment (never sent to a server or kept in referrers) and removes it from the address bar. */
function takeCode(): string | null {
  const code = codeFromHash(window.location.hash);
  if (window.location.hash) window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
  return code;
}

/**
 * Phone side of QR sign-in: the signed-in user sees where the request comes from and must pick the number shown on the
 * computer (defeats a QR code relayed by an attacker). Nothing is approved without that explicit choice.
 */
export default function QrApprovePage() {
  const seen = useRef<string | null>(null);
  const [code, setCode] = useState<string | null>(null);
  const [info, setInfo] = useState<QrScanResponse | null>(null);
  const [state, setState] = useState<'loading' | 'ask' | 'approved' | 'rejected' | 'error'>('loading');
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const load = () => {
      const c = takeCode();
      if (!c) { if (!seen.current) { setState('error'); setError('Liên kết đăng nhập QR không hợp lệ. Hãy quét lại mã trên máy tính.'); } return; }
      if (c === seen.current) return; // StrictMode runs effects twice; the scan binds the request to this account only once
      seen.current = c;
      setCode(c); setInfo(null); setError(undefined); setState('loading');
      securityApi.qrScan(c).then(r => { setInfo(r); setState('ask'); })
        .catch(e => { setState('error'); setError(e instanceof HttpError ? e.message : 'Không kiểm tra được yêu cầu đăng nhập.'); });
    };
    load();
    // a second code opened in the same tab only changes the fragment
    window.addEventListener('hashchange', load);
    return () => window.removeEventListener('hashchange', load);
  }, []);

  const approve = async (n: number) => {
    if (!code) return;
    setBusy(true);
    try { await securityApi.qrApprove(code, n); setState('approved'); }
    catch (e) { setState('error'); setError(e instanceof HttpError ? e.message : 'Không phê duyệt được.'); } finally { setBusy(false); }
  };
  const reject = async () => {
    if (!code) return;
    setBusy(true);
    try { await securityApi.qrReject(code); setState('rejected'); }
    catch (e) { setState('error'); setError(e instanceof HttpError ? e.message : 'Không từ chối được.'); } finally { setBusy(false); }
  };

  return (
    <main className="flex min-h-screen items-start justify-center bg-canvas px-4 py-10">
      <Card className="w-full max-w-md">
        <CardBody className="space-y-4">
          <h1 className="flex items-center gap-2 text-xl font-semibold"><MonitorSmartphone className="h-6 w-6 text-primary" aria-hidden />Đăng nhập bằng mã QR</h1>
          {state === 'loading' && <PageLoader label="Đang kiểm tra yêu cầu…" />}
          {state === 'error' && <Alert tone="danger">{error}</Alert>}
          {state === 'approved' && (
            <Alert tone="success"><span className="flex items-center gap-2"><CheckCircle2 className="h-4 w-4" aria-hidden />Đã xác nhận. Máy tính sẽ đăng nhập trong giây lát.</span></Alert>
          )}
          {state === 'rejected' && (
            <Alert tone="info"><span className="flex items-center gap-2"><XCircle className="h-4 w-4" aria-hidden />Đã từ chối yêu cầu đăng nhập.</span></Alert>
          )}
          {state === 'ask' && info && (
            <>
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 rounded-md bg-slate-50 p-3 text-sm">
                <dt className="text-ink-muted">Thiết bị</dt><dd>{info.device ?? 'Không xác định'}</dd>
                <dt className="text-ink-muted">Địa chỉ IP</dt><dd className="font-mono text-xs">{info.requestIp ?? '—'}</dd>
                <dt className="text-ink-muted">Yêu cầu lúc</dt><dd>{fmtDateTime(info.requestedAt)}</dd>
                <dt className="text-ink-muted">Hết hạn</dt><dd>{fmtDateTime(info.expiresAt)}</dd>
              </dl>
              <Alert tone="warning">Chỉ xác nhận nếu chính bạn đang đăng nhập trên máy tính này. Không xác nhận yêu cầu do người khác gửi cho bạn.</Alert>
              <fieldset>
                <legend className="mb-2 text-sm font-medium">Chọn số đang hiển thị trên màn hình máy tính</legend>
                <div className="grid grid-cols-3 gap-3">
                  {info.numberChoices.map(n => (
                    <Button key={n} size="lg" variant="secondary" disabled={busy} onClick={() => approve(n)} className="text-2xl font-semibold tabular-nums" aria-label={`Số ${n}`}>{n}</Button>
                  ))}
                </div>
              </fieldset>
              <Button block variant="ghost" className="text-danger" disabled={busy} icon={<ShieldX className="h-4 w-4" />} onClick={reject}>Không phải tôi – từ chối</Button>
            </>
          )}
          <p className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
            <Link to="/qr/scan" className="inline-flex items-center gap-1.5 font-medium text-primary hover:underline"><ScanLine className="h-4 w-4" aria-hidden />Quét mã khác</Link>
            <Link to="/" className="font-medium text-primary hover:underline">Về trang chủ</Link>
          </p>
        </CardBody>
      </Card>
    </main>
  );
}
