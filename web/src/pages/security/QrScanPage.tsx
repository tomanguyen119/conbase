import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Camera, ImageUp, MonitorSmartphone, RefreshCw } from 'lucide-react';
import { Alert, Button, Card, CardBody } from '../../design-system';
import { parseQrLoginLink } from './qrLink';

/** Minimal typing for the browser's own QR reader (Chrome/Edge on Android); jsQR is used where it is missing (Safari, Firefox). */
interface Detector { detect(src: CanvasImageSource): Promise<{ rawValue: string }[]> }
type DetectorCtor = { new (o: { formats: string[] }): Detector; getSupportedFormats?: () => Promise<string[]> };

const SCAN_EVERY_MS = 200;
const MAX_SIDE = 720; // frames are scaled down before decoding: plenty for a QR on a monitor, cheap on older phones

async function makeDecoder(): Promise<(src: HTMLVideoElement | HTMLImageElement | ImageBitmap, w: number, h: number) => Promise<string | null>> {
  const Native = (window as unknown as { BarcodeDetector?: DetectorCtor }).BarcodeDetector;
  if (Native) {
    try {
      const formats = (await Native.getSupportedFormats?.()) ?? ['qr_code'];
      if (formats.includes('qr_code')) {
        const d = new Native({ formats: ['qr_code'] });
        return async src => (await d.detect(src))[0]?.rawValue ?? null;
      }
    } catch { /* fall through to jsQR */ }
  }
  const { default: jsQR } = await import('jsqr');
  const canvas = document.createElement('canvas');
  const ctx = canvas.getContext('2d', { willReadFrequently: true });
  return async (src, w, h) => {
    if (!ctx || !w || !h) return null;
    const k = Math.min(1, MAX_SIDE / Math.max(w, h));
    canvas.width = Math.round(w * k); canvas.height = Math.round(h * k);
    ctx.drawImage(src, 0, 0, canvas.width, canvas.height);
    const img = ctx.getImageData(0, 0, canvas.width, canvas.height);
    return jsQR(img.data, img.width, img.height, { inversionAttempts: 'attemptBoth' })?.data ?? null;
  };
}

function cameraError(e: unknown): string {
  const name = (e as { name?: string })?.name;
  if (!window.isSecureContext) return 'Trình duyệt chỉ cho dùng camera trên kết nối bảo mật (https). Hãy mở CONBASE bằng địa chỉ https.';
  if (name === 'NotAllowedError' || name === 'SecurityError') return 'Bạn chưa cho phép dùng camera. Hãy cấp quyền camera cho trang này trong cài đặt trình duyệt, hoặc chọn ảnh chụp mã QR bên dưới.';
  if (name === 'NotFoundError' || name === 'OverconstrainedError') return 'Không tìm thấy camera trên thiết bị này. Hãy chọn ảnh chụp mã QR bên dưới.';
  if (name === 'NotReadableError') return 'Camera đang được ứng dụng khác sử dụng. Hãy đóng ứng dụng đó rồi thử lại.';
  return 'Không mở được camera. Hãy chọn ảnh chụp mã QR bên dưới.';
}

/**
 * Phone side, step 1: scan the QR shown on the computer's sign-in screen. The scanned link is checked to belong to this site and
 * then opened in the existing confirmation screen (/qr), where the user must pick the number shown on the computer. Nothing is
 * approved here, and the code is not stored or logged.
 */
export default function QrScanPage() {
  const nav = useNavigate();
  const video = useRef<HTMLVideoElement>(null);
  const stream = useRef<MediaStream | null>(null);
  const file = useRef<HTMLInputElement>(null);
  const [state, setState] = useState<'starting' | 'scanning' | 'stopped'>('starting');
  const [error, setError] = useState<string>();
  const [hint, setHint] = useState<string>();
  const [attempt, setAttempt] = useState(0);

  const stop = useCallback(() => { stream.current?.getTracks().forEach(t => t.stop()); stream.current = null; }, []);

  /** true when the text was a sign-in link of this site and we moved on. */
  const handle = useCallback((text: string) => {
    const r = parseQrLoginLink(text, window.location.origin);
    if ('code' in r) { stop(); nav({ pathname: '/qr', hash: `c=${r.code}` }, { replace: true }); return true; }
    setHint(r.error);
    return false;
  }, [nav, stop]);

  useEffect(() => {
    let alive = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    setError(undefined); setHint(undefined); setState('starting');
    (async () => {
      if (!navigator.mediaDevices?.getUserMedia) { setError(cameraError(new Error())); setState('stopped'); return; }
      try {
        const s = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } }, audio: false });
        if (!alive) { s.getTracks().forEach(t => t.stop()); return; }
        stream.current = s;
        const v = video.current!;
        v.srcObject = s;
        await v.play().catch(() => undefined);
        const decode = await makeDecoder();
        if (!alive) return;
        setState('scanning');
        let last = '';
        const tick = async () => {
          if (!alive) return;
          if (v.readyState >= 2) {
            const text = await decode(v, v.videoWidth, v.videoHeight).catch(() => null);
            if (!alive) return;
            if (text && text !== last) { last = text; if (handle(text)) return; }
          }
          timer = setTimeout(tick, SCAN_EVERY_MS);
        };
        void tick();
      } catch (e) {
        if (alive) { setError(cameraError(e)); setState('stopped'); }
      }
    })();
    // leaving the page (or retrying) always releases the camera
    return () => { alive = false; clearTimeout(timer); stop(); };
  }, [attempt, handle, stop]);

  // camera off while the page is in the background; back on when it returns
  useEffect(() => {
    const vis = () => { if (document.hidden) { stop(); setState('stopped'); } else if (!stream.current) setAttempt(a => a + 1); };
    document.addEventListener('visibilitychange', vis);
    return () => document.removeEventListener('visibilitychange', vis);
  }, [stop]);

  const fromPhoto = async (f: File | undefined) => {
    if (!f) return;
    setHint(undefined);
    try {
      const bmp = await createImageBitmap(f);
      const decode = await makeDecoder();
      const text = await decode(bmp, bmp.width, bmp.height);
      bmp.close();
      if (!text) setHint('Không đọc được mã QR trong ảnh. Hãy chụp gần hơn, đủ sáng và thấy trọn mã.');
      else handle(text);
    } catch { setHint('Không mở được ảnh này. Hãy chọn ảnh khác.'); }
    finally { if (file.current) file.current.value = ''; }
  };

  return (
    <main className="flex min-h-screen items-start justify-center bg-canvas px-4 py-6 sm:py-10">
      <Card className="w-full max-w-md">
        <CardBody className="space-y-4">
          <h1 className="flex items-center gap-2 text-xl font-semibold"><MonitorSmartphone className="h-6 w-6 text-primary" aria-hidden />Quét QR đăng nhập máy tính</h1>
          <ol className="list-decimal space-y-1 pl-5 text-sm text-ink-muted">
            <li>Trên máy tính, mở trang đăng nhập CONBASE và chọn <strong>Mã QR</strong>.</li>
            <li>Hướng camera điện thoại vào mã QR trên màn hình.</li>
            <li>Kiểm tra thông tin và chọn đúng số hiển thị trên máy tính.</li>
          </ol>

          <div className={`relative w-full overflow-hidden rounded-lg bg-slate-900 ${state === 'stopped' ? 'h-32' : 'aspect-square'}`}>
            <video ref={video} muted playsInline aria-label="Hình ảnh từ camera" className="h-full w-full object-cover" />
            {state === 'scanning' && (
              <div className="pointer-events-none absolute inset-[12%] rounded-xl border-4 border-white/90 shadow-[0_0_0_9999px_rgba(15,23,42,.45)]" aria-hidden>
                <div className="absolute inset-x-3 top-1/2 h-0.5 animate-pulse bg-primary" />
              </div>
            )}
            {state !== 'scanning' && (
              <div className="absolute inset-0 flex items-center justify-center p-6 text-center text-sm text-slate-200">
                {state === 'starting' ? 'Đang mở camera…' : <Camera className="h-10 w-10 opacity-60" aria-hidden />}
              </div>
            )}
          </div>
          <p className="sr-only" role="status" aria-live="polite">{state === 'scanning' ? 'Camera đang quét mã QR.' : state === 'starting' ? 'Đang mở camera.' : 'Camera đã tắt.'}</p>

          {error && <Alert tone="warning">{error}</Alert>}
          {hint && <Alert tone="danger">{hint}</Alert>}

          <div className="grid gap-2 sm:grid-cols-2">
            <Button variant="secondary" icon={<ImageUp className="h-4 w-4" />} onClick={() => file.current?.click()}>Chọn ảnh mã QR</Button>
            <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} disabled={state === 'starting'} onClick={() => setAttempt(a => a + 1)}>Mở lại camera</Button>
          </div>
          <input ref={file} type="file" accept="image/*" className="sr-only" tabIndex={-1} aria-label="Ảnh chụp mã QR" onChange={e => fromPhoto(e.target.files?.[0])} />

          <Alert tone="info">Chỉ quét mã trên máy tính mà chính bạn đang đăng nhập. Không quét mã QR do người khác gửi qua tin nhắn hoặc email.</Alert>
          <p className="text-sm"><Link to="/" className="font-medium text-primary hover:underline">Về trang chủ</Link></p>
        </CardBody>
      </Card>
    </main>
  );
}
