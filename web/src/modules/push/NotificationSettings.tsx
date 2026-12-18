import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { BellRing, Mail, Smartphone, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, toast } from '../../design-system';
import { preferenceApi, pushApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { fmtDateTime } from '../../utils/format';
import { currentSubscription, disablePush, enablePush, pushSupported } from './push';

const NOTIFY_KEY = 'notify.channels';
const message = (x: unknown) => (x instanceof HttpError || x instanceof Error ? x.message : String(x));

/**
 * "Cá nhân → Thông báo" (V095). In-app notifications are always on. E-mail about approvals is an opt-in stored as the user's own
 * preference; Web Push is turned on per browser (the server keeps one subscription per device, at most 10 per user).
 */
export function NotificationSettings() {
  const qc = useQueryClient();
  const pref = useQuery({ queryKey: ['pref', NOTIFY_KEY], queryFn: () => preferenceApi.get(NOTIFY_KEY) });
  const config = useQuery({ queryKey: ['push-config'], queryFn: pushApi.config, staleTime: 5 * 60_000 });
  const [endpoint, setEndpoint] = useState<string | null | undefined>(undefined); // undefined = still checking this browser
  useEffect(() => { void currentSubscription().then(s => setEndpoint(s?.endpoint ?? null), () => setEndpoint(null)); }, []);
  const devices = useQuery({ queryKey: ['push-devices', endpoint], queryFn: () => pushApi.devices(endpoint ?? null), enabled: endpoint !== undefined });
  const [busy, setBusy] = useState<string | null>(null);

  const emailOn = (pref.data?.value as { emailApproval?: boolean } | null)?.emailApproval === true;
  const thisDeviceOn = !!devices.data?.some(d => d.thisDevice);
  const supported = pushSupported();

  const run = async (key: string, fn: () => Promise<void>) => {
    setBusy(key);
    try { await fn(); } catch (x) { toast.error(message(x)); } finally { setBusy(null); }
  };
  const refreshDevices = async () => {
    const s = await currentSubscription().catch(() => null);
    setEndpoint(s?.endpoint ?? null);
    await qc.invalidateQueries({ queryKey: ['push-devices'] });
  };

  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <Card>
        <CardHeader title="Email" subtitle="Thông báo trong ứng dụng luôn được bật. Có thể nhận thêm email." />
        <CardBody className="space-y-3">
          {pref.error && <Alert tone="danger">{message(pref.error)}</Alert>}
          <div className="flex items-start gap-3">
            <Mail className="mt-0.5 h-5 w-5 text-ink-muted" aria-hidden />
            <div className="space-y-1">
              <Checkbox label="Gửi email khi có chứng từ chờ tôi duyệt và khi yêu cầu tôi trình được xử lý" checked={emailOn} disabled={pref.isLoading || busy === 'email'}
                onChange={v => run('email', async () => {
                  await preferenceApi.save(NOTIFY_KEY, { emailApproval: v });
                  await qc.invalidateQueries({ queryKey: ['pref', NOTIFY_KEY] });
                  toast.success(v ? 'Đã bật nhận email về phê duyệt.' : 'Đã tắt nhận email về phê duyệt.');
                })} />
              <p className="text-xs text-ink-muted">Email gửi tới địa chỉ trong hồ sơ của bạn, chỉ có tiêu đề và tóm tắt, không kèm đường dẫn đăng nhập. Bước "Gửi thông báo" trong quy trình có thể gửi email theo thiết lập của quản trị.</p>
            </div>
          </div>
        </CardBody>
      </Card>

      <Card>
        <CardHeader title="Thông báo đẩy trên thiết bị này" subtitle="Hiện thông báo của hệ điều hành cả khi không mở ConBase." />
        <CardBody className="space-y-3">
          {config.error && <Alert tone="danger">{message(config.error)}</Alert>}
          {config.data && !config.data.enabled && <Alert tone="info">Máy chủ chưa bật thông báo đẩy. Liên hệ quản trị hệ thống.</Alert>}
          {!supported && <Alert tone="warning">Trình duyệt này không hỗ trợ thông báo đẩy, hoặc trang không chạy qua HTTPS. Trên iPhone/iPad cần thêm ConBase vào Màn hình chính trước.</Alert>}
          {supported && config.data?.enabled && typeof Notification !== 'undefined' && Notification.permission === 'denied' &&
            <Alert tone="warning">Trình duyệt đang chặn thông báo của trang này. Hãy cho phép trong cài đặt trang web rồi thử lại.</Alert>}
          <div className="flex flex-wrap items-center gap-3">
            <BellRing className="h-5 w-5 text-ink-muted" aria-hidden />
            <span className="text-sm">Trạng thái: {endpoint === undefined || devices.isLoading ? 'đang kiểm tra…' : thisDeviceOn ? <Badge tone="success">Đang bật</Badge> : <Badge>Đang tắt</Badge>}</span>
            {thisDeviceOn
              ? <Button size="sm" variant="secondary" loading={busy === 'push'} onClick={() => run('push', async () => { await disablePush(); await refreshDevices(); toast.success('Đã tắt thông báo đẩy trên thiết bị này.'); })}>Tắt trên thiết bị này</Button>
              : <Button size="sm" loading={busy === 'push'} disabled={!supported || !config.data?.enabled || !config.data.publicKey}
                  onClick={() => run('push', async () => { await enablePush(config.data!.publicKey!); await refreshDevices(); toast.success('Đã bật thông báo đẩy trên thiết bị này.'); })}>Bật trên thiết bị này</Button>}
          </div>
        </CardBody>
      </Card>

      <Card className="lg:col-span-2">
        <CardHeader title="Thiết bị nhận thông báo đẩy" subtitle="Gỡ thiết bị bạn không còn dùng. Tối đa 10 thiết bị." />
        <CardBody>
          {devices.error && <Alert tone="danger">{message(devices.error)}</Alert>}
          {devices.data && devices.data.length === 0 && <p className="text-sm text-ink-muted">Chưa có thiết bị nào bật thông báo đẩy.</p>}
          <ul className="divide-y divide-line">
            {devices.data?.map(d => (
              <li key={d.id} className="flex flex-wrap items-center justify-between gap-3 py-2 text-sm">
                <span className="flex min-w-0 items-center gap-2">
                  <Smartphone className="h-4 w-4 shrink-0 text-ink-muted" aria-hidden />
                  <span className="min-w-0">
                    <span className="block truncate" title={d.userAgent ?? undefined}>{d.userAgent ?? 'Thiết bị không rõ'}{d.thisDevice && <Badge tone="primary" className="ml-2">Thiết bị này</Badge>}</span>
                    <span className="block text-xs text-ink-muted">Dịch vụ {d.host} · bật {fmtDateTime(d.createdAt)}{d.lastSuccessAt ? ` · gửi được lần cuối ${fmtDateTime(d.lastSuccessAt)}` : ''}</span>
                  </span>
                </span>
                <Button size="sm" variant="ghost" className="text-danger" icon={<Trash2 className="h-4 w-4" />} loading={busy === `rm${d.id}`} aria-label={`Gỡ thiết bị ${d.userAgent ?? d.host}`}
                  onClick={() => run(`rm${d.id}`, async () => {
                    if (d.thisDevice) await disablePush(); else await pushApi.revoke(d.id);
                    await refreshDevices();
                    toast.success('Đã gỡ thiết bị.');
                  })}>Gỡ</Button>
              </li>
            ))}
          </ul>
        </CardBody>
      </Card>
    </div>
  );
}
