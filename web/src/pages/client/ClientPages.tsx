import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, Navigate, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Box, ChevronDown, ChevronRight, Download, FileCheck2, FileText, Image as ImageIcon, MessageSquare, Plus, Send, Sparkles, Upload } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, ProgressBar, Select, Tabs, Textarea, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { LabelBadge } from '../../components/StatusBadge';
import { clientApi } from '../../services/clientPortalApi';
import { http } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import { ChangePasswordForm, SecurityLinkCard } from '../account/MePage';
import type { AskResult, BimPublicationDto, ClientDocumentDto, ClientOverview, PhotoDto, ThreadInput } from '../../types/clientportal';
import { fmtDate, fmtDateTime, fmtFileSize, fmtMoney, fmtPercent } from '../../utils/format';
import {
  ActivityList, ApprovalDetail, DecisionDialog, MilestoneList, NewThreadDialog, ProgressGantt, ReportView, ThreadView,
} from '../../modules/clientportal/ClientViews';
import { errText } from '../../modules/clientportal/util';
import {
  acceptanceStatus, accessRoleShort, approvalStatus, docCategoryLabel, issueSeverity, issueStatus, label, reportTypeLabel, requestTypeLabel,
  threadKindLabel, threadStatus,
} from '../../modules/clientportal/labels';

// ------------------------------------------------------------------ project list
export function ClientHomePage() {
  const q = useQuery({ queryKey: ['cpt-me'], queryFn: clientApi.me });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const me = q.data;
  if (me.projects.length === 1) return <Navigate to={`/client/projects/${me.projects[0].projectId}`} replace />;
  return (
    <>
      <PageHeader title="Dự án của tôi" subtitle={me.partnerName} />
      {me.projects.length === 0 ? (
        <EmptyState title="Chưa có dự án nào được chia sẻ" description="Nhà thầu chưa cấp quyền xem dự án cho tài khoản này, hoặc quyền đã hết hạn." />
      ) : (
        <ul className="grid gap-4 md:grid-cols-2" data-testid="cpt-projects">
          {me.projects.map(p => (
            <li key={p.projectId}>
              <Link to={`/client/projects/${p.projectId}`} className="block rounded-xl border border-line bg-surface p-4 shadow-sm hover:border-primary focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
                <div className="flex items-start justify-between gap-2">
                  <div className="min-w-0"><p className="truncate font-semibold">{p.projectName}</p><p className="text-sm text-ink-muted">{p.projectCode}{p.location ? ` · ${p.location}` : ''}</p></div>
                  <Badge>{accessRoleShort[p.accessRole] ?? p.accessRole}</Badge>
                </div>
                {p.actualPercent != null && <div className="mt-3"><div className="mb-1 flex justify-between text-sm"><span className="text-ink-muted">Tiến độ thực tế</span>
                  <span className="font-medium tabular-nums">{fmtPercent(p.actualPercent)}</span></div><ProgressBar value={p.actualPercent} /></div>}
                <p className="mt-3 flex gap-4 text-sm text-ink-muted"><span>{p.pendingApprovals} chờ phê duyệt</span><span>{p.openThreads} trao đổi đang mở</span></p>
              </Link>
            </li>))}
        </ul>)}
    </>
  );
}

export function ClientAccountPage() {
  const me = useAuth(s => s.me);
  return (
    <>
      <PageHeader title="Tài khoản" subtitle={`${me?.userName} · ${me?.email}`} />
      <Card><CardHeader title="Đổi mật khẩu" /><CardBody><ChangePasswordForm /></CardBody></Card>
      <SecurityLinkCard to="/client/security" className="mt-4" />
    </>
  );
}

// ------------------------------------------------------------------ project workspace
const SECTIONS = ['overview', 'progress', 'documents', 'site', 'reports', 'approvals', 'threads', 'models', 'finance', 'assistant', 'activity'] as const;
type Section = typeof SECTIONS[number];

export function ClientProjectPage() {
  const params = useParams();
  const pid = Number(params.pid);
  const section = (SECTIONS as readonly string[]).includes(params.section ?? 'overview') ? (params.section ?? 'overview') as Section : null;
  const nav = useNavigate();
  const q = useQuery({ queryKey: ['cpt-overview', pid], queryFn: () => clientApi.overview(pid), enabled: Number.isFinite(pid) });
  if (!Number.isFinite(pid) || !section) return <Navigate to="/client" replace />;
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const o = q.data;
  const s = o.sections;
  const tabs = [
    { key: 'overview', label: 'Tổng quan' }, ...(s.progress || s.milestones ? [{ key: 'progress', label: 'Tiến độ' }] : []),
    { key: 'documents', label: 'Tài liệu' }, { key: 'site', label: 'Hiện trường' }, { key: 'reports', label: 'Báo cáo' },
    { key: 'approvals', label: 'Phê duyệt', count: o.pendingApprovals.length || undefined }, { key: 'threads', label: 'Trao đổi', count: o.openThreads || undefined },
    { key: 'models', label: 'Mô hình BIM' }, ...(s.finance ? [{ key: 'finance', label: 'Tài chính' }] : []),
    { key: 'assistant', label: 'Trợ lý' }, { key: 'activity', label: 'Lịch sử' },
  ];
  return (
    <>
      <PageHeader title={o.project.projectName}
        meta={<><Badge>{o.project.projectCode}</Badge>{o.project.location && <span className="text-sm text-ink-muted">{o.project.location}</span>}
          <span className="text-sm text-ink-muted">{fmtDate(o.project.startDate)} – {fmtDate(o.project.plannedEndDate)}</span>
          <Badge tone="info">{accessRoleShort[o.project.accessRole] ?? o.project.accessRole}</Badge></>} />
      <div className="mb-4">
        <Tabs idPrefix="cpt" value={section} onChange={k => nav(k === 'overview' ? `/client/projects/${pid}` : `/client/projects/${pid}/${k}`)} items={tabs} />
      </div>
      <div role="tabpanel" id={`cpt-panel-${section}`} aria-labelledby={`cpt-${section}`}>
        {section === 'overview' && <OverviewSection o={o} />}
        {section === 'progress' && <ProgressSection pid={pid} o={o} />}
        {section === 'documents' && <DocumentsSection pid={pid} o={o} />}
        {section === 'site' && <SiteSection pid={pid} />}
        {section === 'reports' && <ReportsSection pid={pid} />}
        {section === 'approvals' && <ApprovalsSection pid={pid} o={o} />}
        {section === 'threads' && <ThreadsSection pid={pid} o={o} />}
        {section === 'models' && <ModelsSection pid={pid} />}
        {section === 'finance' && <FinanceSection pid={pid} />}
        {section === 'assistant' && <AssistantSection pid={pid} />}
        {section === 'activity' && <ActivitySection pid={pid} />}
      </div>
    </>
  );
}

function Kpi({ label: l, value, hint, testid }: { label: string; value: string; hint?: string; testid?: string }) {
  return (
    <div className="rounded-xl border border-line bg-surface p-4" data-testid={testid}>
      <p className="text-sm text-ink-muted">{l}</p><p className="mt-1 text-2xl font-semibold tabular-nums">{value}</p>{hint && <p className="mt-0.5 text-xs text-ink-muted">{hint}</p>}
    </div>
  );
}

function OverviewSection({ o }: { o: ClientOverview }) {
  const pid = o.project.projectId;
  const p = o.progress;
  return (
    <div className="space-y-4" data-testid="cpt-overview">
      {o.welcomeNote && <Alert tone="info">{o.welcomeNote}</Alert>}
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        {p ? <>
          <Kpi testid="cpt-kpi-actual" label="Tiến độ thực tế" value={fmtPercent(p.actualPercent)} hint={`Đến ngày ${fmtDate(p.asOf)}`} />
          <Kpi testid="cpt-kpi-planned" label="Tiến độ kế hoạch" value={fmtPercent(p.plannedPercent)}
            hint={p.variance == null ? 'Chưa có kế hoạch' : p.variance >= 0 ? `Vượt ${fmtPercent(p.variance)}` : `Chậm ${fmtPercent(-p.variance)}`} />
          <Kpi label="Hạng mục chậm" value={String(p.delayedItems)} />
        </> : <Kpi label="Tiến độ" value="—" hint="Nhà thầu chưa công bố" />}
        <Kpi testid="cpt-kpi-approvals" label="Chờ tôi phê duyệt" value={String(o.pendingApprovals.length)} />
      </div>
      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader title="Chờ phê duyệt" actions={<Link className="text-sm text-primary hover:underline" to={`/client/projects/${pid}/approvals`}>Xem tất cả</Link>} />
          {o.pendingApprovals.length === 0 ? <EmptyState title="Không có yêu cầu chờ phê duyệt" /> : (
            <ul className="divide-y divide-line">{o.pendingApprovals.map(a => (
              <li key={a.id} className="flex items-center justify-between gap-2 px-4 py-2.5 text-sm sm:px-5">
                <Link to={`/client/projects/${pid}/approvals?open=${a.id}`} className="min-w-0 hover:underline"><span className="block truncate font-medium">{a.title}</span>
                  <span className="text-xs text-ink-muted">{a.approvalNo} · {label(requestTypeLabel, a.requestType)}{a.dueDate ? ` · Hạn ${fmtDate(a.dueDate)}` : ''}</span></Link>
                <LabelBadge map={approvalStatus} status={a.status} />
              </li>))}</ul>)}
        </Card>
        {o.sections.milestones && (
          <Card><CardHeader title="Mốc sắp tới" />
            <MilestoneList items={o.upcomingMilestones} /></Card>)}
        {o.sections.acceptances && (
          <Card><CardHeader title="Nghiệm thu" />
            <CardBody className="flex gap-6 text-sm"><span><strong className="text-lg tabular-nums">{o.acceptancesApproved}</strong> đã nghiệm thu</span>
              <span><strong className="text-lg tabular-nums">{o.acceptancesPending}</strong> đang chờ</span></CardBody></Card>)}
        <Card>
          <CardHeader title="Vấn đề hiện trường đang mở" actions={<Link className="text-sm text-primary hover:underline" to={`/client/projects/${pid}/site`}>Hiện trường</Link>} />
          {o.openIssues.length === 0 ? <EmptyState title="Không có vấn đề đang mở được công bố" /> : (
            <ul className="divide-y divide-line">{o.openIssues.map(i => (
              <li key={i.publicationId} className="flex items-center justify-between gap-2 px-4 py-2.5 text-sm sm:px-5">
                <span className="min-w-0"><span className="block truncate font-medium">{i.title}</span><span className="text-xs text-ink-muted">{i.issueNo}{i.dueDate ? ` · Hạn xử lý ${fmtDate(i.dueDate)}` : ''}</span></span>
                <LabelBadge map={issueSeverity} status={i.severity} />
              </li>))}</ul>)}
        </Card>
        {o.finance && (
          <Card><CardHeader title="Hợp đồng & thanh toán" actions={<Link className="text-sm text-primary hover:underline" to={`/client/projects/${pid}/finance`}>Chi tiết</Link>} />
            <CardBody><dl className="grid grid-cols-2 gap-3 text-sm">
              <div><dt className="text-ink-muted">Giá trị hợp đồng</dt><dd className="font-semibold tabular-nums">{fmtMoney(o.finance.contractValue)}</dd></div>
              <div><dt className="text-ink-muted">Đã xác nhận thanh toán</dt><dd className="font-semibold tabular-nums">{fmtMoney(o.finance.certifiedTotal)}</dd></div>
              <div><dt className="text-ink-muted">Đã thanh toán</dt><dd className="font-semibold tabular-nums">{fmtMoney(o.finance.receivedTotal)}</dd></div>
              <div><dt className="text-ink-muted">Còn phải thanh toán</dt><dd className="font-semibold tabular-nums">{fmtMoney(o.finance.outstandingTotal)}</dd></div>
            </dl></CardBody></Card>)}
        {o.latestReport && (
          <Card><CardHeader title="Báo cáo mới nhất" />
            <CardBody className="text-sm"><Link className="font-medium text-primary hover:underline" to={`/client/projects/${pid}/reports?open=${o.latestReport.id}`}>{o.latestReport.title}</Link>
              <p className="text-ink-muted">{label(reportTypeLabel, o.latestReport.reportType)} · {fmtDate(o.latestReport.periodFrom)} – {fmtDate(o.latestReport.periodTo)}</p></CardBody></Card>)}
      </div>
      {o.latestPhotos.length > 0 && (
        <Card><CardHeader title="Ảnh hiện trường mới" />
          <ul className="grid grid-cols-2 gap-3 px-4 pb-4 sm:grid-cols-4 sm:px-5">{o.latestPhotos.map(ph => <li key={ph.publicationId}><PhotoTile pid={pid} p={ph} /></li>)}</ul></Card>)}
      <p className="text-xs text-ink-muted">{o.disclaimer}</p>
    </div>
  );
}

/** The record opened in a dialog is kept in ?open= so links (dashboard → approval) and the back button work. */
function useOpenParam(): [number | null, (id: number | null) => void] {
  const [sp, setSp] = useSearchParams();
  const v = Number(sp.get('open'));
  return [Number.isInteger(v) && v > 0 ? v : null, id => setSp(id ? { open: String(id) } : {}, { replace: true })];
}

function ProgressSection({ pid, o }: { pid: number; o: ClientOverview }) {
  const prog = useQuery({ queryKey: ['cpt-progress', pid], queryFn: () => clientApi.progress(pid), enabled: o.sections.progress });
  const ms = useQuery({ queryKey: ['cpt-milestones', pid], queryFn: () => clientApi.milestones(pid), enabled: o.sections.milestones });
  const acc = useQuery({ queryKey: ['cpt-acceptances', pid], queryFn: () => clientApi.acceptances(pid), enabled: o.sections.acceptances });
  return (
    <div className="space-y-4">
      {o.sections.progress && (prog.isLoading ? <PageLoader /> : prog.error || !prog.data ? <ErrorState error={prog.error} onRetry={() => prog.refetch()} /> : <>
        {prog.data.delayed.length > 0 && (
          <Alert tone="warning"><span className="font-medium">{prog.data.delayed.length} hạng mục chậm so với kế hoạch: </span>
            {prog.data.delayed.slice(0, 5).map(d => `${d.wbsName} (thực tế ${fmtPercent(d.actualPercent)} / kế hoạch ${fmtPercent(d.plannedPercent)})`).join('; ')}</Alert>)}
        <ProgressGantt progress={prog.data} />
        <p className="text-xs text-ink-muted">{prog.data.note}</p>
      </>)}
      {o.sections.milestones && (
        <Card><CardHeader title="Mốc tiến độ" />
          {ms.isLoading ? <PageLoader /> : ms.error ? <ErrorState error={ms.error} /> : <MilestoneList items={ms.data ?? []} />}</Card>)}
      {o.sections.acceptances && (
        <Card><CardHeader title="Nghiệm thu với chủ đầu tư" />
          {acc.isLoading ? <PageLoader /> : acc.error ? <ErrorState error={acc.error} /> : !acc.data?.length ? <EmptyState title="Chưa có biên bản nghiệm thu" /> : (
            <ul className="divide-y divide-line" data-testid="cpt-acceptances">{acc.data.map(a => (
              <li key={a.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5 text-sm sm:px-5">
                <span><strong>{a.acceptanceNo}</strong> · {fmtDate(a.acceptanceDate)}{a.milestoneName ? ` · ${a.milestoneName}` : ''}
                  {a.amount != null && <span className="text-ink-muted"> · {fmtMoney(a.amount)}</span>}</span>
                <LabelBadge map={acceptanceStatus} status={a.status} />
              </li>))}</ul>)}
        </Card>)}
    </div>
  );
}

// ------------------------------------------------------------------ documents
function DocumentsSection({ pid, o }: { pid: number; o: ClientOverview }) {
  const qc = useQueryClient();
  const [category, setCategory] = useState('');
  const [search, setSearch] = useState('');
  const [open, setOpen] = useState<number | null>(null);
  const [upload, setUpload] = useState(false);
  const [comment, setComment] = useState<ClientDocumentDto | null>(null);
  const q = useQuery({ queryKey: ['cpt-documents', pid, category, search], queryFn: () => clientApi.documents(pid, { category: category || undefined, search: search || undefined }) });
  const download = (d: ClientDocumentDto, v: { versionNo: number; fileName: string }) =>
    clientApi.download(pid, d.publicationId, v.versionNo, v.fileName).catch(e => toast.error(errText(e)));
  return (
    <Card>
      <CardHeader title="Tài liệu dự án" subtitle="Chỉ gồm tài liệu và phiên bản nhà thầu đã công bố cho chủ đầu tư."
        actions={o.sections.canUpload && <Button size="sm" icon={<Upload className="h-4 w-4" />} onClick={() => setUpload(true)}>Gửi tài liệu</Button>} />
      <div className="flex flex-wrap items-end gap-3 px-4 pb-3 sm:px-5">
        <Field label="Nhóm tài liệu"><Select value={category} onChange={e => setCategory(e.target.value)}>
          <option value="">Tất cả</option>{Object.entries(docCategoryLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Tìm kiếm"><Input value={search} onChange={e => setSearch(e.target.value)} placeholder="Số hoặc tên tài liệu" /></Field>
      </div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.length ? <EmptyState title="Chưa có tài liệu được công bố" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-documents">
          {q.data.map(d => {
            const expanded = open === d.publicationId;
            const latest = d.versions[0];
            return (
              <li key={d.publicationId} className="px-4 py-3 sm:px-5">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <button type="button" className="flex min-w-0 items-start gap-2 text-left" aria-expanded={expanded} onClick={() => setOpen(expanded ? null : d.publicationId)}>
                    {expanded ? <ChevronDown className="mt-0.5 h-4 w-4 shrink-0" aria-hidden /> : <ChevronRight className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />}
                    <span className="min-w-0"><span className="block truncate font-medium">{d.title}</span>
                      <span className="text-xs text-ink-muted">{d.documentNo} · {label(docCategoryLabel, d.category)} · {d.versions.length} phiên bản{d.origin === 'CLIENT' ? ' · Do chủ đầu tư gửi' : ''}</span></span>
                  </button>
                  <span className="flex gap-2">
                    {o.sections.canComment && <Button size="sm" variant="secondary" icon={<MessageSquare className="h-4 w-4" />} onClick={() => setComment(d)}>Góp ý</Button>}
                    {latest && <Button size="sm" variant="secondary" icon={<Download className="h-4 w-4" />} aria-label={`Tải ${d.title} phiên bản ${latest.versionNo}`} onClick={() => download(d, latest)}>Tải</Button>}
                  </span>
                </div>
                {expanded && (
                  <ul className="mt-2 space-y-1 pl-6 text-sm" aria-label={`Phiên bản của ${d.title}`}>
                    {d.versions.map(v => (
                      <li key={v.versionNo} className="flex flex-wrap items-center justify-between gap-2 rounded-lg bg-canvas px-3 py-2">
                        <span><strong>Phiên bản {v.versionNo}</strong> · {v.fileName} · {fmtFileSize(v.fileSize)} · công bố {fmtDateTime(v.publishedAt)}
                          {(v.changeNote || v.note) && <span className="block text-xs text-ink-muted">{v.note ?? v.changeNote}</span>}</span>
                        <Button size="sm" variant="ghost" icon={<Download className="h-4 w-4" />} aria-label={`Tải phiên bản ${v.versionNo}`} onClick={() => download(d, v)}>Tải</Button>
                      </li>))}
                  </ul>)}
              </li>);
          })}
        </ul>)}
      {upload && <UploadDialog pid={pid} onClose={() => setUpload(false)} onDone={() => { setUpload(false); qc.invalidateQueries({ queryKey: ['cpt-documents', pid] }); }} />}
      {comment && <NewThreadDialog open onClose={() => setComment(null)} target={{ type: 'PUBLICATION', id: comment.publicationId, label: comment.title }}
        onSubmit={async i => { await clientApi.createThread(pid, i); toast.success('Đã gửi góp ý cho nhà thầu.'); setComment(null); qc.invalidateQueries({ queryKey: ['cpt-threads', pid] }); }} />}
    </Card>
  );
}

function UploadDialog({ pid, onClose, onDone }: { pid: number; onClose: () => void; onDone: () => void }) {
  const [file, setFile] = useState<File | null>(null);
  const [title, setTitle] = useState('');
  const [category, setCategory] = useState('OTHER');
  const [note, setNote] = useState('');
  const [err, setErr] = useState<{ file?: string; title?: string; form?: string }>({});
  const [busy, setBusy] = useState(false);
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const v: typeof err = {};
    if (!file) v.file = 'Chọn tệp cần gửi.';
    if (!title.trim()) v.title = 'Nhập tên tài liệu.';
    setErr(v);
    if (Object.keys(v).length) return;
    setBusy(true);
    try { await clientApi.upload(pid, { file: file!, title: title.trim(), category, note: note.trim() || undefined }); toast.success('Đã gửi tài liệu cho nhà thầu.'); onDone(); }
    catch (ex) { setErr({ form: errText(ex) }); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Gửi tài liệu cho nhà thầu" description="Tài liệu được lưu vào hồ sơ dự án và hiển thị trong cổng với nguồn “Do chủ đầu tư gửi”."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button type="submit" form="cpt-upload" loading={busy}>Gửi</Button></>}>
      <form id="cpt-upload" onSubmit={submit} className="space-y-4" noValidate>
        {err.form && <Alert tone="danger">{err.form}</Alert>}
        <Field label="Tệp" required error={err.file}><Input type="file" onChange={e => setFile(e.target.files?.[0] ?? null)} /></Field>
        <Field label="Tên tài liệu" required error={err.title}><Input value={title} onChange={e => setTitle(e.target.value)} maxLength={300} /></Field>
        <Field label="Nhóm"><Select value={category} onChange={e => setCategory(e.target.value)}>{Object.entries(docCategoryLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Ghi chú"><Textarea value={note} onChange={e => setNote(e.target.value)} maxLength={1000} rows={2} /></Field>
      </form>
    </Modal>
  );
}

// ------------------------------------------------------------------ site: photos + issues
function PhotoTile({ pid, p }: { pid: number; p: PhotoDto }) {
  const [url, setUrl] = useState<string>();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let live = true; let u: string | undefined;
    http.blob(clientApi.fileUrl(pid, p.publicationId)).then(b => { u = URL.createObjectURL(b); if (live) setUrl(u); }).catch(() => live && setFailed(true));
    return () => { live = false; if (u) URL.revokeObjectURL(u); };
  }, [pid, p.publicationId]);
  return (
    <figure className="overflow-hidden rounded-lg border border-line bg-surface">
      <div className="flex aspect-[4/3] items-center justify-center bg-canvas">
        {url ? <img src={url} alt={p.caption ?? p.title} className="h-full w-full object-cover" /> : failed ? <ImageIcon className="h-6 w-6 text-ink-muted" aria-label="Không tải được ảnh" /> : <span className="text-xs text-ink-muted">Đang tải…</span>}
      </div>
      <figcaption className="px-2 py-1.5 text-xs"><span className="block truncate font-medium">{p.title}</span>
        <span className="text-ink-muted">{fmtDateTime(p.takenAt ?? p.publishedAt)}{p.wbsName ? ` · ${p.wbsName}` : ''}</span></figcaption>
    </figure>
  );
}

function SiteSection({ pid }: { pid: number }) {
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const photos = useQuery({ queryKey: ['cpt-photos', pid, from, to], queryFn: () => clientApi.photos(pid, { from: from || undefined, to: to || undefined }) });
  const issues = useQuery({ queryKey: ['cpt-issues', pid], queryFn: () => clientApi.issues(pid) });
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Ảnh hiện trường" />
        <div className="flex flex-wrap gap-3 px-4 pb-3 sm:px-5">
          <Field label="Từ ngày"><Input type="date" value={from} onChange={e => setFrom(e.target.value)} /></Field>
          <Field label="Đến ngày"><Input type="date" value={to} onChange={e => setTo(e.target.value)} /></Field>
        </div>
        {photos.isLoading ? <PageLoader /> : photos.error ? <ErrorState error={photos.error} /> : !photos.data?.length ? <EmptyState title="Chưa có ảnh được công bố" /> : (
          <ul className="grid grid-cols-2 gap-3 px-4 pb-4 sm:grid-cols-3 sm:px-5 lg:grid-cols-4" data-testid="cpt-photos">
            {photos.data.map(p => <li key={p.publicationId}><PhotoTile pid={pid} p={p} /></li>)}</ul>)}
      </Card>
      <Card>
        <CardHeader title="Vấn đề hiện trường" subtitle="Các vấn đề nhà thầu công bố và tình trạng xử lý." />
        {issues.isLoading ? <PageLoader /> : issues.error ? <ErrorState error={issues.error} /> : !issues.data?.length ? <EmptyState title="Chưa có vấn đề được công bố" /> : (
          <ul className="divide-y divide-line" data-testid="cpt-issues">{issues.data.map(i => (
            <li key={i.publicationId} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
              <span className="min-w-0"><span className="block font-medium"><AlertTriangle className="mr-1 inline h-4 w-4 text-warning" aria-hidden />{i.title}</span>
                <span className="text-xs text-ink-muted">{i.issueNo} · Phát hiện {fmtDate(i.observedAt)}{i.location ? ` · ${i.location}` : ''}{i.dueDate ? ` · Hạn ${fmtDate(i.dueDate)}` : ''}</span>
                {i.note && <span className="block text-xs">{i.note}</span>}</span>
              <span className="flex gap-2"><LabelBadge map={issueSeverity} status={i.severity} /><LabelBadge map={issueStatus} status={i.status} /></span>
            </li>))}</ul>)}
      </Card>
    </div>
  );
}

// ------------------------------------------------------------------ reports
function ReportsSection({ pid }: { pid: number }) {
  const [openId, setOpen] = useOpenParam();
  const q = useQuery({ queryKey: ['cpt-reports', pid], queryFn: () => clientApi.reports(pid) });
  const r = useQuery({ queryKey: ['cpt-report', pid, openId], queryFn: () => clientApi.report(pid, openId!), enabled: openId != null });
  return (
    <Card>
      <CardHeader title="Báo cáo tuần / tháng" />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Chưa có báo cáo được công bố" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-reports">{q.data.map(x => (
          <li key={x.id}><button type="button" className="flex w-full items-center justify-between gap-2 px-4 py-3 text-left text-sm hover:bg-canvas sm:px-5" onClick={() => setOpen(x.id)}>
            <span className="min-w-0"><span className="block font-medium"><FileText className="mr-1 inline h-4 w-4" aria-hidden />{x.title}</span>
              <span className="text-xs text-ink-muted">{x.reportNo} · {label(reportTypeLabel, x.reportType)} · {fmtDate(x.periodFrom)} – {fmtDate(x.periodTo)}</span></span>
            <span className="text-xs text-ink-muted">{fmtDateTime(x.publishedAt)}</span>
          </button></li>))}</ul>)}
      {openId != null && (
        <Modal open size="lg" onClose={() => setOpen(null)} title={r.data?.header.title ?? 'Báo cáo'}>
          {r.isLoading ? <PageLoader /> : r.error || !r.data ? <ErrorState error={r.error} /> : <ReportView r={r.data} />}
        </Modal>)}
    </Card>
  );
}

// ------------------------------------------------------------------ approvals
function ApprovalsSection({ pid, o }: { pid: number; o: ClientOverview }) {
  const qc = useQueryClient();
  const [status, setStatus] = useState('');
  const [openId, setOpen] = useOpenParam();
  const [deciding, setDeciding] = useState(false);
  const q = useQuery({ queryKey: ['cpt-approvals', pid, status], queryFn: () => clientApi.approvals(pid, status || undefined) });
  const a = useQuery({ queryKey: ['cpt-approval', pid, openId], queryFn: () => clientApi.approval(pid, openId!), enabled: openId != null });
  return (
    <Card>
      <CardHeader title="Yêu cầu phê duyệt" subtitle={o.sections.canApprove ? 'Mỗi quyết định cần nhập lại mật khẩu và được lưu vết.' : 'Tài khoản của bạn chỉ được xem; người phê duyệt do nhà thầu cấp quyền.'} />
      <div className="px-4 pb-3 sm:px-5"><Field label="Trạng thái"><Select value={status} onChange={e => setStatus(e.target.value)}>
        <option value="">Tất cả</option>{Object.entries(approvalStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Không có yêu cầu phê duyệt" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-approvals">{q.data.map(x => (
          <li key={x.id}><button type="button" className="flex w-full flex-wrap items-center justify-between gap-2 px-4 py-3 text-left text-sm hover:bg-canvas sm:px-5" onClick={() => setOpen(x.id)}>
            <span className="min-w-0"><span className="block font-medium"><FileCheck2 className="mr-1 inline h-4 w-4" aria-hidden />{x.title}</span>
              <span className="text-xs text-ink-muted">{x.approvalNo} · {label(requestTypeLabel, x.requestType)} · Lần {x.round} · Trình {fmtDate(x.submittedAt)}{x.dueDate ? ` · Hạn ${fmtDate(x.dueDate)}` : ''}</span></span>
            <LabelBadge map={approvalStatus} status={x.status} />
          </button></li>))}</ul>)}
      {openId != null && (
        <Modal open size="lg" onClose={() => setOpen(null)} title={a.data?.header.title ?? 'Yêu cầu phê duyệt'}
          footer={a.data && o.sections.canApprove && a.data.header.status === 'PENDING'
            ? <Button onClick={() => setDeciding(true)}>Ra quyết định</Button> : undefined}>
          {a.isLoading ? <PageLoader /> : a.error || !a.data ? <ErrorState error={a.error} /> : (
            <ApprovalDetail a={a.data} onDownload={(id, v, n) => clientApi.download(pid, id, v ?? undefined, n ?? undefined).catch(e => toast.error(errText(e)))} />)}
        </Modal>)}
      {deciding && a.data && (
        <DecisionDialog open title={`${a.data.header.approvalNo} – ${a.data.header.title}`} onClose={() => setDeciding(false)}
          onSubmit={async i => {
            const r = await clientApi.decide(pid, a.data!.header.id, i);
            qc.setQueryData(['cpt-approval', pid, openId], r);
            qc.invalidateQueries({ queryKey: ['cpt-approvals', pid] }); qc.invalidateQueries({ queryKey: ['cpt-overview', pid] });
            toast.success(`Đã ghi nhận quyết định: ${approvalStatus[r.header.status]?.label ?? r.header.status}.`);
            setDeciding(false);
          }} />)}
    </Card>
  );
}

// ------------------------------------------------------------------ threads
function ThreadsSection({ pid, o }: { pid: number; o: ClientOverview }) {
  const qc = useQueryClient();
  const [status, setStatus] = useState('');
  const [openId, setOpen] = useOpenParam();
  const [create, setCreate] = useState(false);
  const q = useQuery({ queryKey: ['cpt-threads', pid, status], queryFn: () => clientApi.threads(pid, status || undefined) });
  const t = useQuery({ queryKey: ['cpt-thread', pid, openId], queryFn: () => clientApi.thread(pid, openId!), enabled: openId != null });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['cpt-threads', pid] }); qc.invalidateQueries({ queryKey: ['cpt-overview', pid] }); };
  return (
    <Card>
      <CardHeader title="Trao đổi với nhà thầu" subtitle="Bình luận, yêu cầu làm rõ và phản hồi; nhà thầu được thông báo khi có tin mới."
        actions={o.sections.canComment && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreate(true)}>Tạo trao đổi</Button>} />
      <div className="px-4 pb-3 sm:px-5"><Field label="Trạng thái"><Select value={status} onChange={e => setStatus(e.target.value)}>
        <option value="">Tất cả</option>{Object.entries(threadStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Chưa có trao đổi" /> : (
        <ul className="divide-y divide-line" data-testid="cpt-threads">{q.data.map(x => (
          <li key={x.id}><button type="button" className="flex w-full flex-wrap items-center justify-between gap-2 px-4 py-3 text-left text-sm hover:bg-canvas sm:px-5" onClick={() => setOpen(x.id)}>
            <span className="min-w-0"><span className="block font-medium">{x.subject}</span>
              <span className="text-xs text-ink-muted">{label(threadKindLabel, x.kind)}{x.targetLabel ? ` · ${x.targetLabel}` : ''} · {x.messages} tin · {fmtDateTime(x.lastMessageAt)}</span></span>
            <LabelBadge map={threadStatus} status={x.status} />
          </button></li>))}</ul>)}
      {openId != null && (
        <Modal open size="lg" onClose={() => setOpen(null)} title={t.data?.header.subject ?? 'Trao đổi'}>
          {t.isLoading ? <PageLoader /> : t.error || !t.data ? <ErrorState error={t.error} /> : (
            <ThreadView t={t.data} canReply={o.sections.canComment}
              onReply={async body => { qc.setQueryData(['cpt-thread', pid, openId], await clientApi.reply(pid, openId, body)); refresh(); }}
              onClose={async () => { qc.setQueryData(['cpt-thread', pid, openId], await clientApi.closeThread(pid, openId)); refresh(); }} />)}
        </Modal>)}
      {create && <NewThreadDialog open onClose={() => setCreate(false)}
        onSubmit={async (i: ThreadInput) => { const r = await clientApi.createThread(pid, i); setCreate(false); refresh(); setOpen(r.header.id); toast.success('Đã gửi cho nhà thầu.'); }} />}
    </Card>
  );
}

// ------------------------------------------------------------------ BIM
function ModelsSection({ pid }: { pid: number }) {
  const q = useQuery({ queryKey: ['cpt-models', pid], queryFn: () => clientApi.models(pid) });
  const [view, setView] = useState<BimPublicationDto | null>(null);
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Mô hình BIM được chia sẻ" />
        {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} /> : !q.data?.length ? <EmptyState title="Nhà thầu chưa chia sẻ mô hình BIM" /> : (
          <ul className="divide-y divide-line" data-testid="cpt-models">{q.data.map(m => (
            <li key={m.publicationId} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
              <span><span className="block font-medium"><Box className="mr-1 inline h-4 w-4" aria-hidden />{m.title}</span>
                <span className="text-xs text-ink-muted">{m.modelName}{m.discipline ? ` · ${m.discipline}` : ''} · Phiên bản {m.versionNo} · {m.elementCount} cấu kiện · {fmtFileSize(m.fileSize)}</span></span>
              <Button size="sm" variant="secondary" onClick={() => setView(m)}>Xem 3D</Button>
            </li>))}</ul>)}
      </Card>
      {view && <ClientBimViewer key={view.publicationId} pid={pid} m={view} />}
    </div>
  );
}

/** Read-only 3D view of a shared IFC model (orbit / zoom only). The file is served through the portal, so only shared models can be opened. */
function ClientBimViewer({ pid, m }: { pid: number; m: BimPublicationDto }) {
  const host = useRef<HTMLDivElement>(null);
  const [state, setState] = useState<{ loading: boolean; err?: string; elements?: number }>({ loading: true });
  useEffect(() => {
    if (!host.current) return;
    let live = true;
    let scene: { dispose(): void } | null = null;
    const el = host.current;
    Promise.all([import('../../modules/bim/BimScene'), http.blob(clientApi.fileUrl(pid, m.publicationId)).then(b => b.arrayBuffer())])
      .then(([mod, buf]) => { if (!live) return null; const s = new mod.BimScene(el); scene = s; return s.load(new Uint8Array(buf)); })
      .then(r => { if (live) setState({ loading: false, elements: r?.elements }); })
      .catch(e => { if (live) setState({ loading: false, err: errText(e) }); });
    return () => { live = false; scene?.dispose(); };
  }, [pid, m.publicationId]);
  return (
    <Card>
      <CardHeader title={m.title} subtitle={state.loading ? 'Đang tải mô hình…' : state.err ? undefined : `${state.elements ?? 0} cấu kiện · kéo để xoay, cuộn để phóng to`} />
      {state.err && <div className="px-4 pb-3"><Alert tone="danger">{state.err}</Alert></div>}
      <div ref={host} className="h-[60vh] min-h-[320px] w-full bg-canvas" role="img" aria-label={`Mô hình 3D ${m.title}`} data-testid="cpt-bim-host" />
    </Card>
  );
}

// ------------------------------------------------------------------ finance
function FinanceSection({ pid }: { pid: number }) {
  const q = useQuery({ queryKey: ['cpt-finance', pid], queryFn: () => clientApi.finance(pid) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const f = q.data;
  return (
    <div className="space-y-4" data-testid="cpt-finance">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Kpi label="Giá trị hợp đồng" value={fmtMoney(f.contractValue)} /><Kpi label="Đã xác nhận" value={fmtMoney(f.certifiedTotal)} />
        <Kpi label="Đã thanh toán" value={fmtMoney(f.receivedTotal)} /><Kpi label="Còn phải thanh toán" value={fmtMoney(f.outstandingTotal)} />
      </div>
      <Card><CardHeader title="Hợp đồng" />
        <div className="overflow-x-auto"><table className="w-full text-sm"><caption className="sr-only">Hợp đồng với chủ đầu tư</caption>
          <thead><tr className="border-b border-line text-left text-ink-muted"><th scope="col" className="px-4 py-2 font-medium">Số hợp đồng</th><th scope="col" className="px-3 py-2 font-medium">Tên</th>
            <th scope="col" className="px-3 py-2 text-right font-medium">Giá trị ban đầu</th><th scope="col" className="px-3 py-2 text-right font-medium">Phát sinh đã duyệt</th>
            <th scope="col" className="px-4 py-2 text-right font-medium">Giá trị hiện hành</th></tr></thead>
          <tbody>{f.contracts.map(c => <tr key={c.id} className="border-b border-line last:border-0"><td className="px-4 py-2">{c.contractNo}</td><td className="px-3 py-2">{c.contractName}</td>
            <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.originalValue)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.approvedVariationValue)}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtMoney(c.currentValue)}</td></tr>)}</tbody></table></div></Card>
      <Card><CardHeader title="Đề nghị thanh toán" />
        {!f.claims.length ? <EmptyState title="Chưa có đề nghị thanh toán" /> : (
          <div className="overflow-x-auto"><table className="w-full text-sm"><caption className="sr-only">Đề nghị thanh toán</caption>
            <thead><tr className="border-b border-line text-left text-ink-muted"><th scope="col" className="px-4 py-2 font-medium">Số</th><th scope="col" className="px-3 py-2 font-medium">Kỳ</th>
              <th scope="col" className="px-3 py-2 text-right font-medium">Đề nghị</th><th scope="col" className="px-3 py-2 text-right font-medium">Xác nhận</th>
              <th scope="col" className="px-3 py-2 text-right font-medium">Đã thanh toán</th><th scope="col" className="px-4 py-2 font-medium">Trạng thái</th></tr></thead>
            <tbody>{f.claims.map(c => <tr key={c.id} className="border-b border-line last:border-0"><td className="px-4 py-2">{c.claimNo}</td><td className="px-3 py-2">{c.periodNo} · {fmtDate(c.claimDate)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.netAmount)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.certifiedAmount)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(c.received)}</td><td className="px-4 py-2">{c.status}</td></tr>)}</tbody></table></div>)}
      </Card>
    </div>
  );
}

// ------------------------------------------------------------------ assistant
const SUGGESTIONS = [
  'Dự án đã hoàn thành bao nhiêu phần trăm?', 'Hạng mục nào đang chậm?', 'Có tài liệu nào đang chờ tôi phê duyệt?',
  'Những vấn đề nào chưa được xử lý?', 'Mốc nào sẽ diễn ra trong tuần tới?', 'Những nghiệm thu nào đã hoàn thành?',
];

/** Answers only from the same publication-layer data the portal shows this account (deterministic, no access to internal data). */
export function AssistantSection({ pid }: { pid: number }) {
  const [question, setQuestion] = useState('');
  const [answers, setAnswers] = useState<AskResult[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const ask = async (text: string) => {
    if (!text.trim()) { setErr('Nhập câu hỏi.'); return; }
    setBusy(true); setErr(undefined);
    try { const r = await clientApi.ask(pid, text.trim()); setAnswers(a => [r, ...a]); setQuestion(''); } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Card data-testid="cpt-assistant">
      <CardHeader title="Trợ lý chủ đầu tư" subtitle="Trả lời từ dữ liệu nhà thầu đã công bố cho tài khoản của bạn; không truy cập dữ liệu nội bộ của nhà thầu." />
      <CardBody className="space-y-4">
        <form onSubmit={e => { e.preventDefault(); void ask(question); }} className="flex flex-col gap-2 sm:flex-row sm:items-end" noValidate>
          <Field label="Câu hỏi" error={err} className="flex-1"><Input value={question} onChange={e => setQuestion(e.target.value)} maxLength={500} placeholder="Ví dụ: Hạng mục nào đang chậm?" /></Field>
          <Button type="submit" loading={busy} icon={<Send className="h-4 w-4" />}>Hỏi</Button>
        </form>
        <div className="flex flex-wrap gap-2" aria-label="Câu hỏi gợi ý">
          {SUGGESTIONS.map(s => <Button key={s} size="sm" variant="secondary" icon={<Sparkles className="h-3.5 w-3.5" />} disabled={busy} onClick={() => void ask(s)}>{s}</Button>)}
        </div>
        <div aria-live="polite" className="space-y-3">
          {answers.map((a, i) => (
            <article key={`${i}-${a.question}`} className="rounded-xl border border-line p-4" data-testid="cpt-answer">
              <p className="text-sm text-ink-muted">{a.question}</p>
              <p className="mt-1 whitespace-pre-line font-medium">{a.answer}</p>
              {a.facts.length > 0 && <ul className="mt-2 list-disc pl-5 text-sm">{a.facts.map(f => <li key={f}>{f}</li>)}</ul>}
              <p className="mt-2 text-xs text-ink-muted">Nguồn: {a.sources.length ? a.sources.join(', ') : '—'} · Số liệu đến {fmtDate(a.asOf)}</p>
            </article>))}
        </div>
      </CardBody>
    </Card>
  );
}

// ------------------------------------------------------------------ activity
function ActivitySection({ pid }: { pid: number }) {
  const [page, setPage] = useState(1);
  const q = useQuery({ queryKey: ['cpt-activity', pid, page], queryFn: () => clientApi.activity(pid, { page, pageSize: 50 }) });
  return (
    <Card>
      <CardHeader title="Lịch sử hoạt động của tôi" subtitle="Các lần xem, tải, góp ý và quyết định của tài khoản này trên dự án." />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} /> : <>
        <ActivityList items={q.data.items} />
        {q.data.total > 50 && <div className="flex justify-end gap-2 px-4 py-3">
          <Button size="sm" variant="secondary" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Trước</Button>
          <Button size="sm" variant="secondary" disabled={page * 50 >= q.data.total} onClick={() => setPage(p => p + 1)}>Sau</Button></div>}
      </>}
    </Card>
  );
}

