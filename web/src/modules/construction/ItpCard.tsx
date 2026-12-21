// D6-05 (V127): ITP / hold points of a project – plans per WBS item or work type (WBS node type), the state of each step per WBS item, and the
// company setting quality.itpEnforcement. Results are recorded with the existing quality inspections (pick the step in "Lập phiếu kiểm tra").
import { useLayoutEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Edit3, Pause, Play, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, Select, Skeleton, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { itpApi } from '../../services/itpApi';
import type { WbsItemDto } from '../../types/operations';
import type { HoldPointStatus, ItpEnforcement, ItpPlanListItem, ItpPointType } from '../../types/quality';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import {
  draftFromPlan, groupByWbs, holdPointNotice, itpEnforcement, itpPlanStatus, itpPointType, itpStepState, moveStep, newStep, planInput, validatePlanDraft, type ItpPlanDraft,
} from './itp';

const errMsg = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

function ItpPlanDialog({ projectId, planId, open, onClose, wbs }: { projectId: number; planId?: number; open: boolean; onClose: () => void; wbs: WbsItemDto[] }) {
  const qc = useQueryClient();
  const plan = useQuery({ queryKey: ['itp-plan', planId], queryFn: () => itpApi.plan(planId!), enabled: open && !!planId });
  const [d, setD] = useState<ItpPlanDraft>(() => draftFromPlan());
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setD(draftFromPlan(planId ? plan.data : undefined)); setErrs({}); } }, [open, planId, plan.data]);
  const nodeTypes = useMemo(() => [...new Set(wbs.map(w => w.nodeType?.trim()).filter((x): x is string => !!x))].sort(), [wbs]);
  const active = wbs.filter(w => w.status === 'ACTIVE');
  const setStep = (i: number, patch: Partial<ItpPlanDraft['steps'][number]>) => setD({ ...d, steps: d.steps.map((s, k) => (k === i ? { ...s, ...patch } : s)) });
  const save = async () => {
    const fe = validatePlanDraft(d);
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = planInput(d, projectId, plan.data?.rowVersion);
      if (planId) await itpApi.update(planId, body); else await itpApi.create(body);
      qc.invalidateQueries({ queryKey: ['itp-plans', projectId] }); qc.invalidateQueries({ queryKey: ['itp-plan', planId] });
      toast.success('Đã lưu ITP (nháp) – áp dụng để bắt đầu kiểm điểm dừng.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={planId ? `Sửa ITP ${plan.data?.planCode ?? ''}` : 'Thêm kế hoạch kiểm tra (ITP)'} size="xl"
      description="Các bước kiểm theo trình tự thi công. Điểm dừng (H): chưa kiểm tra đạt thì báo cáo tiến độ / nghiệm thu hạng mục bị cảnh báo hoặc chặn theo cài đặt công ty. Ngưỡng tiến độ để trống = 100%."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} disabled={!!planId && !plan.data} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {planId && plan.error ? <ErrorState error={plan.error} onRetry={() => plan.refetch()} /> : (
        <div className="space-y-4">
          <div className="grid gap-4 sm:grid-cols-2">
            <Field label="Mã ITP" required error={errs.planCode}><Input value={d.planCode} maxLength={50} onChange={e => setD({ ...d, planCode: e.target.value })} /></Field>
            <Field label="Tên ITP" required error={errs.planName}><Input value={d.planName} maxLength={255} onChange={e => setD({ ...d, planName: e.target.value })} /></Field>
            <Field label="Áp dụng cho" required>
              <Select value={d.scope} disabled={!!planId} onChange={e => setD({ ...d, scope: e.target.value as ItpPlanDraft['scope'] })}>
                <option value="WBS">Hạng mục WBS của dự án (gồm các hạng mục con)</option>
                <option value="TYPE">Loại công việc trong dự án</option>
                <option value="COMPANY">Loại công việc – mọi dự án của công ty</option>
              </Select></Field>
            {d.scope === 'WBS'
              ? <Field label="Hạng mục WBS" required error={errs.wbsItemId}><Select value={d.wbsId} onChange={e => setD({ ...d, wbsId: e.target.value })}>
                  <option value="">— Chọn —</option>{active.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
              : <Field label="Loại công việc (loại nút WBS)" required error={errs.workType} hint="So khớp với loại nút của hạng mục WBS, không phân biệt hoa thường.">
                  <Input list="itp-node-types" value={d.workType} maxLength={30} onChange={e => setD({ ...d, workType: e.target.value })} />
                  <datalist id="itp-node-types">{nodeTypes.map(t => <option key={t} value={t} />)}</datalist></Field>}
            <Field label="Mô tả" className="sm:col-span-2"><Textarea value={d.description} maxLength={2000} onChange={e => setD({ ...d, description: e.target.value })} /></Field>
          </div>
          <div>
            <div className="mb-2 flex items-center justify-between"><p className="text-sm font-medium">Bước kiểm</p>
              <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setD({ ...d, steps: [...d.steps, newStep('WITNESS')] })}>Thêm bước</Button></div>
            {errs.items && <Alert tone="danger" className="mb-2">{errs.items}</Alert>}
            <ol className="space-y-3">{d.steps.map((s, i) => (
              <li key={s.key} className="rounded-lg border border-line p-3">
                <div className="grid gap-3 sm:grid-cols-12">
                  <span className="text-sm font-semibold tabular-nums sm:col-span-1 sm:pt-8">{i + 1}.</span>
                  <Field label="Bước kiểm" className="sm:col-span-5"><Input aria-label={`Tên bước ${i + 1}`} value={s.stepName} maxLength={255} onChange={e => setStep(i, { stepName: e.target.value })} /></Field>
                  <Field label="Loại điểm" className="sm:col-span-3"><Select aria-label={`Loại điểm bước ${i + 1}`} value={s.pointType} onChange={e => setStep(i, { pointType: e.target.value as ItpPointType })}>
                    {(Object.keys(itpPointType) as ItpPointType[]).map(k => <option key={k} value={k}>{itpPointType[k].label}</option>)}</Select></Field>
                  <Field label="Ngưỡng tiến độ (%)" className="sm:col-span-3" hint="Kiểm khi báo cáo đạt mức này"><Input inputMode="decimal" placeholder="100" value={s.gate} onChange={e => setStep(i, { gate: e.target.value })} /></Field>
                  <Field label="Các bên tham gia" className="sm:col-span-6"><Input value={s.parties} maxLength={500} placeholder="VD: TVGS, chỉ huy trưởng, nhà thầu phụ" onChange={e => setStep(i, { parties: e.target.value })} /></Field>
                  <Field label="Tiêu chí chấp nhận" className="sm:col-span-6"><Input value={s.criteria} maxLength={1000} onChange={e => setStep(i, { criteria: e.target.value })} /></Field>
                </div>
                <div className="mt-1 flex justify-end gap-1">
                  <IconButton label="Lên" disabled={i === 0} onClick={() => setD({ ...d, steps: moveStep(d.steps, i, -1) })}><ArrowUp className="h-4 w-4" /></IconButton>
                  <IconButton label="Xuống" disabled={i === d.steps.length - 1} onClick={() => setD({ ...d, steps: moveStep(d.steps, i, 1) })}><ArrowDown className="h-4 w-4" /></IconButton>
                  <IconButton label="Xóa bước" onClick={() => setD({ ...d, steps: d.steps.filter((_, k) => k !== i) })}><Trash2 className="h-4 w-4" /></IconButton>
                </div>
              </li>))}</ol>
          </div>
        </div>)}
    </Modal>
  );
}

const scopeLabel = (p: ItpPlanListItem) =>
  p.projectId == null ? `Mọi dự án · loại ${p.workType}` : p.wbsItemId != null ? `WBS ${p.wbsCode}${p.workType ? ` · loại ${p.workType}` : ''}` : `Loại ${p.workType}`;

function ItpSettings() {
  const qc = useQueryClient();
  const s = useQuery({ queryKey: ['itp-settings'], queryFn: itpApi.settings });
  if (!s.data) return null;
  const change = async (v: ItpEnforcement) => {
    try { await itpApi.saveSettings(v); qc.invalidateQueries({ queryKey: ['itp-settings'] }); toast.success('Đã lưu cài đặt điểm dừng của công ty.'); } catch (e) { toast.error(errMsg(e)); }
  };
  return s.data.canManage
    ? <Select aria-label="Chế độ kiểm điểm dừng của công ty" className="w-auto" value={s.data.itpEnforcement} onChange={e => change(e.target.value as ItpEnforcement)}>
        {(Object.keys(itpEnforcement) as ItpEnforcement[]).map(k => <option key={k} value={k}>Công ty: {itpEnforcement[k]}</option>)}</Select>
    : <Badge tone={s.data.itpEnforcement === 'BLOCK' ? 'danger' : s.data.itpEnforcement === 'WARN' ? 'warning' : 'neutral'}>Công ty: {itpEnforcement[s.data.itpEnforcement]}</Badge>;
}

export function ProjectItpCard({ projectId, editable, wbs }: { projectId: number; editable: boolean; wbs: WbsItemDto[] }) {
  const qc = useQueryClient();
  const canManage = useCan(P.ops.qualityManage) && editable;
  const plans = useQuery({ queryKey: ['itp-plans', projectId], queryFn: () => itpApi.plans(projectId) });
  const [wbsFilter, setWbsFilter] = useState('');
  const status = useQuery({ queryKey: ['itp-status', projectId, wbsFilter], queryFn: () => itpApi.status(projectId, wbsFilter ? Number(wbsFilter) : null) });
  const [edit, setEdit] = useState<{ id?: number } | null>(null);
  const [del, setDel] = useState<ItpPlanListItem>();
  const groups = useMemo(() => groupByWbs(status.data ?? []), [status.data]);
  const act = async (p: ItpPlanListItem, fn: (rv: string) => Promise<unknown>, ok: string) => {
    try { const full = await itpApi.plan(p.id); await fn(full.rowVersion); toast.success(ok); qc.invalidateQueries({ queryKey: ['itp-plans', projectId] }); qc.invalidateQueries({ queryKey: ['itp-status', projectId] }); qc.invalidateQueries({ queryKey: ['itp-plan', p.id] }); }
    catch (e) { toast.error(errMsg(e)); }
  };
  return (
    <Card>
      <CardHeader title="Kế hoạch kiểm tra & thử nghiệm (ITP)" subtitle="Điểm dừng / chứng kiến / xem xét hồ sơ theo hạng mục WBS hoặc loại công việc. Kết quả ghi bằng phiếu kiểm tra chất lượng."
        actions={<><ItpSettings />{canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setEdit({})}>Thêm ITP</Button>}</>} />
      {plans.error ? <ErrorState error={plans.error} onRetry={() => plans.refetch()} /> : !plans.data ? <Skeleton className="m-4 h-16" /> : plans.data.length === 0 ? <EmptyState title="Chưa có ITP" description="Thêm ITP cho hạng mục WBS hoặc loại công việc để theo dõi điểm dừng." /> : (
        <ul className="divide-y divide-line">{plans.data.map(p => (
          <li key={p.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1">
              <p className="text-sm font-medium">{p.planCode} · {p.planName}</p>
              <p className="text-xs text-ink-muted">{scopeLabel(p)} · {p.itemCount} bước, {p.holdCount} điểm dừng{p.activatedAt ? ` · áp dụng từ ${fmtDateTime(p.activatedAt)}` : ''}</p>
            </div>
            <Badge tone={itpPlanStatus[p.status]?.tone ?? 'neutral'}>{itpPlanStatus[p.status]?.label ?? p.status}</Badge>
            {canManage && p.status !== 'ACTIVE' && <IconButton label={`Sửa ${p.planCode}`} onClick={() => setEdit({ id: p.id })}><Edit3 className="h-4 w-4" /></IconButton>}
            {canManage && p.status !== 'ACTIVE' && <Button size="sm" icon={<Play className="h-4 w-4" />} onClick={() => act(p, rv => itpApi.activate(p.id, rv), `Đã áp dụng ${p.planCode}.`)}>Áp dụng</Button>}
            {canManage && p.status === 'ACTIVE' && <Button size="sm" variant="secondary" icon={<Pause className="h-4 w-4" />} onClick={() => act(p, rv => itpApi.deactivate(p.id, rv), `Đã ngừng áp dụng ${p.planCode}.`)}>Ngừng</Button>}
            {canManage && p.status === 'DRAFT' && <IconButton label={`Xóa ${p.planCode}`} onClick={() => setDel(p)}><Trash2 className="h-4 w-4" /></IconButton>}
          </li>))}</ul>)}
      <div className="border-t border-line p-4">
        <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm font-medium">Trạng thái bước kiểm theo hạng mục</p>
          <Select aria-label="Lọc theo hạng mục WBS" className="w-auto" value={wbsFilter} onChange={e => setWbsFilter(e.target.value)}>
            <option value="">Mọi hạng mục</option>{wbs.filter(w => w.status === 'ACTIVE').map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select>
        </div>
        {status.error ? <ErrorState error={status.error} onRetry={() => status.refetch()} /> : !status.data ? <Skeleton className="h-12" /> : groups.length === 0 ? <p className="text-sm text-ink-muted">Không có bước kiểm nào của ITP đang áp dụng.</p> : (
          <div className="space-y-3">{groups.map(g => (
            <div key={g.wbsItemId}>
              <p className="mb-1 text-sm font-medium">{g.wbsCode} – {g.wbsName} {g.open > 0 ? <Badge tone="warning">{g.open} bước chưa đạt</Badge> : <Badge tone="success">Đã đạt hết</Badge>}</p>
              <ul className="space-y-1">{g.steps.map(s => (
                <li key={`${s.planId}-${s.itpItemId}`} className="flex flex-wrap items-center gap-2 text-sm">
                  <Badge tone={itpPointType[s.pointType].tone}>{itpPointType[s.pointType].label}</Badge>
                  <span className="min-w-0 flex-1">{s.planCode} · {s.seqNo}. {s.stepName}{s.parties ? <span className="text-xs text-ink-muted"> · {s.parties}</span> : null}{s.progressGate < 100 ? <span className="text-xs text-ink-muted"> · từ {s.progressGate}%</span> : null}</span>
                  {s.inspectionNo && <span className="text-xs text-ink-muted">{s.inspectionNo}{s.inspectionDate ? ` · ${fmtDate(s.inspectionDate)}` : ''}</span>}
                  <Badge tone={itpStepState[s.state].tone}>{itpStepState[s.state].label}</Badge>
                </li>))}</ul>
            </div>))}</div>)}
      </div>
      <ItpPlanDialog projectId={projectId} planId={edit?.id} open={!!edit} onClose={() => setEdit(null)} wbs={wbs} />
      <ConfirmDialog open={!!del} title={`Xóa ITP ${del?.planCode ?? ''}?`} message="Chỉ xóa được ITP nháp." confirmLabel="Xóa" tone="danger" onClose={() => setDel(undefined)}
        onConfirm={async () => { if (del) await act(del, rv => itpApi.remove(del.id, rv), `Đã xóa ${del.planCode}.`); setDel(undefined); }} />
    </Card>
  );
}

/** Acceptance page: ITP steps not passed on the acceptance's WBS (a warning, or blocking under BLOCK for hold points). */
export function HoldPointWarnings({ enforcement, open, className }: { enforcement?: ItpEnforcement | null; open?: HoldPointStatus[] | null; className?: string }) {
  const notice = holdPointNotice(enforcement ? { enforcement, open: open ?? [], blocked: enforcement === 'BLOCK' && (open ?? []).some(s => s.pointType === 'HOLD') } : null);
  if (!notice) return null;
  return (
    <Alert tone={notice.tone} className={className}>
      <p className="font-medium">ITP / điểm dừng: {notice.title}</p>
      <ul className="mt-1 list-disc pl-5 text-sm">{notice.lines.map(l => <li key={l}>{l}</li>)}</ul>
    </Alert>
  );
}
