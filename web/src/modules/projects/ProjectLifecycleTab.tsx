import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { CalendarClock, CheckCircle2, ChevronLeft, ChevronRight, ClipboardCheck, Plus, Send, Trash2, XCircle } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, ProgressBar, Select, Tabs, Textarea, toast,
} from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { contractApi } from '../../services/procurementApi';
import { constructionApi, wbsApi } from '../../services/operationsApi';
import { documentApi } from '../../services/api';
import { portalAdminApi } from '../../services/clientPortalApi';
import { projectLifecycleApi as api } from '../../services/projectLifecycleApi';
import { P } from '../../types/permissions';
import type { WbsBaselineDto, WbsItemDto } from '../../types/operations';
import type { ChangeRequestDto, CloseoutChecklistDto, CloseoutItemDto, HandoverDto, ProjectLifecycleSettings } from '../../types/projectLifecycle';
import { fmtDate, fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';
import { ApprovalCard } from '../purchasing/shared';
import { openItemGroups } from './openItems';
import {
  addDays, baselineStatus, buildChangeRequestItems, changeRequestStatus, checklistProgress, closeoutItemStatus, closeoutNextStatuses, emptyDraftLine,
  handoverStatus, lifecycleErrorText, slipText, warrantyEnd, weekStartOf, type ChangeRequestDraftLine,
} from './lifecycle';

const errText = (e: unknown) => (e instanceof HttpError ? lifecycleErrorText[e.error.code] ? `${lifecycleErrorText[e.error.code]} ${e.error.message}` : e.error.message
  : e instanceof Error ? e.message : String(e));
const today = () => new Date().toISOString().slice(0, 10);

/**
 * Project tab "Vòng đời & bàn giao" (D6-03): Change Request of scope / schedule, baseline approval and schedule variance, weekly plan, conditions to
 * close the project, closeout checklist (as-built documents) and handover records. Every action is checked again by the server.
 */
export function ProjectLifecycleTab({ projectId, status }: { projectId: number; status: string }) {
  const [sub, setSub] = useState('close');
  return (
    <div className="space-y-4" data-testid="project-lifecycle">
      <Tabs idPrefix="plc" value={sub} onChange={setSub} items={[
        { key: 'close', label: 'Điều kiện đóng dự án' }, { key: 'changes', label: 'Change Request' }, { key: 'schedule', label: 'Baseline & kế hoạch tuần' },
        { key: 'closeout', label: 'Hồ sơ hoàn công' }, { key: 'handover', label: 'Bàn giao & bảo hành' },
      ]} />
      <div role="tabpanel" id={`plc-panel-${sub}`} aria-labelledby={`plc-${sub}`}>
        {sub === 'close' && <ClosePanel projectId={projectId} />}
        {sub === 'changes' && <ChangesPanel projectId={projectId} open={status === 'PLANNING' || status === 'ACTIVE'} />}
        {sub === 'schedule' && <SchedulePanel projectId={projectId} open={status === 'PLANNING' || status === 'ACTIVE'} />}
        {sub === 'closeout' && <CloseoutPanel projectId={projectId} editable={status !== 'CLOSED' && status !== 'CANCELLED'} />}
        {sub === 'handover' && <HandoverPanel projectId={projectId} editable={status !== 'CLOSED' && status !== 'CANCELLED'} />}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ close conditions + company settings
function ClosePanel({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['plc-close', projectId], queryFn: () => api.closeCheck(projectId) });
  const s = useQuery({ queryKey: ['plc-settings'], queryFn: api.settings });
  const canConfig = useCan(P.core.configManage);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const groups = openItemGroups(Object.fromEntries(q.data.blockers.map(b => [b.kind, b.items.map(i => `${i.id}|${i.docNo}|${i.status}`)])), projectId);
  return (
    <div className="grid gap-4 lg:grid-cols-[1fr_minmax(0,22rem)]">
      <Card>
        <CardHeader title="Điều kiện hoàn thành / đóng dự án" subtitle="Danh sách chứng từ còn mở – hệ thống từ chối chuyển trạng thái Hoàn thành / Đóng khi còn mục chặn."
          actions={<Button size="sm" variant="secondary" onClick={() => q.refetch()}>Kiểm tra lại</Button>} />
        <CardBody className="space-y-3" data-testid="plc-close-check">
          {q.data.canClose ? <Alert tone="success">Không còn điều kiện chặn: có thể chuyển dự án sang Hoàn thành / Đóng.</Alert> : <>
            <Alert tone="warning">Còn {q.data.blockers.reduce((n, b) => n + b.count, 0)} mục chặn việc đóng dự án.</Alert>
            {groups.map(g => {
              const b = q.data!.blockers.find(x => x.kind === g.kind)!;
              return (
                <section key={g.kind} aria-label={g.title}>
                  <h3 className="flex items-center gap-2 text-sm font-semibold">{g.title} ({b.count}){b.configurable && <Badge tone="info">Cấu hình công ty</Badge>}</h3>
                  <ul className="mt-1 divide-y divide-line rounded-lg border border-line">{g.items.map(i => (
                    <li key={`${g.kind}-${i.id}`} className="flex items-center justify-between gap-3 px-3 py-1.5 text-sm">
                      <Link className="font-medium text-primary hover:underline" to={i.href}>{i.docNo}</Link><span className="text-ink-muted">{i.statusLabel}</span>
                    </li>))}</ul>
                  {b.count > b.items.length && <p className="mt-1 text-xs text-ink-muted">Hiển thị {b.items.length}/{b.count} mục đầu tiên.</p>}
                </section>);
            })}</>}
        </CardBody>
      </Card>
      {s.data && <SettingsCard settings={s.data} canEdit={canConfig} onSaved={() => q.refetch()} />}
    </div>
  );
}

function SettingsCard({ settings, canEdit, onSaved }: { settings: ProjectLifecycleSettings; canEdit: boolean; onSaved: () => void }) {
  const qc = useQueryClient();
  const [v, setV] = useState(settings);
  const [busy, setBusy] = useState(false);
  const save = async () => {
    setBusy(true);
    try {
      const r = await api.saveSettings({ scheduleChangeRequired: v.scheduleChangeRequired,
        closeChecks: Object.fromEntries(v.closeChecks.filter(c => !c.locked).map(c => [c.kind, c.enabled])) });
      qc.setQueryData(['plc-settings'], r); setV(r); toast.success('Đã lưu cài đặt vòng đời dự án của công ty.'); onSaved();
    } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Cài đặt của công ty" subtitle="Áp dụng cho mọi dự án của công ty hiện hành." />
      <CardBody className="space-y-3" data-testid="plc-settings">
        <Checkbox label="Đổi ngày WBS đã chốt trong baseline được duyệt phải qua Change Request" checked={v.scheduleChangeRequired} disabled={!canEdit}
          onChange={c => setV({ ...v, scheduleChangeRequired: c })} />
        <fieldset className="space-y-2 rounded-lg border border-line p-3">
          <legend className="px-1 text-sm font-medium">Kiểm tra khi đóng dự án</legend>
          {v.closeChecks.map(c => (
            <Checkbox key={c.kind} label={c.locked ? `${c.title} (luôn kiểm tra)` : c.title} checked={c.enabled} disabled={!canEdit || c.locked}
              onChange={on => setV({ ...v, closeChecks: v.closeChecks.map(x => (x.kind === c.kind ? { ...x, enabled: on } : x)) })} />))}
        </fieldset>
        {canEdit ? <Button onClick={save} loading={busy}>Lưu cài đặt</Button> : <p className="text-xs text-ink-muted">Cần quyền cấu hình hệ thống để thay đổi.</p>}
      </CardBody>
    </Card>
  );
}

// ------------------------------------------------------------------ change requests
function ChangesPanel({ projectId, open }: { projectId: number; open: boolean }) {
  const q = useQuery({ queryKey: ['plc-cr', projectId], queryFn: () => api.changeRequests(projectId) });
  const canManage = useCan(P.prj.changeManage);
  const [edit, setEdit] = useState<ChangeRequestDto | 'new' | null>(null);
  const [view, setView] = useState<number | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <Card>
      <CardHeader title="Change Request phạm vi / tiến độ" subtitle="Duyệt qua quy trình phê duyệt; khi duyệt, ngày và trọng số mới được áp dụng vào WBS. Phát sinh hợp đồng chỉ được liên kết, không sao chép số liệu."
        actions={canManage && open && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setEdit('new')}>Lập Change Request</Button>} />
      {q.data.length === 0 ? <EmptyState title="Chưa có Change Request" /> : (
        <ul className="divide-y divide-line" data-testid="plc-cr-list">{q.data.map(c => (
          <li key={c.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
            <button type="button" className="min-w-0 text-left" onClick={() => setView(c.id)}>
              <span className="block font-medium text-primary">{c.requestNo} – {c.title}</span>
              <span className="text-xs text-ink-muted">{c.itemCount} hạng mục · chi phí ước tính {fmtMoney(c.estimatedCostTotal)}{c.variationNo ? ` · phát sinh ${c.variationNo}` : ''} · {fmtDate(c.createdAt)}</span>
            </button>
            <LabelBadge map={changeRequestStatus} status={c.status} />
          </li>))}</ul>)}
      {edit && <ChangeRequestDialog projectId={projectId} initial={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); q.refetch(); }} />}
      {view != null && <ChangeRequestView projectId={projectId} id={view} canManage={canManage && open} onClose={() => setView(null)}
        onEdit={c => { setView(null); setEdit(c); }} onChanged={() => q.refetch()} />}
    </Card>
  );
}

function ChangeRequestView({ projectId, id, canManage, onClose, onEdit, onChanged }: {
  projectId: number; id: number; canManage: boolean; onClose: () => void; onEdit: (c: ChangeRequestDto) => void; onChanged: () => void;
}) {
  const q = useQuery({ queryKey: ['plc-cr', projectId, id], queryFn: () => api.changeRequest(projectId, id) });
  const [busy, setBusy] = useState(false);
  const act = async (f: (c: ChangeRequestDto) => Promise<ChangeRequestDto>, ok: string) => {
    setBusy(true);
    try { await f(q.data!); toast.success(ok); onChanged(); q.refetch(); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  const c = q.data;
  return (
    <Modal open onClose={onClose} size="lg" title={c ? `${c.requestNo} – ${c.title}` : 'Change Request'}
      footer={<>{c && canManage && c.status === 'DRAFT' && <>
        <Button variant="secondary" icon={<XCircle className="h-4 w-4" />} loading={busy} onClick={() => act(x => api.cancelChangeRequest(projectId, x.id, x.rowVersion), 'Đã hủy Change Request.')}>Hủy</Button>
        <Button variant="secondary" onClick={() => onEdit(c)}>Sửa</Button>
        <Button icon={<Send className="h-4 w-4" />} loading={busy} onClick={() => act(x => api.submitChangeRequest(projectId, x.id, x.rowVersion), 'Đã trình duyệt.')}>Trình duyệt</Button></>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      {!c ? <PageLoader /> : (
        <div className="space-y-3 text-sm">
          <div className="flex flex-wrap items-center gap-2"><LabelBadge map={changeRequestStatus} status={c.status} />
            {c.variationNo && <Badge tone="info">Phát sinh HĐ {c.variationNo}</Badge>}
</div>
          {c.reason && <p className="whitespace-pre-line">{c.reason}</p>}
          <div className="overflow-x-auto"><table className="w-full text-left text-sm">
            <thead className="text-xs text-ink-muted"><tr><th className="py-1 pr-2">WBS</th><th className="pr-2">Ngày hiện hành</th><th className="pr-2">Ngày mới</th>
              <th className="pr-2">Trọng số</th><th className="pr-2">Khối lượng</th><th className="pr-2 text-right">Chi phí ước tính</th></tr></thead>
            <tbody className="divide-y divide-line">{c.items.map(i => (
              <tr key={i.id}><td className="py-1 pr-2"><span className="font-medium">{i.wbsCode}</span> {i.wbsName}</td>
                <td className="pr-2">{fmtDate(i.oldStart)} → {fmtDate(i.oldEnd)}</td>
                <td className="pr-2">{fmtDate(i.newStart ?? i.oldStart)} → {fmtDate(i.newEnd ?? i.oldEnd)}</td>
                <td className="pr-2">{fmtNumber(i.oldWeight)}{i.newWeight != null ? ` → ${fmtNumber(i.newWeight)}` : ''}</td>
                <td className="pr-2">{i.oldQuantity != null || i.newQuantity != null ? `${fmtNumber(i.oldQuantity)} → ${fmtNumber(i.newQuantity)} ${i.unit ?? ''}` : '—'}</td>
                <td className="pr-2 text-right">{fmtMoney(i.estimatedCost)}</td></tr>))}</tbody></table></div>
          <p className="text-xs text-ink-muted">Khối lượng và chi phí là căn cứ đề xuất (WBS không lưu khối lượng); khi duyệt, hệ thống áp dụng ngày và trọng số mới vào WBS.</p>
          {c.workflowInstanceId && <ApprovalCard type="PROJECT_CHANGE_REQUEST" id={c.id} title="Quy trình phê duyệt" />}
        </div>)}
    </Modal>
  );
}

function ChangeRequestDialog({ projectId, initial, onClose, onSaved }: { projectId: number; initial: ChangeRequestDto | null; onClose: () => void; onSaved: () => void }) {
  const wbs = useQuery({ queryKey: ['wbs', projectId], queryFn: () => constructionApi.progress(projectId) });
  const canCtr = useCan(P.ctr.view);
  const contracts = useQuery({ queryKey: ['plc-contracts', projectId], queryFn: () => contractApi.list({ projectId, pageSize: 100 }), enabled: canCtr });
  const [contractId, setContractId] = useState<number | null>(null);
  const contract = useQuery({ queryKey: ['contract', contractId], queryFn: () => contractApi.get(contractId!), enabled: contractId != null });
  const [title, setTitle] = useState(initial?.title ?? '');
  const [reason, setReason] = useState(initial?.reason ?? '');
  const [variationId, setVariationId] = useState<number | null>(initial?.variationId ?? null);
  const [lines, setLines] = useState<ChangeRequestDraftLine[]>(initial ? initial.items.map(i => ({
    wbsItemId: i.wbsItemId, newStart: i.newStart ?? '', newEnd: i.newEnd ?? '', newWeight: i.newWeight?.toString() ?? '', unit: i.unit ?? '',
    oldQuantity: i.oldQuantity?.toString() ?? '', newQuantity: i.newQuantity?.toString() ?? '', estimatedCost: i.estimatedCost?.toString() ?? '', note: i.note ?? '',
  })) : [emptyDraftLine()]);
  const [errors, setErrors] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const items: WbsItemDto[] = wbs.data?.items ?? [];
  const current = useMemo(() => new Map(items.map(w => [w.id, { plannedStart: w.plannedStart, plannedEnd: w.plannedEnd, weight: w.weight, wbsCode: w.wbsCode }])), [items]);
  const set = (n: number, p: Partial<ChangeRequestDraftLine>) => setLines(ls => ls.map((l, i) => (i === n ? { ...l, ...p } : l)));
  const submit = async () => {
    const built = buildChangeRequestItems(lines, current);
    const errs = [...(title.trim() ? [] : ['Nhập tiêu đề.']), ...built.errors];
    setErrors(errs);
    if (errs.length) return;
    setBusy(true);
    try {
      const body = { title: title.trim(), reason: reason.trim() || null, variationId, items: built.items, rowVersion: initial?.rowVersion ?? null };
      if (initial) await api.updateChangeRequest(projectId, initial.id, body); else await api.createChangeRequest(projectId, body);
      toast.success('Đã lưu Change Request (nháp).'); onSaved();
    } catch (e) { setErrors([errText(e)]); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="lg" title={initial ? `Sửa ${initial.requestNo}` : 'Lập Change Request'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={submit}>Lưu nháp</Button></>}>
      <div className="space-y-3">
        {errors.length > 0 && <Alert tone="danger"><ul className="list-disc pl-4">{errors.map(e => <li key={e}>{e}</li>)}</ul></Alert>}
        <Field label="Tiêu đề" required><Input value={title} maxLength={255} onChange={e => setTitle(e.target.value)} /></Field>
        <Field label="Lý do / căn cứ"><Textarea value={reason} maxLength={2000} rows={2} onChange={e => setReason(e.target.value)} /></Field>
        {canCtr && <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Hợp đồng (để chọn phát sinh liên kết)"><Select value={contractId ?? ''} onChange={e => { setContractId(Number(e.target.value) || null); }}>
            <option value="">—</option>{contracts.data?.items.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.contractName}</option>)}</Select></Field>
          <Field label="Phát sinh hợp đồng liên kết" hint={variationId && !contractId ? `Đang liên kết #${initial?.variationNo ?? variationId}` : undefined}>
            <Select value={variationId ?? ''} onChange={e => setVariationId(Number(e.target.value) || null)}>
              <option value="">Không liên kết</option>
              {variationId && !contract.data?.variations.some(v => v.id === variationId) && <option value={variationId}>{initial?.variationNo ?? `#${variationId}`}</option>}
              {contract.data?.variations.filter(v => v.status !== 'CANCELLED' && v.status !== 'REJECTED').map(v => <option key={v.id} value={v.id}>{v.variationNo} – {v.title}</option>)}
            </Select></Field></div>}
        <div className="space-y-2">
          {lines.map((l, n) => {
            const w = l.wbsItemId != null ? current.get(l.wbsItemId) : undefined;
            return (
              <fieldset key={n} className="space-y-2 rounded-lg border border-line p-3" aria-label={`Hạng mục ${n + 1}`}>
                <div className="flex items-end gap-2">
                  <Field label="Hạng mục WBS" className="flex-1"><Select value={l.wbsItemId ?? ''} onChange={e => set(n, { wbsItemId: Number(e.target.value) || null })}>
                    <option value="">Chọn…</option>{items.filter(i => i.status !== 'INACTIVE').map(i => <option key={i.id} value={i.id}>{i.wbsCode} – {i.wbsName}</option>)}</Select></Field>
                  <Button variant="ghost" size="sm" icon={<Trash2 className="h-4 w-4" />} aria-label="Xóa dòng" onClick={() => setLines(ls => ls.filter((_, i) => i !== n))} />
                </div>
                {w && <p className="text-xs text-ink-muted">Hiện hành: {fmtDate(w.plannedStart)} → {fmtDate(w.plannedEnd)} · trọng số {fmtNumber(w.weight)}</p>}
                <div className="grid gap-2 sm:grid-cols-3">
                  <Field label="Bắt đầu mới"><Input type="date" value={l.newStart} onChange={e => set(n, { newStart: e.target.value })} /></Field>
                  <Field label="Kết thúc mới"><Input type="date" value={l.newEnd} onChange={e => set(n, { newEnd: e.target.value })} /></Field>
                  <Field label="Trọng số mới"><Input inputMode="decimal" value={l.newWeight} onChange={e => set(n, { newWeight: e.target.value })} /></Field>
                  <Field label="Khối lượng cũ"><Input inputMode="decimal" value={l.oldQuantity} onChange={e => set(n, { oldQuantity: e.target.value })} /></Field>
                  <Field label="Khối lượng mới"><Input inputMode="decimal" value={l.newQuantity} onChange={e => set(n, { newQuantity: e.target.value })} /></Field>
                  <Field label="Đơn vị"><Input value={l.unit} maxLength={30} onChange={e => set(n, { unit: e.target.value })} /></Field>
                  <Field label="Chi phí ước tính (đ)"><Input inputMode="decimal" value={l.estimatedCost} onChange={e => set(n, { estimatedCost: e.target.value })} /></Field>
                  <Field label="Ghi chú" className="sm:col-span-2"><Input value={l.note} maxLength={500} onChange={e => set(n, { note: e.target.value })} /></Field>
                </div>
              </fieldset>);
          })}
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setLines(ls => [...ls, emptyDraftLine()])}>Thêm hạng mục</Button>
        </div>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ baselines, variance, weekly plan
function SchedulePanel({ projectId, open }: { projectId: number; open: boolean }) {
  const baselines = useQuery({ queryKey: ['wbs-baselines', projectId], queryFn: () => wbsApi.baselines(projectId) });
  const variance = useQuery({ queryKey: ['plc-variance', projectId], queryFn: () => api.variance(projectId) });
  const canWbs = useCan(P.ops.wbsManage);
  const [busy, setBusy] = useState<number | null>(null);
  const submit = async (b: WbsBaselineDto) => {
    setBusy(b.id);
    try { await api.submitBaseline(projectId, b.id); toast.success(`Đã trình duyệt baseline V${b.baselineNo}.`); baselines.refetch(); }
    catch (e) { toast.error(errText(e)); } finally { setBusy(null); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Baseline tiến độ" subtitle="Tạo phiên bản ở WBS Builder (Tiến độ); trình duyệt tại đây. Baseline được duyệt gần nhất là baseline hiện hành để so sánh tiến độ." />
        {baselines.isLoading ? <PageLoader /> : baselines.error ? <ErrorState error={baselines.error} onRetry={() => baselines.refetch()} /> :
          !baselines.data?.length ? <EmptyState title="Chưa có baseline" /> : (
            <ul className="divide-y divide-line" data-testid="plc-baselines">{baselines.data.map(b => (
              <li key={b.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5 text-sm sm:px-5">
                <span><span className="font-medium">V{b.baselineNo} – {b.baselineName}</span>
                  <span className="block text-xs text-ink-muted">{b.itemCount} hạng mục · tạo {fmtDate(b.createdAt)}{b.approvedAt ? ` · duyệt ${fmtDate(b.approvedAt)}` : ''}</span></span>
                <span className="flex items-center gap-2">{b.isCurrent && <Badge tone="primary">Hiện hành</Badge>}<LabelBadge map={baselineStatus} status={b.status} />
                  {canWbs && open && b.status === 'DRAFT' && <Button size="sm" icon={<Send className="h-4 w-4" />} loading={busy === b.id} onClick={() => submit(b)}>Trình duyệt</Button>}</span>
              </li>))}</ul>)}
      </Card>
      <Card>
        <CardHeader title="So sánh với baseline hiện hành" subtitle={variance.data?.baseline ? `V${variance.data.baseline.baselineNo} – ${variance.data.baseline.baselineName}` : undefined} />
        {variance.isLoading ? <PageLoader /> : variance.error ? <ErrorState error={variance.error} onRetry={() => variance.refetch()} /> :
          !variance.data?.baseline ? <EmptyState title="Dự án chưa có baseline được duyệt" /> : (
            <CardBody className="space-y-2">
              {variance.data.lateCount > 0 && <Alert tone="warning">{variance.data.lateCount} hạng mục đã quá ngày kết thúc theo baseline mà chưa hoàn thành.</Alert>}
              <div className="overflow-x-auto"><table className="w-full text-left text-sm" data-testid="plc-variance">
                <thead className="text-xs text-ink-muted"><tr><th className="py-1 pr-2">WBS</th><th className="pr-2">Baseline</th><th className="pr-2">Kế hoạch hiện hành</th>
                  <th className="pr-2">Thực tế</th><th className="pr-2">Tiến độ</th><th className="pr-2">Kết thúc</th></tr></thead>
                <tbody className="divide-y divide-line">{variance.data.lines.map(l => (
                  <tr key={l.wbsItemId} className={l.late ? 'text-danger' : undefined}>
                    <td className="py-1 pr-2"><span className="font-medium">{l.wbsCode}</span> {l.wbsName}</td>
                    <td className="pr-2">{l.baselineStart || l.baselineEnd ? `${fmtDate(l.baselineStart)} → ${fmtDate(l.baselineEnd)}` : 'Mới thêm'}</td>
                    <td className="pr-2">{fmtDate(l.plannedStart)} → {fmtDate(l.plannedEnd)}</td>
                    <td className="pr-2">{l.actualStart ? `${fmtDate(l.actualStart)} → ${fmtDate(l.actualEnd)}` : '—'}</td>
                    <td className="pr-2">{fmtPercent(l.progressPercent)}</td><td className="pr-2">{slipText(l.finishSlipDays)}</td></tr>))}</tbody></table></div>
            </CardBody>)}
      </Card>
      <WeeklyPlanCard projectId={projectId} />
    </div>
  );
}

function WeeklyPlanCard({ projectId }: { projectId: number }) {
  const [week, setWeek] = useState(() => weekStartOf(today()));
  const canTask = useCan(P.work.view);
  const q = useQuery({ queryKey: ['plc-weekly', projectId, week], queryFn: () => api.weeklyPlan(projectId, week), enabled: canTask });
  if (!canTask) return null;
  return (
    <Card>
      <CardHeader title="Kế hoạch tuần" subtitle={`${fmtDate(week)} – ${fmtDate(addDays(week, 6))} · lấy từ công việc của dự án`}
        actions={<span className="flex gap-1">
          <Button size="sm" variant="ghost" icon={<ChevronLeft className="h-4 w-4" />} aria-label="Tuần trước" onClick={() => setWeek(addDays(week, -7))} />
          <Button size="sm" variant="ghost" onClick={() => setWeek(weekStartOf(today()))}>Tuần này</Button>
          <Button size="sm" variant="ghost" icon={<ChevronRight className="h-4 w-4" />} aria-label="Tuần sau" onClick={() => setWeek(addDays(week, 7))} /></span>} />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.tasks.length === 0 ? <EmptyState title="Không có công việc trong tuần" /> : (
        <CardBody className="space-y-2">
          <p className="text-sm text-ink-muted">{q.data.total} công việc · {q.data.done} hoàn thành · {q.data.overdue} quá hạn</p>
          <ul className="divide-y divide-line rounded-lg border border-line" data-testid="plc-weekly">{q.data.tasks.map(t => (
            <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm">
              <span><span className="font-medium">{t.taskNo ? `${t.taskNo} – ` : ''}{t.title}</span>
                <span className="block text-xs text-ink-muted">{fmtDate(t.startDate)} → {fmtDate(t.dueDate)}{t.wbsCode ? ` · WBS ${t.wbsCode}` : ''}{t.assigneeName ? ` · ${t.assigneeName}` : ''}</span></span>
              <span className="flex items-center gap-2">{t.overdue && <Badge tone="danger">Quá hạn</Badge>}<Badge tone={t.status === 'DONE' ? 'success' : 'neutral'}>{t.statusName ?? t.statusCode}</Badge>
                <span className="text-xs text-ink-muted">{fmtPercent(t.progressPercent)}</span></span>
            </li>))}</ul>
        </CardBody>)}
    </Card>
  );
}

// ------------------------------------------------------------------ closeout checklist
function CloseoutPanel({ projectId, editable }: { projectId: number; editable: boolean }) {
  const q = useQuery({ queryKey: ['plc-closeout', projectId], queryFn: () => api.checklists(projectId) });
  const templates = useQuery({ queryKey: ['plc-templates'], queryFn: api.templates });
  const hasCloseoutRight = useCan(P.prj.closeoutManage);
  const canManage = hasCloseoutRight && editable;
  const [create, setCreate] = useState(false);
  const [templateDlg, setTemplateDlg] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <div className="space-y-4">
      <Alert tone="info">Danh mục hồ sơ hoàn công do công ty tự lập theo mẫu của mình – hệ thống không đặt sẵn danh mục theo quy định (cần xác minh căn cứ pháp lý hiện hành khi lập mẫu).</Alert>
      <div className="flex flex-wrap gap-2">
        {canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCreate(true)}>Lập checklist cho dự án</Button>}
        {hasCloseoutRight && <Button size="sm" variant="secondary" icon={<ClipboardCheck className="h-4 w-4" />} onClick={() => setTemplateDlg(true)}>Mẫu checklist của công ty ({templates.data?.length ?? 0})</Button>}
      </div>
      {q.data.length === 0 ? <EmptyState title="Dự án chưa có checklist hồ sơ hoàn công" /> :
        q.data.map(c => <ChecklistCard key={c.id} projectId={projectId} c={c} canManage={canManage} onChanged={() => q.refetch()} />)}
      {create && <CreateChecklistDialog projectId={projectId} templates={templates.data ?? []} onClose={() => setCreate(false)} onSaved={() => { setCreate(false); q.refetch(); }} />}
      {templateDlg && <TemplatesDialog templates={templates.data ?? []} onClose={() => setTemplateDlg(false)} onChanged={() => templates.refetch()} />}
    </div>
  );
}

function ChecklistCard({ projectId, c, canManage, onChanged }: { projectId: number; c: CloseoutChecklistDto; canManage: boolean; onChanged: () => void }) {
  const p = checklistProgress(c);
  const [statusOf, setStatusOf] = useState<CloseoutItemDto | null>(null);
  const [add, setAdd] = useState(false);
  const qc = useQueryClient();
  const set = (r: CloseoutChecklistDto) => { qc.setQueryData<CloseoutChecklistDto[]>(['plc-closeout', projectId], ls => ls?.map(x => (x.id === r.id ? r : x))); onChanged(); };
  const remove = async (i: CloseoutItemDto) => {
    try { set(await api.deleteItem(projectId, c.id, i.id, i.rowVersion)); toast.success('Đã xóa mục.'); } catch (e) { toast.error(errText(e)); }
  };
  return (
    <Card>
      <CardHeader title={c.checklistName} subtitle={`${p.approved}/${p.required} mục bắt buộc đã duyệt`}
        actions={canManage && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setAdd(true)}>Thêm mục</Button>} />
      <CardBody className="space-y-2">
        <ProgressBar value={p.percent} tone={p.percent === 100 ? 'success' : 'primary'} />
        {c.items.length === 0 ? <p className="text-sm text-ink-muted">Checklist chưa có mục nào.</p> : (
          <ul className="divide-y divide-line rounded-lg border border-line">{c.items.map(i => (
            <li key={i.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm">
              <span className="min-w-0"><span className="font-medium">{i.itemName}</span>{!i.isRequired && <span className="text-xs text-ink-muted"> (không bắt buộc)</span>}
                <span className="block text-xs text-ink-muted">{i.wbsCode ? `WBS ${i.wbsCode} · ` : ''}{i.documentNo ? `Tài liệu ${i.documentNo} – ${i.documentTitle}` : 'Chưa gắn tài liệu'}{i.statusNote ? ` · ${i.statusNote}` : ''}</span></span>
              <span className="flex items-center gap-2"><LabelBadge map={closeoutItemStatus} status={i.status} />
                {canManage && <Button size="sm" variant="ghost" onClick={() => setStatusOf(i)}>Cập nhật</Button>}
                {canManage && i.status === 'NOT_SUBMITTED' && <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa ${i.itemName}`} onClick={() => remove(i)} />}</span>
            </li>))}</ul>)}
      </CardBody>
      {statusOf && <ItemStatusDialog projectId={projectId} checklistId={c.id} item={statusOf} onClose={() => setStatusOf(null)} onSaved={r => { setStatusOf(null); set(r); }} />}
      {add && <AddItemDialog projectId={projectId} checklistId={c.id} onClose={() => setAdd(false)} onSaved={r => { setAdd(false); set(r); }} />}
    </Card>
  );
}

function ItemStatusDialog({ projectId, checklistId, item, onClose, onSaved }: {
  projectId: number; checklistId: number; item: CloseoutItemDto; onClose: () => void; onSaved: (c: CloseoutChecklistDto) => void;
}) {
  const next = closeoutNextStatuses(item.status);
  const [status, setStatus] = useState(next[0] ?? item.status);
  const [documentId, setDocumentId] = useState<number | null>(item.documentId);
  const [note, setNote] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const docs = useQuery({ queryKey: ['plc-asbuilt', projectId], queryFn: () => documentApi.list({ projectId, category: 'ASBUILT', pageSize: 200 }) });
  const save = async () => {
    if (status !== 'NOT_SUBMITTED' && !documentId) { setErr('Chọn tài liệu hồ sơ hoàn công (loại ASBUILT) của dự án.'); return; }
    setBusy(true);
    try { onSaved(await api.itemStatus(projectId, checklistId, item.id, { status, documentId, note: note.trim() || null, rowVersion: item.rowVersion })); toast.success('Đã cập nhật.'); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title={item.itemName} footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Trạng thái mới"><Select value={status} onChange={e => setStatus(e.target.value)}>
          {next.map(s => <option key={s} value={s}>{closeoutItemStatus[s].label}</option>)}</Select></Field>
        {status !== 'NOT_SUBMITTED' && <Field label="Tài liệu hồ sơ hoàn công (ASBUILT)" required hint="Tải tài liệu ở tab Tài liệu với loại Hồ sơ hoàn công.">
          <Select value={documentId ?? ''} onChange={e => setDocumentId(Number(e.target.value) || null)}>
            <option value="">Chọn…</option>{docs.data?.items.map(d => <option key={d.id} value={d.id}>{d.documentNo} – {d.title}</option>)}</Select></Field>}
        <Field label="Ghi chú"><Input value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function AddItemDialog({ projectId, checklistId, onClose, onSaved }: { projectId: number; checklistId: number; onClose: () => void; onSaved: (c: CloseoutChecklistDto) => void }) {
  const wbs = useQuery({ queryKey: ['wbs', projectId], queryFn: () => constructionApi.progress(projectId) });
  const [name, setName] = useState('');
  const [required, setRequired] = useState(true);
  const [wbsItemId, setWbsItemId] = useState<number | null>(null);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!name.trim()) { setErr('Nhập tên mục hồ sơ.'); return; }
    setBusy(true);
    try { onSaved(await api.addItem(projectId, checklistId, { itemName: name.trim(), description: null, isRequired: required, sortOrder: null, wbsItemId })); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Thêm mục hồ sơ" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Thêm</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tên mục hồ sơ" required><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Hạng mục WBS"><Select value={wbsItemId ?? ''} onChange={e => setWbsItemId(Number(e.target.value) || null)}>
          <option value="">Toàn dự án</option>{wbs.data?.items.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Checkbox label="Bắt buộc trước khi đóng dự án" checked={required} onChange={setRequired} />
      </div>
    </Modal>
  );
}

function CreateChecklistDialog({ projectId, templates, onClose, onSaved }: { projectId: number; templates: CloseoutChecklistDto[]; onClose: () => void; onSaved: () => void }) {
  const [templateId, setTemplateId] = useState<number | null>(templates[0]?.id ?? null);
  const [name, setName] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const save = async () => {
    if (!templateId && !name.trim()) { setErr('Chọn mẫu hoặc nhập tên checklist.'); return; }
    setBusy(true);
    try { await api.createChecklist(projectId, { templateId, checklistName: name.trim() || null, description: null }); toast.success('Đã lập checklist.'); onSaved(); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} title="Lập checklist hồ sơ hoàn công" footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Từ mẫu của công ty"><Select value={templateId ?? ''} onChange={e => setTemplateId(Number(e.target.value) || null)}>
          <option value="">Không dùng mẫu</option>{templates.map(t => <option key={t.id} value={t.id}>{t.checklistName} ({t.items.length} mục)</option>)}</Select></Field>
        <Field label="Tên checklist" hint={templateId ? 'Để trống để dùng tên mẫu.' : undefined}><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function TemplatesDialog({ templates, onClose, onChanged }: { templates: CloseoutChecklistDto[]; onClose: () => void; onChanged: () => void }) {
  const [name, setName] = useState('');
  const [lines, setLines] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const create = async () => {
    // one item per line; a line starting with "?" is optional
    const items = lines.split('\n').map(l => l.trim()).filter(Boolean)
      .map((l, i) => ({ itemName: l.replace(/^\?\s*/, ''), description: null, isRequired: !l.startsWith('?'), sortOrder: (i + 1) * 10 }));
    if (!name.trim() || items.length === 0) { setErr('Nhập tên mẫu và ít nhất một mục.'); return; }
    setBusy(true);
    try { await api.createTemplate({ checklistName: name.trim(), description: null, items }); setName(''); setLines(''); setErr(undefined); onChanged(); toast.success('Đã tạo mẫu.'); }
    catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  const remove = async (t: CloseoutChecklistDto) => {
    try { await api.deleteTemplate(t.id); onChanged(); toast.success('Đã xóa mẫu.'); } catch (e) { toast.error(errText(e)); }
  };
  return (
    <Modal open onClose={onClose} size="lg" title="Mẫu checklist hồ sơ hoàn công của công ty" footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      <div className="space-y-4">
        {templates.length > 0 && <ul className="divide-y divide-line rounded-lg border border-line">{templates.map(t => (
          <li key={t.id} className="flex items-center justify-between gap-2 px-3 py-2 text-sm">
            <span><span className="font-medium">{t.checklistName}</span><span className="block text-xs text-ink-muted">{t.items.map(i => i.itemName).join(' · ')}</span></span>
            <Button size="sm" variant="ghost" icon={<Trash2 className="h-4 w-4" />} aria-label={`Xóa mẫu ${t.checklistName}`} onClick={() => remove(t)} />
          </li>))}</ul>}
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tên mẫu mới"><Input value={name} maxLength={255} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Các mục (mỗi dòng một mục; bắt đầu bằng ? nếu không bắt buộc)"><Textarea rows={5} value={lines} onChange={e => setLines(e.target.value)} /></Field>
        <Button loading={busy} onClick={create}>Tạo mẫu</Button>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ handover + warranty
function HandoverPanel({ projectId, editable }: { projectId: number; editable: boolean }) {
  const q = useQuery({ queryKey: ['plc-handover', projectId], queryFn: () => api.handovers(projectId) });
  const canManage = useCan(P.prj.closeoutManage) && editable;
  const [edit, setEdit] = useState<HandoverDto | 'new' | null>(null);
  const [view, setView] = useState<number | null>(null);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  return (
    <Card>
      <CardHeader title="Biên bản bàn giao" subtitle="Thời hạn bảo hành do công ty nhập theo hợp đồng (không đặt sẵn). Hết hạn bảo hành, hệ thống nhắc xem xét giải tỏa bảo lãnh bảo hành còn hiệu lực."
        actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setEdit('new')}>Lập biên bản</Button>} />
      {q.data.length === 0 ? <EmptyState title="Chưa có biên bản bàn giao" /> : (
        <ul className="divide-y divide-line" data-testid="plc-handovers">{q.data.map(h => (
          <li key={h.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
            <button type="button" className="min-w-0 text-left" onClick={() => setView(h.id)}>
              <span className="block font-medium text-primary">{h.handoverNo} – {h.title}</span>
              <span className="text-xs text-ink-muted">{fmtDate(h.handoverDate)} · {h.wbsCode ? `WBS ${h.wbsCode}` : 'Toàn dự án'} · nhận: {h.receiverName}
                {h.warrantyEndDate ? ` · bảo hành đến ${fmtDate(h.warrantyEndDate)}` : ''}</span>
            </button>
            <LabelBadge map={handoverStatus} status={h.status} />
          </li>))}</ul>)}
      {edit && <HandoverDialog projectId={projectId} initial={edit === 'new' ? null : edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); q.refetch(); }} />}
      {view != null && <HandoverView projectId={projectId} id={view} canManage={canManage} onClose={() => setView(null)} onEdit={h => { setView(null); setEdit(h); }} onChanged={() => q.refetch()} />}
    </Card>
  );
}

function HandoverView({ projectId, id, canManage, onClose, onEdit, onChanged }: {
  projectId: number; id: number; canManage: boolean; onClose: () => void; onEdit: (h: HandoverDto) => void; onChanged: () => void;
}) {
  const q = useQuery({ queryKey: ['plc-handover', projectId, id], queryFn: () => api.handover(projectId, id) });
  const [busy, setBusy] = useState(false);
  const act = async (f: (h: HandoverDto) => Promise<unknown>, ok: string) => {
    setBusy(true);
    try { await f(q.data!.handover); toast.success(ok); onChanged(); q.refetch(); } catch (e) { toast.error(errText(e)); } finally { setBusy(false); }
  };
  const d = q.data;
  const h = d?.handover;
  return (
    <Modal open onClose={onClose} size="lg" title={h ? `${h.handoverNo} – ${h.title}` : 'Biên bản bàn giao'}
      footer={<>{h && canManage && h.status === 'DRAFT' && <>
        <Button variant="secondary" loading={busy} onClick={() => act(x => api.cancelHandover(projectId, x.id, x.rowVersion), 'Đã hủy biên bản.')}>Hủy biên bản</Button>
        <Button variant="secondary" onClick={() => onEdit(h)}>Sửa</Button>
        <Button icon={<CheckCircle2 className="h-4 w-4" />} loading={busy} onClick={() => act(x => api.confirmHandover(projectId, x.id, x.rowVersion), 'Đã xác nhận bàn giao.')}>Xác nhận đã bàn giao</Button></>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      {!d || !h ? <PageLoader /> : (
        <div className="space-y-3 text-sm">
          <div className="flex flex-wrap items-center gap-2"><LabelBadge map={handoverStatus} status={h.status} />
            {h.portalApprovalNo && <Badge tone={h.portalApprovalStatus === 'APPROVED' ? 'success' : 'warning'}>Cổng CĐT {h.portalApprovalNo}: {h.portalApprovalStatus === 'APPROVED' ? 'đã duyệt' : 'chưa duyệt'}</Badge>}
            {h.milestoneName && <Badge tone="info">Mốc {h.milestoneName}</Badge>}</div>
          <dl className="grid gap-2 sm:grid-cols-2">
            <div><dt className="text-ink-muted">Ngày bàn giao</dt><dd>{fmtDate(h.handoverDate)}</dd></div>
            <div><dt className="text-ink-muted">Phạm vi</dt><dd>{h.wbsCode ? `${h.wbsCode} – ${h.wbsName}` : 'Toàn dự án'}</dd></div>
            <div><dt className="text-ink-muted">Bên nhận</dt><dd>{h.receiverName}{h.receiverPartnerName ? ` (${h.receiverPartnerName})` : ''}</dd></div>
            <div><dt className="text-ink-muted">Bảo hành</dt><dd>{h.warrantyMonths != null ? `${h.warrantyMonths} tháng – đến ${fmtDate(h.warrantyEndDate)}` : 'Chưa nhập'}</dd></div>
          </dl>
          {h.note && <p className="whitespace-pre-line">{h.note}</p>}
          <section aria-label="Bảo lãnh bảo hành">
            <h3 className="flex items-center gap-2 font-semibold"><CalendarClock className="h-4 w-4" />Bảo lãnh bảo hành của dự án</h3>
            {d.warrantyEnded && h.status === 'CONFIRMED' && d.warrantyGuarantees.some(g => g.status === 'ACTIVE') &&
              <Alert tone="warning" className="mt-1">Đã hết thời hạn bảo hành – kiểm tra nghĩa vụ bảo hành rồi xem xét giải tỏa bảo lãnh trong Sổ bảo lãnh.</Alert>}
            {d.warrantyGuarantees.length === 0 ? <p className="text-ink-muted">Không có bảo lãnh bảo hành trên hợp đồng của dự án.</p> : (
              <ul className="mt-1 divide-y divide-line rounded-lg border border-line">{d.warrantyGuarantees.map(g => (
                <li key={g.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-1.5">
                  <span><Link className="font-medium text-primary hover:underline" to={`/contracts/${g.contractId}`}>{g.guaranteeNo}</Link> · HĐ {g.contractNo} · {g.issuingBank}</span>
                  <span className="text-ink-muted">{fmtMoney(g.amount)} · hết hạn {fmtDate(g.expiryDate)} · {g.status}</span>
                </li>))}</ul>)}
          </section>
        </div>)}
    </Modal>
  );
}

function HandoverDialog({ projectId, initial, onClose, onSaved }: { projectId: number; initial: HandoverDto | null; onClose: () => void; onSaved: () => void }) {
  const wbs = useQuery({ queryKey: ['wbs', projectId], queryFn: () => constructionApi.progress(projectId) });
  const canCpt = useCan(P.cpt.view);
  const milestones = useQuery({ queryKey: ['cpt-admin-milestones', projectId], queryFn: () => portalAdminApi.milestones(projectId), enabled: canCpt });
  const approvals = useQuery({ queryKey: ['cpt-admin-approvals', projectId], queryFn: () => portalAdminApi.approvals(projectId), enabled: canCpt });
  const [v, setV] = useState({
    title: initial?.title ?? '', wbsItemId: initial?.wbsItemId ?? null as number | null, handoverDate: initial?.handoverDate ?? today(), receiverName: initial?.receiverName ?? '',
    warrantyMonths: initial?.warrantyMonths?.toString() ?? '', milestoneId: initial?.milestoneId ?? null as number | null,
    portalApprovalId: initial?.portalApprovalId ?? null as number | null, note: initial?.note ?? '',
  });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const months = v.warrantyMonths.trim() ? Number(v.warrantyMonths) : null;
  const save = async () => {
    if (!v.title.trim() || !v.receiverName.trim() || !v.handoverDate) { setErr('Nhập tiêu đề, ngày bàn giao và bên nhận.'); return; }
    if (months != null && (!Number.isInteger(months) || months < 0 || months > 600)) { setErr('Thời hạn bảo hành từ 0 đến 600 tháng.'); return; }
    setBusy(true);
    try {
      const body = { title: v.title.trim(), wbsItemId: v.wbsItemId, handoverDate: v.handoverDate, receiverName: v.receiverName.trim(), receiverPartnerId: initial?.receiverPartnerId ?? null,
        warrantyMonths: months, milestoneId: v.milestoneId, portalApprovalId: v.portalApprovalId, note: v.note.trim() || null, rowVersion: initial?.rowVersion ?? null };
      if (initial) await api.updateHandover(projectId, initial.id, body); else await api.createHandover(projectId, body);
      toast.success('Đã lưu biên bản bàn giao.'); onSaved();
    } catch (e) { setErr(errText(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open onClose={onClose} size="lg" title={initial ? `Sửa ${initial.handoverNo}` : 'Lập biên bản bàn giao'}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tiêu đề" required><Input value={v.title} maxLength={255} onChange={e => setV({ ...v, title: e.target.value })} /></Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Phạm vi (nhánh WBS)"><Select value={v.wbsItemId ?? ''} onChange={e => setV({ ...v, wbsItemId: Number(e.target.value) || null })}>
            <option value="">Toàn dự án</option>{wbs.data?.items.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
          <Field label="Ngày bàn giao" required><Input type="date" value={v.handoverDate} onChange={e => setV({ ...v, handoverDate: e.target.value })} /></Field>
          <Field label="Bên nhận" required><Input value={v.receiverName} maxLength={255} onChange={e => setV({ ...v, receiverName: e.target.value })} /></Field>
          <Field label="Thời hạn bảo hành (tháng)" hint={months != null && v.handoverDate ? `Hết bảo hành: ${fmtDate(warrantyEnd(v.handoverDate, months))}` : 'Nhập theo hợp đồng'}>
            <Input inputMode="numeric" value={v.warrantyMonths} onChange={e => setV({ ...v, warrantyMonths: e.target.value })} /></Field>
          {canCpt && <Field label="Mốc bàn giao"><Select value={v.milestoneId ?? ''} onChange={e => setV({ ...v, milestoneId: Number(e.target.value) || null })}>
            <option value="">Không liên kết</option>{milestones.data?.filter(m => m.type === 'HANDOVER' && m.status !== 'CANCELLED').map(m => <option key={m.id} value={m.id}>{m.name}</option>)}</Select></Field>}
          {canCpt && <Field label="Yêu cầu duyệt hồ sơ bàn giao (cổng CĐT)" hint="Nếu liên kết, chủ đầu tư phải duyệt trước khi xác nhận bàn giao.">
            <Select value={v.portalApprovalId ?? ''} onChange={e => setV({ ...v, portalApprovalId: Number(e.target.value) || null })}>
              <option value="">Không liên kết</option>{approvals.data?.filter(a => a.requestType === 'HANDOVER' && a.status !== 'CANCELLED').map(a => <option key={a.id} value={a.id}>{a.approvalNo} – {a.title}</option>)}</Select></Field>}
        </div>
        <Field label="Ghi chú"><Textarea rows={2} maxLength={2000} value={v.note} onChange={e => setV({ ...v, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}
