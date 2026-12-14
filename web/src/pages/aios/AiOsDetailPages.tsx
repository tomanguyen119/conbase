import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, FlaskConical, Pause, Play, RotateCcw, ShieldCheck, ThumbsDown, ThumbsUp, Trash2, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { StatCard } from '../../components/StatCard';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { aiosApi } from '../../services/aiosApi';
import { P } from '../../types/permissions';
import type { AgentDetail, EvalRun, ExecutionLevel, RunDetail } from '../../types/aios';
import { fmtDateTime, fmtNumber } from '../../utils/format';
import { agentStatus, domains, levelChangeProblem, levelInfo, levels, rate, stepStatus, stepTypes, toolStatus, triggers, usd } from '../../modules/aios/labels';
import { RunStatusBadge } from './CommandCenterPage';

const json = (v: unknown) => (v == null ? '' : typeof v === 'string' ? v : JSON.stringify(v, null, 2));

/** Changes the execution level. The evaluation gate and the reason rule are checked here for guidance and again by the server. */
export function LevelDialog({ agent, open, onClose }: { agent: AgentDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [level, setLevel] = useState<ExecutionLevel>(agent.executionLevel);
  const [reason, setReason] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const problem = levelChangeProblem(agent.executionLevel, level, reason, agent.autonomyGateOpen);
  const save = async () => {
    if (problem) return setErr(problem);
    setBusy(true); setErr(undefined);
    try {
      await aiosApi.setLevel(agent.id, level, reason.trim() || null);
      toast.success('Đã đổi mức thực thi.');
      void qc.invalidateQueries({ queryKey: ['aios'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Mức thực thi của agent" description="Mức thực thi chỉ do người thay đổi; hệ thống không bao giờ tự nâng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <fieldset className="space-y-2">
        <legend className="sr-only">Chọn mức thực thi</legend>
        {levels.map(l => (
          <label key={l} className="flex cursor-pointer gap-3 rounded-lg border border-line p-3 has-[:checked]:border-primary">
            <input type="radio" name="level" value={l} checked={level === l} onChange={() => setLevel(l)} disabled={l === 'EXECUTE' && !agent.autonomyGateOpen} />
            <span><span className="font-medium text-ink">{levelInfo[l].label}</span><span className="block text-sm text-ink-muted">{levelInfo[l].hint}</span>
              {l === 'EXECUTE' && !agent.autonomyGateOpen && <span className="block text-xs text-warning">Chưa đạt đánh giá của phiên bản hiện tại.</span>}</span>
          </label>
        ))}
      </fieldset>
      <Field label="Lý do" required={levels.indexOf(level) > levels.indexOf(agent.executionLevel)} className="mt-3">
        <Textarea value={reason} maxLength={500} onChange={e => setReason(e.target.value)} />
      </Field>
    </Modal>
  );
}

export function EvalRunSummary({ run }: { run: EvalRun }) {
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <Badge tone={run.status === 'COMPLETED' ? (run.meetsThresholds ? 'success' : 'danger') : run.status === 'FAILED' ? 'danger' : 'info'}>
          {run.status === 'RUNNING' ? 'Đang chạy' : run.status === 'FAILED' ? 'Lỗi' : run.meetsThresholds ? 'Đạt ngưỡng' : 'Chưa đạt'}
        </Badge>
        <span>v{run.agentVersionNo} · {run.passed}/{run.cases} ca đạt · {fmtDateTime(run.startedAt)}</span>
      </div>
      <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
        <dt className="text-ink-muted">Độ chính xác</dt><dd className="tabular-nums">{rate(run.accuracy)}</dd>
        <dt className="text-ink-muted">Hoàn thành nhiệm vụ</dt><dd className="tabular-nums">{rate(run.taskCompletionRate)}</dd>
        <dt className="text-ink-muted">Công cụ thành công</dt><dd className="tabular-nums">{rate(run.toolSuccessRate)}</dd>
        <dt className="text-ink-muted">Bịa đặt (hallucination)</dt><dd className="tabular-nums">{rate(run.hallucinationRate)}</dd>
        <dt className="text-ink-muted">Ngoại lệ</dt><dd className="tabular-nums">{rate(run.exceptionRate)}</dd>
        <dt className="text-ink-muted">Chi phí / ca</dt><dd className="tabular-nums">{usd(run.cases ? run.totalCost / run.cases : null)}</dd>
        <dt className="text-ink-muted">Thời gian TB</dt><dd className="tabular-nums">{run.avgDurationMs != null ? `${fmtNumber(run.avgDurationMs)} ms` : '—'}</dd>
        <dt className="text-ink-muted">Token</dt><dd className="tabular-nums">{fmtNumber(run.tokensIn + run.tokensOut)}</dd>
      </dl>
      {run.results.length > 0 && (
        <ul className="divide-y divide-line rounded-lg border border-line text-sm">
          {run.results.map(r => (
            <li key={r.id} className="flex flex-wrap items-center gap-2 px-3 py-2">
              {r.passed ? <CircleCheck className="h-4 w-4 text-success" aria-label="Đạt" /> : <XCircle className="h-4 w-4 text-danger" aria-label="Không đạt" />}
              <span className="flex-1">{r.caseName}</span>
              {r.hallucination && <Badge tone="danger">Bịa đặt</Badge>}{r.isException && <Badge tone="danger">Ngoại lệ</Badge>}
              {r.agentRunId && <Link className="text-xs text-primary underline" to={`/ai/os/runs/${r.agentRunId}`}>Xem lượt chạy</Link>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

function EvalCard({ agent }: { agent: AgentDetail }) {
  const qc = useQueryClient();
  const canRun = useCan(P.ai.evalRun);
  const q = useQuery({ queryKey: ['aios', 'suites', agent.id], queryFn: () => aiosApi.suites(agent.id) });
  const [busy, setBusy] = useState<number>();
  const run = async (suiteId: number) => {
    setBusy(suiteId);
    try { await aiosApi.runSuite(suiteId); toast.success('Đã đưa bộ đánh giá vào hàng đợi.'); void qc.invalidateQueries({ queryKey: ['aios'] }); }
    catch (e) { toast.error(e); } finally { setBusy(undefined); }
  };
  return (
    <Card>
      <CardHeader title="Đánh giá" subtitle={`Ngưỡng của phiên bản hiện tại: chính xác ≥ ${rate(agent.currentVersion?.minEvalAccuracy)}, công cụ thành công ≥ ${rate(agent.currentVersion?.minToolSuccess)}, bịa đặt ≤ ${rate(agent.currentVersion?.maxHallucinationRate)}, tối thiểu ${agent.currentVersion?.minEvalCases ?? '—'} ca.`} />
      <CardBody className="space-y-4">
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : q.data.length === 0 ? <EmptyState icon={<FlaskConical className="h-6 w-6" />} title="Chưa có bộ kiểm thử" /> : q.data.map(s => (
          <div key={s.id} className="space-y-2">
            <div className="flex flex-wrap items-center gap-2">
              <p className="flex-1 font-medium text-ink">{s.suiteName} <span className="font-normal text-ink-muted">· {s.cases.filter(c => c.isActive).length} ca</span></p>
              {canRun && <Button size="sm" variant="secondary" icon={<FlaskConical className="h-4 w-4" />} loading={busy === s.id} disabled={s.cases.length === 0} onClick={() => run(s.id)}>Chạy đánh giá</Button>}
            </div>
            {s.runs[0] ? <EvalRunSummary run={s.runs[0]} /> : <p className="text-sm text-ink-muted">Chưa chạy lần nào.</p>}
          </div>
        ))}
      </CardBody>
    </Card>
  );
}

export function AgentDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.ai.agentManage);
  const q = useQuery({ queryKey: ['aios', 'agent', id], queryFn: () => aiosApi.agent(id) });
  const metrics = useQuery({ queryKey: ['aios', 'metrics', id], queryFn: () => aiosApi.metrics(id, 30) });
  const [levelOpen, setLevelOpen] = useState(false);
  const [action, setAction] = useState<'pause' | 'retire' | 'activate'>();
  const [removing, setRemoving] = useState<number>();
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const a = q.data!;
  const v = a.currentVersion;
  const m = metrics.data;
  const refresh = () => void qc.invalidateQueries({ queryKey: ['aios'] });
  return (
    <>
      <PageHeader title={a.agentName} subtitle={`${a.agentCode} · ${domains[a.businessDomain] ?? a.businessDomain}${a.ownerDepartmentName ? ` · ${a.ownerDepartmentName}` : ''}`}
        actions={canManage && a.status !== 'RETIRED' ? (
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" icon={<ShieldCheck className="h-4 w-4" />} onClick={() => setLevelOpen(true)}>Mức thực thi</Button>
            {a.status === 'ACTIVE'
              ? <Button variant="secondary" icon={<Pause className="h-4 w-4" />} onClick={() => setAction('pause')}>Tạm dừng</Button>
              : <Button icon={<Play className="h-4 w-4" />} onClick={() => setAction('activate')}>Kích hoạt</Button>}
            <Button variant="ghost" onClick={() => setAction('retire')}>Ngừng sử dụng</Button>
          </div>) : undefined} />
      <div className="space-y-4">
        <div className="flex flex-wrap gap-2">
          <LabelBadge map={agentStatus} status={a.status} dot />
          <Badge tone={levelInfo[a.executionLevel].tone}>{levelInfo[a.executionLevel].label}</Badge>
          {a.autonomyGateOpen ? <Badge tone="success">Đạt đánh giá – có thể tự thực hiện</Badge> : <Badge>Chưa mở cổng tự thực hiện</Badge>}
        </div>
        {a.statusReason && <Alert tone="warning">{a.statusReason}</Alert>}
        <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Lượt chạy (30 ngày)" value={fmtNumber(m?.runs)} hint={m ? `${m.completed} xong · ${m.failed} lỗi · ${m.escalated} chuyển người` : undefined} icon={<Play className="h-5 w-5" />} />
          <StatCard label="Hoàn thành nhiệm vụ" value={rate(m?.taskCompletionRate)} hint={`Người can thiệp ${rate(m?.humanInterventionRate)}`} icon={<CircleCheck className="h-5 w-5" />} tone="success" />
          <StatCard label="Công cụ thành công" value={rate(m?.toolSuccessRate)} hint={`Bịa đặt ${rate(m?.hallucinationRate)} · ngoại lệ ${rate(m?.exceptionRate)}`} icon={<ShieldCheck className="h-5 w-5" />} tone="info" />
          <StatCard label="Chi phí / nhiệm vụ" value={usd(m?.costPerTask)} hint={m?.avgProcessingMs != null ? `TB ${fmtNumber(m.avgProcessingMs)} ms · tổng ${usd(m.cost)}` : undefined} icon={<FlaskConical className="h-5 w-5" />} />
        </div>
        <div className="grid gap-4 lg:grid-cols-2">
          <Card>
            <CardHeader title={v ? `Cấu hình phiên bản v${v.versionNo}` : 'Chưa có cấu hình'} subtitle={v ? `${v.modelTier}${v.modelOverride ? ` · ${v.modelOverride}` : ''} · ${v.providerName ?? 'nhà cung cấp đang dùng'}` : undefined} />
            {v && (
              <CardBody className="space-y-3 text-sm">
                <div><p className="font-medium text-ink">Công cụ được cấp</p><div className="mt-1 flex flex-wrap gap-1">{v.allowedTools.map(t => <code key={t} className="rounded bg-slate-100 px-1.5 py-0.5 text-xs">{t}</code>)}</div></div>
                {v.approvalRules.length > 0 && <div><p className="font-medium text-ink">Quy tắc phê duyệt</p><ul className="list-disc pl-5 text-ink-muted">{v.approvalRules.map((r, i) => <li key={i}>{r.toolCode}: {r.field} {r.op} — {r.reason}</li>)}</ul></div>}
                <dl className="grid grid-cols-2 gap-x-4 gap-y-1">
                  <dt className="text-ink-muted">Vòng suy luận tối đa</dt><dd>{v.maxSteps}</dd>
                  <dt className="text-ink-muted">Lệnh gọi công cụ tối đa</dt><dd>{v.maxToolCalls}</dd>
                  <dt className="text-ink-muted">Thời hạn</dt><dd>{v.timeoutSeconds} giây</dd>
                  <dt className="text-ink-muted">Lượt chạy / giờ</dt><dd>{v.maxRunsPerHour}</dd>
                  <dt className="text-ink-muted">Ngân sách tháng</dt><dd>{v.monthlyCostLimit != null ? usd(v.monthlyCostLimit) : v.monthlyTokenLimit != null ? `${fmtNumber(v.monthlyTokenLimit)} token` : 'Theo doanh nghiệp'}</dd>
                  <dt className="text-ink-muted">Bộ nhớ</dt><dd>{v.memoryEnabled ? `Bật (${v.memoryRetentionDays} ngày)` : 'Tắt'}</dd>
                </dl>
                <details><summary className="cursor-pointer text-primary">Chỉ dẫn hệ thống</summary><pre className="mt-2 whitespace-pre-wrap rounded bg-slate-50 p-3 text-xs">{v.systemInstructions}</pre></details>
                {a.versions.length > 1 && <p className="text-xs text-ink-muted">Các phiên bản: {a.versions.map(x => `v${x.versionNo}${x.isCurrent ? ' (hiện tại)' : ''}`).join(', ')}</p>}
              </CardBody>
            )}
          </Card>
          <Card>
            <CardHeader title="Danh tính của agent" subtitle={`${a.identity.userName}${a.identity.isLocked ? ' · đã khóa' : ''} – tài khoản hệ thống, không đăng nhập được, chỉ có quyền theo vai trò dưới đây.`} />
            <CardBody>
              {a.identity.roles.length === 0 ? <Alert tone="warning">Chưa gán vai trò – agent không đọc được dữ liệu nào và không kích hoạt được.</Alert> : (
                <ul className="divide-y divide-line text-sm">
                  {a.identity.roles.map(r => (
                    <li key={r.id} className="flex items-center gap-2 py-2">
                      <span className="flex-1">{r.roleName} <span className="text-ink-muted">· {r.scopeType}{r.scopeLabel ? ` · ${r.scopeLabel}` : ''}</span></span>
                      {canManage && <IconButton label={`Thu hồi vai trò ${r.roleName}`} onClick={() => setRemoving(r.id)}><Trash2 className="h-4 w-4" /></IconButton>}
                    </li>
                  ))}
                </ul>
              )}
            </CardBody>
          </Card>
        </div>
        <EvalCard agent={a} />
      </div>
      <LevelDialog key={`${a.executionLevel}-${levelOpen}`} agent={a} open={levelOpen} onClose={() => setLevelOpen(false)} />
      <ConfirmDialog open={!!action} onClose={() => setAction(undefined)} requireReason={action !== 'activate'} tone={action === 'activate' ? 'primary' : 'danger'}
        title={action === 'activate' ? 'Kích hoạt agent' : action === 'pause' ? 'Tạm dừng agent' : 'Ngừng sử dụng agent'}
        confirmLabel={action === 'activate' ? 'Kích hoạt' : action === 'pause' ? 'Tạm dừng' : 'Ngừng sử dụng'}
        message={action === 'activate' ? 'Agent sẽ nhận sự kiện đã đăng ký và chạy theo mức thực thi hiện tại.'
          : action === 'pause' ? 'Agent không nhận sự kiện mới; đề xuất đang chờ của agent không thể xác nhận cho tới khi kích hoạt lại.'
            : 'Không thể kích hoạt lại; danh tính của agent bị khóa. Lịch sử chạy và nhật ký được giữ nguyên.'}
        onConfirm={async reason => {
          if (action === 'activate') await aiosApi.activate(a.id);
          else if (action === 'pause') await aiosApi.pause(a.id, reason);
          else await aiosApi.retire(a.id, reason);
          toast.success('Đã cập nhật agent.'); refresh();
        }} />
      <ConfirmDialog open={removing != null} onClose={() => setRemoving(undefined)} tone="danger" title="Thu hồi vai trò" confirmLabel="Thu hồi"
        message="Agent mất ngay các quyền của vai trò này." onConfirm={async () => { await aiosApi.removeRole(a.id, removing!); toast.success('Đã thu hồi.'); refresh(); }} />
    </>
  );
}

function FeedbackDialog({ run, open, onClose }: { run: RunDetail; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [fb, setFb] = useState('CORRECT');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (fb !== 'CORRECT' && !note.trim()) return toast.error('Mô tả sai sót để cải thiện agent.');
    setBusy(true);
    try { await aiosApi.feedback(run.run.id, fb, note.trim() || null); toast.success('Đã ghi nhận đánh giá.'); void qc.invalidateQueries({ queryKey: ['aios'] }); onClose(); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Đánh giá kết quả của AI" description="Dùng để đo độ chính xác thực tế của agent."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        <Field label="Kết quả"><Select value={fb} onChange={e => setFb(e.target.value)}>
          <option value="CORRECT">Đúng</option><option value="INCORRECT">Sai</option><option value="HALLUCINATION">Bịa đặt thông tin</option></Select></Field>
        <Field label="Ghi chú" required={fb !== 'CORRECT'} hint={fb !== 'CORRECT' ? 'Mô tả sai sót để cải thiện agent.' : undefined}><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

export function RunDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({
    queryKey: ['aios', 'run', id], queryFn: () => aiosApi.run(id),
    refetchInterval: d => (d.state.data && ['QUEUED', 'RUNNING'].includes(d.state.data.run.status) ? 5000 : false),
  });
  const [cancel, setCancel] = useState(false);
  const [feedback, setFeedback] = useState(false);
  const [busy, setBusy] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data!;
  const r = d.run;
  const open = ['QUEUED', 'RUNNING', 'WAITING_APPROVAL'].includes(r.status);
  const retry = async () => {
    setBusy(true);
    try { await aiosApi.retryRun(r.id); toast.success('Đã đưa vào hàng đợi.'); void qc.invalidateQueries({ queryKey: ['aios'] }); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  return (
    <>
      <PageHeader title={r.title} subtitle={`#${r.id} · ${triggers[r.triggerType] ?? r.triggerType}${r.eventType ? ` · ${r.eventType}` : ''}${r.isDryRun ? ' · chạy thử (không tác động dữ liệu)' : ''}`}
        actions={d.canControl ? (
          <div className="flex flex-wrap gap-2">
            {open && <Button variant="danger" icon={<XCircle className="h-4 w-4" />} onClick={() => setCancel(true)}>Hủy lượt chạy</Button>}
            {['FAILED', 'ESCALATED', 'TIMED_OUT'].includes(r.status) && !r.isDryRun && <Button variant="secondary" icon={<RotateCcw className="h-4 w-4" />} loading={busy} onClick={retry}>Chạy lại</Button>}
            {!open && <Button variant="secondary" icon={r.feedback === 'INCORRECT' ? <ThumbsDown className="h-4 w-4" /> : <ThumbsUp className="h-4 w-4" />} onClick={() => setFeedback(true)}>Đánh giá kết quả</Button>}
          </div>) : undefined} />
      <div className="space-y-4">
        <div className="flex flex-wrap gap-2">
          <RunStatusBadge status={r.status} />
          {r.injectionSuspected && <Badge tone="danger">Nghi chèn lệnh trong dữ liệu</Badge>}
          {r.humanIntervention && <Badge tone="info">Có người can thiệp</Badge>}
          {r.feedback && <Badge tone={r.feedback === 'CORRECT' ? 'success' : r.feedback === 'INCORRECT' ? 'danger' : 'warning'}>Phản hồi: {r.feedback}</Badge>}
        </div>
        {d.error && <Alert tone="danger">{d.error}</Alert>}
        {d.summary && <Alert tone="success">{d.summary}</Alert>}
        {d.proposals.some(p => p.status === 'PROPOSED') && <Alert tone="warning">Lượt chạy đang chờ người duyệt. <Link className="font-medium underline" to="/ai/proposals">Mở danh sách đề xuất</Link> để xác nhận hoặc từ chối.</Alert>}
        <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
          <StatCard label="Token" value={fmtNumber(r.tokensIn + r.tokensOut)} hint={`vào ${fmtNumber(r.tokensIn)} · ra ${fmtNumber(r.tokensOut)}`} icon={<FlaskConical className="h-5 w-5" />} />
          <StatCard label="Chi phí" value={usd(r.cost)} icon={<FlaskConical className="h-5 w-5" />} />
          <StatCard label="Lệnh gọi công cụ" value={fmtNumber(r.toolCalls)} hint={r.toolFailures ? `${r.toolFailures} lỗi/bị chặn` : undefined} icon={<ShieldCheck className="h-5 w-5" />} tone={r.toolFailures ? 'warning' : 'success'} />
          <StatCard label="Lần thử" value={`${d.attempt}/${d.maxAttempts}`} hint={d.deadlineAt ? `Hạn ${fmtDateTime(d.deadlineAt)}` : undefined} icon={<RotateCcw className="h-5 w-5" />} />
        </div>
        <Card>
          <CardHeader title="Các bước" />
          {d.steps.length === 0 ? <EmptyState title="Chưa có bước nào chạy" /> : (
            <ol className="divide-y divide-line">
              {d.steps.map(s => (
                <li key={s.id} className="space-y-1 px-4 py-3 sm:px-5">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-medium text-ink">{s.stepNo + 1}. {s.stepKey}</span>
                    <span className="text-sm text-ink-muted">{stepTypes[s.stepType] ?? s.stepType}{s.agentCode ? ` · ${s.agentCode} v${s.agentVersionNo ?? '?'}` : ''}{s.model ? ` · ${s.model}` : ''}</span>
                    <LabelBadge map={stepStatus} status={s.status} />
                    {s.llmCalls > 0 && <span className="text-xs text-ink-muted">{s.llmCalls} lệnh gọi mô hình{s.cacheHits ? ` (${s.cacheHits} từ bộ nhớ đệm)` : ''} · {usd(s.cost)}</span>}
                  </div>
                  {s.error && <p className="text-sm text-danger">{s.error}</p>}
                  {s.output != null && <details><summary className="cursor-pointer text-sm text-primary">Kết quả</summary><pre className="mt-1 max-h-72 overflow-auto whitespace-pre-wrap rounded bg-slate-50 p-3 text-xs">{json(s.output)}</pre></details>}
                </li>
              ))}
            </ol>
          )}
        </Card>
        <Card>
          <CardHeader title="Nhật ký công cụ" subtitle="Mọi lệnh gọi đều qua kiểm tra quyền, lược đồ và chính sách." />
          {d.tools.length === 0 ? <EmptyState title="Không có lệnh gọi công cụ" /> : (
            <ul className="divide-y divide-line">
              {d.tools.map(t => (
                <li key={t.id} className="space-y-1 px-4 py-2.5 text-sm sm:px-5">
                  <div className="flex flex-wrap items-center gap-2"><code className="text-xs">{t.toolCode}</code><LabelBadge map={toolStatus} status={t.status} />
                    <span className="text-xs text-ink-muted">{t.agentCode ?? t.executedByName ?? ''} · {t.durationMs} ms · {fmtDateTime(t.createdAt)}</span></div>
                  {t.policyReason && <p className="text-xs text-ink-muted">Chính sách: {t.policyDecision} – {t.policyReason}</p>}
                  <details><summary className="cursor-pointer text-xs text-primary">Tham số</summary><pre className="mt-1 max-h-48 overflow-auto whitespace-pre-wrap rounded bg-slate-50 p-2 text-xs">{json(t.input)}</pre></details>
                </li>
              ))}
            </ul>
          )}
        </Card>
        {d.proposals.length > 0 && (
          <Card>
            <CardHeader title="Đề xuất chờ / đã xử lý" />
            <ul className="divide-y divide-line text-sm">
              {d.proposals.map(p => (
                <li key={p.id} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
                  <span className="flex-1">{p.title}</span><Badge tone={p.status === 'PROPOSED' ? 'warning' : p.status === 'EXECUTED' ? 'success' : 'neutral'}>{p.status}</Badge>
                  {p.confirmedByName && <span className="text-xs text-ink-muted">bởi {p.confirmedByName}</span>}
                  {p.targetEntity === 'pur.PurchaseRequest' && p.targetId && <Link className="text-xs text-primary underline" to={`/purchase-requests/${p.targetId}`}>Mở đề nghị mua</Link>}
                </li>
              ))}
            </ul>
          </Card>
        )}
        {d.children.length > 0 && (
          <Card>
            <CardHeader title="Giao việc cho agent khác" />
            <ul className="divide-y divide-line text-sm">{d.children.map(c => <li key={c.id} className="flex items-center gap-2 px-4 py-2.5 sm:px-5"><Link className="flex-1 text-primary underline" to={`/ai/os/runs/${c.id}`}>{c.title}</Link><RunStatusBadge status={c.status} /></li>)}</ul>
          </Card>
        )}
      </div>
      <ConfirmDialog open={cancel} onClose={() => setCancel(false)} tone="danger" requireReason title="Hủy lượt chạy" confirmLabel="Hủy lượt chạy"
        message="Các bước chưa chạy sẽ không chạy. Đề xuất đang chờ của lượt chạy hết hiệu lực."
        onConfirm={async reason => { await aiosApi.cancelRun(r.id, reason); toast.success('Đã hủy.'); void qc.invalidateQueries({ queryKey: ['aios'] }); }} />
      <FeedbackDialog run={d} open={feedback} onClose={() => setFeedback(false)} />
    </>
  );
}
