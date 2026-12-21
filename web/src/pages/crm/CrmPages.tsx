import { useLayoutEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarPlus, Check, Columns3, Edit3, List, Plus } from 'lucide-react';
import { OpportunityKanban } from './OpportunityKanban';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Skeleton, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { PartnerPicker } from '../../components/PartnerPicker';
import { ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { useLookup } from '../../hooks/useLookups';
import { crmApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { OpportunityDetail, OpportunityListItem } from '../../types/commercial';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, fmtPercent, parseNumber } from '../../utils/format';
import { activityStatus, activityType, openStages, opportunityStage, tenderStatus } from '../../utils/labels';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const StageBadge = ({ stage }: { stage: string }) => <Badge tone={opportunityStage[stage]?.tone} dot>{opportunityStage[stage]?.label ?? stage}</Badge>;

function OpportunityForm({ open, onClose, o, onSaved }: { open: boolean; onClose: () => void; o?: OpportunityDetail; onSaved: (d: OpportunityDetail) => void }) {
  const qc = useQueryClient();
  const sources = useLookup('LEAD_SOURCE');
  const types = useLookup('PROJECT_TYPE');
  const init = () => ({
    opportunityName: o?.opportunityName ?? '', customerPartnerId: o?.customerPartnerId ?? null as number | null, customerName: o?.customerName ?? null as string | null,
    investorPartnerId: o?.investorPartnerId ?? null as number | null, investorName: o?.investorName ?? null as string | null, sourceId: o?.sourceId?.toString() ?? '',
    projectTypeId: o?.projectTypeId?.toString() ?? '', location: o?.location ?? '', estimatedValue: o ? String(o.estimatedValue) : '', winProbability: o ? String(o.winProbability) : '20',
    expectedAwardDate: o?.expectedAwardDate ?? '', description: o?.description ?? '',
  });
  const [f, setF] = useState(init);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useLayoutEffect(() => { if (open) { setF(init()); setErrs({}); } }, [open]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.opportunityName.trim()) fe.opportunityName = 'Nhập tên cơ hội.';
    if (!f.customerPartnerId) fe.customerPartnerId = 'Chọn khách hàng.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        opportunityCode: o?.opportunityCode ?? null, opportunityName: f.opportunityName.trim(), customerPartnerId: f.customerPartnerId!, investorPartnerId: f.investorPartnerId, contactId: o?.contactId ?? null,
        sourceId: f.sourceId ? Number(f.sourceId) : null, projectTypeId: f.projectTypeId ? Number(f.projectTypeId) : null, location: f.location.trim() || null,
        estimatedValue: parseNumber(f.estimatedValue) ?? 0, winProbability: parseNumber(f.winProbability) ?? 0, expectedAwardDate: f.expectedAwardDate || null,
        ownerUserId: o?.ownerUserId ?? null, description: f.description.trim() || null, rowVersion: o?.rowVersion ?? null,
      };
      const d = o ? await crmApi.update(o.id, body) : await crmApi.create(body);
      qc.invalidateQueries({ queryKey: ['opportunities'] }); qc.invalidateQueries({ queryKey: ['pipeline'] });
      toast.success(o ? 'Đã cập nhật cơ hội.' : `Đã tạo ${d.opportunityCode}.`); onSaved(d); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={o ? `Sửa ${o.opportunityCode}` : 'Thêm cơ hội kinh doanh'} footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tên cơ hội" required error={errs.opportunityName} className="sm:col-span-2"><Input value={f.opportunityName} onChange={e => setF({ ...f, opportunityName: e.target.value })} /></Field>
        <Field label="Khách hàng" required error={errs.customerPartnerId}><PartnerPicker role="CUSTOMER" value={f.customerPartnerId} valueLabel={f.customerName} onChange={(id, l) => setF({ ...f, customerPartnerId: id, customerName: l })} /></Field>
        <Field label="Chủ đầu tư" error={errs.investorPartnerId}><PartnerPicker role="INVESTOR" value={f.investorPartnerId} valueLabel={f.investorName} onChange={(id, l) => setF({ ...f, investorPartnerId: id, investorName: l })} /></Field>
        <Field label="Giá trị ước tính (VND)" error={errs.estimatedValue}><Input inputMode="decimal" value={f.estimatedValue} onChange={e => setF({ ...f, estimatedValue: e.target.value })} /></Field>
        <Field label="Xác suất thắng (%)" error={errs.winProbability}><Input inputMode="decimal" value={f.winProbability} onChange={e => setF({ ...f, winProbability: e.target.value })} /></Field>
        <Field label="Nguồn" error={errs.sourceId}><Select value={f.sourceId} onChange={e => setF({ ...f, sourceId: e.target.value })}><option value="">—</option>{sources.data?.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
        <Field label="Loại công trình" error={errs.projectTypeId}><Select value={f.projectTypeId} onChange={e => setF({ ...f, projectTypeId: e.target.value })}><option value="">—</option>{types.data?.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
        <Field label="Địa điểm" error={errs.location}><Input value={f.location} onChange={e => setF({ ...f, location: e.target.value })} /></Field>
        <Field label="Dự kiến có kết quả" error={errs.expectedAwardDate}><Input type="date" value={f.expectedAwardDate} onChange={e => setF({ ...f, expectedAwardDate: e.target.value })} /></Field>
        <Field label="Mô tả" className="sm:col-span-2" error={errs.description}><Textarea value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function Pipeline() {
  const q = useQuery({ queryKey: ['pipeline'], queryFn: crmApi.pipeline });
  if (q.isLoading) return <div className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-5">{Array.from({ length: 5 }).map((_, i) => <Skeleton key={i} className="h-20" />)}</div>;
  if (!q.data) return null;
  const by = Object.fromEntries(q.data.map(s => [s.stage, s]));
  return (
    <section aria-label="Phễu cơ hội" className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-4 xl:grid-cols-7">
      {[...openStages, 'WON', 'LOST'].map(s => (
        <div key={s} className="rounded-xl border border-line bg-surface p-3">
          <p className="text-xs font-medium text-ink-muted">{opportunityStage[s]?.label}</p>
          <p className="mt-1 text-xl font-semibold tabular-nums">{by[s]?.count ?? 0}</p>
          <p className="text-xs text-ink-muted tabular-nums">{fmtCompactMoney(by[s]?.estimatedValue ?? 0)}{openStages.includes(s) && by[s] ? ` · kỳ vọng ${fmtCompactMoney(by[s].expectedRevenue)}` : ''}</p>
        </div>))}
    </section>
  );
}

const VIEW_KEY = 'conbase.crm.view';

export function OpportunityListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const canManage = useCan(P.crm.manage);
  // View: ?view=kanban, else the last one chosen on this device (list by default).
  const view = (params.view as string) ?? localStorage.getItem(VIEW_KEY) ?? 'list';
  const kanban = view === 'kanban';
  const setView = (v: 'list' | 'kanban') => { localStorage.setItem(VIEW_KEY, v); update({ view: v === 'kanban' ? 'kanban' : null }); };
  const listParams = { ...params, view: undefined };
  const q = useQuery({ queryKey: ['opportunities', listParams], queryFn: () => crmApi.list(listParams), placeholderData: keepPreviousData, enabled: !kanban });
  const [open, setOpen] = useState(false);
  const columns: Column<OpportunityListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'opportunityCode', cell: r => <span className="font-medium text-primary">{r.opportunityCode}</span> },
    { key: 'name', header: 'Cơ hội', sortKey: 'opportunityName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.opportunityName}</p><p className="truncate text-xs text-ink-muted">{r.customerName}</p></div> },
    { key: 'value', header: 'Giá trị', sortKey: 'estimatedValue', align: 'right', cell: r => fmtCompactMoney(r.estimatedValue) },
    { key: 'exp', header: 'Kỳ vọng', sortKey: 'expectedRevenue', align: 'right', cell: r => <div><p>{fmtCompactMoney(r.expectedRevenue)}</p><p className="text-xs text-ink-muted">{fmtPercent(r.winProbability)}</p></div>, hideBelow: 'xl' },
    { key: 'date', header: 'Dự kiến', sortKey: 'expectedAwardDate', cell: r => fmtDate(r.expectedAwardDate), hideBelow: 'xl' },
    { key: 'owner', header: 'Phụ trách', cell: r => <div className="text-sm"><p>{r.ownerName}</p>{r.openActivities > 0 && <p className="text-xs text-ink-muted">{r.openActivities} việc mở</p>}</div>, hideBelow: 'lg' },
    { key: 'stage', header: 'Giai đoạn', sortKey: 'stage', cell: r => <StageBadge stage={r.stage} /> },
  ];
  return (
    <>
      <PageHeader title="Cơ hội kinh doanh" subtitle="Theo dõi khách hàng tiềm năng đến khi chuyển thành gói thầu và dự án."
        actions={<><ProcessMapButton module="sales" />{<Can perm={P.crm.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm cơ hội</Button></Can>}</>} />
      <Pipeline />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, khách hàng…" label="Tìm cơ hội" />
          {!kanban && <Select aria-label="Lọc theo giai đoạn" value={(params.stage as string) ?? ''} onChange={e => update({ stage: e.target.value })} className="md:w-48">
            <option value="">Mọi giai đoạn</option>{Object.entries(opportunityStage).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>}
          {!kanban && q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} cơ hội</p>}
          <div role="group" aria-label="Kiểu hiển thị" className={`inline-flex shrink-0 rounded-lg border border-line p-0.5 ${kanban ? 'md:ml-auto' : ''}`}>
            {([['list', 'Danh sách', List], ['kanban', 'Kanban', Columns3]] as const).map(([v, label, Icon]) => (
              <button key={v} type="button" aria-pressed={view === v} onClick={() => setView(v)}
                className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1.5 text-sm font-medium focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary ${view === v ? 'bg-primary text-white' : 'text-ink-muted hover:bg-slate-100'}`}>
                <Icon className="h-4 w-4" aria-hidden="true" />{label}
              </button>))}
          </div>
        </div>
        {kanban ? (
          <div className="p-4">
            {canManage && <p className="mb-3 text-sm text-ink-muted">Kéo thẻ sang cột khác (hoặc dùng ô “Chuyển giai đoạn…” trên thẻ) để chuyển giai đoạn. Chuyển sang Thắng / Thua cần xác nhận và không mở lại được.</p>}
            <OpportunityKanban search={(params.search as string) ?? ''} canManage={canManage} />
          </div>
        ) : <DataTable caption="Danh sách cơ hội" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/crm/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.opportunityName}</p><StageBadge stage={r.stage} /></div>
              <p className="text-xs text-ink-muted">{r.opportunityCode} · {r.customerName}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtCompactMoney(r.estimatedValue)} <span className="text-xs text-ink-muted">· {fmtPercent(r.winProbability)}</span></p>
            </div>
          )} />}
      </Card>
      <OpportunityForm open={open} onClose={() => setOpen(false)} onSaved={d => nav(`/crm/${d.id}`)} />
    </>
  );
}

function ActivityDialog({ opportunityId, partnerId, open, onClose }: { opportunityId: number; partnerId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ activityType: 'MEETING', subject: '', description: '', scheduledAt: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      await crmApi.createActivity({ activityType: f.activityType, subject: f.subject.trim(), description: f.description.trim() || null, partnerId, contactId: null, opportunityId, scheduledAt: f.scheduledAt ? new Date(f.scheduledAt).toISOString() : null, ownerUserId: null });
      qc.invalidateQueries({ queryKey: ['opportunity', opportunityId] }); toast.success('Đã thêm hoạt động.'); setF({ activityType: 'MEETING', subject: '', description: '', scheduledAt: '' }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Thêm hoạt động" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại" error={errs.activityType}><Select value={f.activityType} onChange={e => setF({ ...f, activityType: e.target.value })}>{Object.entries(activityType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Thời gian" error={errs.scheduledAt}><Input type="datetime-local" value={f.scheduledAt} onChange={e => setF({ ...f, scheduledAt: e.target.value })} /></Field>
        <Field label="Nội dung" required error={errs.subject} className="sm:col-span-2"><Input value={f.subject} onChange={e => setF({ ...f, subject: e.target.value })} /></Field>
        <Field label="Chi tiết" error={errs.description} className="sm:col-span-2"><Textarea value={f.description} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function StageDialog({ o, stage, onClose, onSaved }: { o: OpportunityDetail; stage: string | null; onClose: () => void; onSaved: (d: OpportunityDetail) => void }) {
  const [reason, setReason] = useState('');
  const [project, setProject] = useState<{ id: number | null; label: string | null }>({ id: null, label: null });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try { onSaved(await crmApi.stage(o.id, stage!, reason.trim() || null, project.id)); toast.success('Đã chuyển giai đoạn.'); setReason(''); onClose(); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const closing = stage === 'WON' || stage === 'LOST' || stage === 'CANCELLED';
  return (
    <Modal open={!!stage} onClose={onClose} size="sm" title={`Chuyển sang "${stage ? opportunityStage[stage]?.label : ''}"`}
      description={closing ? 'Giai đoạn kết thúc là cuối cùng – không thể mở lại cơ hội.' : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} variant={stage === 'LOST' || stage === 'CANCELLED' ? 'danger' : 'primary'} onClick={save}>Xác nhận</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {(stage === 'LOST' || stage === 'CANCELLED') && <Field label="Lý do" required><Textarea value={reason} onChange={e => setReason(e.target.value)} /></Field>}
      {stage === 'WON' && <Field label="Dự án đã tạo (nếu có)"><ProjectPicker value={project.id} valueLabel={project.label} onChange={(id, l) => setProject({ id, label: l })} /></Field>}
    </Modal>
  );
}

export function OpportunityDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.crm.manage);
  const canAct = useCan(P.crm.activity);
  const q = useQuery({ queryKey: ['opportunity', id], queryFn: () => crmApi.get(id) });
  const [edit, setEdit] = useState(false);
  const [act, setAct] = useState(false);
  const [stage, setStage] = useState<string | null>(null);
  const [done, setDone] = useState<number | null>(null);
  useCrumb(`/crm/${id}`, q.data?.opportunityCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const o = q.data;
  const set = (d: OpportunityDetail) => { qc.setQueryData(['opportunity', id], d); qc.invalidateQueries({ queryKey: ['opportunities'] }); qc.invalidateQueries({ queryKey: ['pipeline'] }); };
  const isOpen = openStages.includes(o.stage);
  const row = (l: string, v: React.ReactNode) => <div><dt className="text-sm text-ink-muted">{l}</dt><dd className="mt-0.5 text-sm font-medium">{v || '—'}</dd></div>;
  return (
    <>
      <PageHeader title={o.opportunityName} meta={<><Badge>{o.opportunityCode}</Badge><StageBadge stage={o.stage} /></>}
        actions={canManage && isOpen && <>
          <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>
          <Select aria-label="Chuyển giai đoạn" value="" onChange={e => e.target.value && setStage(e.target.value)} className="w-48">
            <option value="">Chuyển giai đoạn…</option>{Object.entries(opportunityStage).filter(([k]) => k !== o.stage).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
        </>} />
      {o.lostReason && <Alert tone="danger" className="mb-4">Lý do: {o.lostReason}</Alert>}
      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin cơ hội" />
          <CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {row('Khách hàng', <Link to={`/partners/${o.customerPartnerId}`} className="text-primary hover:underline">{o.customerName}</Link>)}{row('Chủ đầu tư', o.investorName)}{row('Phụ trách', o.ownerName)}
            {row('Giá trị ước tính', fmtMoney(o.estimatedValue))}{row('Xác suất thắng', fmtPercent(o.winProbability))}{row('Doanh thu kỳ vọng', fmtMoney(o.expectedRevenue))}
            {row('Nguồn', o.sourceName)}{row('Loại công trình', o.projectTypeName)}{row('Địa điểm', o.location)}
            {row('Dự kiến có kết quả', fmtDate(o.expectedAwardDate))}{row('Dự án', o.convertedProjectId ? <Link to={`/projects/${o.convertedProjectId}`} className="text-primary hover:underline">{o.convertedProjectCode}</Link> : null)}{row('Ngày tạo', fmtDateTime(o.createdAt))}
            {o.description && <div className="col-span-full">{row('Mô tả', <span className="whitespace-pre-line font-normal">{o.description}</span>)}</div>}
          </dl></CardBody>
        </Card>
        <Card>
          <CardHeader title="Gói thầu liên quan" actions={isOpen && <Can perm={P.tnd.manage}><Link to={`/tenders?new=1&opportunityId=${o.id}`} className="text-sm font-medium text-primary hover:underline">Tạo gói thầu</Link></Can>} />
          {o.tenders.length === 0 ? <EmptyState title="Chưa có gói thầu" /> : (
            <ul className="divide-y divide-line">{o.tenders.map(t => (
              <li key={t.id}><Link to={`/tenders/${t.id}`} className="flex items-center gap-2 px-4 py-3 hover:bg-slate-50">
                <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{t.packageName}</p><p className="text-xs text-ink-muted">{t.packageCode}{t.bidPrice != null ? ` · ${fmtCompactMoney(t.bidPrice)}` : ''}</p></div>
                <Badge tone={tenderStatus[t.status]?.tone}>{tenderStatus[t.status]?.label ?? t.status}</Badge></Link></li>))}</ul>
          )}
        </Card>
        <Card className="xl:col-span-3">
          <CardHeader title="Hoạt động" actions={canAct && isOpen && <Button size="sm" variant="secondary" icon={<CalendarPlus className="h-4 w-4" />} onClick={() => setAct(true)}>Thêm</Button>} />
          {o.activities.length === 0 ? <EmptyState title="Chưa có hoạt động" /> : (
            <ul className="divide-y divide-line">{o.activities.map(a => (
              <li key={a.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
                <Badge tone="neutral">{activityType[a.activityType] ?? a.activityType}</Badge>
                <div className="min-w-0 flex-1"><p className="text-sm font-medium">{a.subject}</p>
                  <p className="text-xs text-ink-muted">{a.ownerName}{a.scheduledAt ? ` · ${fmtDateTime(a.scheduledAt)}` : ''}{a.outcome ? ` · Kết quả: ${a.outcome}` : ''}</p></div>
                <Badge tone={activityStatus[a.status]?.tone}>{activityStatus[a.status]?.label ?? a.status}</Badge>
                {canAct && a.status === 'PLANNED' && <Button size="sm" variant="ghost" icon={<Check className="h-4 w-4" />} onClick={() => setDone(a.id)}>Hoàn thành</Button>}
              </li>))}</ul>
          )}
        </Card>
      </div>
      <OpportunityForm open={edit} onClose={() => setEdit(false)} o={o} onSaved={set} />
      <ActivityDialog opportunityId={o.id} partnerId={o.customerPartnerId} open={act} onClose={() => setAct(false)} />
      <StageDialog o={o} stage={stage} onClose={() => setStage(null)} onSaved={set} />
      <ConfirmDialog open={done != null} onClose={() => setDone(null)} title="Hoàn thành hoạt động" message="Ghi nhận kết quả của hoạt động." confirmLabel="Hoàn thành" requireReason reasonLabel="Kết quả"
        onConfirm={async r => { await crmApi.completeActivity(done!, r); qc.invalidateQueries({ queryKey: ['opportunity', id] }); toast.success('Đã cập nhật.'); }} />
    </>
  );
}
