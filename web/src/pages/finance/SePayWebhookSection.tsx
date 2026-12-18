import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy, KeyRound, RefreshCw, ShieldOff } from 'lucide-react';
import { Alert, Badge, Button, toast } from '../../design-system';
import { webhookUrl } from '../../modules/finance/bankStatements';
import { bankConnectionApi } from '../../services/financeApi';
import type { BankConnectionDto, BankWebhookEventDto, WebhookAuth, WebhookKeyIssued } from '../../types/finance';
import { fmtDateTime, fmtMoney } from '../../utils/format';

const eventStatus: Record<BankWebhookEventDto['status'], { label: string; tone: 'success' | 'neutral' | 'danger' }> = {
  ACCEPTED: { label: 'Đã ghi', tone: 'success' }, DUPLICATE: { label: 'Trùng – bỏ qua', tone: 'neutral' }, REJECTED: { label: 'Từ chối', tone: 'danger' },
};

async function copy(text: string, what: string) {
  try { await navigator.clipboard.writeText(text); toast.success(`Đã sao chép ${what}.`); } catch { toast.error('Trình duyệt không cho phép sao chép – hãy chọn và sao chép thủ công.'); }
}

const authLabel: Record<WebhookAuth, string> = { HMAC: 'HMAC-SHA256 (khuyến nghị)', APIKEY: 'API Key' };

/**
 * SePay webhook of a connection: the authentication (HMAC-SHA256 signature – SePay's recommendation – or API key), the URL and the key / Secret Key
 * to enter in SePay (generated here, shown ONCE; an HMAC connection has its own URL, also shown once), replacing or revoking it, and the latest
 * webhooks received. Generating / revoking needs the configuration rights.
 */
export function SePayWebhookSection({ conn, canConfigure }: { conn: BankConnectionDto; canConfigure: boolean }) {
  const qc = useQueryClient();
  // webhooks arrive at any time: always fresh when shown, refreshed every 30 s while the dialog is open
  const events = useQuery({ queryKey: ['bank-connections', conn.id, 'webhook-events'], queryFn: () => bankConnectionApi.webhookEvents(conn.id),
    staleTime: 0, refetchInterval: 30_000 });
  const [issued, setIssued] = useState<WebhookKeyIssued | null>(null);
  const [confirm, setConfirm] = useState<null | 'replace' | 'revoke'>(null);
  const [busy, setBusy] = useState(false);
  const [auth, setAuth] = useState<WebhookAuth>(conn.webhookAuth ?? 'HMAC');
  const current: WebhookAuth | null = issued?.auth ?? (conn.hasWebhookKey ? conn.webhookAuth ?? 'APIKEY' : null);
  // an HMAC connection's URL carries its own id, known only when generated; the API-key URL is shared
  const urlHidden = current === 'HMAC' && !issued;
  const url = webhookUrl(issued?.path);
  const refresh = () => qc.invalidateQueries({ queryKey: ['bank-connections'] });
  const generate = async () => {
    setBusy(true);
    try { setIssued(await bankConnectionApi.webhookKey(conn.id, auth)); setConfirm(null); await refresh(); } catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  const revoke = async () => {
    setBusy(true);
    try { await bankConnectionApi.revokeWebhookKey(conn.id); setIssued(null); setConfirm(null); await refresh(); toast.success('Đã thu hồi khóa webhook.'); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  return (
    <section aria-labelledby="sepay-h" className="mt-5 rounded-lg border border-line p-3">
      <h3 id="sepay-h" className="mb-1 text-sm font-semibold">Webhook SePay (nhận giao dịch tức thì)</h3>
      <p className="mb-3 text-xs text-ink-muted">
        Trong SePay → Webhooks → Thêm webhook: chọn sự kiện “Cả hai”, tài khoản {conn.accountNo}, dán URL dưới đây; ở bước Bảo mật chọn đúng kiểu xác thực
        đã tạo ở đây (HMAC-SHA256: dán Secret Key; API Key: dán khóa). HMAC-SHA256 được SePay khuyến nghị: Conbase kiểm chữ ký trên nội dung gốc và
        thời điểm ký (lệch tối đa 5 phút). API Token ở trên dùng để lấy bù giao dịch webhook bị lỡ (bấm “Lấy sao kê ngay” hoặc đặt lịch tự động).
      </p>
      <dl className="grid gap-2 text-sm sm:grid-cols-[10rem_1fr]">
        <dt className="text-ink-muted">URL nhận webhook</dt>
        <dd className="flex flex-wrap items-center gap-2">{urlHidden
          ? <span className="text-ink-muted">URL riêng của kết nối – chỉ hiển thị lúc tạo khóa. Nếu không còn, tạo khóa mới và cập nhật cả URL lẫn Secret Key trong SePay.</span>
          : <><code className="break-all rounded bg-surface-muted px-1" data-testid="webhook-url">{url}</code>
            <Button size="sm" variant="ghost" icon={<Copy className="h-4 w-4" />} onClick={() => copy(url, 'URL')} aria-label="Sao chép URL webhook">Sao chép</Button></>}</dd>
        <dt className="text-ink-muted">Xác thực</dt>
        <dd>{current ? authLabel[current] : <span className="text-ink-muted">Chưa chọn</span>}</dd>
        <dt className="text-ink-muted">Khóa webhook</dt>
        <dd>{conn.hasWebhookKey
          ? <>Đã tạo {conn.webhookKeyCreatedAt ? fmtDateTime(conn.webhookKeyCreatedAt) : ''}, kết thúc bằng <code>…{conn.webhookKeyHint}</code></>
          : <span className="text-ink-muted">Chưa có – SePay chưa gửi được webhook vào Conbase.</span>}
          {conn.lastWebhookAt && <span className="block text-xs text-ink-muted">Webhook gần nhất: {fmtDateTime(conn.lastWebhookAt)}</span>}</dd>
      </dl>
      {issued && (
        <Alert tone="warning" className="mt-3">
          <p className="font-medium">{issued.auth === 'HMAC'
            ? 'Secret Key và URL chỉ hiển thị một lần – dán ngay vào SePay (Bảo mật → HMAC-SHA256 → Secret Key, và ô URL). Không gửi khóa qua chat hay email.'
            : 'Khóa chỉ hiển thị một lần – dán ngay vào SePay (ô API Key). Không gửi khóa qua chat hay email.'}</p>
          <p className="mt-1 flex flex-wrap items-center gap-2"><code className="break-all rounded bg-surface px-1" data-testid="webhook-key">{issued.key}</code>
            <Button size="sm" variant="secondary" icon={<Copy className="h-4 w-4" />} onClick={() => copy(issued.key, 'khóa')}>Sao chép khóa</Button></p>
        </Alert>)}
      {canConfigure && (confirm
        ? <Alert tone="warning" className="mt-3">
          <p>{confirm === 'replace' ? 'Tạo khóa mới: khóa (và URL riêng nếu dùng HMAC) cũ ngừng hoạt động ngay, cần cập nhật lại trong SePay.' : 'Thu hồi khóa: Conbase từ chối mọi webhook cho tới khi tạo khóa mới.'}</p>
          <p className="mt-2 flex gap-2">
            <Button size="sm" loading={busy} onClick={confirm === 'replace' ? generate : revoke}>{confirm === 'replace' ? 'Tạo khóa mới' : 'Thu hồi khóa'}</Button>
            <Button size="sm" variant="secondary" disabled={busy} onClick={() => setConfirm(null)}>Hủy</Button></p>
        </Alert>
        : <div className="mt-3 flex flex-wrap items-center gap-2">
          <fieldset className="flex flex-wrap items-center gap-3 text-sm">
            <legend className="sr-only">Kiểu xác thực webhook</legend>
            {(['HMAC', 'APIKEY'] as const).map(a => (
              <label key={a} className="flex items-center gap-1">
                <input type="radio" name={`sepay-auth-${conn.id}`} value={a} checked={auth === a} onChange={() => setAuth(a)} />{authLabel[a]}
              </label>))}
          </fieldset>
          <Button size="sm" variant="secondary" icon={<KeyRound className="h-4 w-4" />} loading={busy}
            onClick={() => conn.hasWebhookKey ? setConfirm('replace') : generate()}>{conn.hasWebhookKey ? 'Tạo khóa mới…' : 'Tạo khóa webhook'}</Button>
          {conn.hasWebhookKey && <Button size="sm" variant="ghost" icon={<ShieldOff className="h-4 w-4" />} onClick={() => setConfirm('revoke')}>Thu hồi khóa…</Button>}
        </div>)}
      <div className="mb-1 mt-4 flex items-center justify-between gap-2">
        <h4 className="text-sm font-semibold">Webhook gần đây</h4>
        <Button size="sm" variant="ghost" icon={<RefreshCw className="h-4 w-4" />} loading={events.isFetching}
          onClick={() => { events.refetch(); refresh(); }}>Tải lại</Button>
      </div>
      {events.isLoading ? <p className="text-sm text-ink-muted">Đang tải…</p> : (events.data ?? []).length === 0 ? <p className="text-sm text-ink-muted">Chưa nhận webhook nào.</p> : (
        <ul className="divide-y divide-line rounded-lg border border-line">{events.data!.slice(0, 10).map(e => (
          <li key={e.id} className="px-3 py-2 text-sm">
            <p className="flex flex-wrap items-center gap-2"><Badge tone={eventStatus[e.status].tone}>{eventStatus[e.status].label}</Badge>{fmtDateTime(e.receivedAt)}
              {e.amount != null && <span className="text-ink-muted">· {e.direction === 'OUT' ? 'Chi' : 'Thu'} {fmtMoney(e.amount)}{e.externalId && ` · SePay #${e.externalId}`}</span>}
              {e.matched && <Badge tone="success">Đã tự ghép</Badge>}</p>
            {e.message && <p className={`text-xs ${e.status === 'REJECTED' ? 'text-danger' : 'text-ink-muted'}`}>{e.message}
              {e.statementId && <> · <Link className="text-primary underline" to={`/bank-statements/${e.statementId}`}>Mở sao kê</Link></>}</p>}
          </li>))}</ul>)}
    </section>
  );
}
