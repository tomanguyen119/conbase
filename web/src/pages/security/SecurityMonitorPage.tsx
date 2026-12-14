import { useMemo, useState, type FormEvent, type ReactNode } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { Activity, AlertTriangle, Ban, Download, FileWarning, Plus, ShieldAlert, Siren } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, Select, Skeleton, Tabs, Textarea, toast,
  type Tone,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { DataTable, type Column } from '../../components/DataTable';
import { HttpError, withStepUp } from '../../services/http';
import { securityAdminApi, securityMonitorApi } from '../../services/securityApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtNumber } from '../../utils/format';
import { SERIES } from '../../modules/analytics/spec';
import type { IncidentDetail, IncidentRow, IncidentStatus, Severity, TenantAlert, TenantEvent } from '../../types/security';

// ---------------------------------------------------------------- labels

const SEVERITY: Record<Severity, { label: string; tone: Tone }> = {
  LOW: { label: 'Thấp', tone: 'neutral' }, MEDIUM: { label: 'Trung bình', tone: 'warning' },
  HIGH: { label: 'Cao', tone: 'danger' }, CRITICAL: { label: 'Nghiêm trọng', tone: 'danger' },
};
const ALERT_STATUS: Record<string, { label: string; tone: Tone }> = {
  OPEN: { label: 'Mới', tone: 'danger' }, ACKNOWLEDGED: { label: 'Đang xử lý', tone: 'warning' }, RESOLVED: { label: 'Đã đóng', tone: 'success' },
};
const INCIDENT_STATUS: Record<IncidentStatus, { label: string; tone: Tone }> = {
  OPEN: { label: 'Mở', tone: 'danger' }, CONTAINED: { label: 'Đã ngăn chặn', tone: 'warning' },
  RESOLVED: { label: 'Đã xử lý', tone: 'info' }, CLOSED: { label: 'Đã đóng', tone: 'success' },
};
const CATEGORY: Record<string, string> = {
  ACCOUNT_COMPROMISE: 'Tài khoản bị chiếm quyền', BRUTE_FORCE: 'Dò / đoán mật khẩu', DATA_EXFILTRATION: 'Rò rỉ / xuất dữ liệu trái phép',
  PRIVILEGE_MISUSE: 'Lạm dụng quyền', MALWARE: 'Mã độc', PHISHING: 'Lừa đảo (phishing)', MISCONFIGURATION: 'Cấu hình sai',
  LOST_DEVICE: 'Mất thiết bị', OTHER: 'Khác',
};
const ALERT_TYPE: Record<string, string> = {
  PASSWORD_SPRAY: 'Dò mật khẩu hàng loạt', IP_BRUTE_FORCE: 'Đăng nhập sai nhiều từ một IP', SUCCESS_AFTER_FAILURES: 'Đăng nhập được sau nhiều lần sai',
  UNUSUAL_SIGN_IN: 'Đăng nhập bất thường', MASS_EXPORT: 'Xuất dữ liệu bất thường', PRIVILEGE_CHANGE: 'Thay đổi quyền nhạy cảm',
  ACCOUNT_LOCKED: 'Tài khoản tạm khóa', NEW_DEVICE: 'Thiết bị mới', TOKEN_REUSE: 'Dùng lại phiên đã thu hồi', MFA_BRUTE_FORCE: 'Dò mã xác thực',
  PASSKEY_CLONED: 'Nghi sao chép khóa truy cập', QR_MATCH_FAILED: 'Đăng nhập QR sai số khớp', RECOVERY_CODE_USED: 'Dùng mã khôi phục',
  PASSWORD_RESET: 'Đặt lại mật khẩu', ADMIN_MFA_RESET: 'Quản trị đặt lại 2 lớp',
};
const EVENT_TYPE: Record<string, string> = {
  LOGIN_SUCCESS: 'Đăng nhập thành công', LOGIN_FAILED: 'Đăng nhập thất bại', LOGIN_IP_BLOCKED: 'Chặn đăng nhập theo IP', MFA_CHALLENGE: 'Yêu cầu xác thực 2 lớp',
  DATA_EXPORT: 'Xuất dữ liệu', PRIVILEGE_GRANTED: 'Gán vai trò', PRIVILEGE_REVOKED: 'Thu hồi vai trò', ROLE_PERMISSIONS_CHANGED: 'Sửa quyền vai trò',
  ADMIN_ACCOUNT_LOCKED: 'Khóa tài khoản', ADMIN_ACCOUNT_UNLOCKED: 'Mở khóa tài khoản', ADMIN_PASSWORD_RESET: 'Quản trị đặt lại mật khẩu',
  PASSWORD_SPRAY_DETECTED: 'Phát hiện dò mật khẩu', IP_BRUTE_FORCE_DETECTED: 'Phát hiện dò từ một IP', REFRESH_TOKEN_REUSE: 'Dùng lại phiên đã thu hồi',
  SECURITY_POLICY_CHANGED: 'Đổi chính sách bảo mật', STEP_UP: 'Xác nhận lại danh tính', PASSWORD_CHANGED: 'Đổi mật khẩu',
  ADMIN_SESSIONS_REVOKED: 'Quản trị thu hồi phiên', ADMIN_MFA_RESET: 'Quản trị đặt lại 2 lớp', SESSION_REVOKED: 'Thu hồi phiên',
};
const RESULT: Record<string, { label: string; tone: Tone }> = {
  SUCCESS: { label: 'Thành công', tone: 'success' }, FAILURE: { label: 'Thất bại', tone: 'warning' }, BLOCKED: { label: 'Bị chặn', tone: 'danger' },
};
const ACTION: Record<string, string> = {
  CREATED: 'Mở sự cố', STATUS: 'Đổi trạng thái', NOTE: 'Ghi chú', LINK_ALERT: 'Gắn cảnh báo', UPDATED: 'Cập nhật',
  CONTAIN_REVOKE_SESSIONS: 'Ngăn chặn: thu hồi phiên', CONTAIN_RESET_MFA: 'Ngăn chặn: đặt lại 2 lớp', CONTAIN_LOCK_ACCOUNT: 'Ngăn chặn: khóa tài khoản',
};
const label = (map: Record<string, string>, k: string) => map[k] ?? k;
const Sev = ({ s }: { s: Severity }) => <Badge tone={SEVERITY[s]?.tone ?? 'neutral'} dot>{SEVERITY[s]?.label ?? s}</Badge>;
const errText = (e: unknown) => (e instanceof HttpError ? e.message : 'Không thực hiện được.');
const cancelled = (e: unknown) => e instanceof HttpError && e.error.code === 'STEP_UP_CANCELLED';

// ---------------------------------------------------------------- page

const TABS = ['overview', 'alerts', 'events', 'incidents'] as const;
type TabKey = typeof TABS[number];

/** Quản trị doanh nghiệp → Giám sát bảo mật. Read with sec.monitor.view; handling alerts and incidents needs sec.incident.manage (server-enforced). */
export default function SecurityMonitorPage() {
  const [sp, setSp] = useSearchParams();
  const tab = (TABS as readonly string[]).includes(sp.get('tab') ?? '') ? (sp.get('tab') as TabKey) : 'overview';
  const go = (t: TabKey, extra: Record<string, string> = {}) => setSp({ tab: t, ...extra }, { replace: true });
  const canManage = useCan(P.sec.incidentManage);
  return (
    <>
      <PageHeader title="Giám sát bảo mật" subtitle="Đăng nhập, cảnh báo, sự kiện và sự cố bảo mật của doanh nghiệp. Chỉ hiển thị dữ liệu bảo mật, không có dữ liệu nghiệp vụ." />
      <Tabs idPrefix="secmon" value={tab} onChange={k => go(k as TabKey)} items={[
        { key: 'overview', label: 'Tổng quan' }, { key: 'alerts', label: 'Cảnh báo' }, { key: 'events', label: 'Sự kiện' }, { key: 'incidents', label: 'Sự cố' },
      ]} />
      <div role="tabpanel" id={`secmon-panel-${tab}`} aria-labelledby={`secmon-${tab}`} className="pt-4">
        {tab === 'overview' && <Overview onIp={ip => go('events', { ip })} onAlerts={() => go('alerts')} onIncidents={() => go('incidents')} />}
        {tab === 'alerts' && <Alerts canManage={canManage} />}
        {tab === 'events' && <Events initialIp={sp.get('ip') ?? ''} />}
        {tab === 'incidents' && <Incidents canManage={canManage} />}
      </div>
    </>
  );
}

// ---------------------------------------------------------------- overview

function Overview({ onIp, onAlerts, onIncidents }: { onIp: (ip: string) => void; onAlerts: () => void; onIncidents: () => void }) {
  const [days, setDays] = useState(7);
  const q = useQuery({ queryKey: ['sec-monitor', 'summary', days], queryFn: () => securityMonitorApi.summary(days) });
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const s = q.data;
  const openAlerts = s?.openAlerts.reduce((n, a) => n + a.count, 0) ?? 0;
  const highAlerts = s?.openAlerts.filter(a => a.severity === 'HIGH' || a.severity === 'CRITICAL').reduce((n, a) => n + a.count, 0) ?? 0;
  const mfaPct = s && s.posture.activeUsers > 0 ? Math.round((s.posture.usersWithMfa / s.posture.activeUsers) * 100) : 0;
  const chart = s?.daily.map(d => ({ name: fmtDate(d.day).slice(0, 5), 'Thành công': d.success, 'Thất bại': d.failed })) ?? [];
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <Field label="Khoảng thời gian" className="w-48">
          <Select value={String(days)} onChange={e => setDays(Number(e.target.value))}>
            <option value="1">Hôm nay</option><option value="7">7 ngày</option><option value="30">30 ngày</option><option value="90">90 ngày</option>
          </Select>
        </Field>
        <p className="text-xs text-ink-muted">Ngày tính theo giờ UTC. Số liệu chỉ gồm doanh nghiệp của bạn.</p>
      </div>
      {!s ? <Skeleton className="h-96" /> : (
        <>
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-3 xl:grid-cols-6">
            <button type="button" onClick={onAlerts} className="text-left">
              <StatCard label="Cảnh báo cần xử lý" value={fmtNumber(openAlerts)} hint={highAlerts ? `${highAlerts} mức cao` : 'Không có mức cao'}
                icon={<Siren className="h-5 w-5" />} tone={highAlerts ? 'danger' : openAlerts ? 'warning' : 'success'} />
            </button>
            <button type="button" onClick={onIncidents} className="text-left">
              <StatCard label="Sự cố đang mở" value={fmtNumber(s.openIncidents)} icon={<ShieldAlert className="h-5 w-5" />} tone={s.openIncidents ? 'danger' : 'success'} />
            </button>
            <StatCard label="Đăng nhập thất bại" value={fmtNumber(s.totals.signInFailed)} hint={`${fmtNumber(s.totals.distinctFailingIps)} địa chỉ IP`}
              icon={<AlertTriangle className="h-5 w-5" />} tone="warning" />
            <StatCard label="Đăng nhập thành công" value={fmtNumber(s.totals.signInSuccess)} icon={<Activity className="h-5 w-5" />} tone="info" />
            <StatCard label="Bị chặn / rủi ro cao" value={`${fmtNumber(s.totals.blocked)} / ${fmtNumber(s.totals.highRiskEvents)}`} icon={<Ban className="h-5 w-5" />} tone="danger" />
            <StatCard label="Lượt xuất dữ liệu" value={fmtNumber(s.totals.exports)} icon={<Download className="h-5 w-5" />} tone="primary" />
          </div>

          <div className="grid gap-4 xl:grid-cols-3">
            <Card className="xl:col-span-2">
              <CardHeader title="Đăng nhập theo ngày" subtitle="Thành công và thất bại (gồm cả sai mã xác thực hai lớp)" />
              <CardBody>
                <figure aria-label="Biểu đồ đăng nhập theo ngày">
                  <div className="h-64">
                    <ResponsiveContainer width="100%" height="100%">
                      <BarChart data={chart} margin={{ top: 8, right: 8, left: -16, bottom: 0 }} barGap={2}>
                        <CartesianGrid strokeDasharray="3 3" stroke="#E2E8F0" vertical={false} />
                        <XAxis dataKey="name" tick={{ fontSize: 12, fill: '#475569' }} tickLine={false} axisLine={{ stroke: '#CBD5E1' }} interval="preserveStartEnd" />
                        <YAxis allowDecimals={false} tick={{ fontSize: 12, fill: '#475569' }} tickLine={false} axisLine={false} />
                        <Tooltip cursor={{ fill: '#F1F5F9' }} contentStyle={{ borderRadius: 8, borderColor: '#E2E8F0', fontSize: 13 }} />
                        <Legend wrapperStyle={{ fontSize: 12, color: '#334155' }} iconType="circle" iconSize={8} />
                        <Bar dataKey="Thành công" fill={SERIES[0]} radius={[4, 4, 0, 0]} maxBarSize={28} />
                        <Bar dataKey="Thất bại" fill={SERIES[1]} radius={[4, 4, 0, 0]} maxBarSize={28} />
                      </BarChart>
                    </ResponsiveContainer>
                  </div>
                  <details className="mt-2 text-sm">
                    <summary className="cursor-pointer text-ink-muted">Xem dạng bảng</summary>
                    <table className="mt-2 w-full text-left text-sm">
                      <caption className="sr-only">Số lần đăng nhập theo ngày</caption>
                      <thead><tr className="text-ink-muted"><th scope="col" className="py-1">Ngày</th><th scope="col" className="py-1 text-right">Thành công</th><th scope="col" className="py-1 text-right">Thất bại</th></tr></thead>
                      <tbody>{s.daily.map(d => <tr key={d.day} className="border-t border-line"><td className="py-1">{fmtDate(d.day)}</td><td className="py-1 text-right tabular-nums">{fmtNumber(d.success)}</td><td className="py-1 text-right tabular-nums">{fmtNumber(d.failed)}</td></tr>)}</tbody>
                    </table>
                  </details>
                </figure>
              </CardBody>
            </Card>
            <Card>
              <CardHeader title="Tư thế bảo mật" subtitle="Hiện tại" />
              <CardBody className="space-y-3 text-sm">
                <div>
                  <div className="flex justify-between"><span>Người dùng đã bật xác thực hai lớp</span><span className="font-semibold tabular-nums">{mfaPct}%</span></div>
                  <div className="mt-1 h-2 rounded-full bg-slate-100" role="img" aria-label={`${s.posture.usersWithMfa}/${s.posture.activeUsers} người dùng`}>
                    <div className="h-2 rounded-full bg-primary" style={{ width: `${mfaPct}%` }} />
                  </div>
                  <p className="mt-1 text-xs text-ink-muted">{fmtNumber(s.posture.usersWithMfa)}/{fmtNumber(s.posture.activeUsers)} người dùng nội bộ đang hoạt động</p>
                </div>
                {s.posture.adminsWithoutMfa > 0 && <Alert tone="danger">{s.posture.adminsWithoutMfa} quản trị viên chưa bật xác thực hai lớp.</Alert>}
                <dl className="grid grid-cols-2 gap-2">
                  <Stat k="Phiên đang hoạt động" v={s.posture.activeSessions} />
                  <Stat k="Phiên chỉ dùng mật khẩu" v={s.posture.singleFactorSessions} />
                  <Stat k="Tài khoản đang khóa" v={s.posture.lockedOut} />
                </dl>
              </CardBody>
            </Card>
          </div>

          <div className="grid gap-4 xl:grid-cols-2">
            <Card>
              <CardHeader title="IP đăng nhập sai nhiều nhất" subtitle="Bấm một IP để xem toàn bộ sự kiện" />
              <CardBody>
                {s.topIps.length === 0 ? <p className="text-sm text-ink-muted">Không có đăng nhập thất bại.</p> : (
                  <table className="w-full text-left text-sm">
                    <caption className="sr-only">IP đăng nhập sai nhiều nhất</caption>
                    <thead><tr className="text-xs uppercase text-ink-muted"><th scope="col" className="py-2">IP</th><th scope="col" className="py-2 pl-4 text-right">Sai</th><th scope="col" className="py-2 pl-4 text-right">Tài khoản</th><th scope="col" className="py-2 pl-4 text-right">Thành công</th><th scope="col" className="hidden whitespace-nowrap py-2 pl-6 sm:table-cell">Gần nhất</th></tr></thead>
                    <tbody>{s.topIps.map(i => (
                      <tr key={i.ipAddress} className="border-t border-line">
                        <td className="py-2"><button type="button" className="font-mono text-primary underline-offset-2 hover:underline" onClick={() => onIp(i.ipAddress)}>{i.ipAddress}</button></td>
                        <td className="py-2 pl-4 text-right tabular-nums">{fmtNumber(i.failures)}</td>
                        <td className="py-2 pl-4 text-right tabular-nums">{fmtNumber(i.accounts)}</td>
                        <td className="py-2 pl-4 text-right tabular-nums">{fmtNumber(i.successes)}</td>
                        <td className="hidden whitespace-nowrap py-2 pl-6 sm:table-cell">{fmtDateTime(i.lastAt)}</td>
                      </tr>))}</tbody>
                  </table>)}
              </CardBody>
            </Card>
            <Card>
              <CardHeader title="Tài khoản bị nhắm tới" subtitle="Nhiều lần đăng nhập sai nhất (kể cả tên không tồn tại)" />
              <CardBody>
                {s.topAccounts.length === 0 ? <p className="text-sm text-ink-muted">Không có đăng nhập thất bại.</p> : (
                  <table className="w-full text-left text-sm">
                    <caption className="sr-only">Tài khoản bị đăng nhập sai nhiều nhất</caption>
                    <thead><tr className="text-xs uppercase text-ink-muted"><th scope="col" className="py-2">Tên đăng nhập</th><th scope="col" className="py-2 pl-4 text-right">Sai</th><th scope="col" className="py-2 pl-4 text-right">Số IP</th><th scope="col" className="hidden whitespace-nowrap py-2 pl-6 sm:table-cell">Gần nhất</th></tr></thead>
                    <tbody>{s.topAccounts.map(a => (
                      <tr key={a.userName} className="border-t border-line">
                        <td className="py-2">{a.userName}{a.userId == null && <span className="ml-1 text-xs text-ink-muted">(không tồn tại)</span>}</td>
                        <td className="py-2 pl-4 text-right tabular-nums">{fmtNumber(a.failures)}</td>
                        <td className="py-2 pl-4 text-right tabular-nums">{fmtNumber(a.distinctIps)}</td>
                        <td className="hidden whitespace-nowrap py-2 pl-6 sm:table-cell">{fmtDateTime(a.lastAt)}</td>
                      </tr>))}</tbody>
                  </table>)}
              </CardBody>
            </Card>
          </div>
        </>
      )}
    </div>
  );
}
const Stat = ({ k, v }: { k: string; v: number }) => (
  <div className="rounded-lg bg-slate-50 p-2"><dt className="text-xs text-ink-muted">{k}</dt><dd className="text-lg font-semibold tabular-nums">{fmtNumber(v)}</dd></div>
);

// ---------------------------------------------------------------- alerts

function Alerts({ canManage }: { canManage: boolean }) {
  const [status, setStatus] = useState('ACTIVE');
  const [severity, setSeverity] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState<TenantAlert | null>(null);
  const q = useQuery({
    queryKey: ['sec-monitor', 'alerts', status, severity, search, page],
    queryFn: () => securityMonitorApi.alerts({ status: status || undefined, severity, search, page, pageSize: 20 }),
  });
  const cols: Column<TenantAlert>[] = [
    { key: 'sev', header: 'Mức độ', cell: a => <Sev s={a.severity} /> },
    { key: 'title', header: 'Cảnh báo', cell: a => <div><div className="font-medium">{a.title}</div><div className="text-xs text-ink-muted">{label(ALERT_TYPE, a.alertType)}</div></div> },
    { key: 'user', header: 'Tài khoản', cell: a => a.userName ?? '—', hideBelow: 'xl' },
    { key: 'n', header: 'Số lần', cell: a => fmtNumber(a.occurrences), align: 'right' },
    { key: 'last', header: 'Gần nhất', cell: a => fmtDateTime(a.lastSeenAt ?? a.createdAt), hideBelow: 'xl' },
    { key: 'status', header: 'Trạng thái', cell: a => <Badge tone={ALERT_STATUS[a.status].tone}>{ALERT_STATUS[a.status].label}</Badge> },
    { key: 'inc', header: 'Sự cố', cell: a => a.incidentNo ?? '—', hideBelow: 'xl' },
  ];
  return (
    <div className="space-y-3">
      <div className="grid gap-3 sm:grid-cols-3">
        <Field label="Trạng thái"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
          <option value="ACTIVE">Cần xử lý</option><option value="OPEN">Mới</option><option value="ACKNOWLEDGED">Đang xử lý</option><option value="RESOLVED">Đã đóng</option><option value="">Tất cả</option>
        </Select></Field>
        <Field label="Mức độ"><Select value={severity} onChange={e => { setSeverity(e.target.value); setPage(1); }}>
          <option value="">Tất cả</option>{Object.entries(SEVERITY).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select></Field>
        <Field label="Tìm kiếm"><Input type="search" value={search} placeholder="Tiêu đề, tài khoản…" onChange={e => { setSearch(e.target.value); setPage(1); }} /></Field>
      </div>
      <Card>
        <DataTable caption="Cảnh báo bảo mật" columns={cols} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={a => a.id}
          onRowClick={setOpen} onPage={setPage}
          empty={<EmptyState title="Không có cảnh báo" description="Không có cảnh báo nào khớp bộ lọc." />}
          mobileCard={a => (
            <div className="space-y-1">
              <div className="flex items-center justify-between gap-2"><Sev s={a.severity} /><Badge tone={ALERT_STATUS[a.status].tone}>{ALERT_STATUS[a.status].label}</Badge></div>
              <div className="font-medium">{a.title}</div>
              <div className="text-xs text-ink-muted">{fmtDateTime(a.lastSeenAt ?? a.createdAt)} · {a.occurrences} lần</div>
            </div>)} />
      </Card>
      {open && <AlertDialog alert={open} canManage={canManage} onClose={() => setOpen(null)} />}
    </div>
  );
}

function AlertDialog({ alert, canManage, onClose }: { alert: TenantAlert; canManage: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState<string>();
  const [err, setErr] = useState<string>();
  const [createIncident, setCreateIncident] = useState(false);
  const act = async (what: 'ack' | 'resolve') => {
    if (what === 'resolve' && !note.trim()) { setErr('Nhập kết luận trước khi đóng cảnh báo.'); return; }
    setBusy(what); setErr(undefined);
    try {
      if (what === 'ack') await securityMonitorApi.acknowledge(alert.id, note.trim() || undefined);
      else await securityMonitorApi.resolve(alert.id, note.trim());
      toast.success(what === 'ack' ? 'Đã tiếp nhận cảnh báo.' : 'Đã đóng cảnh báo.');
      await qc.invalidateQueries({ queryKey: ['sec-monitor'] });
      onClose();
    } catch (e) { setErr(errText(e)); } finally { setBusy(undefined); }
  };
  const active = alert.status !== 'RESOLVED';
  return (
    <>
      <Modal open onClose={onClose} title={alert.title} description={label(ALERT_TYPE, alert.alertType)} size="lg"
        footer={canManage && active ? (
          <div className="flex flex-wrap justify-end gap-2">
            {alert.incidentId == null && <Button variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setCreateIncident(true)}>Tạo sự cố</Button>}
            {alert.status === 'OPEN' && <Button variant="secondary" loading={busy === 'ack'} onClick={() => act('ack')}>Tiếp nhận</Button>}
            <Button loading={busy === 'resolve'} onClick={() => act('resolve')}>Đóng cảnh báo</Button>
          </div>) : <Button variant="secondary" onClick={onClose}>Đóng</Button>}>
        <div className="space-y-3 text-sm">
          {err && <Alert tone="danger">{err}</Alert>}
          <div className="flex flex-wrap gap-2"><Sev s={alert.severity} /><Badge tone={ALERT_STATUS[alert.status].tone}>{ALERT_STATUS[alert.status].label}</Badge>
            {alert.incidentNo && <Badge tone="info">Sự cố {alert.incidentNo}</Badge>}</div>
          {alert.detail && <p className="whitespace-pre-line">{alert.detail}</p>}
          <dl className="grid gap-2 sm:grid-cols-2">
            <Info k="Tài khoản liên quan" v={alert.userName ?? 'Toàn doanh nghiệp'} />
            <Info k="Số lần ghi nhận" v={`${alert.occurrences} (lần đầu ${fmtDateTime(alert.createdAt)})`} />
            <Info k="Gần nhất" v={fmtDateTime(alert.lastSeenAt ?? alert.createdAt)} />
            {alert.acknowledgedByName && <Info k="Tiếp nhận" v={`${alert.acknowledgedByName} · ${fmtDateTime(alert.acknowledgedAt)}`} />}
            {alert.handledByName && <Info k="Đóng bởi" v={`${alert.handledByName} · ${fmtDateTime(alert.handledAt)}`} />}
            {alert.note && <Info k="Ghi chú / kết luận" v={alert.note} />}
          </dl>
          {canManage && active && (
            <Field label="Ghi chú / kết luận" hint="Bắt buộc khi đóng cảnh báo. Không ghi mật khẩu, mã OTP hay token.">
              <Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} />
            </Field>)}
          <p className="text-xs text-ink-muted">Hệ thống chỉ cảnh báo, không tự khóa hay thu hồi gì. IP và trình duyệt chỉ là dấu hiệu, cần xác minh với người dùng.</p>
        </div>
      </Modal>
      {createIncident && <IncidentForm alerts={[alert]} onClose={() => setCreateIncident(false)} onCreated={() => { setCreateIncident(false); onClose(); }} />}
    </>
  );
}
const Info = ({ k, v }: { k: string; v: ReactNode }) => (<div><dt className="text-xs text-ink-muted">{k}</dt><dd className="whitespace-pre-line">{v}</dd></div>);

// ---------------------------------------------------------------- events

function Events({ initialIp }: { initialIp: string }) {
  const [f, setF] = useState({ eventType: '', risk: '', result: '', ip: initialIp, search: '' });
  const [page, setPage] = useState(1);
  const types = useQuery({ queryKey: ['sec-monitor', 'summary', 90], queryFn: () => securityMonitorApi.summary(90) });
  const q = useQuery({ queryKey: ['sec-monitor', 'events', f, page], queryFn: () => securityMonitorApi.events({ ...f, page, pageSize: 30 }) });
  const set = (k: keyof typeof f, v: string) => { setF({ ...f, [k]: v }); setPage(1); };
  const cols: Column<TenantEvent>[] = [
    { key: 'at', header: 'Thời điểm', cell: e => fmtDateTime(e.createdAt) },
    { key: 'type', header: 'Sự kiện', cell: e => <div><div className="font-medium">{label(EVENT_TYPE, e.eventType)}</div><div className="font-mono text-xs text-ink-muted">{e.eventType}</div></div> },
    { key: 'result', header: 'Kết quả', cell: e => <Badge tone={RESULT[e.result]?.tone ?? 'neutral'}>{RESULT[e.result]?.label ?? e.result}</Badge> },
    { key: 'risk', header: 'Rủi ro', cell: e => e.riskLevel === 'INFO' ? 'Thông tin' : <Sev s={e.riskLevel as Severity} />, hideBelow: 'md' },
    { key: 'user', header: 'Tài khoản', cell: e => e.userName ?? '—' },
    { key: 'ip', header: 'IP', cell: e => <span className="font-mono">{e.ipAddress ?? '—'}</span>, hideBelow: 'lg' },
    { key: 'detail', header: 'Chi tiết', cell: e => <span className="text-ink-muted">{[e.resource, e.detail].filter(Boolean).join(' · ') || '—'}</span>, hideBelow: 'xl' },
  ];
  return (
    <div className="space-y-3">
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Field label="Loại sự kiện"><Select value={f.eventType} onChange={e => set('eventType', e.target.value)}>
          <option value="">Tất cả</option>
          {(types.data?.eventTypes ?? []).map(t => <option key={t.eventType} value={t.eventType}>{label(EVENT_TYPE, t.eventType)} ({t.count})</option>)}
        </Select></Field>
        <Field label="Kết quả"><Select value={f.result} onChange={e => set('result', e.target.value)}>
          <option value="">Tất cả</option>{Object.entries(RESULT).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select></Field>
        <Field label="Rủi ro"><Select value={f.risk} onChange={e => set('risk', e.target.value)}>
          <option value="">Tất cả</option><option value="INFO">Thông tin</option>{Object.entries(SEVERITY).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select></Field>
        <Field label="Địa chỉ IP"><Input value={f.ip} onChange={e => set('ip', e.target.value.trim())} placeholder="vd. 203.0.113.7" /></Field>
        <Field label="Tìm kiếm"><Input type="search" value={f.search} onChange={e => set('search', e.target.value)} placeholder="Tài khoản, chi tiết…" /></Field>
      </div>
      <Card>
        <DataTable caption="Sự kiện bảo mật" columns={cols} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={e => e.id} onPage={setPage}
          empty={<EmptyState title="Không có sự kiện" description="Không có sự kiện nào khớp bộ lọc." />}
          mobileCard={e => (
            <div className="space-y-1">
              <div className="flex items-center justify-between gap-2"><span className="font-medium">{label(EVENT_TYPE, e.eventType)}</span><Badge tone={RESULT[e.result]?.tone ?? 'neutral'}>{RESULT[e.result]?.label ?? e.result}</Badge></div>
              <div className="text-xs text-ink-muted">{fmtDateTime(e.createdAt)} · {e.userName ?? '—'} · {e.ipAddress ?? '—'}</div>
            </div>)} />
      </Card>
    </div>
  );
}

// ---------------------------------------------------------------- incidents

function Incidents({ canManage }: { canManage: boolean }) {
  const [status, setStatus] = useState('ACTIVE');
  const [page, setPage] = useState(1);
  const [creating, setCreating] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const q = useQuery({ queryKey: ['sec-monitor', 'incidents', status, page], queryFn: () => securityMonitorApi.incidents({ status: status || undefined, page, pageSize: 20 }) });
  const cols: Column<IncidentRow>[] = [
    { key: 'no', header: 'Số', cell: i => <span className="font-mono">{i.incidentNo}</span> },
    { key: 'title', header: 'Sự cố', cell: i => <div><div className="font-medium">{i.title}</div><div className="text-xs text-ink-muted">{label(CATEGORY, i.category)}</div></div> },
    { key: 'sev', header: 'Mức độ', cell: i => <Sev s={i.severity} /> },
    { key: 'status', header: 'Trạng thái', cell: i => <Badge tone={INCIDENT_STATUS[i.status].tone}>{INCIDENT_STATUS[i.status].label}</Badge> },
    { key: 'owner', header: 'Phụ trách', cell: i => i.ownerName ?? '—', hideBelow: 'xl' },
    { key: 'detected', header: 'Phát hiện', cell: i => fmtDateTime(i.detectedAt), hideBelow: 'lg' },
    { key: 'alerts', header: 'Cảnh báo', cell: i => fmtNumber(i.alertCount), align: 'right', hideBelow: 'xl' },
  ];
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <Field label="Trạng thái" className="w-56"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
          <option value="ACTIVE">Đang xử lý</option>{Object.entries(INCIDENT_STATUS).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}<option value="">Tất cả</option>
        </Select></Field>
        {canManage && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Tạo sự cố</Button>}
      </div>
      <Card>
        <DataTable caption="Sự cố bảo mật" columns={cols} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={i => i.id}
          onRowClick={i => setOpenId(i.id)} onPage={setPage}
          empty={<EmptyState title="Không có sự cố" description="Chưa có sự cố nào khớp bộ lọc." icon={<FileWarning className="h-6 w-6" />} />}
          mobileCard={i => (
            <div className="space-y-1">
              <div className="flex items-center justify-between gap-2"><span className="font-mono text-sm">{i.incidentNo}</span><Badge tone={INCIDENT_STATUS[i.status].tone}>{INCIDENT_STATUS[i.status].label}</Badge></div>
              <div className="font-medium">{i.title}</div>
              <div className="flex items-center gap-2 text-xs text-ink-muted"><Sev s={i.severity} />{fmtDateTime(i.detectedAt)}</div>
            </div>)} />
      </Card>
      {creating && <IncidentForm alerts={[]} onClose={() => setCreating(false)} onCreated={d => { setCreating(false); setOpenId(d.incident.id); }} />}
      {openId != null && <IncidentDialog id={openId} canManage={canManage} onClose={() => setOpenId(null)} />}
    </div>
  );
}

function IncidentForm({ alerts, onClose, onCreated }: { alerts: TenantAlert[]; onClose: () => void; onCreated: (d: IncidentDetail) => void }) {
  const qc = useQueryClient();
  const first = alerts[0];
  const responders = useQuery({ queryKey: ['sec-monitor', 'responders'], queryFn: securityMonitorApi.responders });
  const [v, setV] = useState({
    title: first ? first.title : '', severity: (first?.severity ?? 'MEDIUM') as Severity,
    category: first?.alertType === 'MASS_EXPORT' ? 'DATA_EXFILTRATION' : first?.alertType === 'PRIVILEGE_CHANGE' ? 'PRIVILEGE_MISUSE'
      : first && /SPRAY|BRUTE|FAILURES/.test(first.alertType) ? 'BRUTE_FORCE' : first ? 'ACCOUNT_COMPROMISE' : 'OTHER',
    summary: first?.detail ?? '', ownerId: '',
  });
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault(); setBusy(true); setErr(undefined); setFe({});
    try {
      const d = await securityMonitorApi.createIncident({ ...v, ownerId: v.ownerId ? Number(v.ownerId) : null, alertIds: alerts.map(a => a.id) });
      toast.success(`Đã mở sự cố ${d.incident.incidentNo}.`);
      await qc.invalidateQueries({ queryKey: ['sec-monitor'] });
      onCreated(d);
    } catch (x) {
      if (x instanceof HttpError) { setErr(x.message); setFe(Object.fromEntries(Object.entries(x.fieldErrors).map(([k, m]) => [k, String(m)]))); } else setErr('Không tạo được sự cố.');
    } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Tạo sự cố bảo mật" description={alerts.length ? `Gắn ${alerts.length} cảnh báo` : undefined} size="lg"
      footer={<div className="flex justify-end gap-2"><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="incident-form" loading={busy}>Tạo sự cố</Button></div>}>
      <form id="incident-form" onSubmit={submit} noValidate className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tiêu đề" required error={fe.title}><Input value={v.title} maxLength={300} onChange={e => setV({ ...v, title: e.target.value })} invalid={!!fe.title} /></Field>
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Mức độ" required error={fe.severity}><Select value={v.severity} onChange={e => setV({ ...v, severity: e.target.value as Severity })}>
            {Object.entries(SEVERITY).map(([k, s]) => <option key={k} value={k}>{s.label}</option>)}</Select></Field>
          <Field label="Phân loại" required error={fe.category}><Select value={v.category} onChange={e => setV({ ...v, category: e.target.value })}>
            {Object.entries(CATEGORY).map(([k, s]) => <option key={k} value={k}>{s}</option>)}</Select></Field>
          <Field label="Người phụ trách" error={fe.ownerId} hint="Mặc định là bạn"><Select value={v.ownerId} onChange={e => setV({ ...v, ownerId: e.target.value })}>
            <option value="">(Tôi)</option>{(responders.data ?? []).map(r => <option key={r.id} value={r.id}>{r.fullName} ({r.userName})</option>)}</Select></Field>
        </div>
        <Field label="Mô tả ban đầu" hint="Điều gì đã xảy ra, phạm vi ảnh hưởng ước tính. Không ghi mật khẩu, OTP, token."><Textarea rows={4} value={v.summary} maxLength={2000} onChange={e => setV({ ...v, summary: e.target.value })} /></Field>
      </form>
    </Modal>
  );
}

const NEXT_LABEL: Record<IncidentStatus, string> = { OPEN: 'Mở lại', CONTAINED: 'Đã ngăn chặn', RESOLVED: 'Đã xử lý xong', CLOSED: 'Đóng sự cố' };

function IncidentDialog({ id, canManage, onClose }: { id: number; canManage: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['sec-monitor', 'incident', id], queryFn: () => securityMonitorApi.incident(id) });
  const [moving, setMoving] = useState<IncidentStatus | null>(null);
  const [containing, setContaining] = useState(false);
  const [linking, setLinking] = useState(false);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const refresh = (d: IncidentDetail) => { qc.setQueryData(['sec-monitor', 'incident', id], d); void qc.invalidateQueries({ queryKey: ['sec-monitor'] }); };
  const addNote = async () => {
    if (!note.trim()) return;
    setBusy(true); setErr(undefined);
    try { refresh(await securityMonitorApi.addNote(id, note.trim())); setNote(''); } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const d = q.data;
  const active = d && (d.incident.status === 'OPEN' || d.incident.status === 'CONTAINED');
  return (
    <>
      <Modal open onClose={onClose} size="xl" title={d ? `${d.incident.incidentNo} · ${d.incident.title}` : 'Sự cố'}
        description={d ? `${label(CATEGORY, d.incident.category)} · phát hiện ${fmtDateTime(d.incident.detectedAt)}` : undefined}
        footer={<div className="flex flex-wrap justify-end gap-2">
          {canManage && d?.allowedTransitions.map(s => <Button key={s} variant={s === 'OPEN' ? 'secondary' : 'primary'} onClick={() => setMoving(s)}>{NEXT_LABEL[s]}</Button>)}
          <Button variant="secondary" onClick={onClose}>Đóng</Button></div>}>
        {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !d ? <Skeleton className="h-64" /> : (
          <div className="space-y-4 text-sm">
            {err && <Alert tone="danger">{err}</Alert>}
            <div className="flex flex-wrap gap-2"><Sev s={d.incident.severity} /><Badge tone={INCIDENT_STATUS[d.incident.status].tone}>{INCIDENT_STATUS[d.incident.status].label}</Badge></div>
            <dl className="grid gap-3 sm:grid-cols-3">
              <Info k="Người phụ trách" v={d.incident.ownerName ?? '—'} />
              <Info k="Mở bởi" v={`${d.incident.createdByName} · ${fmtDateTime(d.incident.createdAt)}`} />
              <Info k="Mốc thời gian" v={[d.incident.containedAt && `Ngăn chặn ${fmtDateTime(d.incident.containedAt)}`, d.incident.resolvedAt && `Xử lý ${fmtDateTime(d.incident.resolvedAt)}`,
                d.incident.closedAt && `Đóng ${fmtDateTime(d.incident.closedAt)}`].filter(Boolean).join('\n') || '—'} />
              {d.incident.summary && <div className="sm:col-span-3"><Info k="Mô tả" v={d.incident.summary} /></div>}
              {d.incident.resolution && <div className="sm:col-span-3"><Info k="Kết quả xử lý" v={d.incident.resolution} /></div>}
              {d.incident.rootCause && <div className="sm:col-span-3"><Info k="Nguyên nhân gốc" v={d.incident.rootCause} /></div>}
              {d.incident.lessonsLearned && <div className="sm:col-span-3"><Info k="Bài học / phòng ngừa" v={d.incident.lessonsLearned} /></div>}
            </dl>

            <section aria-labelledby="inc-alerts">
              <div className="mb-2 flex items-center justify-between gap-2">
                <h3 id="inc-alerts" className="font-semibold">Cảnh báo liên quan ({d.alerts.length})</h3>
                {canManage && active && <Button size="sm" variant="secondary" onClick={() => setLinking(true)}>Gắn thêm cảnh báo</Button>}
              </div>
              {d.alerts.length === 0 ? <p className="text-ink-muted">Chưa gắn cảnh báo nào.</p> : (
                <ul className="divide-y divide-line rounded-lg border border-line">
                  {d.alerts.map(a => <li key={a.id} className="flex flex-wrap items-center gap-2 p-2"><Sev s={a.severity} /><span className="flex-1">{a.title}</span>
                    <Badge tone={ALERT_STATUS[a.status].tone}>{ALERT_STATUS[a.status].label}</Badge></li>)}
                </ul>)}
            </section>

            {canManage && active && (
              <section aria-labelledby="inc-contain" className="rounded-lg border border-warning/40 bg-warning-soft/40 p-3">
                <h3 id="inc-contain" className="font-semibold">Ngăn chặn</h3>
                <p className="mt-1 text-ink-muted">Thu hồi phiên, đặt lại xác thực hai lớp hoặc khóa tài khoản liên quan. Mỗi biện pháp cần lý do và được ghi vào dòng thời gian; đặt lại 2 lớp và khóa tài khoản cần xác nhận lại danh tính.</p>
                <Button size="sm" variant="secondary" className="mt-2" onClick={() => setContaining(true)}>Thực hiện biện pháp…</Button>
              </section>)}

            <section aria-labelledby="inc-timeline">
              <h3 id="inc-timeline" className="mb-2 font-semibold">Dòng thời gian</h3>
              <ol className="space-y-2 border-l-2 border-line pl-4">
                {d.timeline.map(l => (
                  <li key={l.id}>
                    <div className="text-xs text-ink-muted">{fmtDateTime(l.createdAt)} · {l.byUserName}</div>
                    <div className="font-medium">{label(ACTION, l.action)}{l.toStatus && l.action === 'STATUS' && <> → {INCIDENT_STATUS[l.toStatus as IncidentStatus]?.label ?? l.toStatus}</>}
                      {l.targetUserName && <> · {l.targetUserName}</>}</div>
                    {l.note && <p className="whitespace-pre-line text-ink-muted">{l.note}</p>}
                  </li>))}
              </ol>
              {canManage && d.incident.status !== 'CLOSED' && (
                <div className="mt-3 flex flex-col gap-2 sm:flex-row sm:items-end">
                  <Field label="Thêm ghi chú" className="flex-1"><Textarea rows={2} value={note} maxLength={2000} onChange={e => setNote(e.target.value)} /></Field>
                  <Button variant="secondary" loading={busy} disabled={!note.trim()} onClick={addNote}>Lưu ghi chú</Button>
                </div>)}
            </section>
          </div>)}
      </Modal>
      {moving && d && <TransitionDialog incident={d} to={moving} onClose={() => setMoving(null)} onDone={x => { refresh(x); setMoving(null); }} />}
      {containing && d && <ContainDialog incident={d} onClose={() => setContaining(false)} onDone={x => { refresh(x); setContaining(false); }} />}
      {linking && d && <LinkAlertsDialog incident={d} onClose={() => setLinking(false)} onDone={x => { refresh(x); setLinking(false); }} />}
    </>
  );
}

function TransitionDialog({ incident, to, onClose, onDone }: { incident: IncidentDetail; to: IncidentStatus; onClose: () => void; onDone: (d: IncidentDetail) => void }) {
  const i = incident.incident;
  const [v, setV] = useState({ note: '', resolution: i.resolution ?? '', rootCause: i.rootCause ?? '', lessonsLearned: i.lessonsLearned ?? '' });
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault(); setBusy(true); setErr(undefined); setFe({});
    try {
      onDone(await securityMonitorApi.transition(i.id, { status: to, note: v.note || undefined, resolution: v.resolution || undefined,
        rootCause: v.rootCause || undefined, lessonsLearned: v.lessonsLearned || undefined }));
      toast.success(`Sự cố ${i.incidentNo}: ${INCIDENT_STATUS[to].label}.`);
    } catch (x) {
      if (x instanceof HttpError) { setErr(x.message); setFe(Object.fromEntries(Object.entries(x.fieldErrors).map(([k, m]) => [k, String(m)]))); } else setErr('Không cập nhật được.');
    } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title={`${NEXT_LABEL[to]} · ${i.incidentNo}`} size="lg"
      footer={<div className="flex justify-end gap-2"><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="inc-transition" loading={busy}>Xác nhận</Button></div>}>
      <form id="inc-transition" onSubmit={submit} noValidate className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        {(to === 'CONTAINED' || to === 'OPEN') && (
          <Field label={to === 'CONTAINED' ? 'Biện pháp ngăn chặn đã thực hiện' : 'Lý do mở lại'} required error={fe.note}>
            <Textarea rows={3} value={v.note} maxLength={2000} onChange={e => setV({ ...v, note: e.target.value })} invalid={!!fe.note} /></Field>)}
        {(to === 'RESOLVED' || to === 'CLOSED') && (
          <Field label="Kết quả xử lý" required error={fe.resolution}>
            <Textarea rows={3} value={v.resolution} maxLength={2000} onChange={e => setV({ ...v, resolution: e.target.value })} invalid={!!fe.resolution} /></Field>)}
        {to === 'CLOSED' && (
          <>
            <Field label="Nguyên nhân gốc" required error={fe.rootCause}>
              <Textarea rows={3} value={v.rootCause} maxLength={2000} onChange={e => setV({ ...v, rootCause: e.target.value })} invalid={!!fe.rootCause} /></Field>
            <Field label="Bài học kinh nghiệm / biện pháp phòng ngừa" required error={fe.lessonsLearned}>
              <Textarea rows={3} value={v.lessonsLearned} maxLength={2000} onChange={e => setV({ ...v, lessonsLearned: e.target.value })} invalid={!!fe.lessonsLearned} /></Field>
            <p className="text-xs text-ink-muted">Sự cố đã đóng không sửa được nữa. Xem docs/15-incident-response.md về rà soát sau sự cố.</p>
          </>)}
        {to === 'RESOLVED' && <p className="text-xs text-ink-muted">Các cảnh báo gắn với sự cố sẽ được đóng theo.</p>}
      </form>
    </Modal>
  );
}

function ContainDialog({ incident, onClose, onDone }: { incident: IncidentDetail; onClose: () => void; onDone: (d: IncidentDetail) => void }) {
  const users = useQuery({ queryKey: ['sec-admin', 'users', ''], queryFn: () => securityAdminApi.users() });
  const suggested = useMemo(() => new Set(incident.alerts.map(a => a.userId).filter((x): x is number => x != null)), [incident.alerts]);
  const [v, setV] = useState({ action: 'REVOKE_SESSIONS' as 'REVOKE_SESSIONS' | 'RESET_MFA' | 'LOCK_ACCOUNT', userId: suggested.values().next().value ? String(suggested.values().next().value) : '', reason: '' });
  const [fe, setFe] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!v.userId) { setFe({ userId: 'Chọn tài khoản.' }); return; }
    setBusy(true); setErr(undefined); setFe({});
    try {
      onDone(await withStepUp(() => securityMonitorApi.contain(incident.incident.id, { action: v.action, userId: Number(v.userId), reason: v.reason })));
      toast.success('Đã thực hiện biện pháp ngăn chặn.');
    } catch (x) {
      if (cancelled(x)) return;
      if (x instanceof HttpError) { setErr(x.message); setFe(Object.fromEntries(Object.entries(x.fieldErrors).map(([k, m]) => [k, String(m)]))); } else setErr('Không thực hiện được.');
    } finally { setBusy(false); }
  };
  const sorted = [...(users.data ?? [])].sort((a, b) => Number(suggested.has(b.userId)) - Number(suggested.has(a.userId)));
  return (
    <Modal open onClose={onClose} title="Biện pháp ngăn chặn" description={incident.incident.incidentNo} size="md"
      footer={<div className="flex justify-end gap-2"><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="inc-contain" variant="danger" loading={busy}>Thực hiện</Button></div>}>
      <form id="inc-contain" onSubmit={submit} noValidate className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Biện pháp" required><Select value={v.action} onChange={e => setV({ ...v, action: e.target.value as typeof v.action })}>
          <option value="REVOKE_SESSIONS">Thu hồi mọi phiên đăng nhập (buộc đăng nhập lại)</option>
          <option value="RESET_MFA">Đặt lại xác thực hai lớp và thu hồi phiên</option>
          <option value="LOCK_ACCOUNT">Khóa tài khoản và thu hồi phiên (cần quyền quản lý người dùng)</option>
        </Select></Field>
        <Field label="Tài khoản" required error={fe.userId}><Select value={v.userId} onChange={e => setV({ ...v, userId: e.target.value })} invalid={!!fe.userId}>
          <option value="">— Chọn —</option>
          {sorted.map(u => <option key={u.userId} value={u.userId}>{u.fullName} ({u.userName}){suggested.has(u.userId) ? ' · trong cảnh báo' : ''}</option>)}
        </Select></Field>
        <Field label="Lý do" required error={fe.reason} hint="Ghi vào dòng thời gian sự cố và nhật ký hệ thống.">
          <Textarea rows={3} value={v.reason} maxLength={1000} onChange={e => setV({ ...v, reason: e.target.value })} invalid={!!fe.reason} /></Field>
        <Alert tone="warning">Biện pháp này ảnh hưởng ngay tới người dùng. Hãy chắc chắn trước khi thực hiện; không dùng cho tài khoản của chính bạn.</Alert>
      </form>
    </Modal>
  );
}

function LinkAlertsDialog({ incident, onClose, onDone }: { incident: IncidentDetail; onClose: () => void; onDone: (d: IncidentDetail) => void }) {
  const q = useQuery({ queryKey: ['sec-monitor', 'alerts', 'unlinked'], queryFn: () => securityMonitorApi.alerts({ status: 'ACTIVE', unlinked: true, pageSize: 100 }) });
  const [picked, setPicked] = useState<number[]>([]);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    setBusy(true); setErr(undefined);
    try { onDone(await securityMonitorApi.linkAlerts(incident.incident.id, picked)); toast.success(`Đã gắn ${picked.length} cảnh báo.`); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Gắn cảnh báo vào sự cố" description={incident.incident.incidentNo} size="lg"
      footer={<div className="flex justify-end gap-2"><Button variant="secondary" onClick={onClose}>Hủy</Button><Button disabled={picked.length === 0} loading={busy} onClick={submit}>Gắn {picked.length || ''} cảnh báo</Button></div>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="h-40" /> : q.data.items.length === 0
        ? <p className="text-sm text-ink-muted">Không có cảnh báo đang mở nào chưa gắn sự cố.</p> : (
          <fieldset className="space-y-2"><legend className="sr-only">Cảnh báo chưa gắn sự cố</legend>
            {q.data.items.map(a => (
              <div key={a.id} className="flex items-start gap-2 rounded-lg border border-line p-2">
                <Checkbox label={a.title} checked={picked.includes(a.id)} onChange={c => setPicked(c ? [...picked, a.id] : picked.filter(x => x !== a.id))} />
                <span className="ml-auto"><Sev s={a.severity} /></span>
              </div>))}
          </fieldset>)}
    </Modal>
  );
}
