import { useEffect, useLayoutEffect, useMemo, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, Check, Edit3, FilePlus2, Flag, FolderPlus, Gavel, History, Plus, Send, Trophy, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, ProgressBar, Select, Tabs, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { Can } from '../../components/Can';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { PartnerPicker } from '../../components/PartnerPicker';
import { UserPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { boqApi, crmApi, tenderApi } from '../../services/commercialApi';
import { workflowApi } from '../../services/api';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { TenderDetail, TenderListItem } from '../../types/commercial';
import { P } from '../../types/permissions';
import { BoqListCard } from '../../modules/estimates/BoqListCard';
import { today } from '../../modules/purchasing/shared';
import { InstanceTimeline } from '../../modules/workflow/InstanceTimeline';
import { ContractFormDialog, type ContractPreset } from '../contracts/ContractPages';
import { BidTab, PricingTab, RequirementsTab } from '../../modules/tenderintel/TenderIntelTabs';
import { TenderHistoryCard } from './TenderResultsPage';
import { TenderBidBondsCard } from '../contracts/GuaranteePages';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { awardStatus, contractType, taskStatus, tenderStatus } from '../../utils/labels';
import { ProcessMapButton } from '../../modules/processCenter/ProcessButtons';

const StatusBadge = ({ s }: { s: string }) => <Badge tone={tenderStatus[s]?.tone} dot>{tenderStatus[s]?.label ?? s}</Badge>;
const toLocalInput = (iso: string | null) => { if (!iso) return ''; const d = new Date(iso); return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16); };

function TenderForm({ open, onClose, t, opportunityId, onSaved }: { open: boolean; onClose: () => void; t?: TenderDetail; opportunityId?: number; onSaved: (d: TenderDetail) => void }) {
  const qc = useQueryClient();
  const opp = useQuery({ queryKey: ['opportunity', opportunityId], queryFn: () => crmApi.get(opportunityId!), enabled: open && !!opportunityId && !t });
  const init = () => ({
    packageName: t?.packageName ?? '', investorPartnerId: t?.investorPartnerId ?? null as number | null, investorName: t?.investorName ?? null as string | null,
    estimatedValue: t ? String(t.estimatedValue) : '', plannedBudget: t ? String(t.plannedBudget) : '0', bidSecurityAmount: t ? String(t.bidSecurityAmount) : '0',
    issueDate: t?.issueDate ?? '', submissionDeadline: toLocalInput(t?.submissionDeadline ?? null), openingDate: toLocalInput(t?.openingDate ?? null), contractType: t?.contractType ?? 'LUMP_SUM',
  });
  const [f, setF] = useState(init);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useLayoutEffect(() => { if (open) { setF(init()); setErrs({}); } }, [open]);
  useEffect(() => { // prefill from the opportunity the tender is created from
    const o = opp.data;
    if (o && !t) setF(s => ({ ...s, packageName: s.packageName || o.opportunityName, investorPartnerId: s.investorPartnerId ?? o.investorPartnerId ?? o.customerPartnerId,
      investorName: s.investorName ?? o.investorName ?? o.customerName, estimatedValue: s.estimatedValue || String(o.estimatedValue) }));
  }, [opp.data, t]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.packageName.trim()) fe.packageName = 'Nhập tên gói thầu.';
    if (!f.investorPartnerId) fe.investorPartnerId = 'Chọn bên mời thầu.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = {
        packageCode: t?.packageCode ?? null, packageName: f.packageName.trim(), projectId: t?.projectId ?? null, opportunityId: t?.opportunityId ?? opportunityId ?? null,
        investorPartnerId: f.investorPartnerId!, estimatedValue: parseNumber(f.estimatedValue) ?? 0, plannedBudget: parseNumber(f.plannedBudget) ?? 0, bidSecurityAmount: parseNumber(f.bidSecurityAmount) ?? 0,
        issueDate: f.issueDate || null, submissionDeadline: f.submissionDeadline ? new Date(f.submissionDeadline).toISOString() : null, openingDate: f.openingDate ? new Date(f.openingDate).toISOString() : null,
        ownerUserId: t?.ownerUserId ?? null, contractType: f.contractType || null, rowVersion: t?.rowVersion ?? null,
      };
      const d = t ? await tenderApi.update(t.id, body) : await tenderApi.create(body);
      qc.invalidateQueries({ queryKey: ['tenders'] }); toast.success(t ? 'Đã cập nhật gói thầu.' : `Đã tạo ${d.packageCode}.`); onSaved(d); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={t ? `Sửa ${t.packageCode}` : 'Thêm gói thầu'} description={opp.data ? `Từ cơ hội ${opp.data.opportunityCode} – ${opp.data.opportunityName}` : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Tên gói thầu" required error={errs.packageName} className="sm:col-span-2"><Input value={f.packageName} onChange={e => setF({ ...f, packageName: e.target.value })} /></Field>
        <Field label="Bên mời thầu / chủ đầu tư" required error={errs.investorPartnerId} className="sm:col-span-2"><PartnerPicker role="INVESTOR" value={f.investorPartnerId} valueLabel={f.investorName} onChange={(id, l) => setF({ ...f, investorPartnerId: id, investorName: l })} /></Field>
        <Field label="Giá gói thầu (VND)" error={errs.estimatedValue}><Input inputMode="decimal" value={f.estimatedValue} onChange={e => setF({ ...f, estimatedValue: e.target.value })} /></Field>
        <Field label="Bảo đảm dự thầu (VND)" error={errs.bidSecurityAmount}><Input inputMode="decimal" value={f.bidSecurityAmount} onChange={e => setF({ ...f, bidSecurityAmount: e.target.value })} /></Field>
        <Field label="Ngân sách chuẩn bị (VND)" error={errs.plannedBudget}><Input inputMode="decimal" value={f.plannedBudget} onChange={e => setF({ ...f, plannedBudget: e.target.value })} /></Field>
        <Field label="Hình thức hợp đồng" error={errs.contractType}><Select value={f.contractType} onChange={e => setF({ ...f, contractType: e.target.value })}>{Object.entries(contractType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Ngày phát hành HSMT" error={errs.issueDate}><Input type="date" value={f.issueDate} onChange={e => setF({ ...f, issueDate: e.target.value })} /></Field>
        <Field label="Hạn nộp hồ sơ" error={errs.submissionDeadline}><Input type="datetime-local" value={f.submissionDeadline} onChange={e => setF({ ...f, submissionDeadline: e.target.value })} /></Field>
        <Field label="Thời điểm mở thầu" error={errs.openingDate}><Input type="datetime-local" value={f.openingDate} onChange={e => setF({ ...f, openingDate: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function TenderListPage() {
  const nav = useNavigate();
  const [sp, setSp] = useSearchParams();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['tenders', params], queryFn: () => tenderApi.list(params), placeholderData: keepPreviousData });
  const fromOpp = Number(sp.get('opportunityId')) || undefined;
  const [open, setOpen] = useState(sp.get('new') === '1');
  const close = () => { setOpen(false); if (sp.has('new')) setSp(s => { s.delete('new'); s.delete('opportunityId'); return s; }, { replace: true }); };
  const columns: Column<TenderListItem>[] = [
    { key: 'code', header: 'Mã', sortKey: 'packageCode', cell: r => <span className="font-medium text-primary">{r.packageCode}</span> },
    { key: 'name', header: 'Gói thầu', sortKey: 'packageName', cell: r => <div className="max-w-sm"><p className="truncate font-medium">{r.packageName}</p><p className="truncate text-xs text-ink-muted">{r.investorName}</p></div> },
    { key: 'value', header: 'Giá gói thầu', sortKey: 'estimatedValue', align: 'right', cell: r => fmtCompactMoney(r.estimatedValue) },
    { key: 'bid', header: 'Giá dự thầu', align: 'right', cell: r => r.bidPrice != null ? fmtCompactMoney(r.bidPrice) : '—', hideBelow: 'lg' },
    { key: 'deadline', header: 'Hạn nộp', sortKey: 'submissionDeadline', cell: r => fmtDateTime(r.submissionDeadline), hideBelow: 'xl' },
    { key: 'tasks', header: 'Chuẩn bị', cell: r => r.tasksTotal ? <div className="w-28"><ProgressBar value={(r.tasksDone / r.tasksTotal) * 100} /><p className="mt-0.5 text-xs text-ink-muted">{r.tasksDone}/{r.tasksTotal} việc</p></div> : '—', hideBelow: 'xl' },
    { key: 'status', header: 'Trạng thái', sortKey: 'status', cell: r => <StatusBadge s={r.status} /> },
  ];
  return (
    <>
      <PageHeader title="Gói thầu" subtitle="Chuẩn bị hồ sơ, BOQ dự thầu, trình duyệt giá và ghi nhận kết quả đấu thầu."
        actions={<><ProcessMapButton module="sales" />{<><Link to="/tenders/results" className="inline-flex items-center gap-1.5 rounded-lg border border-line px-3 py-2 text-sm font-medium text-primary hover:bg-surface-muted">
          <History className="h-4 w-4" aria-hidden />Lịch sử kết quả</Link>
          <Can perm={P.tnd.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm gói thầu</Button></Can></>}</>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 md:flex-row md:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Tìm theo mã, tên, bên mời thầu…" label="Tìm gói thầu" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="md:w-48">
            <option value="">Mọi trạng thái</option>{Object.entries(tenderStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          {q.data && <p className="text-sm text-ink-muted md:ml-auto">{q.data.total.toLocaleString('vi-VN')} gói thầu</p>}
        </div>
        <DataTable caption="Danh sách gói thầu" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/tenders/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="truncate font-medium">{r.packageName}</p><StatusBadge s={r.status} /></div>
              <p className="text-xs text-ink-muted">{r.packageCode} · {r.investorName}</p>
              <p className="mt-1 text-sm tabular-nums">{fmtCompactMoney(r.estimatedValue)}{r.submissionDeadline && <span className="text-xs text-ink-muted"> · hạn {fmtDateTime(r.submissionDeadline)}</span>}</p>
            </div>
          )} />
      </Card>
      <TenderForm open={open} onClose={close} opportunityId={fromOpp} onSaved={d => nav(`/tenders/${d.id}`)} />
    </>
  );
}

function PriceDialog({ t, open, onClose, onSaved }: { t: TenderDetail; open: boolean; onClose: () => void; onSaved: (d: TenderDetail) => void }) {
  const approvedBoqs = t.boqs.filter(b => b.status === 'APPROVED' || b.status === 'LOCKED');
  const [boqId, setBoqId] = useState<string>('');
  const boq = useQuery({ queryKey: ['boq', Number(boqId)], queryFn: () => boqApi.get(Number(boqId)), enabled: open && !!boqId });
  const estimates = boq.data?.estimates.filter(e => e.status === 'APPROVED') ?? [];
  const [f, setF] = useState({ estimateId: '', bidPrice: '', discountPct: '0', reason: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const est = estimates.find(e => String(e.id) === f.estimateId);
  const save = async () => {
    const price = parseNumber(f.bidPrice);
    if (price == null || price <= 0) { setErrs({ bidPrice: 'Nhập giá dự thầu.' }); return; }
    setBusy(true); setErrs({});
    try {
      onSaved(await tenderApi.submitPrice(t.id, { estimateId: f.estimateId ? Number(f.estimateId) : null, bidPrice: price, discountPct: parseNumber(f.discountPct) ?? 0, reason: f.reason.trim() || null }));
      toast.success('Đã trình duyệt giá dự thầu.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Trình duyệt giá dự thầu" description="Giá chỉ được dùng nộp thầu sau khi được phê duyệt theo quy trình 'Giá dự thầu'."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} icon={<Send className="h-4 w-4" />} onClick={save}>Trình duyệt</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="BOQ dự thầu (đã duyệt)" hint={approvedBoqs.length ? undefined : 'Chưa có BOQ đã duyệt – có thể trình giá không kèm dự toán.'}>
          <Select value={boqId} onChange={e => { setBoqId(e.target.value); setF({ ...f, estimateId: '' }); }} disabled={!approvedBoqs.length}>
            <option value="">— Không —</option>{approvedBoqs.map(b => <option key={b.id} value={b.id}>{b.boqNo} v{b.versionNo} – {b.boqName}</option>)}
          </Select>
        </Field>
        {boqId && <Field label="Dự toán đã duyệt" error={errs.estimateId}>
          <Select value={f.estimateId} onChange={e => { const x = estimates.find(z => String(z.id) === e.target.value); setF({ ...f, estimateId: e.target.value, bidPrice: x ? String(x.totalAmount) : f.bidPrice }); }}>
            <option value="">— Chọn —</option>{estimates.map(e => <option key={e.id} value={e.id}>{e.estimateNo} – {fmtMoney(e.totalAmount)}</option>)}
          </Select>
        </Field>}
        <Field label="Giá dự thầu (VND)" required error={errs.bidPrice} hint={est ? `Dự toán: ${fmtMoney(est.totalAmount)}` : undefined}><Input inputMode="decimal" value={f.bidPrice} onChange={e => setF({ ...f, bidPrice: e.target.value })} /></Field>
        <Field label="Giảm giá (%)" error={errs.discountPct}><Input inputMode="decimal" value={f.discountPct} onChange={e => setF({ ...f, discountPct: e.target.value })} /></Field>
        <Field label="Thuyết minh" error={errs.reason}><Textarea value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function ResultDialog({ t, open, onClose, onSaved }: { t: TenderDetail; open: boolean; onClose: () => void; onSaved: (d: TenderDetail) => void }) {
  const [f, setF] = useState({ result: 'WON', resultDate: today(), resultNote: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try { onSaved(await tenderApi.result(t.id, { result: f.result, resultDate: f.resultDate, resultNote: f.resultNote.trim() || null })); toast.success('Đã ghi nhận kết quả.'); onClose(); }
    catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Kết quả đấu thầu" description={t.opportunityId ? 'Cơ hội liên quan được tự động đóng theo kết quả.' : undefined}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4">
        <Field label="Kết quả" error={errs.result}><Select value={f.result} onChange={e => setF({ ...f, result: e.target.value })}><option value="WON">Trúng thầu</option><option value="LOST">Trượt thầu</option></Select></Field>
        <Field label="Ngày có kết quả" error={errs.resultDate}><Input type="date" value={f.resultDate} onChange={e => setF({ ...f, resultDate: e.target.value })} /></Field>
        <Field label={f.result === 'LOST' ? 'Lý do trượt thầu' : 'Ghi chú'} required={f.result === 'LOST'} error={errs.resultNote}><Textarea value={f.resultNote} onChange={e => setF({ ...f, resultNote: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function CompetitorDialog({ t, open, onClose, onSaved }: { t: TenderDetail; open: boolean; onClose: () => void; onSaved: (d: TenderDetail) => void }) {
  const [f, setF] = useState({ partnerId: null as number | null, partnerName: null as string | null, competitorName: '', bidPrice: '', technicalScore: '', rank: '', isWinner: false, note: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true); setErrs({});
    try {
      onSaved(await tenderApi.addCompetitor(t.id, { partnerId: f.partnerId, competitorName: f.partnerId ? null : f.competitorName.trim() || null, bidPrice: parseNumber(f.bidPrice), technicalScore: parseNumber(f.technicalScore), rank: f.rank ? Number(f.rank) : null, isWinner: f.isWinner, note: f.note.trim() || null }));
      toast.success('Đã thêm đối thủ.'); setF({ partnerId: null, partnerName: null, competitorName: '', bidPrice: '', technicalScore: '', rank: '', isWinner: false, note: '' }); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Thêm đối thủ / kết quả mở thầu" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Đối thủ trong danh mục" className="sm:col-span-2" error={errs.partnerId}><PartnerPicker role="COMPETITOR" value={f.partnerId} valueLabel={f.partnerName} onChange={(id, l) => setF({ ...f, partnerId: id, partnerName: l })} /></Field>
        {!f.partnerId && <Field label="Hoặc nhập tên" className="sm:col-span-2" error={errs.competitorName}><Input value={f.competitorName} onChange={e => setF({ ...f, competitorName: e.target.value })} /></Field>}
        <Field label="Giá dự thầu" error={errs.bidPrice}><Input inputMode="decimal" value={f.bidPrice} onChange={e => setF({ ...f, bidPrice: e.target.value })} /></Field>
        <Field label="Điểm kỹ thuật" error={errs.technicalScore}><Input inputMode="decimal" value={f.technicalScore} onChange={e => setF({ ...f, technicalScore: e.target.value })} /></Field>
        <Field label="Xếp hạng" error={errs.rank}><Input inputMode="numeric" value={f.rank} onChange={e => setF({ ...f, rank: e.target.value })} /></Field>
        <div className="flex items-end"><Checkbox label="Đơn vị trúng thầu" checked={f.isWinner} onChange={v => setF({ ...f, isWinner: v })} /></div>
        <Field label="Ghi chú" className="sm:col-span-2" error={errs.note}><Input value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function RevisionTimeline({ instanceId }: { instanceId: number }) {
  const q = useQuery({ queryKey: ['wf-instance', instanceId], queryFn: () => workflowApi.instance(instanceId) });
  return q.data ? <InstanceTimeline instance={q.data} /> : null;
}

export function TenderDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const canManage = useCan(P.tnd.manage);
  const canPricing = useCan(P.tnd.pricingView);
  const [sp, setSp] = useSearchParams();
  const tabs = ['overview', 'requirements', 'bid', ...(canPricing ? ['pricing'] : [])];
  const tab = tabs.includes(sp.get('tab') ?? '') ? sp.get('tab')! : 'overview';
  const q = useQuery({ queryKey: ['tender', id], queryFn: () => tenderApi.get(id) });
  const [dlg, setDlg] = useState<null | 'edit' | 'price' | 'result' | 'competitor' | 'task' | 'submit' | 'opened' | 'cancel' | 'contract'>(null);
  const nav = useNavigate();
  const canCreateProject = useCan(P.prj.create) && canManage;
  const canCreateContract = useCan(P.ctr.manage);
  const d = q.data;
  // Won package → investor contract on the package's project, signed with the inviting party, value = approved bid price (server re-checks all of it).
  const contractPreset = useMemo<ContractPreset | undefined>(() => d && d.projectId != null ? {
    projectLabel: d.projectCode ?? undefined, partnerId: d.investorPartnerId, partnerLabel: d.investorName, contractName: `Hợp đồng ${d.packageName}`,
    originalValue: d.bidPrice, tenderPackageId: d.id,
  } : undefined, [d]);
  const revenueTypes = useMemo(() => ['INVESTOR', 'MAIN_CONTRACTOR'], []);
  const [task, setTask] = useState<{ title: string; dueDate: string; userId: number | null; userName: string | null }>({ title: '', dueDate: '', userId: null, userName: null });
  useCrumb(`/tenders/${id}`, q.data?.packageCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const t = q.data;
  const set = (d: TenderDetail) => { qc.setQueryData(['tender', id], d); qc.invalidateQueries({ queryKey: ['tenders'] }); qc.invalidateQueries({ queryKey: ['tender', id, 'history'] }); };
  const close = () => setDlg(null);
  const preparing = t.status === 'PREPARING' || t.status === 'PRICE_APPROVAL';
  const latest = t.revisions[0];
  const row = (l: string, v: React.ReactNode) => <div><dt className="text-sm text-ink-muted">{l}</dt><dd className="mt-0.5 text-sm font-medium">{v || '—'}</dd></div>;
  const addTask = async () => {
    try { set(await tenderApi.addTask(id, { title: task.title.trim(), assigneeUserId: task.userId, dueDate: task.dueDate || null })); setTask({ title: '', dueDate: '', userId: null, userName: null }); close(); toast.success('Đã thêm việc.'); }
    catch (e) { toast.error(e); }
  };
  return (
    <>
      <PageHeader title={t.packageName} meta={<><Badge>{t.packageCode}</Badge><StatusBadge s={t.status} />{t.contractType && <Badge tone="neutral">{contractType[t.contractType]}</Badge>}</>}
        actions={<>
          {t.status === 'WON' && t.projectId == null && canCreateProject &&
            <Button icon={<FolderPlus className="h-4 w-4" />} onClick={() => nav(`/projects/new?tenderId=${t.id}`)}>Khởi tạo dự án</Button>}
          {t.status === 'WON' && t.projectId != null && canCreateContract &&
            <Button variant="secondary" icon={<FilePlus2 className="h-4 w-4" />} onClick={() => setDlg('contract')}>Lập HĐ chủ đầu tư</Button>}
          {canManage && <>
          {preparing && <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDlg('edit')}>Sửa</Button>}
          {t.status === 'PREPARING' && <Button variant="secondary" icon={<Gavel className="h-4 w-4" />} onClick={() => setDlg('price')}>Trình giá</Button>}
          {t.status === 'PREPARING' && t.bidPrice != null && <Button icon={<Send className="h-4 w-4" />} onClick={() => setDlg('submit')}>Nộp thầu</Button>}
          {t.status === 'SUBMITTED' && <Button variant="secondary" icon={<Flag className="h-4 w-4" />} onClick={() => setDlg('opened')}>Đã mở thầu</Button>}
          {(t.status === 'SUBMITTED' || t.status === 'OPENED') && <Button icon={<Trophy className="h-4 w-4" />} onClick={() => setDlg('result')}>Ghi kết quả</Button>}
          {!['WON', 'LOST', 'CANCELLED'].includes(t.status) && <Button variant="ghost" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy</Button>}
          </>}
        </>} />
      {t.status === 'PRICE_APPROVAL' && <Alert tone="warning" className="mb-4">Giá dự thầu đang chờ phê duyệt – chưa thể nộp thầu.</Alert>}
      {t.resultNote && <Alert tone={t.status === 'WON' ? 'success' : 'danger'} className="mb-4">Kết quả ({fmtDate(t.resultDate)}): {t.resultNote}</Alert>}
      <div className="mb-4">
        <Tabs idPrefix="tnd" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })}
          items={[{ key: 'overview', label: 'Tổng quan' }, { key: 'requirements', label: 'Yêu cầu hồ sơ' }, { key: 'bid', label: 'Bid / No-Bid' },
            ...(canPricing ? [{ key: 'pricing', label: 'Kịch bản giá' }] : [])]} />
      </div>
      <div role="tabpanel" id={`tnd-panel-${tab}`} aria-labelledby={`tnd-${tab}`}>
      {tab === 'requirements' && <RequirementsTab tenderId={t.id} />}
      {tab === 'bid' && <BidTab tenderId={t.id} />}
      {tab === 'pricing' && canPricing && <PricingTab tenderId={t.id} preparing={t.status === 'PREPARING'} onProposed={() => qc.invalidateQueries({ queryKey: ['tender', id] })} />}
      {tab === 'overview' && <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader title="Thông tin gói thầu" />
          <CardBody><dl className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {row('Bên mời thầu', <Link className="text-primary hover:underline" to={`/partners/${t.investorPartnerId}`}>{t.investorName}</Link>)}
            {row('Dự án', t.projectId != null ? <Link className="text-primary hover:underline" to={`/projects/${t.projectId}`}>{t.projectCode}</Link> : null)}
            {row('Cơ hội', t.opportunityId ? <Link className="text-primary hover:underline" to={`/crm/${t.opportunityId}`}>{t.opportunityName}</Link> : null)}{row('Phụ trách', t.ownerName)}
            {row('Giá gói thầu', fmtMoney(t.estimatedValue))}{row('Giá dự thầu đã duyệt', t.bidPrice != null ? <span className="text-success">{fmtMoney(t.bidPrice)}</span> : null)}{row('Bảo đảm dự thầu', fmtMoney(t.bidSecurityAmount))}
            {row('Phát hành HSMT', fmtDate(t.issueDate))}{row('Hạn nộp', fmtDateTime(t.submissionDeadline))}{row('Mở thầu', fmtDateTime(t.openingDate))}
          </dl></CardBody>
        </Card>
        <Card>
          <CardHeader title="Việc chuẩn bị hồ sơ" actions={canManage && preparing && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('task')}>Thêm</Button>} />
          {t.tasks.length === 0 ? <EmptyState title="Chưa có việc" /> : (
            <ul className="divide-y divide-line">{t.tasks.map(k => (
              <li key={k.id} className="flex items-center gap-2 px-4 py-2.5">
                <div className="min-w-0 flex-1"><p className={`text-sm ${k.status === 'DONE' ? 'text-ink-muted line-through' : 'font-medium'}`}>{k.title}</p><p className="text-xs text-ink-muted">{k.assigneeName ?? 'Chưa giao'}{k.dueDate ? ` · hạn ${fmtDate(k.dueDate)}` : ''}</p></div>
                <Badge tone={taskStatus[k.status]?.tone}>{taskStatus[k.status]?.label}</Badge>
                {canManage && preparing && k.status !== 'DONE' && <IconButton label={`Hoàn thành ${k.title}`} onClick={() => tenderApi.taskStatus(id, k.id, 'DONE').then(set, toast.error)}><Check className="h-4 w-4" /></IconButton>}
                {canManage && preparing && <IconButton label={`Xóa ${k.title}`} onClick={() => tenderApi.removeTask(id, k.id).then(set, toast.error)}><X className="h-4 w-4" /></IconButton>}
              </li>))}</ul>
          )}
        </Card>
        <div className="xl:col-span-2"><BoqListCard tenderPackageId={t.id} editable={preparing} /></div>
        <Card>
          <CardHeader title="Lần trình giá" />
          {t.revisions.length === 0 ? <EmptyState title="Chưa trình giá" /> : (
            <ul className="divide-y divide-line">{t.revisions.map(r => (
              <li key={r.id} className="px-4 py-3 text-sm">
                <div className="flex items-center justify-between gap-2"><span className="font-medium">Lần {r.revisionNo} · {fmtMoney(r.bidPrice)}</span><Badge tone={awardStatus[r.status]?.tone}>{awardStatus[r.status]?.label ?? r.status}</Badge></div>
                <p className="text-xs text-ink-muted">{r.createdByName} · {fmtDateTime(r.createdAt)}{r.estimateNo ? ` · ${r.estimateNo}` : ''}{r.discountPct ? ` · giảm ${fmtNumber(r.discountPct)}%` : ''}</p>
                {r.reason && <p className="mt-1 text-xs">{r.reason}</p>}
              </li>))}</ul>
          )}
          {latest?.workflowInstanceId && <CardBody className="border-t border-line"><RevisionTimeline instanceId={latest.workflowInstanceId} /></CardBody>}
        </Card>
        <Card className="xl:col-span-2">
          <CardHeader title="Đối thủ & kết quả mở thầu" actions={canManage && t.status !== 'CANCELLED' && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setDlg('competitor')}>Thêm</Button>} />
          {t.competitors.length === 0 ? <EmptyState title="Chưa có thông tin đối thủ" /> : (
            <div className="relative overflow-x-auto"><table className="w-full text-left text-sm">
              <caption className="sr-only">Đối thủ</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">Hạng</th><th className="px-4 py-2">Đơn vị</th><th className="px-4 py-2 text-right">Giá dự thầu</th><th className="px-4 py-2 text-right">Điểm KT</th><th className="px-4 py-2">Ghi chú</th><th className="px-4 py-2"><span className="sr-only">Thao tác</span></th></tr></thead>
              <tbody className="divide-y divide-line">{t.competitors.map(c => (
                <tr key={c.id}><td className="px-4 py-2">{c.rank ?? '—'}</td><td className="px-4 py-2 font-medium">{c.competitorName}{c.isWinner && <Badge tone="success" className="ml-2">Trúng thầu</Badge>}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{c.bidPrice != null ? fmtMoney(c.bidPrice) : '—'}</td><td className="px-4 py-2 text-right">{c.technicalScore ?? '—'}</td><td className="px-4 py-2 text-xs">{c.note ?? ''}</td>
                  <td className="px-4 py-2 text-right">{canManage && <IconButton label={`Xóa ${c.competitorName}`} onClick={() => tenderApi.removeCompetitor(id, c.id).then(set, toast.error)}><X className="h-4 w-4" /></IconButton>}</td></tr>))}</tbody>
            </table></div>
          )}
        </Card>
        <TenderHistoryCard tenderId={t.id} />
        <TenderBidBondsCard tender={t} />
      </div>}
      </div>
      <TenderForm open={dlg === 'edit'} onClose={close} t={t} onSaved={set} />
      {canCreateContract && t.projectId != null && <ContractFormDialog open={dlg === 'contract'} onClose={close} projectId={t.projectId} types={revenueTypes} preset={contractPreset}
        onSaved={c => nav(`/contracts/${c.id}`)} />}
      <PriceDialog t={t} open={dlg === 'price'} onClose={close} onSaved={set} />
      <ResultDialog t={t} open={dlg === 'result'} onClose={close} onSaved={set} />
      <CompetitorDialog t={t} open={dlg === 'competitor'} onClose={close} onSaved={set} />
      <Modal open={dlg === 'task'} onClose={close} size="sm" title="Thêm việc chuẩn bị" footer={<><Button variant="secondary" onClick={close}>Hủy</Button><Button disabled={!task.title.trim()} onClick={addTask}>Lưu</Button></>}>
        <div className="grid gap-4">
          <Field label="Công việc" required><Input value={task.title} onChange={e => setTask({ ...task, title: e.target.value })} /></Field>
          <Field label="Người thực hiện"><UserPicker value={task.userId} valueLabel={task.userName} onChange={(uid, label) => setTask({ ...task, userId: uid, userName: label })} /></Field>
          <Field label="Hạn"><Input type="date" value={task.dueDate} onChange={e => setTask({ ...task, dueDate: e.target.value })} /></Field>
        </div>
      </Modal>
      <ConfirmDialog open={dlg === 'submit'} onClose={close} title="Nộp hồ sơ dự thầu" message={`Xác nhận đã nộp hồ sơ với giá ${fmtMoney(t.bidPrice)} (giá đã phê duyệt).`} confirmLabel="Xác nhận đã nộp"
        onConfirm={async () => { set(await tenderApi.submitBid(id)); toast.success('Đã ghi nhận nộp thầu.'); }} />
      <ConfirmDialog open={dlg === 'opened'} onClose={close} title="Ghi nhận mở thầu" message="Bên mời thầu đã tổ chức mở thầu." confirmLabel="Xác nhận"
        onConfirm={async () => { set(await tenderApi.opened(id)); toast.success('Đã cập nhật.'); }} />
      <ConfirmDialog open={dlg === 'cancel'} onClose={close} title="Hủy gói thầu" message="Gói thầu sẽ không tiếp tục chuẩn bị." confirmLabel="Hủy gói thầu" tone="danger" requireReason
        onConfirm={async r => { set(await tenderApi.cancel(id, r)); toast.success('Đã hủy gói thầu.'); }} />
    </>
  );
}
