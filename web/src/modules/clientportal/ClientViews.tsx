import { useState, type FormEvent } from 'react';
import { CheckCircle2, Download, KeyRound, MessageSquare, ShieldCheck, Table2, BarChart3 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, Field, Input, Modal, Select, Textarea } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { fmtDate, fmtDateTime, fmtPercent } from '../../utils/format';
import type {
  ActivityDto, ApprovalDto, MilestoneDto, ProgressDto, ReportDto, ThreadDto, ThreadInput,
} from '../../types/clientportal';
import { DAY, day, errText, ganttRange } from './util';
import {
  activityActionLabel, approvalStatus, historyActionLabel, label, milestoneStatus, milestoneTypeLabel, reportTypeLabel,
  requestTypeLabel, targetTypeLabel, threadKindLabel, threadStatus, wbsState,
} from './labels';

/**
 * Planned vs confirmed progress. Each row: a planned bar (grey) from planned start to end, filled with the confirmed progress (blue);
 * the state is always written as text next to it. A table view carries the same numbers.
 */
export function ProgressGantt({ progress, maxLevel = 3 }: { progress: ProgressDto; maxLevel?: number }) {
  const [table, setTable] = useState(false);
  const items = progress.items.filter(i => i.level <= maxLevel);
  const range = ganttRange(items, progress.summary.asOf);
  const pos = (d: string) => (range ? ((day(d) - range.start) / (range.end - range.start)) * 100 : 0);
  const today = range ? pos(progress.summary.asOf) : null;
  return (
    <Card data-testid="cpt-gantt">
      <CardHeader title="Tiến độ theo hạng mục" subtitle={`Số liệu đến ngày ${fmtDate(progress.summary.asOf)}. Thanh xám: thời gian kế hoạch; phần xanh: khối lượng đã xác nhận.`}
        actions={<Button size="sm" variant="secondary" icon={table ? <BarChart3 className="h-4 w-4" /> : <Table2 className="h-4 w-4" />} onClick={() => setTable(t => !t)}>
          {table ? 'Xem dạng biểu đồ' : 'Xem dạng bảng'}</Button>} />
      {items.length === 0 ? <EmptyState title="Chưa có hạng mục tiến độ được công bố" /> : table || !range ? (
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="cpt-progress-table">
            <caption className="sr-only">Tiến độ kế hoạch và thực tế theo hạng mục</caption>
            <thead><tr className="border-b border-line text-left text-ink-muted">
              <th scope="col" className="px-4 py-2 font-medium">Hạng mục</th><th scope="col" className="px-3 py-2 font-medium">Kế hoạch</th>
              <th scope="col" className="px-3 py-2 text-right font-medium">KH đến nay</th><th scope="col" className="px-3 py-2 text-right font-medium">Thực tế</th>
              <th scope="col" className="px-4 py-2 font-medium">Tình trạng</th></tr></thead>
            <tbody>{items.map(i => (
              <tr key={i.id} className="border-b border-line last:border-0">
                <td className="px-4 py-2" style={{ paddingLeft: `${1 + (i.level - 1) * 1}rem` }}><span className="text-ink-muted">{i.wbsCode}</span> {i.wbsName}</td>
                <td className="whitespace-nowrap px-3 py-2">{fmtDate(i.plannedStart)} – {fmtDate(i.plannedEnd)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtPercent(i.plannedPercent)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtPercent(i.actualPercent)}</td>
                <td className="px-4 py-2"><LabelBadge map={wbsState} status={i.state} /></td>
              </tr>))}</tbody>
          </table>
        </div>
      ) : (
        <div className="px-4 pb-4 sm:px-5">
          <div className="mb-2 flex justify-between text-xs text-ink-muted" aria-hidden>
            <span>{fmtDate(new Date(range.start * DAY).toISOString().slice(0, 10))}</span><span>{fmtDate(new Date((range.end - 1) * DAY).toISOString().slice(0, 10))}</span>
          </div>
          <ul className="space-y-2">
            {items.map(i => {
              const has = i.plannedStart && i.plannedEnd;
              const left = has ? pos(i.plannedStart!) : 0;
              const width = has ? Math.max(pos(i.plannedEnd!) + 100 / (range.end - range.start) - left, 0.8) : 0;
              const text = `${i.wbsCode} ${i.wbsName}: kế hoạch ${fmtDate(i.plannedStart)} – ${fmtDate(i.plannedEnd)}, kế hoạch đến nay ${fmtPercent(i.plannedPercent)}, thực tế ${fmtPercent(i.actualPercent)}, ${wbsState[i.state]?.label ?? i.state}`;
              return (
                <li key={i.id} className="grid grid-cols-1 items-center gap-1 sm:grid-cols-[minmax(10rem,16rem)_1fr_auto] sm:gap-3">
                  <span className="truncate text-sm" style={{ paddingLeft: `${(i.level - 1) * 0.75}rem` }} title={`${i.wbsCode} ${i.wbsName}`}>
                    <span className="text-ink-muted">{i.wbsCode}</span> {i.wbsName}</span>
                  <div className="relative h-5 rounded bg-canvas" role="img" aria-label={text} title={text}>
                    {today != null && <span className="absolute inset-y-0 w-0.5 bg-ink-muted/50" style={{ left: `${today}%` }} aria-hidden />}
                    {has && (
                      <span className="absolute inset-y-1 overflow-hidden rounded bg-slate-300" style={{ left: `${left}%`, width: `${width}%` }}>
                        <span className="block h-full rounded bg-[#257de0]" style={{ width: `${Math.min(100, Math.max(0, i.actualPercent))}%` }} />
                      </span>)}
                  </div>
                  <span className="flex items-center gap-2 text-xs sm:justify-end">
                    <span className="tabular-nums">{fmtPercent(i.actualPercent)}</span><LabelBadge map={wbsState} status={i.state} />
                  </span>
                </li>);
            })}
          </ul>
          <p className="mt-3 flex flex-wrap gap-4 text-xs text-ink-muted">
            <span className="inline-flex items-center gap-1.5"><span className="h-2.5 w-4 rounded bg-slate-300" aria-hidden />Thời gian kế hoạch</span>
            <span className="inline-flex items-center gap-1.5"><span className="h-2.5 w-4 rounded bg-[#257de0]" aria-hidden />Khối lượng đã xác nhận</span>
            <span className="inline-flex items-center gap-1.5"><span className="h-3 w-0.5 bg-ink-muted/50" aria-hidden />Ngày số liệu</span>
          </p>
        </div>
      )}
    </Card>
  );
}

export function MilestoneList({ items }: { items: MilestoneDto[] }) {
  if (!items.length) return <EmptyState title="Chưa có mốc nào được công bố" />;
  return (
    <ul className="divide-y divide-line" data-testid="cpt-milestones">
      {items.map(m => (
        <li key={m.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 sm:px-5">
          <div className="min-w-0">
            <p className="font-medium">{m.name}</p>
            <p className="text-xs text-ink-muted">{label(milestoneTypeLabel, m.type)}{m.wbsName ? ` · ${m.wbsName}` : ''} · Kế hoạch {fmtDate(m.plannedDate)}
              {m.actualDate ? ` · Thực tế ${fmtDate(m.actualDate)}` : ''}</p>
          </div>
          <span className="flex items-center gap-2">
            {m.confirmationStatus === 'APPROVED' && <Badge tone="success"><CheckCircle2 className="mr-1 h-3.5 w-3.5" aria-hidden />CĐT đã xác nhận</Badge>}
            {m.confirmationStatus === 'PENDING' && <Badge tone="warning">Chờ CĐT xác nhận</Badge>}
            <LabelBadge map={milestoneStatus} status={m.status} />
          </span>
        </li>))}
    </ul>
  );
}

// ------------------------------------------------------------------ approvals
export function ApprovalDetail({ a, onDownload }: { a: ApprovalDto; onDownload?: (publicationId: number, versionNo: number | null, fileName: string | null) => void }) {
  const h = a.header;
  const current = a.items.filter(i => i.round === h.round);
  return (
    <div className="space-y-4" data-testid="cpt-approval-detail">
      <div className="flex flex-wrap items-center gap-2">
        <Badge>{h.approvalNo}</Badge><LabelBadge map={approvalStatus} status={h.status} /><span className="text-sm text-ink-muted">{label(requestTypeLabel, h.requestType)} · Lần {h.round}</span>
        {h.dueDate && <span className="text-sm text-ink-muted">· Hạn {fmtDate(h.dueDate)}</span>}
      </div>
      {a.description && <p className="whitespace-pre-line text-sm">{a.description}</p>}
      {h.milestoneName && <p className="text-sm">Mốc cần xác nhận: <strong>{h.milestoneName}</strong></p>}
      {current.length > 0 && (
        <div>
          <h3 className="mb-2 text-sm font-semibold">Hồ sơ trình (lần {h.round})</h3>
          <ul className="divide-y divide-line rounded-lg border border-line">
            {current.map(i => (
              <li key={`${i.publicationId}-${i.round}`} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
                <span className="min-w-0"><span className="block truncate font-medium">{i.title}</span>
                  <span className="text-xs text-ink-muted">{i.documentNo}{i.versionNo ? ` · Phiên bản ${i.versionNo}` : ''}{i.fileName ? ` · ${i.fileName}` : ''}</span></span>
                {onDownload && <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} onClick={() => onDownload(i.publicationId, i.versionNo, i.fileName)}
                  aria-label={`Tải ${i.title}`}>Tải</Button>}
              </li>))}
          </ul>
        </div>)}
      <div>
        <h3 className="mb-2 text-sm font-semibold">Lịch sử</h3>
        <ol className="space-y-2" data-testid="cpt-approval-history">
          {a.history.map(x => (
            <li key={x.id} className="rounded-lg border border-line px-3 py-2 text-sm">
              <div className="flex flex-wrap items-center gap-2">
                <strong>{label(historyActionLabel, x.action)}</strong>
                <span className="text-ink-muted">· {x.actorSide === 'CLIENT' ? 'Chủ đầu tư' : 'Nhà thầu'}{x.actorName ? ` – ${x.actorName}` : ''} · Lần {x.round} · {fmtDateTime(x.createdAt)}</span>
                {x.reauthenticated && <Badge tone="success"><ShieldCheck className="mr-1 h-3.5 w-3.5" aria-hidden />Đã xác thực lại</Badge>}
              </div>
              {x.comment && <p className="mt-1 whitespace-pre-line">{x.comment}</p>}
            </li>))}
        </ol>
      </div>
    </div>
  );
}

/**
 * Investor decision. The account must type its password again (re-authentication); the server checks it, locks the account after
 * repeated failures and records the decision with "re-authenticated" in the history and the audit log.
 */
export function DecisionDialog({ open, title, onClose, onSubmit }: {
  open: boolean; title: string; onClose: () => void;
  onSubmit: (i: { action: 'APPROVE' | 'REJECT' | 'REQUEST_INFO'; comment: string; password: string }) => Promise<unknown>;
}) {
  const [action, setAction] = useState<'APPROVE' | 'REJECT' | 'REQUEST_INFO'>('APPROVE');
  const [comment, setComment] = useState('');
  const [password, setPassword] = useState('');
  const [err, setErr] = useState<{ comment?: string; password?: string; form?: string }>({});
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const v: typeof err = {};
    if (action !== 'APPROVE' && !comment.trim()) v.comment = 'Vui lòng nêu lý do / nội dung cần bổ sung.';
    if (!password) v.password = 'Nhập mật khẩu để xác nhận quyết định.';
    setErr(v);
    if (Object.keys(v).length) return;
    setBusy(true);
    try { await onSubmit({ action, comment: comment.trim(), password }); }
    catch (ex) { setPassword(''); setErr({ form: errText(ex) }); }
    finally { setBusy(false); }
  };
  const verb = action === 'APPROVE' ? 'Phê duyệt' : action === 'REJECT' ? 'Từ chối' : 'Yêu cầu bổ sung';
  return (
    <Modal open={open} onClose={onClose} title="Quyết định phê duyệt" description={title}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        <Button type="submit" form="cpt-decision" loading={busy} variant={action === 'REJECT' ? 'danger' : 'primary'} icon={<KeyRound className="h-4 w-4" />}>{verb}</Button></>}>
      <form id="cpt-decision" onSubmit={submit} className="space-y-4" noValidate>
        {err.form && <Alert tone="danger">{err.form}</Alert>}
        <fieldset>
          <legend className="mb-2 text-sm font-medium">Quyết định</legend>
          <div className="flex flex-wrap gap-2">
            {(['APPROVE', 'REQUEST_INFO', 'REJECT'] as const).map(k => (
              <label key={k} className="flex min-h-11 cursor-pointer items-center gap-2 rounded-lg border border-line px-3 text-sm has-[:checked]:border-primary has-[:checked]:bg-primary/5">
                <input type="radio" name="cpt-action" value={k} checked={action === k} onChange={() => setAction(k)} />
                {k === 'APPROVE' ? 'Phê duyệt' : k === 'REJECT' ? 'Từ chối' : 'Yêu cầu bổ sung'}
              </label>))}
          </div>
        </fieldset>
        <Field label={action === 'APPROVE' ? 'Ý kiến (không bắt buộc)' : 'Lý do / nội dung cần bổ sung'} required={action !== 'APPROVE'} error={err.comment}>
          <Textarea value={comment} onChange={e => setComment(e.target.value)} maxLength={2000} rows={3} />
        </Field>
        <Field label="Mật khẩu của bạn" required error={err.password} hint="Quyết định được ghi nhận kèm xác thực lại và lưu vết kiểm toán.">
          <Input type="password" autoComplete="current-password" value={password} onChange={e => setPassword(e.target.value)} />
        </Field>
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ threads
export function ThreadView({ t, canReply, onReply, onClose }: { t: ThreadDto; canReply: boolean; onReply: (body: string) => Promise<unknown>; onClose?: () => Promise<unknown> }) {
  const [body, setBody] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const h = t.header;
  const send = async (e: FormEvent) => {
    e.preventDefault();
    if (!body.trim()) { setErr('Nhập nội dung trả lời.'); return; }
    setBusy(true); setErr(undefined);
    try { await onReply(body.trim()); setBody(''); } catch (ex) { setErr(errText(ex)); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-3" data-testid="cpt-thread">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <Badge>{label(threadKindLabel, h.kind)}</Badge><LabelBadge map={threadStatus} status={h.status} />
        <span className="text-ink-muted">{label(targetTypeLabel, h.targetType)}{h.targetLabel ? `: ${h.targetLabel}` : ''}</span>
      </div>
      <ol className="space-y-2">
        {t.messages.map(m => (
          <li key={m.id} className={`max-w-[90%] rounded-xl px-3 py-2 text-sm ${m.authorSide === 'CLIENT' ? 'ml-auto bg-primary/10' : 'bg-canvas'}`}>
            <p className="mb-0.5 text-xs text-ink-muted">{m.authorSide === 'CLIENT' ? 'Chủ đầu tư' : 'Nhà thầu'}{m.authorName ? ` – ${m.authorName}` : ''} · {fmtDateTime(m.createdAt)}</p>
            <p className="whitespace-pre-line">{m.body}</p>
          </li>))}
      </ol>
      {h.status !== 'CLOSED' && canReply && (
        <form onSubmit={send} className="space-y-2" noValidate>
          <Field label="Trả lời" error={err}><Textarea value={body} onChange={e => setBody(e.target.value)} rows={3} maxLength={4000} /></Field>
          <div className="flex justify-end gap-2">
            {onClose && <Button type="button" variant="secondary" onClick={() => onClose().catch(ex => setErr(errText(ex)))}>Đóng trao đổi</Button>}
            <Button type="submit" loading={busy} icon={<MessageSquare className="h-4 w-4" />}>Gửi</Button>
          </div>
        </form>)}
    </div>
  );
}

export function NewThreadDialog({ open, onClose, onSubmit, target }: {
  open: boolean; onClose: () => void; onSubmit: (i: ThreadInput) => Promise<unknown>; target?: { type: string; id: number; label: string };
}) {
  const [kind, setKind] = useState('COMMENT');
  const [subject, setSubject] = useState('');
  const [body, setBody] = useState('');
  const [err, setErr] = useState<{ subject?: string; body?: string; form?: string }>({});
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const v: typeof err = {};
    if (!subject.trim()) v.subject = 'Nhập tiêu đề.';
    if (!body.trim()) v.body = 'Nhập nội dung.';
    setErr(v);
    if (Object.keys(v).length) return;
    setBusy(true);
    try { await onSubmit({ kind, subject: subject.trim(), body: body.trim(), targetType: target?.type ?? 'PROJECT', targetId: target?.id ?? null }); }
    catch (ex) { setErr({ form: errText(ex) }); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Tạo trao đổi" description={target ? `Về: ${target.label}` : 'Về dự án'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-new-thread" loading={busy}>Gửi</Button></>}>
      <form id="cpt-new-thread" onSubmit={submit} className="space-y-4" noValidate>
        {err.form && <Alert tone="danger">{err.form}</Alert>}
        <Field label="Loại"><Select value={kind} onChange={e => setKind(e.target.value)}>
          {Object.entries(threadKindLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tiêu đề" required error={err.subject}><Input value={subject} onChange={e => setSubject(e.target.value)} maxLength={300} /></Field>
        <Field label="Nội dung" required error={err.body}><Textarea value={body} onChange={e => setBody(e.target.value)} rows={4} maxLength={4000} /></Field>
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ reports & activity
export function ReportView({ r }: { r: ReportDto }) {
  const s = r.snapshot;
  return (
    <div className="space-y-4" data-testid="cpt-report">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <Badge>{r.header.reportNo}</Badge><span>{label(reportTypeLabel, r.header.reportType)} · {fmtDate(r.header.periodFrom)} – {fmtDate(r.header.periodTo)}</span>
        {r.header.publishedAt && <span className="text-ink-muted">· Công bố {fmtDateTime(r.header.publishedAt)}</span>}
      </div>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        {[['Thực tế', fmtPercent(s.actualPercent)], ['Kế hoạch', fmtPercent(s.plannedPercent)], ['Vấn đề còn mở', String(s.issuesOpen)], ['Nghiệm thu đã duyệt', String(s.acceptancesApproved)]]
          .map(([k, v]) => <div key={k} className="rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{k}</dt><dd className="text-lg font-semibold tabular-nums">{v}</dd></div>)}
      </dl>
      <section><h3 className="mb-1 text-sm font-semibold">Tóm tắt</h3><p className="whitespace-pre-line text-sm">{r.summary}</p></section>
      {r.nextSteps && <section><h3 className="mb-1 text-sm font-semibold">Kế hoạch kỳ tới</h3><p className="whitespace-pre-line text-sm">{r.nextSteps}</p></section>}
      {s.delayed.length > 0 && (
        <section><h3 className="mb-1 text-sm font-semibold">Hạng mục chậm</h3>
          <ul className="list-disc pl-5 text-sm">{s.delayed.map(d => <li key={d.id}>{d.wbsCode} {d.wbsName}: thực tế {fmtPercent(d.actualPercent)} / kế hoạch {fmtPercent(d.plannedPercent)}</li>)}</ul></section>)}
      {s.milestones.length > 0 && <section><h3 className="mb-1 text-sm font-semibold">Mốc</h3><MilestoneList items={s.milestones} /></section>}
      <p className="text-xs text-ink-muted">Số liệu chốt tại ngày {fmtDate(s.asOf)} khi công bố; báo cáo không thay đổi theo số liệu sau đó.</p>
    </div>
  );
}

export function ActivityList({ items }: { items: ActivityDto[] }) {
  if (!items.length) return <EmptyState title="Chưa có hoạt động" />;
  return (
    <ul className="divide-y divide-line" data-testid="cpt-activity">
      {items.map(a => (
        <li key={a.id} className="flex flex-wrap justify-between gap-2 px-4 py-2.5 text-sm sm:px-5">
          <span className="min-w-0"><strong>{label(activityActionLabel, a.action)}</strong>{a.detail ? ` – ${a.detail}` : ''}
            <span className="block text-xs text-ink-muted">{a.side === 'CLIENT' ? 'Chủ đầu tư' : 'Nhà thầu'}{a.userName ? ` · ${a.userName}` : ''}</span></span>
          <time className="text-xs text-ink-muted" dateTime={a.createdAt}>{fmtDateTime(a.createdAt)}</time>
        </li>))}
    </ul>
  );
}
