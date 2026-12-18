import { useEffect, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Camera, CloudOff, Plus, RefreshCw, TriangleAlert } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable } from '../../components/DataTable';
import { UserPicker } from '../../components/EntityPicker';
import { LabelBadge } from '../../components/StatusBadge';
import { StatCard } from '../../components/StatCard';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { fieldApi } from '../../services/intelligenceApi';
import { HttpError, http } from '../../services/http';
import type { FieldIssueDetail, FieldIssueInput, IssueSeverity, IssueType, SitePhotoDto } from '../../types/intelligence';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { fieldQueue, flushQueue, isTransient, newRequestId, type QueuedPhoto, type QueuedReport } from './offlineQueue';
import { issueProblems, issueSeverity, issueStatus, issueTypes, photoStage, resolveProblem, severities, assignInput } from './labels';
import { RecordTasksPanel } from '../work/RecordTasksPanel';

const sender = {
  createIssue: (projectId: number, input: FieldIssueInput) => fieldApi.create(projectId, input),
  addPhoto: (issueId: number, p: QueuedPhoto) => fieldApi.addPhoto(issueId, { file: p.blob, fileName: p.fileName, stage: p.stage, takenAt: p.takenAt, latitude: p.latitude, longitude: p.longitude, clientRequestId: p.clientRequestId }),
};

/** Shows a site photo through the authenticated API (an <img src> cannot carry the bearer token). */
function PhotoThumb({ photo }: { photo: SitePhotoDto }) {
  const [url, setUrl] = useState<string>();
  useEffect(() => {
    let u: string | undefined; let live = true;
    http.blob(fieldApi.photoUrl(photo.id)).then(b => { if (live) { u = URL.createObjectURL(b); setUrl(u); } }).catch(() => undefined);
    return () => { live = false; if (u) URL.revokeObjectURL(u); };
  }, [photo.id]);
  return (
    <figure className="overflow-hidden rounded-lg border border-line">
      {url ? <img src={url} alt={photo.caption ?? `Ảnh ${photoStage[photo.stage]}`} className="h-28 w-full object-cover" /> : <div className="h-28 animate-pulse bg-slate-100" aria-hidden />}
      <figcaption className="px-2 py-1 text-xs text-ink-muted">{photoStage[photo.stage]} · {fmtDateTime(photo.takenAt ?? photo.createdAt)}</figcaption>
    </figure>
  );
}

function position(): Promise<{ latitude: number; longitude: number } | null> {
  if (!('geolocation' in navigator)) return Promise.resolve(null);
  return new Promise(resolve => navigator.geolocation.getCurrentPosition(
    p => resolve({ latitude: Math.round(p.coords.latitude * 1e6) / 1e6, longitude: Math.round(p.coords.longitude * 1e6) / 1e6 }), () => resolve(null), { timeout: 5000, maximumAge: 60_000 }));
}

/** Mobile-first report form: type, severity, what/where, photos from the camera. Without network the report is queued on the device. */
function ReportDialog({ projectId, open, onClose, onQueued }: { projectId: number; open: boolean; onClose: () => void; onQueued: () => void }) {
  const qc = useQueryClient();
  const [type, setType] = useState<IssueType>('QUALITY');
  const [severity, setSeverity] = useState<IssueSeverity>('MEDIUM');
  const [title, setTitle] = useState(''); const [description, setDescription] = useState(''); const [location, setLocation] = useState(''); const [due, setDue] = useState('');
  const [files, setFiles] = useState<File[]>([]); const [geo, setGeo] = useState(false);
  const [errors, setErrors] = useState<Record<string, string>>({}); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  useEffect(() => { if (open) { setTitle(''); setDescription(''); setLocation(''); setDue(''); setFiles([]); setErrors({}); setErr(undefined); } }, [open]);

  const submit = async () => {
    const problems = issueProblems({ title, description });
    setErrors(problems);
    if (Object.keys(problems).length) return;
    setBusy(true); setErr(undefined);
    const coords = geo ? await position() : null;
    const observedAt = new Date().toISOString();
    const report: QueuedReport = {
      clientRequestId: newRequestId(), projectId, createdAt: observedAt, attempts: 0, lastError: null, rejected: false, issueId: null,
      input: {
        issueType: type, title: title.trim(), description: description.trim(), severity, location: location.trim() || null, wbsItemId: null, observedAt,
        assigneeUserId: null, responsiblePartnerId: null, dueDate: due || null, latitude: coords?.latitude ?? null, longitude: coords?.longitude ?? null,
        siteDiaryId: null, ncrId: null, incidentId: null, clientRequestId: null,
      },
      photos: files.map(f => ({ clientRequestId: newRequestId(), blob: f, fileName: f.name || 'anh.jpg', stage: 'BEFORE', takenAt: observedAt, latitude: coords?.latitude ?? null, longitude: coords?.longitude ?? null })),
    };
    const store = fieldQueue();
    await store.put(report); // saved on the device first: closing the app now loses nothing
    try {
      const r = await flushQueue(store, sender);
      if (r.rejected > 0) {
        const left = (await store.all()).find(x => x.clientRequestId === report.clientRequestId);
        if (left?.issueId == null) { await store.remove(report.clientRequestId); setErr(left?.lastError ?? 'Máy chủ từ chối báo cáo.'); return; }
      }
      if (r.failed > 0) { toast.info('Chưa có mạng: báo cáo đã lưu trên máy và sẽ gửi lại khi có kết nối.'); onQueued(); }
      else toast.success('Đã gửi báo cáo hiện trường.');
      qc.invalidateQueries({ queryKey: ['field'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };

  return (
    <Modal open={open} onClose={onClose} size="lg" title="Báo vấn đề hiện trường" description="Báo cáo được lưu trên máy trước khi gửi; mất mạng vẫn không mất dữ liệu và không tạo trùng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={submit}>Gửi báo cáo</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Loại vấn đề" required><Select value={type} onChange={e => setType(e.target.value as IssueType)}>{Object.entries(issueTypes).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Mức độ" required><Select value={severity} onChange={e => setSeverity(e.target.value as IssueSeverity)}>{severities.map(s => <option key={s} value={s}>{issueSeverity[s].label}</option>)}</Select></Field>
        <Field label="Tiêu đề" required error={errors.title} className="sm:col-span-2"><Input value={title} maxLength={255} onChange={e => setTitle(e.target.value)} /></Field>
        <Field label="Mô tả hiện trạng" required error={errors.description} className="sm:col-span-2"><Textarea rows={4} value={description} onChange={e => setDescription(e.target.value)} /></Field>
        <Field label="Vị trí (trục, tầng, hạng mục)"><Input value={location} maxLength={255} onChange={e => setLocation(e.target.value)} /></Field>
        <Field label="Hạn xử lý"><Input type="date" value={due} onChange={e => setDue(e.target.value)} /></Field>
        <Field label="Ảnh hiện trường" hint="Chụp trực tiếp bằng camera hoặc chọn ảnh JPG/PNG/WebP." className="sm:col-span-2">
          <Input type="file" accept="image/jpeg,image/png,image/webp" capture="environment" multiple onChange={e => setFiles(Array.from(e.target.files ?? []))} />
        </Field>
        <label className="flex items-center gap-2 text-sm sm:col-span-2"><input type="checkbox" checked={geo} onChange={e => setGeo(e.target.checked)} />Đính kèm vị trí GPS của thiết bị</label>
      </div>
      {(severity === 'HIGH' || severity === 'CRITICAL') && <Alert tone="warning" className="mt-3">Mức cao/nghiêm trọng: giám đốc dự án được thông báo ngay; khi xử lý xong cần ghi nguyên nhân và ảnh SAU xử lý.</Alert>}
    </Modal>
  );
}

function IssueDialog({ id, onClose }: { id: number | null; onClose: () => void }) {
  const qc = useQueryClient();
  const me = useAuth(s => s.me);
  const canVerify = useCan(P.ops.issueVerify), canManage = useCan(P.ops.issueManage), canReport = useCan(P.ops.issueReport);
  const q = useQuery({ queryKey: ['field', 'issue', id], queryFn: () => fieldApi.get(id!), enabled: id != null });
  const [resolution, setResolution] = useState(''); const [rootCause, setRootCause] = useState(''); const [note, setNote] = useState('');
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const [assignee, setAssignee] = useState<{ id: number; name: string } | null>(null);
  useEffect(() => { setResolution(''); setRootCause(''); setNote(''); setErr(undefined); setAssignee(null); }, [id]);
  const d = q.data;
  const act = async (fn: (d: FieldIssueDetail) => Promise<unknown>, ok: string) => {
    if (!d) return;
    setBusy(true); setErr(undefined);
    try { await fn(d); toast.success(ok); qc.invalidateQueries({ queryKey: ['field'] }); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const addAfter = (file: File | undefined) => file && act(x => fieldApi.addPhoto(x.id, { file, fileName: file.name, stage: 'AFTER', takenAt: new Date().toISOString(), clientRequestId: newRequestId() }), 'Đã thêm ảnh sau xử lý.');
  const working = d && ['OPEN', 'IN_PROGRESS'].includes(d.status);
  const afterCount = d?.photos.filter(p => p.stage === 'AFTER').length ?? 0;
  const resolveBlock = d ? resolveProblem(d.severity, rootCause || d.rootCause || '', afterCount) : null;

  return (
    <Modal open={id != null} onClose={onClose} size="xl" title={d ? `${d.issueNo} – ${d.title}` : 'Vấn đề hiện trường'}>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !d ? <PageLoader /> : (
        <div className="space-y-4">
          {err && <Alert tone="danger">{err}</Alert>}
          <div className="flex flex-wrap gap-2"><LabelBadge map={issueStatus} status={d.status} /><LabelBadge map={issueSeverity} status={d.severity} /><Badge>{issueTypes[d.issueType]}</Badge>
            {d.overdue && <Badge tone="danger">Quá hạn</Badge>}</div>
          <dl className="grid gap-3 text-sm sm:grid-cols-3">
            <div><dt className="text-ink-muted">Vị trí</dt><dd>{d.location ?? '—'}</dd></div>
            <div><dt className="text-ink-muted">Phát hiện</dt><dd>{fmtDateTime(d.observedAt)} · {d.createdByName}</dd></div>
            <div><dt className="text-ink-muted">Hạn xử lý</dt><dd>{fmtDate(d.dueDate)}</dd></div>
            <div><dt className="text-ink-muted">Người phụ trách</dt><dd>{d.assigneeName ?? '—'}</dd></div>
            {d.resolvedByName && <div><dt className="text-ink-muted">Xử lý</dt><dd>{d.resolvedByName} · {fmtDateTime(d.resolvedAt)}</dd></div>}
            {d.verifiedByName && <div><dt className="text-ink-muted">Xác nhận</dt><dd>{d.verifiedByName} · {fmtDateTime(d.verifiedAt)}</dd></div>}
          </dl>
          <p className="whitespace-pre-line text-sm">{d.description}</p>
          {d.rootCause && <p className="text-sm"><span className="text-ink-muted">Nguyên nhân: </span>{d.rootCause}</p>}
          {d.resolution && <p className="text-sm"><span className="text-ink-muted">Biện pháp: </span>{d.resolution}</p>}
          {d.statusNote && <Alert tone="info">{d.statusNote}</Alert>}
          {d.photos.length > 0 && <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">{d.photos.map(p => <PhotoThumb key={p.id} photo={p} />)}</div>}
          <RecordTasksPanel entityName="ops.FieldIssue" entityId={d.id} />

          {working && canManage && (
            <div className="flex flex-wrap items-end gap-2">
              <Field label="Giao người xử lý" className="min-w-0 flex-1"><UserPicker value={assignee?.id ?? d.assigneeUserId}
                valueLabel={assignee?.name ?? d.assigneeName} onChange={(uid, label) => setAssignee(uid ? { id: uid, name: label ?? '' } : null)} /></Field>
              <Button variant="secondary" loading={busy} disabled={!assignee || assignee.id === d.assigneeUserId}
                onClick={() => act(x => fieldApi.update(x.id, assignInput(x, assignee!.id)), 'Đã giao người xử lý.')}>Giao việc</Button>
            </div>
          )}
          {working && canReport && (
            <Card><CardBody className="space-y-3">
              {d.status === 'OPEN' && <Button variant="secondary" loading={busy} onClick={() => act(x => fieldApi.start(x.id, x.rowVersion), 'Đã nhận xử lý.')}>Nhận xử lý</Button>}
              <Field label="Thêm ảnh SAU xử lý"><Input type="file" accept="image/jpeg,image/png,image/webp" capture="environment" onChange={e => addAfter(e.target.files?.[0])} /></Field>
              <Field label="Biện pháp đã thực hiện" required><Textarea value={resolution} onChange={e => setResolution(e.target.value)} /></Field>
              <Field label="Nguyên nhân" required={d.severity === 'HIGH' || d.severity === 'CRITICAL'}><Textarea value={rootCause} onChange={e => setRootCause(e.target.value)} /></Field>
              {resolveBlock && <p className="text-sm text-warning">{resolveBlock}</p>}
              <Button loading={busy} disabled={!resolution.trim() || !!resolveBlock}
                onClick={() => act(x => fieldApi.resolve(x.id, resolution.trim(), rootCause.trim() || null, x.rowVersion), 'Đã ghi nhận xử lý – chờ xác nhận.')}>Ghi nhận đã xử lý</Button>
            </CardBody></Card>
          )}
          {d.status === 'RESOLVED' && canVerify && (d.resolvedBy === me?.userId
            ? <Alert tone="info">Bạn là người xử lý nên không tự xác nhận được (nguyên tắc 4 mắt).</Alert>
            : <Card><CardBody className="space-y-3">
                <Field label="Ghi chú xác nhận / lý do trả lại"><Textarea value={note} onChange={e => setNote(e.target.value)} /></Field>
                <div className="flex flex-wrap gap-2">
                  <Button loading={busy} onClick={() => act(x => fieldApi.verify(x.id, note.trim() || null, x.rowVersion), 'Đã xác nhận kết quả xử lý.')}>Xác nhận đạt</Button>
                  <Button variant="secondary" loading={busy} disabled={!note.trim()} onClick={() => act(x => fieldApi.return(x.id, note.trim(), x.rowVersion), 'Đã trả lại để xử lý tiếp.')}>Trả lại</Button>
                </div>
              </CardBody></Card>)}
          {working && canManage && (
            <div className="flex flex-wrap items-end gap-2 border-t border-line pt-3">
              <Field label="Lý do hủy" className="min-w-0 flex-1"><Input value={note} onChange={e => setNote(e.target.value)} /></Field>
              <Button variant="secondary" loading={busy} disabled={!note.trim()} onClick={() => act(x => fieldApi.cancel(x.id, note.trim(), x.rowVersion), 'Đã hủy vấn đề.')}>Hủy vấn đề</Button>
            </div>
          )}
        </div>
      )}
    </Modal>
  );
}

function QueuePanel({ version, onChange }: { version: number; onChange: () => void }) {
  const qc = useQueryClient();
  const [items, setItems] = useState<QueuedReport[]>([]);
  const [busy, setBusy] = useState(false);
  useEffect(() => { void fieldQueue().all().then(setItems); }, [version]);
  useEffect(() => {
    const online = () => { void retry(true); };
    window.addEventListener('online', online);
    return () => window.removeEventListener('online', online);
  });
  const retry = async (silent = false) => {
    setBusy(true);
    try {
      const r = await flushQueue(fieldQueue(), sender);
      if (r.sent) { toast.success(`Đã gửi ${r.sent} báo cáo đang chờ.`); qc.invalidateQueries({ queryKey: ['field'] }); }
      else if (!silent && r.failed) toast.info('Vẫn chưa kết nối được máy chủ.');
    } catch (e) { if (!isTransient(e)) toast.error(e); } finally { setBusy(false); onChange(); }
  };
  if (items.length === 0) return null;
  return (
    <Alert tone="warning">
      <div className="flex flex-wrap items-center gap-3">
        <CloudOff className="h-4 w-4" aria-hidden /><span className="flex-1">{items.length} báo cáo đang lưu trên máy, chưa gửi lên máy chủ.</span>
        <Button size="sm" variant="secondary" loading={busy} icon={<RefreshCw className="h-4 w-4" />} onClick={() => retry()}>Gửi lại</Button>
      </div>
      <ul className="mt-2 space-y-1 text-sm">
        {items.map(i => <li key={i.clientRequestId}>{i.input.title} · {fmtDateTime(i.createdAt)}{i.rejected && <span className="text-danger"> – bị từ chối: {i.lastError}
          <button type="button" className="ml-2 underline" onClick={async () => { await fieldQueue().remove(i.clientRequestId); onChange(); }}>Xóa khỏi máy</button></span>}</li>)}
      </ul>
    </Alert>
  );
}

/** Project tab "Hiện trường": field issues, photos, alerts – every number is a fact counted from records. */
export function ProjectFieldTab({ projectId, editable }: { projectId: number; editable: boolean }) {
  const canReport = useCan(P.ops.issueReport);
  const [page, setPage] = useState(1); const [status, setStatus] = useState(''); const [severity, setSeverity] = useState(''); const [mine, setMine] = useState(false);
  const [reportOpen, setReportOpen] = useState(false); const [openId, setOpenId] = useState<number | null>(null); const [queueVersion, setQueueVersion] = useState(0);
  const summary = useQuery({ queryKey: ['field', 'summary', projectId], queryFn: () => fieldApi.summary(projectId) });
  const list = useQuery({
    queryKey: ['field', 'issues', projectId, page, status, severity, mine],
    queryFn: () => fieldApi.list(projectId, { page, pageSize: 20, status: status || undefined, severity: severity || undefined, mine: mine || undefined }),
    placeholderData: keepPreviousData,
  });
  const s = summary.data;
  return (
    <div className="space-y-4">
      <QueuePanel version={queueVersion} onChange={() => setQueueVersion(v => v + 1)} />
      {summary.error ? <ErrorState error={summary.error} onRetry={() => summary.refetch()} /> : s && (
        <>
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
            <StatCard label="Đang mở" value={s.open + s.inProgress} hint={`${s.inProgress} đang xử lý`} icon={<TriangleAlert className="h-5 w-5" />} tone="info" />
            <StatCard label="Mức cao/nghiêm trọng" value={s.openHighOrCritical} icon={<TriangleAlert className="h-5 w-5" />} tone={s.openHighOrCritical ? 'danger' : 'success'} />
            <StatCard label="Quá hạn" value={s.overdue} icon={<TriangleAlert className="h-5 w-5" />} tone={s.overdue ? 'danger' : 'success'} />
            <StatCard label="Chờ xác nhận" value={s.awaitingVerification} hint={s.avgResolutionDays != null ? `TB xử lý ${s.avgResolutionDays} ngày (90 ngày)` : undefined} icon={<Camera className="h-5 w-5" />} tone="warning" />
          </div>
          {s.alerts.length > 0 && (
            <Card><CardHeader title="Cảnh báo hiện trường" subtitle="Đếm trực tiếp từ dữ liệu: vấn đề, NCR, nhật ký, ảnh." />
              <ul className="divide-y divide-line">{s.alerts.map(a => (
                <li key={a.code} className="flex items-center gap-2 px-4 py-2.5 text-sm sm:px-5"><Badge tone={a.severity === 'HIGH' ? 'danger' : a.severity === 'MEDIUM' ? 'warning' : 'neutral'}>{a.count}</Badge>{a.message}</li>))}
              </ul>
            </Card>)}
        </>
      )}
      <Card>
        <CardHeader title="Vấn đề hiện trường" actions={editable && canReport ? <Button icon={<Plus className="h-4 w-4" />} onClick={() => setReportOpen(true)}>Báo vấn đề</Button> : undefined} />
        <CardBody className="flex flex-wrap gap-3">
          <Field label="Trạng thái"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">Tất cả</option>
            {Object.entries(issueStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
          <Field label="Mức độ"><Select value={severity} onChange={e => { setSeverity(e.target.value); setPage(1); }}><option value="">Tất cả</option>
            {severities.map(k => <option key={k} value={k}>{issueSeverity[k].label}</option>)}</Select></Field>
          <label className="flex items-end gap-2 pb-2 text-sm"><input type="checkbox" checked={mine} onChange={e => { setMine(e.target.checked); setPage(1); }} />Giao cho tôi</label>
        </CardBody>
        <DataTable caption="Danh sách vấn đề hiện trường" data={list.data} loading={list.isLoading} error={list.error} onRetry={() => list.refetch()} rowKey={i => i.id}
          onPage={setPage} onRowClick={i => setOpenId(i.id)}
          columns={[
            { key: 'no', header: 'Số', cell: i => <span className="font-medium">{i.issueNo}</span> },
            { key: 'title', header: 'Vấn đề', cell: i => <div><p>{i.title}</p><p className="text-xs text-ink-muted">{issueTypes[i.issueType]}{i.location ? ` · ${i.location}` : ''}</p></div> },
            { key: 'sev', header: 'Mức độ', cell: i => <LabelBadge map={issueSeverity} status={i.severity} /> },
            { key: 'status', header: 'Trạng thái', cell: i => <div className="flex gap-1"><LabelBadge map={issueStatus} status={i.status} />{i.overdue && <Badge tone="danger">Quá hạn</Badge>}</div> },
            { key: 'due', header: 'Hạn', cell: i => fmtDate(i.dueDate), hideBelow: 'md' },
            { key: 'photos', header: 'Ảnh', cell: i => i.photoCount, align: 'right', hideBelow: 'md' },
          ]}
          mobileCard={i => <div className="space-y-1"><div className="flex flex-wrap items-center gap-1"><span className="font-medium">{i.issueNo}</span><LabelBadge map={issueSeverity} status={i.severity} /><LabelBadge map={issueStatus} status={i.status} /></div>
            <p className="text-sm">{i.title}</p><p className="text-xs text-ink-muted">{fmtDateTime(i.observedAt)}{i.overdue ? ' · quá hạn' : ''}</p></div>}
          empty={<EmptyState title="Chưa có vấn đề hiện trường" description="Kỹ sư báo vấn đề ngay tại công trường, kèm ảnh, kể cả khi mất mạng." />} />
      </Card>
      <ReportDialog projectId={projectId} open={reportOpen} onClose={() => setReportOpen(false)} onQueued={() => setQueueVersion(v => v + 1)} />
      <IssueDialog id={openId} onClose={() => setOpenId(null)} />
    </div>
  );
}
