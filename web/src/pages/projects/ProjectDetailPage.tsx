import { useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarDays, Edit3, MapPin, Send, Trash2, UserPlus, Upload, X, Building2, UserRound } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, ProgressBar, Select, GroupedTabs, groupedTabLabelId, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ProjectStatusBadge } from '../../components/StatusBadge';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { InstanceTimeline } from '../../modules/workflow/InstanceTimeline';
import { DocumentTable } from '../../modules/documents/DocumentTable';
import { DocumentDetailDialog } from '../../modules/documents/DocumentDrawer';
import { UploadDialog } from '../../modules/documents/UploadDialog';
import { BoqListCard } from '../../modules/estimates/BoqListCard';
import { BoqMappingCard, ChangeOrdersCard } from '../../modules/estimates/BoqMappingCards';
import { ProjectRfqCard } from '../../modules/rfqs/ProjectRfqCard';
import { ProjectContractCard, ProjectCostCard, ProjectPurchasingCard } from '../../modules/purchasing/ProjectProcurementCards';
import { ProjectFinanceTab } from '../../modules/finance/ProjectFinanceCards';
import { ProjectFieldTab } from '../../modules/intelligence/FieldTab';
import { ProjectTasksTab } from '../../modules/work/ProjectTasksTab';
import { ProjectProfitTab } from '../../modules/intelligence/ProfitTab';
import { ProjectCashflowTab } from '../../modules/cashflow/CashflowViews';
import { ProjectBimTab } from '../../modules/bim/ProjectBimTab';
import { ProjectBenchmarkTab } from '../../modules/benchmark/ProjectBenchmarkTab';
import { ProjectCarbonTab } from '../../modules/carbon/ProjectCarbonTab';
import { ProjectClientPortalTab } from '../../modules/clientportal/ProjectClientPortalTab';
import { ProjectLifecycleTab } from '../../modules/projects/ProjectLifecycleTab';
import { ProjectIntelTab } from '../../modules/unified/ProjectIntelTab';
import { InvestorContractCard } from '../../modules/projects/InvestorContractCard';
import { ProjectDiaryCard, ProjectProgressCard, ProjectQualityCard, ProjectSafetyCard, ProjectWarehouseCard } from '../../modules/construction/ProjectConstructionCards';
import { ProjectCrewTab } from '../../modules/construction/SiteResourceCards';
import { adminApi, projectApi, workflowApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { ProjectStatusDialog } from '../../modules/projects/ProjectStatusDialog';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { ProjectDetail } from '../../types/api';
import { projectTabGroups } from '../../modules/projects/projectTabs';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtPercent } from '../../utils/format';
import { projectRoles, projectStatus, projectTransitions } from '../../utils/labels';

function Info({ label, children }: { label: string; children: React.ReactNode }) {
  return <div><dt className="text-sm text-ink-muted">{label}</dt><dd className="mt-0.5 text-sm font-medium text-ink">{children ?? '—'}</dd></div>;
}

function Overview({ p }: { p: ProjectDetail }) {
  const linkItems: [string, number][] = [
    ['Hợp đồng', p.links.contracts], ['BOQ / dự toán', p.links.boqs], ['Đề nghị mua hàng', p.links.purchaseRequests], ['Đơn mua hàng', p.links.purchaseOrders],
    ['Gói công việc', p.links.workPackages], ['Nghiệm thu', p.links.acceptances], ['Tài liệu', p.links.documents], ['Công nợ phải trả mở', p.links.openPayables],
    ['Rủi ro', p.links.risks], ['Công việc', p.links.tasks],
  ];
  const delayed = !!p.plannedEndDate && !p.actualEndDate && p.plannedEndDate < new Date().toISOString().slice(0, 10) && ['ACTIVE', 'ON_HOLD'].includes(p.status);
  return (
    <div className="grid gap-4 xl:grid-cols-3">
      <Card className="xl:col-span-2">
        <CardHeader title="Thông tin dự án" />
        <CardBody>
          <dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Info label="Chủ đầu tư"><Link className="text-primary hover:underline" to={`/partners/${p.investorPartnerId}`}>{p.investorName}</Link></Info>
            <Info label="Tổng thầu">{p.mainContractorPartnerId ? <Link className="text-primary hover:underline" to={`/partners/${p.mainContractorPartnerId}`}>{p.mainContractorName}</Link> : null}</Info>
            <Info label="Loại dự án">{p.projectTypeName}</Info>
            <Info label="Chi nhánh">{p.branchName}</Info>
            <Info label="Quản lý dự án">{p.projectManagerName}</Info>
            <Info label="Ngày tạo">{fmtDateTime(p.createdAt)}</Info>
            <Info label="Địa điểm">{p.location}</Info>
          </dl>
          {p.description && <div className="mt-5 border-t border-line pt-4"><p className="text-sm text-ink-muted">Mô tả</p><p className="mt-1 whitespace-pre-line text-sm">{p.description}</p></div>}
        </CardBody>
      </Card>
      <div className="space-y-4">
        <InvestorContractCard p={p} />
        <Card>
          <CardHeader title="Giá trị & tiến độ" />
          <CardBody className="space-y-4">
            <dl className="grid grid-cols-2 gap-4">
              <Info label={p.investorContract ? `Giá trị hợp đồng (theo ${p.investorContract.contractNo})` : 'Giá trị hợp đồng'}><span className="tabular-nums">{fmtMoney(p.contractValue, p.currencyCode)}</span></Info>
              <Info label="Ngân sách"><span className="tabular-nums">{fmtMoney(p.budgetAmount, p.currencyCode)}</span></Info>
              <Info label="Khởi công">{fmtDate(p.startDate)}</Info>
              <Info label="Hoàn thành KH"><span className={delayed ? 'text-danger' : ''}>{fmtDate(p.plannedEndDate)}</span></Info>
              {p.actualEndDate && <Info label="Hoàn thành thực tế">{fmtDate(p.actualEndDate)}</Info>}
            </dl>
            <div>
              <div className="mb-1.5 flex justify-between text-sm"><span className="text-ink-muted">Tiến độ tổng thể</span><span className="font-medium tabular-nums">{fmtPercent(p.progressPercent)}</span></div>
              <ProgressBar value={p.progressPercent} tone={delayed ? 'danger' : undefined} />
              <p className="mt-1.5 text-xs text-ink-muted">Tiến độ được tính từ các báo cáo tiến độ WBS đã được xác nhận (tab Tiến độ), không nhập tay.</p>
            </div>
            {delayed && <Alert tone="danger">Dự án đã quá ngày hoàn thành kế hoạch.</Alert>}
          </CardBody>
        </Card>
        <Card>
          <CardHeader title="Dữ liệu liên kết" subtitle="Số chứng từ phát sinh từ các phân hệ" />
          <ul className="grid grid-cols-2 divide-line text-sm">
            {linkItems.map(([l, n]) => (
              <li key={l} className="flex items-center justify-between gap-2 border-b border-line px-4 py-2.5 odd:border-r"><span className="min-w-0 text-ink-muted">{l}</span><span className="font-semibold tabular-nums">{n}</span></li>
            ))}
          </ul>
        </Card>
      </div>
    </div>
  );
}

function Members({ p }: { p: ProjectDetail }) {
  const qc = useQueryClient();
  const canManage = useCan(P.prj.memberManage);
  const canUsers = useCan(P.core.userView);
  const [open, setOpen] = useState(false);
  const [userId, setUserId] = useState('');
  const [role, setRole] = useState('ENGINEER');
  const [from, setFrom] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string>();
  const [removing, setRemoving] = useState<number | null>(null);
  const users = useQuery({ queryKey: ['users-pick'], queryFn: () => adminApi.users({ pageSize: 200, status: 'ACTIVE', sort: 'fullName' }), enabled: open && canUsers });
  const refresh = () => qc.invalidateQueries({ queryKey: ['project', p.id] });
  const add = async () => {
    if (!userId) { setErr('Chọn người dùng.'); return; }
    setBusy(true); setErr(undefined);
    try { await projectApi.addMember(p.id, { userId: Number(userId), projectRole: role, fromDate: from || null, toDate: null }); toast.success('Đã thêm thành viên.'); setOpen(false); setUserId(''); refresh(); }
    catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const active = p.members.filter(m => m.isActive);
  return (
    <Card>
      <CardHeader title="Thành viên dự án" subtitle="Thành viên được cấp quyền dữ liệu theo phạm vi 'Dự án được phân công'."
        actions={canManage && canUsers && <Button size="sm" icon={<UserPlus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm</Button>} />
      {active.length === 0 ? <EmptyState title="Chưa có thành viên" /> : (
        <ul className="divide-y divide-line">
          {active.map(m => (
            <li key={m.id} className="flex items-center gap-3 px-4 py-3 sm:px-5">
              <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-slate-100 text-ink-muted" aria-hidden><UserRound className="h-4 w-4" /></span>
              <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{m.fullName}</p><p className="truncate text-xs text-ink-muted">{m.email ?? ''}{m.fromDate ? ` · từ ${fmtDate(m.fromDate)}` : ''}</p></div>
              <Badge tone="primary">{projectRoles[m.projectRole] ?? m.projectRole}</Badge>
              {canManage && <IconButton label={`Gỡ ${m.fullName}`} onClick={() => setRemoving(m.id)}><X className="h-4 w-4" /></IconButton>}
            </li>
          ))}
        </ul>
      )}
      <Modal open={open} onClose={() => setOpen(false)} title="Thêm thành viên" size="sm"
        footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button loading={busy} onClick={add}>Thêm</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="space-y-4">
          <Field label="Người dùng" required><Select value={userId} onChange={e => setUserId(e.target.value)}><option value="">— Chọn —</option>{users.data?.items.map(u => <option key={u.id} value={u.id}>{u.fullName} ({u.userName})</option>)}</Select></Field>
          <Field label="Vai trò trong dự án" required><Select value={role} onChange={e => setRole(e.target.value)}>{Object.entries(projectRoles).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Từ ngày"><Input type="date" value={from} onChange={e => setFrom(e.target.value)} /></Field>
        </div>
      </Modal>
      <ConfirmDialog open={removing != null} onClose={() => setRemoving(null)} title="Gỡ thành viên" message="Người này sẽ mất quyền truy cập dữ liệu dự án (nếu chỉ được cấp theo phân công)." confirmLabel="Gỡ" tone="danger"
        onConfirm={async () => { await projectApi.removeMember(p.id, removing!); toast.success('Đã gỡ thành viên.'); refresh(); }} />
    </Card>
  );
}

function Approval({ p }: { p: ProjectDetail }) {
  const q = useQuery({ queryKey: ['wf-doc', 'PROJECT_ACTIVATION', p.id], queryFn: () => workflowApi.forDocument('PROJECT_ACTIVATION', p.id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <Card>
      <CardHeader title="Phê duyệt kích hoạt dự án" />
      <CardBody>{q.data ? <InstanceTimeline instance={q.data} /> : <EmptyState title="Chưa trình duyệt" description="Dự án chưa được trình phê duyệt kích hoạt." />}</CardBody>
    </Card>
  );
}

function Documents({ p }: { p: ProjectDetail }) {
  const [params, setParams] = useState({ projectId: p.id, page: 1, pageSize: 10 } as Record<string, number | string | boolean | undefined>);
  const [upload, setUpload] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  return (
    <Card>
      <CardHeader title="Tài liệu dự án" actions={<Can perm={P.doc.upload}><Button size="sm" icon={<Upload className="h-4 w-4" />} onClick={() => setUpload(true)}>Tải lên</Button></Can>} />
      <DocumentTable params={params} showProject={false} onOpen={d => setOpenId(d.id)}
        onSort={k => setParams(s => ({ ...s, sort: k, desc: s.sort === k ? !s.desc : false }))} onPage={pg => setParams(s => ({ ...s, page: pg }))} />
      <UploadDialog open={upload} onClose={() => setUpload(false)} projectId={p.id} />
      <DocumentDetailDialog id={openId} onClose={() => setOpenId(null)} />
    </Card>
  );
}

export default function ProjectDetailPage() {
  const id = Number(useParams().id);
  const nav = useNavigate();
  const qc = useQueryClient();
  const [sp, setSp] = useSearchParams();
  const requestedTab = sp.get('tab') ?? 'overview';
  const q = useQuery({ queryKey: ['project', id], queryFn: () => projectApi.get(id), enabled: Number.isFinite(id) });
  const [submitOpen, setSubmitOpen] = useState(false);
  const [statusTo, setStatusTo] = useState<string | null>(null);
  const [deleteOpen, setDeleteOpen] = useState(false);
  const canUpdate = useCan(P.prj.update);
  const canApprove = useCan(P.prj.approve);
  const canBim = useCan(P.bim.view);
  const canBmk = useCan(P.bmk.view);
  const canEsg = useCan(P.esg.view);
  const canCpt = useCan(P.cpt.view);
  const canTask = useCan(P.work.view);
  const canIntel = useCan(P.intel.view);
  const canBoq = useCan(P.est.boqView);
  const canRfq = useCan(P.rfq.view);
  const canPrView = useCan(P.pur.requestView), canPoView = useCan(P.pur.orderView), canCtrView = useCan(P.ctr.view), canWpView = useCan(P.sub.packageView);
  const canPur = canPrView || canPoView, canCtr = canCtrView || canWpView;
  const canLedger = useCan(P.fin.ledgerView);
  const canStock = useCan(P.inv.stockView);
  const canFinance = useCan(P.fin.budgetView, P.fin.reportView);
  const canProfit = useCan(P.fin.profitView);
  const canCashflow = useCan(P.fin.cashflowView);
  useCrumb(`/projects/${id}`, q.data?.projectCode);

  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const p = q.data;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['project', id] }); qc.invalidateQueries({ queryKey: ['projects'] }); qc.invalidateQueries({ queryKey: ['dashboard'] }); qc.invalidateQueries({ queryKey: ['wf-doc'] }); };
  const transitions = projectTransitions[p.status] ?? [];
  const needsReason = (s: string) => s === 'CANCELLED' || s === 'ON_HOLD';
  const groups = projectTabGroups(p, { canIntel, canBoq, canRfq, canPur, canCtr, canLedger, canFinance, canProfit, canCashflow, canStock, canBim, canBmk, canEsg, canCpt, canTask });
  // A tab the user cannot open (old link, permission removed) falls back to the overview.
  const tab = groups.some(g => g.items.some(t => t.key === requestedTab)) ? requestedTab : 'overview';

  return (
    <>
      <PageHeader title={p.projectName}
        meta={<><Badge>{p.projectCode}</Badge><ProjectStatusBadge status={p.status} />
          {p.location && <span className="inline-flex items-center gap-1 text-sm text-ink-muted"><MapPin className="h-4 w-4" aria-hidden />{p.location}</span>}
          <span className="inline-flex items-center gap-1 text-sm text-ink-muted"><Building2 className="h-4 w-4" aria-hidden />{p.investorName}</span>
          {p.plannedEndDate && <span className="inline-flex items-center gap-1 text-sm text-ink-muted"><CalendarDays className="h-4 w-4" aria-hidden />{fmtDate(p.startDate)} – {fmtDate(p.plannedEndDate)}</span>}</>}
        actions={<>
          {canUpdate && p.status === 'PLANNING' && <Button variant="secondary" icon={<Trash2 className="h-4 w-4" />} onClick={() => setDeleteOpen(true)}>Xóa</Button>}
          {canUpdate && !['CLOSED', 'CANCELLED'].includes(p.status) && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => nav(`/projects/${id}/edit`)}>Sửa</Button>}
          {canApprove && transitions.length > 0 && (
            <Select aria-label="Chuyển trạng thái" value="" onChange={e => e.target.value && setStatusTo(e.target.value)} className="w-auto">
              <option value="">Chuyển trạng thái…</option>
              {transitions.map(s => <option key={s} value={s}>{projectStatus[s]?.label ?? s}</option>)}
            </Select>
          )}
          {canUpdate && p.status === 'PLANNING' && <Button icon={<Send className="h-4 w-4" />} onClick={() => setSubmitOpen(true)}>Trình kích hoạt</Button>}
        </>} />

      <div className="mb-4">
        <GroupedTabs idPrefix="prj" label="Các mục của dự án" groups={groups} value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })} />
      </div>
      <div role="tabpanel" id={`prj-panel-${tab}`} aria-labelledby={groupedTabLabelId(groups, tab, 'prj')}>
        {tab === 'overview' && <Overview p={p} />}
        {tab === 'intel' && canIntel && <ProjectIntelTab projectId={p.id} />}
        {tab === 'members' && <Members p={p} />}
        {tab === 'documents' && <Documents p={p} />}
        {tab === 'boq' && canBoq && <div className="space-y-4">
          <BoqListCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />
          <BoqMappingCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />
          <ChangeOrdersCard projectId={p.id} />
        </div>}
        {tab === 'rfq' && canRfq && <ProjectRfqCard projectId={p.id} canCreate={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'purchasing' && canPur && <ProjectPurchasingCard projectId={p.id} canCreate={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'contracts' && canCtr && <ProjectContractCard projectId={p.id} canCreate={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'cost' && canLedger && <ProjectCostCard projectId={p.id} />}
        {tab === 'finance' && canFinance && <ProjectFinanceTab projectId={p.id} />}
        {tab === 'profit' && canProfit && <ProjectProfitTab projectId={p.id} />}
        {tab === 'cashflow' && canCashflow && <ProjectCashflowTab projectId={p.id} />}
        {tab === 'tasks' && canTask && <ProjectTasksTab projectId={p.id} projectLabel={`${p.projectCode} – ${p.projectName}`} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'field' && <ProjectFieldTab projectId={p.id} editable={p.status === 'ACTIVE'} />}
        {tab === 'progress' && <ProjectProgressCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'diary' && <ProjectDiaryCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'crews' && <ProjectCrewTab projectId={p.id} editable={p.status === 'ACTIVE'} canTask={canTask} />}
        {tab === 'quality' && <ProjectQualityCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'safety' && <ProjectSafetyCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'warehouse' && canStock && <ProjectWarehouseCard projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'bim' && canBim && <ProjectBimTab projectId={p.id} editable={p.status === 'PLANNING' || p.status === 'ACTIVE'} />}
        {tab === 'benchmark' && canBmk && <ProjectBenchmarkTab projectId={p.id} />}
        {tab === 'carbon' && canEsg && <ProjectCarbonTab projectId={p.id} />}
        {tab === 'client-portal' && canCpt && <ProjectClientPortalTab projectId={p.id} />}
        {tab === 'lifecycle' && <ProjectLifecycleTab projectId={p.id} status={p.status} />}
        {tab === 'approval' && <Approval p={p} />}
      </div>

      <ConfirmDialog open={submitOpen} onClose={() => setSubmitOpen(false)} title="Trình kích hoạt dự án" confirmLabel="Trình duyệt"
        message="Dự án sẽ được gửi theo quy trình phê duyệt PROJECT_ACTIVATION. Khi được duyệt, trạng thái chuyển sang Đang thi công. Yêu cầu: có Quản lý dự án, ngày khởi công và ngày hoàn thành kế hoạch."
        onConfirm={async () => { await projectApi.submitActivation(id); toast.success('Đã trình duyệt kích hoạt dự án.'); refresh(); setSp(s => { s.set('tab', 'approval'); return s; }, { replace: true }); }} />
      <ProjectStatusDialog open={!!statusTo} projectId={id} onClose={() => setStatusTo(null)} title={`Chuyển sang “${projectStatus[statusTo ?? '']?.label ?? ''}”`}
        tone={statusTo === 'CANCELLED' ? 'danger' : 'primary'} requireReason={statusTo ? needsReason(statusTo) : false}
        message={`Trạng thái dự án ${p.projectCode} sẽ được chuyển từ “${projectStatus[p.status]?.label}” sang “${projectStatus[statusTo ?? '']?.label ?? ''}”. Thao tác được ghi nhật ký.`}
        onConfirm={async reason => { await projectApi.changeStatus(id, statusTo!, reason || null); toast.success('Đã chuyển trạng thái.'); refresh(); }} />
      <ConfirmDialog open={deleteOpen} onClose={() => setDeleteOpen(false)} title="Xóa dự án" tone="danger" confirmLabel="Xóa"
        message="Chỉ dự án chưa phát sinh nghiệp vụ mới được xóa. Dự án đã có giao dịch phải được Hủy hoặc Đóng."
        onConfirm={async () => { await projectApi.remove(id); toast.success('Đã xóa dự án.'); qc.invalidateQueries({ queryKey: ['projects'] }); nav('/projects', { replace: true }); }} />
    </>
  );
}
