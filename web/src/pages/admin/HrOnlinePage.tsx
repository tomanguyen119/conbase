import { useLayoutEffect, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Coins, Link2, Plug, RefreshCw, Unlink, Users } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, Field, Input, Modal, PageLoader, Select, Tabs, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { HttpError } from '../../services/http';
import { adminApi } from '../../services/api';
import { hrOnlineApi, orgApi, periodApi } from '../../services/platformApi';
import { P } from '../../types/permissions';
import type { DirectorySyncStats, HrEmployee, HrOnlineConfig, LaborPullStats, SyncRun } from '../../types/platform';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { hrEmployeeStatus, syncKind, syncStatus, syncTrigger } from '../../utils/labels';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

function parseStats(run: SyncRun): string {
  if (!run.statsJson) return run.message ?? '—';
  try {
    if (run.syncKind === 'LABOR_COST') {
      const s = JSON.parse(run.statsJson) as LaborPullStats;
      return `Nhập ${s.imported} lô (${fmtMoney(s.amount)}), đã có ${s.alreadyImported}, bỏ qua ${s.skipped}`;
    }
    const s = JSON.parse(run.statsJson) as DirectorySyncStats;
    return [`Phòng ban +${s.departmentsCreated}/~${s.departmentsUpdated}`, `nhân viên +${s.employeesNew}/~${s.employeesUpdated}`, `liên kết ${s.usersLinked}`,
      s.usersLocked ? `khóa ${s.usersLocked} tài khoản nghỉ việc` : null, s.leaversNotLocked ? `${s.leaversNotLocked} người nghỉ chưa khóa` : null].filter(Boolean).join(' · ');
  } catch { return run.message ?? '—'; }
}
function runErrors(run: SyncRun): string[] {
  try { return run.statsJson ? ((JSON.parse(run.statsJson) as { errors?: string[] }).errors ?? []) : []; } catch { return []; }
}

function ConfigCard({ cfg }: { cfg: HrOnlineConfig }) {
  const qc = useQueryClient();
  const companies = useQuery({ queryKey: ['org-companies'], queryFn: orgApi.companies, retry: false });
  const [f, setF] = useState({ url: '', key: '', company: '', autoLock: true, interval: '60', active: true });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState<'save' | 'test' | 'sync'>();
  useLayoutEffect(() => {
    setF({ url: cfg.baseUrl ?? '', key: '', company: cfg.companyId?.toString() ?? '', autoLock: cfg.autoLockLeavers, interval: cfg.syncIntervalMinutes?.toString() ?? '', active: cfg.isActive || !cfg.configured });
  }, [cfg]);
  const refresh = () => { for (const k of ['hr-config', 'hr-runs', 'hr-employees', 'org-departments']) void qc.invalidateQueries({ queryKey: [k] }); };
  const save = async () => {
    if (!f.url.trim() || !f.company) return setErr('Nhập địa chỉ HrOnline và chọn công ty nhận dữ liệu.');
    if (!cfg.configured && !f.key.trim()) return setErr('Nhập khóa API do HrOnline cấp.');
    setBusy('save'); setErr(undefined);
    try {
      await hrOnlineApi.save({ baseUrl: f.url.trim(), apiKey: f.key.trim() || null, companyId: Number(f.company), autoLockLeavers: f.autoLock,
        syncIntervalMinutes: f.interval ? Number(f.interval) : null, isActive: f.active, rowVersion: cfg.rowVersion });
      toast.success('Đã lưu cấu hình HrOnline.'); refresh();
    } catch (e) { setErr(errText(e)); } finally { setBusy(undefined); }
  };
  const test = async () => {
    setBusy('test');
    try { const r = await hrOnlineApi.test(); if (r.ok) toast.success(`${r.message} (${r.departments} phòng ban, ${r.employees} nhân viên)`); else toast.error(r.message); }
    catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  const sync = async () => {
    setBusy('sync');
    try { const r = await hrOnlineApi.sync(); if (r.status === 'FAILED') toast.error(r.message ?? 'Đồng bộ thất bại.'); else toast.success(`Đồng bộ xong: ${parseStats(r)}`); refresh(); }
    catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  return (
    <Card>
      <CardHeader title="Kết nối" subtitle="HrOnline là nguồn dữ liệu nhân sự duy nhất: Conbase chỉ đọc, không sửa dữ liệu ở HrOnline."
        actions={cfg.lastSyncStatus && <Badge tone={syncStatus[cfg.lastSyncStatus]?.tone}>Lần cuối: {syncStatus[cfg.lastSyncStatus]?.label} · {fmtDateTime(cfg.lastSyncAt)}</Badge>} />
      <CardBody className="space-y-4">
        {err && <Alert tone="danger">{err}</Alert>}
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Địa chỉ API HrOnline" required hint="https://… (hợp đồng kết nối v1)"><Input value={f.url} maxLength={500} placeholder="https://hronline.congty.vn/api/v1" onChange={e => setF({ ...f, url: e.target.value })} /></Field>
          <Field label="Khóa API" required={!cfg.configured} hint={cfg.configured ? `Đã lưu (${cfg.apiKeyHint}) – để trống nếu không đổi` : 'Được mã hóa khi lưu, không bao giờ hiển thị lại'}>
            <Input type="password" autoComplete="off" value={f.key} maxLength={500} onChange={e => setF({ ...f, key: e.target.value })} /></Field>
          <Field label="Công ty nhận cơ cấu tổ chức" required><Select value={f.company} onChange={e => setF({ ...f, company: e.target.value })}>
            <option value="">— Chọn —</option>{companies.data?.map(c => <option key={c.id} value={c.id}>{c.companyName}</option>)}
            {cfg.companyId && !companies.data?.some(c => c.id === cfg.companyId) && <option value={cfg.companyId}>{cfg.companyName}</option>}</Select></Field>
          <Field label="Tự động đồng bộ" hint="Chạy nền theo chu kỳ"><Select value={f.interval} onChange={e => setF({ ...f, interval: e.target.value })}>
            <option value="">Chỉ đồng bộ thủ công</option><option value="60">Mỗi giờ</option><option value="360">Mỗi 6 giờ</option><option value="1440">Mỗi ngày</option></Select></Field>
        </div>
        <div className="flex flex-col gap-2">
          <Checkbox label="Tự động khóa tài khoản Conbase của người đã nghỉ việc (thu hồi phiên đăng nhập)" checked={f.autoLock} onChange={v => setF({ ...f, autoLock: v })} />
          <Checkbox label="Bật kết nối" checked={f.active} onChange={v => setF({ ...f, active: v })} />
        </div>
        <div className="flex flex-wrap gap-2">
          <Button loading={busy === 'save'} onClick={save}>Lưu cấu hình</Button>
          <Button variant="secondary" icon={<Plug className="h-4 w-4" />} disabled={!cfg.configured} loading={busy === 'test'} onClick={test}>Kiểm tra kết nối</Button>
          <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} disabled={!cfg.configured || !cfg.isActive} loading={busy === 'sync'} onClick={sync}>Đồng bộ ngay</Button>
        </div>
      </CardBody>
    </Card>
  );
}

function LaborCard({ cfg }: { cfg: HrOnlineConfig }) {
  const qc = useQueryClient();
  const canImport = useCan(P.fin.costImport);
  const periods = useQuery({ queryKey: ['periods'], queryFn: periodApi.list, enabled: canImport, retry: false });
  const [period, setPeriod] = useState('');
  const [busy, setBusy] = useState(false);
  const open = (periods.data ?? []).filter(p => !p.isClosed && p.startDate <= new Date().toISOString().slice(0, 10)).sort((a, b) => b.startDate.localeCompare(a.startDate));
  if (!canImport) return null;
  const pull = async () => {
    if (!period) return toast.error('Chọn kỳ kế toán.');
    setBusy(true);
    try {
      const r = await hrOnlineApi.pullLabor(Number(period));
      if (r.status === 'FAILED') toast.error(r.message ?? 'Không lấy được dữ liệu.'); else toast.success(parseStats(r));
      void qc.invalidateQueries({ queryKey: ['hr-runs'] });
    } catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Chi phí nhân công" subtitle="Lấy chi phí nhân công theo dự án của một kỳ từ HrOnline và ghi nhận vào chi phí thực tế. Mỗi lô chỉ nhập một lần; kỳ đã khóa sổ không nhập được." />
      <CardBody className="flex flex-wrap items-end gap-3">
        <Field label="Kỳ kế toán" className="w-48"><Select value={period} onChange={e => setPeriod(e.target.value)}>
          <option value="">— Chọn kỳ đang mở —</option>{open.map(p => <option key={p.id} value={p.id}>{p.periodCode}</option>)}</Select></Field>
        <Button icon={<Coins className="h-4 w-4" />} loading={busy} disabled={!cfg.configured || !cfg.isActive} onClick={pull}>Lấy chi phí nhân công</Button>
      </CardBody>
    </Card>
  );
}

function RunsCard() {
  const [page, setPage] = useState(1);
  const [detail, setDetail] = useState<SyncRun>();
  const q = useQuery({ queryKey: ['hr-runs', page], queryFn: () => hrOnlineApi.runs({ page, pageSize: 10 }), placeholderData: keepPreviousData });
  const columns: Column<SyncRun>[] = [
    { key: 'at', header: 'Thời điểm', cell: r => fmtDateTime(r.startedAt) },
    { key: 'kind', header: 'Nội dung', cell: r => syncKind[r.syncKind] ?? r.syncKind },
    { key: 'by', header: 'Khởi chạy', cell: r => (r.triggerType === 'SCHEDULE' ? syncTrigger.SCHEDULE : r.triggeredByName ?? syncTrigger.MANUAL), hideBelow: 'md' },
    { key: 'status', header: 'Kết quả', cell: r => <Badge tone={syncStatus[r.status]?.tone}>{syncStatus[r.status]?.label ?? r.status}</Badge> },
    { key: 'stats', header: 'Chi tiết', cell: r => <span className="text-sm text-ink-muted">{parseStats(r)}</span>, hideBelow: 'lg' },
  ];
  return (
    <Card>
      <CardHeader title="Lịch sử đồng bộ" />
      <DataTable caption="Lịch sử đồng bộ HrOnline" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
        onRowClick={setDetail} onPage={setPage}
        mobileCard={r => (
          <div className="space-y-1">
            <div className="flex items-center justify-between gap-2"><p className="font-medium text-ink">{syncKind[r.syncKind] ?? r.syncKind}</p><Badge tone={syncStatus[r.status]?.tone}>{syncStatus[r.status]?.label}</Badge></div>
            <p className="text-sm text-ink-muted">{fmtDateTime(r.startedAt)} · {parseStats(r)}</p>
          </div>
        )} />
      <Modal open={!!detail} onClose={() => setDetail(undefined)} title={detail ? `${syncKind[detail.syncKind]} – ${fmtDateTime(detail.startedAt)}` : ''}
        footer={<Button variant="secondary" onClick={() => setDetail(undefined)}>Đóng</Button>}>
        {detail && <div className="space-y-3 text-sm">
          <p><Badge tone={syncStatus[detail.status]?.tone}>{syncStatus[detail.status]?.label}</Badge> {detail.finishedAt && <span className="text-ink-muted">kết thúc {fmtDateTime(detail.finishedAt)}</span>}</p>
          <p className="text-ink">{parseStats(detail)}</p>
          {detail.message && <Alert tone={detail.status === 'FAILED' ? 'danger' : 'info'}>{detail.message}</Alert>}
          {runErrors(detail).length > 0 && <ul className="list-disc space-y-1 pl-5 text-ink-muted">{runErrors(detail).map((e, i) => <li key={i}>{e}</li>)}</ul>}
        </div>}
      </Modal>
    </Card>
  );
}

function LinkDialog({ emp, onClose }: { emp?: HrEmployee; onClose: () => void }) {
  const qc = useQueryClient();
  const users = useQuery({ queryKey: ['users-pick'], queryFn: () => adminApi.users({ pageSize: 200, status: 'ACTIVE', sort: 'fullName' }), enabled: !!emp, retry: false });
  const [userId, setUserId] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { setUserId(emp?.userId?.toString() ?? ''); setErr(undefined); }, [emp]);
  const save = async (uid: number | null) => {
    setBusy(true); setErr(undefined);
    try { await hrOnlineApi.link(emp!.id, uid); toast.success(uid ? 'Đã liên kết tài khoản.' : 'Đã bỏ liên kết.'); void qc.invalidateQueries({ queryKey: ['hr-employees'] }); onClose(); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!emp} onClose={onClose} title={`Liên kết tài khoản – ${emp?.fullName ?? ''}`}
      description="Tài khoản được liên kết sẽ theo phòng ban của HrOnline và bị khóa khi nhân viên nghỉ việc. Mỗi tài khoản chỉ liên kết một nhân viên."
      footer={<>
        {emp?.userId && <Button variant="ghost" className="sm:mr-auto" icon={<Unlink className="h-4 w-4" />} loading={busy} onClick={() => save(null)}>Bỏ liên kết</Button>}
        <Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={!userId} onClick={() => save(Number(userId))}>Liên kết</Button>
      </>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <Field label="Tài khoản Conbase"><Select value={userId} onChange={e => setUserId(e.target.value)}>
        <option value="">— Chọn —</option>
        {emp?.userId && !users.data?.items.some(u => u.id === emp.userId) && <option value={emp.userId}>{emp.userName}</option>}
        {users.data?.items.filter(u => u.userType === 'INTERNAL').map(u => <option key={u.id} value={u.id}>{u.fullName} ({u.userName}) · {u.email}</option>)}
      </Select></Field>
    </Modal>
  );
}

function EmployeesCard() {
  const canLink = useCan(P.core.userManage);
  const { params, update } = useListState({ pageSize: 20 });
  const [linking, setLinking] = useState<HrEmployee>();
  const q = useQuery({ queryKey: ['hr-employees', params], queryFn: () => hrOnlineApi.employees(params), placeholderData: keepPreviousData });
  const account = (e: HrEmployee) => (e.userId ? <span>{e.userName}{e.userLocked && <Badge tone="danger" className="ml-2">Đã khóa</Badge>}</span> : <span className="text-ink-muted">Chưa liên kết</span>);
  const columns: Column<HrEmployee>[] = [
    { key: 'name', header: 'Nhân viên', cell: e => <div><p className="font-medium text-ink">{e.fullName}</p><p className="text-xs text-ink-muted">{e.employeeCode ?? e.employeeRef}{e.email ? ` · ${e.email}` : ''}</p></div> },
    { key: 'dept', header: 'Phòng ban', cell: e => e.departmentName ?? e.departmentRef ?? '—', hideBelow: 'md' },
    { key: 'status', header: 'Trạng thái', cell: e => <span><Badge tone={hrEmployeeStatus[e.status]?.tone}>{hrEmployeeStatus[e.status]?.label ?? e.status}</Badge>{e.terminationDate && <span className="ml-1 text-xs text-ink-muted">{fmtDate(e.terminationDate)}</span>}</span> },
    { key: 'user', header: 'Tài khoản Conbase', cell: account },
    { key: 'act', header: '', align: 'right', cell: e => canLink && <Button size="sm" variant="ghost" icon={<Link2 className="h-4 w-4" />} onClick={() => setLinking(e)}>Liên kết</Button> },
  ];
  return (
    <Card>
      <div className="flex flex-wrap items-end gap-3 px-4 py-3 sm:px-5">
        <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm tên, mã, email…" />
        <Field label="Trạng thái" className="w-40"><Select value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })}>
          <option value="">Tất cả</option>{Object.entries(hrEmployeeStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Liên kết" className="w-40"><Select value={(params.link as string) ?? ''} onChange={e => update({ link: e.target.value })}>
          <option value="">Tất cả</option><option value="linked">Đã liên kết</option><option value="unlinked">Chưa liên kết</option></Select></Field>
      </div>
      <DataTable caption="Nhân viên đồng bộ từ HrOnline" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={e => e.id}
        onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
        empty={<div className="py-10 text-center text-sm text-ink-muted"><Users className="mx-auto mb-2 h-6 w-6" aria-hidden />Chưa có dữ liệu – hãy đồng bộ từ HrOnline.</div>}
        mobileCard={e => (
          <div className="space-y-1">
            <div className="flex items-center justify-between gap-2"><p className="font-medium text-ink">{e.fullName}</p><Badge tone={hrEmployeeStatus[e.status]?.tone}>{hrEmployeeStatus[e.status]?.label}</Badge></div>
            <p className="text-sm text-ink-muted">{e.departmentName ?? '—'} · {e.employeeCode ?? e.employeeRef}</p>
            <p className="text-sm">{account(e)}</p>
            {canLink && <Button size="sm" variant="ghost" icon={<Link2 className="h-4 w-4" />} onClick={() => setLinking(e)}>Liên kết</Button>}
          </div>
        )} />
      <LinkDialog emp={linking} onClose={() => setLinking(undefined)} />
    </Card>
  );
}

export default function HrOnlinePage() {
  const q = useQuery({ queryKey: ['hr-config'], queryFn: hrOnlineApi.config });
  const [tab, setTab] = useState('connection');
  return (
    <>
      <PageHeader title="Tích hợp HrOnline" subtitle="Đồng bộ phòng ban, nhân viên và chi phí nhân công từ HrOnline; tự khóa tài khoản của người nghỉ việc." />
      {q.isLoading ? <PageLoader /> : q.error ? <Alert tone="danger">{errText(q.error)}</Alert> : (
        <>
          <div className="mb-4"><Tabs idPrefix="hr" value={tab} onChange={setTab} items={[{ key: 'connection', label: 'Kết nối & đồng bộ' }, { key: 'employees', label: 'Nhân viên' }]} /></div>
          <div role="tabpanel" id={`hr-panel-${tab}`} aria-labelledby={`hr-${tab}`} className="space-y-4">
            {tab === 'connection' ? <><ConfigCard cfg={q.data!} /><LaborCard cfg={q.data!} /><RunsCard /></> : <EmployeesCard />}
          </div>
        </>
      )}
    </>
  );
}
