import { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Activity, Bot, CircleCheck, Clock, Coins, OctagonX, PackageOpen, Power, ShieldAlert, TriangleAlert, Workflow } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, PageLoader, Select, Tabs, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { StatCard } from '../../components/StatCard';
import { DataTable, type Column } from '../../components/DataTable';
import { LabelBadge } from '../../components/StatusBadge';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { aiosApi } from '../../services/aiosApi';
import { P } from '../../types/permissions';
import type { AgentListItem, BusinessEvent, CommandCenterOverview, RunListItem, WorkflowDto } from '../../types/aios';
import { fmtDateTime, fmtNumber } from '../../utils/format';
import { AutonomyTab } from '../../modules/unified/AutonomyTab';
import { agentStatus, domains, eventStatus, levelInfo, rate, runStatus, stepTypes, triggers, usd } from '../../modules/aios/labels';

/** Emergency stop: everything an agent could do stops at once; events are still recorded (and suppressed). */
export function KillSwitchCard({ o }: { o: CommandCenterOverview }) {
  const qc = useQueryClient();
  const canToggle = useCan(P.ai.killSwitch);
  const [confirm, setConfirm] = useState(false);
  const stopped = o.killSwitch || o.globalKillSwitch;
  return (
    <Card className={stopped ? 'border-danger' : undefined}>
      <CardBody className="flex flex-col gap-3 sm:flex-row sm:items-center">
        <div className={stopped ? 'rounded-lg bg-danger-soft p-2.5 text-danger' : 'rounded-lg bg-success-soft p-2.5 text-success'} aria-hidden>
          {stopped ? <OctagonX className="h-5 w-5" /> : <Power className="h-5 w-5" />}
        </div>
        <div className="min-w-0 sm:flex-1">
          <p className="font-medium text-ink">{stopped ? 'AI đang bị DỪNG KHẨN CẤP' : 'AI đang hoạt động'}</p>
          <p className="text-sm text-ink-muted">
            {o.globalKillSwitch ? 'Dừng toàn hệ thống theo cấu hình máy chủ.'
              : o.killSwitch ? `${o.killSwitchReason ?? 'Không ghi lý do'} · ${o.killSwitchByName ?? ''} · ${fmtDateTime(o.killSwitchAt)}`
                : 'Bật dừng khẩn cấp sẽ hủy mọi lượt chạy đang chờ/đang chạy và chặn mọi lệnh gọi công cụ, mô hình.'}
          </p>
        </div>
        {canToggle && !o.globalKillSwitch && (
          <Button variant={o.killSwitch ? 'secondary' : 'danger'} icon={o.killSwitch ? <Power className="h-4 w-4" /> : <OctagonX className="h-4 w-4" />} onClick={() => setConfirm(true)}>
            {o.killSwitch ? 'Cho phép AI hoạt động lại' : 'Dừng khẩn cấp'}
          </Button>
        )}
      </CardBody>
      <ConfirmDialog open={confirm} onClose={() => setConfirm(false)} tone={o.killSwitch ? 'primary' : 'danger'} requireReason={!o.killSwitch}
        title={o.killSwitch ? 'Cho phép AI hoạt động lại' : 'Dừng khẩn cấp toàn bộ AI'}
        confirmLabel={o.killSwitch ? 'Bật lại' : 'Dừng ngay'}
        message={o.killSwitch ? 'Agent và quy trình đang kích hoạt sẽ tiếp tục nhận sự kiện mới. Lượt chạy đã hủy không tự chạy lại.'
          : 'Mọi lượt chạy đang chờ hoặc đang chạy sẽ bị hủy; sự kiện mới vẫn được ghi nhận nhưng không kích hoạt agent.'}
        onConfirm={async reason => {
          await aiosApi.killSwitch(!o.killSwitch, reason || null);
          toast.success(o.killSwitch ? 'AI đã hoạt động lại.' : 'Đã dừng khẩn cấp AI.');
          void qc.invalidateQueries({ queryKey: ['aios'] });
        }} />
    </Card>
  );
}

export const RunStatusBadge = ({ status }: { status: string }) => <LabelBadge map={runStatus} status={status} dot />;

const runColumns: Column<RunListItem>[] = [
  { key: 'title', header: 'Lượt chạy', cell: r => <div className="min-w-0"><p className="truncate font-medium text-ink">{r.title}</p><p className="text-xs text-ink-muted">#{r.id} · {triggers[r.triggerType] ?? r.triggerType}{r.eventType ? ` · ${r.eventType}` : ''}</p></div> },
  { key: 'who', header: 'Agent / quy trình', cell: r => r.workflowCode ?? r.agentCode ?? '—', hideBelow: 'md' },
  { key: 'status', header: 'Trạng thái', cell: r => <div className="flex flex-wrap gap-1"><RunStatusBadge status={r.status} />{r.pendingApprovals > 0 && <Badge tone="warning">{r.pendingApprovals} chờ duyệt</Badge>}{r.injectionSuspected && <Badge tone="danger">Nghi chèn lệnh</Badge>}</div> },
  { key: 'tools', header: 'Công cụ', cell: r => `${r.toolCalls}${r.toolFailures ? ` (${r.toolFailures} lỗi)` : ''}`, align: 'right', hideBelow: 'lg' },
  { key: 'cost', header: 'Chi phí', cell: r => usd(r.cost), align: 'right', hideBelow: 'lg' },
  { key: 'createdAt', header: 'Thời điểm', cell: r => fmtDateTime(r.createdAt), sortKey: 'createdAt', hideBelow: 'md' },
];
const runCard = (r: RunListItem) => (
  <div className="space-y-1"><div className="flex items-start justify-between gap-2"><p className="font-medium text-ink">{r.title}</p><RunStatusBadge status={r.status} /></div>
    <p className="text-xs text-ink-muted">{r.workflowCode ?? r.agentCode ?? ''} · {fmtDateTime(r.createdAt)} · {usd(r.cost)}</p></div>
);

function RunsTab() {
  const nav = useNavigate();
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('');
  const [includeEval, setIncludeEval] = useState(false);
  const q = useQuery({ queryKey: ['aios', 'runs', page, status, includeEval], queryFn: () => aiosApi.runs({ page, pageSize: 20, status: status || undefined, includeEval }), placeholderData: keepPreviousData });
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-3">
        <Field label="Trạng thái"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
          <option value="">Tất cả</option>{Object.entries(runStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <label className="flex min-h-[44px] items-center gap-2 text-sm"><input type="checkbox" checked={includeEval} onChange={e => setIncludeEval(e.target.checked)} /> Gồm lượt đánh giá</label>
      </div>
      <DataTable caption="Lượt chạy của agent và quy trình" columns={runColumns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()}
        rowKey={r => r.id} onRowClick={r => nav(`/ai/os/runs/${r.id}`)} onPage={setPage} mobileCard={runCard}
        empty={<EmptyState icon={<Activity className="h-6 w-6" />} title="Chưa có lượt chạy" description="Lượt chạy được tạo khi có sự kiện, theo lịch hoặc khi chạy thủ công." />} />
    </div>
  );
}

function AgentsTab({ agents }: { agents: AgentListItem[] }) {
  const nav = useNavigate();
  const cols: Column<AgentListItem>[] = [
    { key: 'name', header: 'Agent', cell: a => <div><p className="font-medium text-ink">{a.agentName}</p><p className="text-xs text-ink-muted">{a.agentCode} · {domains[a.businessDomain] ?? a.businessDomain}</p></div> },
    { key: 'status', header: 'Trạng thái', cell: a => <LabelBadge map={agentStatus} status={a.status} dot /> },
    { key: 'level', header: 'Mức thực thi', cell: a => <Badge tone={levelInfo[a.executionLevel].tone}>{levelInfo[a.executionLevel].label}</Badge> },
    { key: 'version', header: 'Phiên bản', cell: a => (a.versionNo ? `v${a.versionNo} · ${a.modelTier}` : '—'), hideBelow: 'lg' },
    { key: 'today', header: 'Hôm nay', cell: a => `${a.runsToday} lượt${a.failedRuns24h ? ` · ${a.failedRuns24h} lỗi/24h` : ''}`, hideBelow: 'md' },
    { key: 'cost', header: 'Chi phí tháng', cell: a => usd(a.costMonth), align: 'right', hideBelow: 'md' },
  ];
  if (agents.length === 0)
    return <EmptyState icon={<Bot className="h-6 w-6" />} title="Chưa có agent" description="Cài pilot mua hàng để bắt đầu: 4 agent ở trạng thái nháp, quy trình bổ sung vật tư và bộ đánh giá." />;
  return <DataTable caption="Danh sách agent" columns={cols} data={{ items: agents, page: 1, pageSize: agents.length, total: agents.length }} rowKey={a => a.id}
    onRowClick={a => nav(`/ai/os/agents/${a.id}`)}
    mobileCard={a => <div className="flex items-start justify-between gap-2"><div><p className="font-medium">{a.agentName}</p><p className="text-xs text-ink-muted">{levelInfo[a.executionLevel].label} · {a.runsToday} lượt hôm nay</p></div><LabelBadge map={agentStatus} status={a.status} /></div>} />;
}

function WorkflowsTab() {
  const qc = useQueryClient();
  const canManage = useCan(P.ai.automationManage);
  const q = useQuery({ queryKey: ['aios', 'workflows'], queryFn: aiosApi.workflows });
  const [busy, setBusy] = useState<number>();
  const setStatus = async (w: WorkflowDto, status: string) => {
    setBusy(w.id);
    try { await aiosApi.setWorkflowStatus(w.id, status); toast.success('Đã cập nhật quy trình.'); void qc.invalidateQueries({ queryKey: ['aios'] }); }
    catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (q.data!.length === 0) return <EmptyState icon={<Workflow className="h-6 w-6" />} title="Chưa có quy trình tự động" />;
  return (
    <div className="space-y-3">
      {q.data!.map(w => (
        <Card key={w.id}>
          <CardHeader title={<span className="flex flex-wrap items-center gap-2">{w.workflowName} <LabelBadge map={agentStatus} status={w.status} /></span>}
            subtitle={`${w.workflowCode} · v${w.versionNo} · ${w.triggerType === 'EVENT' ? `khi ${w.eventType}` : w.triggerType === 'SCHEDULE' ? `mỗi ${w.scheduleMinutes} phút` : 'thủ công'} · ${w.runs30Days} lượt/30 ngày · thành công ${rate(w.successRate30Days)}`}
            actions={canManage && w.status !== 'RETIRED' ? (w.status === 'ACTIVE'
              ? <Button size="sm" variant="secondary" loading={busy === w.id} onClick={() => setStatus(w, 'PAUSED')}>Tạm dừng</Button>
              : <Button size="sm" loading={busy === w.id} onClick={() => setStatus(w, 'ACTIVE')}>Kích hoạt</Button>) : undefined} />
          <CardBody>
            {w.description && <p className="mb-3 text-sm text-ink-muted">{w.description}</p>}
            <ol className="space-y-2" aria-label={`Các bước của ${w.workflowName}`}>
              {w.steps.map((s, i) => (
                <li key={s.key} className="flex gap-3 text-sm">
                  <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary-soft text-xs font-semibold text-primary">{i + 1}</span>
                  <div className="min-w-0">
                    <p className="font-medium text-ink">{s.name} <span className="font-normal text-ink-muted">· {stepTypes[s.type] ?? s.type}{s.agentCode ? ` · ${s.agentCode}` : ''}{s.notifyRoleCode ? ` · vai trò ${s.notifyRoleCode}` : ''}</span></p>
                    {s.condition && <p className="text-xs text-ink-muted">Điều kiện: {s.condition.path} {s.condition.op} {s.condition.value != null ? JSON.stringify(s.condition.value) : ''}</p>}
                    {s.requireApprovalWhen && <p className="text-xs text-warning">Bắt buộc người duyệt khi {s.requireApprovalWhen.path} {s.requireApprovalWhen.op} {JSON.stringify(s.requireApprovalWhen.value)}</p>}
                  </div>
                </li>
              ))}
            </ol>
          </CardBody>
        </Card>
      ))}
    </div>
  );
}

/** Requeue is offered only for parked events and only with ai.automation.manage (the API checks both again). */
export function EventRetry({ event, onDone }: { event: BusinessEvent; onDone: () => void }) {
  const canManage = useCan(P.ai.automationManage);
  const [busy, setBusy] = useState(false);
  if (!canManage || !['DEAD_LETTER', 'FAILED'].includes(event.status)) return null;
  return (
    <Button size="sm" variant="secondary" loading={busy} onClick={async () => {
      setBusy(true);
      try { await aiosApi.requeueEvent(event.id); toast.success('Đã đưa sự kiện lại hàng đợi.'); onDone(); }
      catch (e) { toast.error(e instanceof Error ? e.message : String(e)); } finally { setBusy(false); }
    }}>Đưa lại hàng đợi</Button>
  );
}

function EventsTab() {
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('');
  const types = useQuery({ queryKey: ['aios', 'event-types'], queryFn: aiosApi.eventTypes });
  const q = useQuery({ queryKey: ['aios', 'events', page, status], queryFn: () => aiosApi.events({ page, pageSize: 20, status: status || undefined }), placeholderData: keepPreviousData });
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Danh mục sự kiện nghiệp vụ" subtitle="Agent và quy trình đăng ký sự kiện để tự kích hoạt – không cần trò chuyện." />
        {types.error ? <ErrorState error={types.error} onRetry={() => types.refetch()} /> : !types.data ? <PageLoader /> : (
          <ul className="divide-y divide-line">
            {types.data.map(t => (
              <li key={t.eventType} className="flex flex-wrap items-center gap-2 px-4 py-2.5 text-sm sm:px-5">
                <code className="text-xs text-primary">{t.eventType}</code><span className="flex-1 text-ink">{t.description}</span>
                <Badge tone={t.subscribers > 0 ? 'success' : 'neutral'}>{t.subscribers} đăng ký</Badge><span className="text-xs text-ink-muted">{fmtNumber(t.last30Days)} / 30 ngày</span>
              </li>
            ))}
          </ul>
        )}
      </Card>
      <Field label="Lọc trạng thái" className="max-w-xs">
        <Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
          <option value="">Tất cả</option>{Object.entries(eventStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
        </Select>
      </Field>
      <DataTable caption="Sự kiện gần đây" data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} rowKey={e => e.id} onPage={setPage}
        columns={[
          { key: 'type', header: 'Sự kiện', cell: e => <div><code className="text-xs">{e.eventType}</code><p className="text-xs text-ink-muted">{e.entityType}{e.entityId ? ` #${e.entityId}` : ''}</p></div> },
          { key: 'status', header: 'Xử lý', cell: e => (
            <div className="space-y-1">
              <div className="flex flex-wrap gap-1"><LabelBadge map={eventStatus} status={e.status} />{e.runsCreated > 0 && <Badge tone="info">{e.runsCreated} lượt</Badge>}
                {e.attempts > 1 && <Badge tone="warning">{e.attempts} lần thử</Badge>}</div>
              {e.lastError && e.status !== 'DISPATCHED' && <p className="max-w-md truncate text-xs text-danger" title={e.lastError}>{e.lastError}</p>}
              {e.status === 'PENDING' && e.nextAttemptAt && <p className="text-xs text-ink-muted">Thử lại lúc {fmtDateTime(e.nextAttemptAt)}</p>}
              <EventRetry event={e} onDone={() => q.refetch()} />
            </div>) },
          { key: 'source', header: 'Nguồn', cell: e => e.source, hideBelow: 'md' },
          { key: 'at', header: 'Thời điểm', cell: e => fmtDateTime(e.occurredAt), hideBelow: 'md' },
        ]}
        mobileCard={e => <div className="space-y-1"><code className="text-xs">{e.eventType}</code><p className="text-xs text-ink-muted">{fmtDateTime(e.occurredAt)} · {eventStatus[e.status]?.label ?? e.status}</p><EventRetry event={e} onDone={() => q.refetch()} /></div>}
        empty={<EmptyState title="Chưa có sự kiện" />} />
    </div>
  );
}

function CostTab() {
  const [groupBy, setGroupBy] = useState('agent');
  const q = useQuery({ queryKey: ['aios', 'cost', groupBy], queryFn: () => aiosApi.cost(groupBy) });
  return (
    <Card>
      <CardHeader title="Chi phí AI" subtitle="Theo tháng hiện tại. Mỗi lệnh gọi mô hình được ghi kèm agent, lượt chạy, dự án và phòng ban."
        actions={<Field label="Nhóm theo"><Select value={groupBy} onChange={e => setGroupBy(e.target.value)}>
          <option value="agent">Agent</option><option value="department">Phòng ban</option><option value="project">Dự án</option><option value="model">Mô hình</option><option value="day">Ngày</option>
        </Select></Field>} />
      <CardBody>
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : q.data.rows.length === 0 ? <EmptyState title="Chưa phát sinh chi phí trong kỳ" /> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Chi phí AI theo {groupBy}</caption>
              <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2">Nhóm</th><th className="px-3 py-2 text-right">Lượt gọi</th>
                <th className="px-3 py-2 text-right">Bộ nhớ đệm</th><th className="px-3 py-2 text-right">Token</th><th className="px-3 py-2 text-right">Chi phí</th></tr></thead>
              <tbody className="divide-y divide-line">
                {q.data.rows.map(r => <tr key={r.key}><td className="px-3 py-2">{r.label ?? r.key}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.calls)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.cacheHits)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.tokensIn + r.tokensOut)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{usd(r.cost)}</td></tr>)}
              </tbody>
              <tfoot className="font-medium"><tr><td className="px-3 py-2" colSpan={3}>Tổng</td><td className="px-3 py-2 text-right tabular-nums">{fmtNumber(q.data.totalTokens)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{usd(q.data.totalCost)}</td></tr></tfoot>
            </table>
          </div>
        )}
      </CardBody>
    </Card>
  );
}

function PilotButton() {
  const qc = useQueryClient();
  const [open, setOpen] = useState(false);
  return (
    <>
      <Button variant="secondary" icon={<PackageOpen className="h-4 w-4" />} onClick={() => setOpen(true)}>Cài pilot mua hàng</Button>
      <ConfirmDialog open={open} onClose={() => setOpen(false)} title="Cài pilot mua hàng đầu–cuối" confirmLabel="Cài đặt"
        message="Tạo 4 agent (vật tư, tài chính, mua hàng, nhà cung cấp) ở trạng thái NHÁP với vai trò tối thiểu, quy trình “Bổ sung vật tư dưới định mức”, đăng ký sự kiện và bộ đánh giá dựng từ dữ liệu thật. Không có gì tự chạy cho tới khi anh/chị kích hoạt."
        onConfirm={async () => {
          const r = await aiosApi.installPilot();
          toast.success(`Đã cài ${r.agents.length} agent, ${r.evalCases} ca kiểm thử. ${r.note}`);
          void qc.invalidateQueries({ queryKey: ['aios'] });
        }} />
    </>
  );
}

export default function CommandCenterPage() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'agents';
  const q = useQuery({ queryKey: ['aios', 'overview'], queryFn: aiosApi.overview, refetchInterval: 15_000 });
  const o = q.data;
  return (
    <>
      <PageHeader title="Trung tâm điều hành AI" subtitle="Agent, quy trình tự động, lượt chạy, phê duyệt, chi phí và dừng khẩn cấp."
        actions={<Can perm={[P.ai.agentManage]}><PilotButton /></Can>} />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : o && (
        <div className="space-y-4">
          <KillSwitchCard o={o} />
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
            <StatCard label="Agent đang chạy" value={fmtNumber(o.activeAgents)} hint={o.pausedAgents ? `${o.pausedAgents} tạm dừng` : undefined} icon={<Bot className="h-5 w-5" />} />
            <StatCard label="Đang xử lý" value={fmtNumber(o.runningRuns + o.queuedRuns)} hint={`${o.queuedRuns} chờ · ${o.pendingEvents} sự kiện chờ`} icon={<Clock className="h-5 w-5" />} tone="info" />
            <StatCard label="Chờ người duyệt" value={fmtNumber(o.waitingApproval)} icon={<ShieldAlert className="h-5 w-5" />} tone="warning" to="/ai/proposals" />
            <StatCard label="Lỗi 24 giờ" value={fmtNumber(o.failed24h)} hint={`${o.succeeded24h} hoàn thành`} icon={<TriangleAlert className="h-5 w-5" />} tone={o.failed24h ? 'danger' : 'success'} />
            <StatCard label="Tỷ lệ tự động hóa (30 ngày)" value={rate(o.automationRate30d)} hint="Lượt hoàn thành không cần người can thiệp" icon={<CircleCheck className="h-5 w-5" />} tone="success" />
            <StatCard label="Chi phí tháng" value={usd(o.costMonth)} hint={o.tenantCostLimit != null ? `/ ${usd(o.tenantCostLimit)}` : 'Không giới hạn'} icon={<Coins className="h-5 w-5" />} />
            <StatCard label="Token tháng" value={fmtNumber(o.tokensMonth)} icon={<Activity className="h-5 w-5" />} />
          </div>
          {o.waitingApproval > 0 && <Alert tone="warning">Có {o.waitingApproval} lượt chạy đang chờ người duyệt. <Link className="font-medium underline" to="/ai/proposals">Mở danh sách đề xuất</Link>.</Alert>}
          <Tabs idPrefix="aios" value={tab} onChange={k => setSp({ tab: k }, { replace: true })} items={[
            { key: 'agents', label: 'Agent', count: o.agents.length }, { key: 'runs', label: 'Lượt chạy' }, { key: 'workflows', label: 'Quy trình' },
            { key: 'events', label: 'Sự kiện' }, { key: 'autonomy', label: 'Mức tự chủ' }, { key: 'cost', label: 'Chi phí' },
          ]} />
          <div role="tabpanel" id={`aios-panel-${tab}`} aria-labelledby={`aios-${tab}`}>
            {tab === 'agents' && <AgentsTab agents={o.agents} />}
            {tab === 'runs' && <RunsTab />}
            {tab === 'workflows' && <WorkflowsTab />}
            {tab === 'events' && <EventsTab />}
            {tab === 'autonomy' && <AutonomyTab agents={o.agents} />}
            {tab === 'cost' && <CostTab />}
          </div>
        </div>
      )}
    </>
  );
}
