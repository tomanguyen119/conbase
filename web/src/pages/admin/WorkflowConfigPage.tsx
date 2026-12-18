import { useLayoutEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, Edit3, GitBranch, PlayCircle, Plus, Power, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { EntityPicker, ProjectPicker } from '../../components/EntityPicker';
import { HttpError } from '../../services/http';
import { adminApi } from '../../services/api';
import { orgApi, workflowConfigApi } from '../../services/platformApi';
import { useCan } from '../../hooks/usePermission';
import { P } from '../../types/permissions';
import type { DefinitionDto, DefinitionInput, StepInput } from '../../types/platform';
import { ConditionEditor, toCondForm, toStepCondition, type CondForm } from '../../modules/workflow/ConditionEditor';
import { SimulationDialog } from '../../modules/workflow/SimulationDialog';
import { fmtMoney, parseNumber } from '../../utils/format';
import { approvalMode, approverType, documentType } from '../../utils/labels';

const pickUsers = async (q: string) => (await workflowConfigApi.candidates(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }));

interface StepForm {
  stepName: string; approvalMode: string; approverType: string; roleId: string; userId: number | null; userName: string | null; minAmount: string; sla: string; allowDelegate: boolean;
  escalateRoleId: string; skipIfApproved: boolean;
  // V093 – shared workflow-engine design
  managerLevel: string; quorum: string; conditions: CondForm[]; allowReturn: boolean; requireCommentOnReject: boolean;
}
const newStep = (): StepForm => ({ stepName: '', approvalMode: 'ANY', approverType: 'ROLE', roleId: '', userId: null, userName: null, minAmount: '', sla: '24', allowDelegate: true, escalateRoleId: '', skipIfApproved: false,
  managerLevel: '1', quorum: '2', conditions: [], allowReturn: true, requireCommentOnReject: true });

function DefinitionDialog({ open, onClose, initial }: { open: boolean; onClose: () => void; initial?: DefinitionDto }) {
  const qc = useQueryClient();
  const canSeeRoles = useCan(P.core.roleView);
  const roles = useQuery({ queryKey: ['roles'], queryFn: adminApi.roles, enabled: open && canSeeRoles, retry: false });
  const types = useQuery({ queryKey: ['wf-doc-types'], queryFn: workflowConfigApi.documentTypes, enabled: open, staleTime: 3_600_000 });
  const branches = useQuery({ queryKey: ['org-branches'], queryFn: orgApi.branches, enabled: open, retry: false });
  const [simDraft, setSimDraft] = useState<DefinitionInput | null>(null);
  const empty = { code: '', name: '', type: 'PURCHASE_REQUEST', scope: 'COMPANY', branchId: '', projectId: null as number | null, projectLabel: null as string | null, min: '', max: '', priority: '0' };
  const [f, setF] = useState(empty);
  const [steps, setSteps] = useState<StepForm[]>([newStep()]);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErr(undefined);
    if (!initial) { setF(empty); setSteps([newStep()]); return; }
    setF({ code: initial.workflowCode, name: initial.workflowName, type: initial.documentType, scope: initial.projectId ? 'PROJECT' : initial.branchId ? 'BRANCH' : 'COMPANY',
      branchId: initial.branchId?.toString() ?? '', projectId: initial.projectId, projectLabel: initial.projectId ? `#${initial.projectId}` : null,
      min: initial.minAmount?.toString() ?? '', max: initial.maxAmount?.toString() ?? '', priority: String(initial.priority) });
    setSteps(initial.steps.map(s => ({ stepName: s.stepName, approvalMode: s.approvalMode, approverType: s.approverType, roleId: s.approverRoleId?.toString() ?? '',
      userId: s.approverUserId, userName: s.approverUserName, minAmount: s.minAmount?.toString() ?? '', sla: s.slaHours?.toString() ?? '', allowDelegate: s.allowDelegate,
      escalateRoleId: s.escalateToRoleId?.toString() ?? '', skipIfApproved: s.skipIfApproved ?? false,
      managerLevel: s.managerLevel?.toString() ?? '1', quorum: s.quorumCount?.toString() ?? '2', conditions: (s.conditions ?? []).map(toCondForm),
      allowReturn: s.allowReturn ?? true, requireCommentOnReject: s.requireCommentOnReject ?? true })));
  }, [open, initial]); // eslint-disable-line react-hooks/exhaustive-deps
  const setStep = (i: number, patch: Partial<StepForm>) => setSteps(s => s.map((x, j) => (j === i ? { ...x, ...patch } : x)));
  const move = (i: number, d: number) => setSteps(s => { const n = [...s]; [n[i], n[i + d]] = [n[i + d], n[i]]; return n; });
  const fields = useQuery({ queryKey: ['wf-cond-fields', f.type], queryFn: () => workflowConfigApi.conditionFields(f.type), enabled: open, retry: false });
  /** Builds the payload (shared by save and "simulate the draft"); returns an error text instead when the form is incomplete. */
  const build = (): DefinitionInput | string => {
    if (!f.code.trim() || !f.name.trim()) return 'Nhập mã và tên quy trình.';
    if (steps.length === 0) return 'Quy trình cần ít nhất một bước.';
    const out: StepInput[] = [];
    for (const [i, s] of steps.entries()) {
      if (!s.stepName.trim()) return `Bước ${i + 1}: nhập tên bước.`;
      if (s.approverType === 'ROLE' && !s.roleId) return `Bước ${i + 1}: chọn vai trò duyệt.`;
      if (s.approverType === 'USER' && !s.userId) return `Bước ${i + 1}: chọn người duyệt.`;
      if (s.escalateRoleId && !s.sla) return `Bước ${i + 1}: cần thời hạn SLA để leo thang.`;
      if (s.approvalMode === 'QUORUM' && s.approverType !== 'ROLE') return `Bước ${i + 1}: duyệt đủ n người chỉ dùng với bước theo vai trò.`;
      const quorum = Number(s.quorum);
      if (s.approvalMode === 'QUORUM' && !(Number.isInteger(quorum) && quorum >= 1 && quorum <= 50)) return `Bước ${i + 1}: số người cần duyệt từ 1 đến 50.`;
      const conditions = [];
      for (const c of s.conditions) {
        const r = toStepCondition(c, fields.data ?? []);
        if (typeof r === 'string') return `Bước ${i + 1}, điều kiện: ${r}.`;
        conditions.push(r);
      }
      out.push({ stepNo: i + 1, stepName: s.stepName.trim(), approvalMode: s.approvalMode, approverType: s.approverType,
        approverRoleId: s.approverType === 'ROLE' ? Number(s.roleId) : null, approverUserId: s.approverType === 'USER' ? s.userId : null,
        minAmount: s.minAmount ? parseNumber(s.minAmount) : null, slaHours: s.sla ? Number(s.sla) : null, allowDelegate: s.allowDelegate,
        escalateToRoleId: s.escalateRoleId ? Number(s.escalateRoleId) : null, skipIfApproved: s.skipIfApproved,
        managerLevel: s.approverType === 'LINE_MANAGER' ? Number(s.managerLevel) : null, quorumCount: s.approvalMode === 'QUORUM' ? quorum : null,
        conditions, allowReturn: s.allowReturn, requireCommentOnReject: s.requireCommentOnReject });
    }
    if (f.scope === 'BRANCH' && !f.branchId) return 'Chọn chi nhánh áp dụng.';
    if (f.scope === 'PROJECT' && !f.projectId) return 'Chọn dự án áp dụng.';
    return {
      workflowCode: f.code.trim(), workflowName: f.name.trim(), documentType: f.type, companyId: null,
      branchId: f.scope === 'BRANCH' ? Number(f.branchId) : null, projectId: f.scope === 'PROJECT' ? f.projectId : null,
      minAmount: f.min ? parseNumber(f.min) : null, maxAmount: f.max ? parseNumber(f.max) : null, priority: Number(f.priority) || 0, isActive: true, steps: out,
    };
  };
  const simulateDraft = () => { const d = build(); if (typeof d === 'string') return setErr(d); setErr(undefined); setSimDraft(d); };
  const save = async () => {
    const input = build();
    if (typeof input === 'string') return setErr(input);
    setBusy(true); setErr(undefined);
    try {
      await workflowConfigApi.save(input);
      toast.success(initial ? 'Đã lưu phiên bản mới.' : 'Đã tạo quy trình.'); void qc.invalidateQueries({ queryKey: ['wf-definitions'] }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  const roleOptions = roles.data?.map(r => <option key={r.id} value={r.id}>{r.roleName}</option>);
  return (
    <>
    <Modal open={open && !simDraft} onClose={onClose} size="xl" title={initial ? `Sửa quy trình ${initial.workflowCode}` : 'Thêm quy trình phê duyệt'}
      description="Lưu tạo phiên bản mới; chứng từ đang duyệt tiếp tục theo phiên bản cũ. Người trình không bao giờ tự duyệt chứng từ của mình."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        <Button variant="secondary" icon={<PlayCircle className="h-4 w-4" />} onClick={simulateDraft}>Mô phỏng bản nháp</Button>
        <Button loading={busy} onClick={save}>{initial ? 'Lưu phiên bản mới' : 'Tạo quy trình'}</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {!canSeeRoles && <Alert tone="warning" className="mb-3">Bạn không có quyền xem vai trò – chỉ cấu hình được bước theo người cụ thể / quản lý.</Alert>}
      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <Field label="Mã quy trình" required hint={initial ? 'Giữ nguyên mã để tạo phiên bản mới' : undefined}>
          <Input value={f.code} maxLength={50} disabled={!!initial} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên quy trình" required><Input value={f.name} maxLength={255} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Loại chứng từ" required><Select value={f.type} onChange={e => { setF({ ...f, type: e.target.value }); setSteps(st => st.map(x => ({ ...x, conditions: [] }))); }}>
          {(types.data ?? [f.type]).map(t => <option key={t} value={t}>{documentType[t] ?? t}</option>)}</Select></Field>
        <Field label="Phạm vi áp dụng"><Select value={f.scope} onChange={e => setF({ ...f, scope: e.target.value })}>
          <option value="COMPANY">Toàn công ty</option><option value="BRANCH">Một chi nhánh</option><option value="PROJECT">Một dự án</option></Select></Field>
        {f.scope === 'BRANCH' && <Field label="Chi nhánh" required><Select value={f.branchId} onChange={e => setF({ ...f, branchId: e.target.value })}>
          <option value="">— Chọn —</option>{branches.data?.map(b => <option key={b.id} value={b.id}>{b.branchName}</option>)}</Select></Field>}
        {f.scope === 'PROJECT' && <Field label="Dự án" required><ProjectPicker value={f.projectId} valueLabel={f.projectLabel} onChange={(id, label) => setF({ ...f, projectId: id, projectLabel: label })} /></Field>}
        <Field label="Ưu tiên" hint="0–1000; số lớn được chọn trước khi nhiều quy trình cùng khớp"><Input inputMode="numeric" value={f.priority} onChange={e => setF({ ...f, priority: e.target.value })} /></Field>
        <Field label="Giá trị từ (VND)"><Input inputMode="decimal" value={f.min} onChange={e => setF({ ...f, min: e.target.value })} /></Field>
        <Field label="Giá trị đến (VND)"><Input inputMode="decimal" value={f.max} onChange={e => setF({ ...f, max: e.target.value })} /></Field>
      </div>
      <h3 className="mb-2 mt-6 text-sm font-semibold text-ink">Các bước duyệt (theo thứ tự)</h3>
      <ol className="space-y-3">
        {steps.map((s, i) => (
          <li key={i} className="rounded-lg border border-line p-3">
            <div className="mb-3 flex items-center gap-2">
              <span className="flex h-7 w-7 items-center justify-center rounded-full bg-primary-soft text-sm font-semibold text-primary">{i + 1}</span>
              <Input aria-label={`Tên bước ${i + 1}`} placeholder="Tên bước, ví dụ: Trưởng phòng duyệt" value={s.stepName} maxLength={255} onChange={e => setStep(i, { stepName: e.target.value })} />
              <Button size="sm" variant="ghost" aria-label="Lên" disabled={i === 0} icon={<ArrowUp className="h-4 w-4" />} onClick={() => move(i, -1)} />
              <Button size="sm" variant="ghost" aria-label="Xuống" disabled={i === steps.length - 1} icon={<ArrowDown className="h-4 w-4" />} onClick={() => move(i, 1)} />
              <Button size="sm" variant="ghost" aria-label={`Xóa bước ${i + 1}`} disabled={steps.length === 1} icon={<Trash2 className="h-4 w-4" />} onClick={() => setSteps(st => st.filter((_, j) => j !== i))} />
            </div>
            <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <Field label="Người duyệt"><Select value={s.approverType} onChange={e => setStep(i, { approverType: e.target.value })}>
                {Object.entries(approverType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
              {s.approverType === 'ROLE' && <Field label="Vai trò"><Select value={s.roleId} onChange={e => setStep(i, { roleId: e.target.value })}><option value="">— Chọn —</option>{roleOptions}</Select></Field>}
              {s.approverType === 'LINE_MANAGER' && <Field label="Cấp quản lý" hint="1 = quản lý trực tiếp; 2 = quản lý của người đó…"><Select value={s.managerLevel} onChange={e => setStep(i, { managerLevel: e.target.value })}>
                {[1, 2, 3, 4, 5].map(n => <option key={n} value={n}>Cấp {n}</option>)}</Select></Field>}
              {s.approverType === 'USER' && <Field label="Người cụ thể"><EntityPicker queryKey="wf-step-user" search={pickUsers} value={s.userId} valueLabel={s.userName}
                onChange={(id, label) => setStep(i, { userId: id, userName: label })} /></Field>}
              <Field label="Cách duyệt"><Select value={s.approvalMode} onChange={e => setStep(i, { approvalMode: e.target.value })}>
                {Object.entries(approvalMode).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
              {s.approvalMode === 'QUORUM' && <Field label="Số người cần duyệt" hint="Trong số người có vai trò ở bước này"><Input inputMode="numeric" value={s.quorum} onChange={e => setStep(i, { quorum: e.target.value })} /></Field>}
              <Field label="Chỉ khi giá trị ≥ (VND)" hint="Trống = luôn áp dụng"><Input inputMode="decimal" value={s.minAmount} onChange={e => setStep(i, { minAmount: e.target.value })} /></Field>
              <Field label="Thời hạn SLA (giờ)"><Input inputMode="numeric" value={s.sla} onChange={e => setStep(i, { sla: e.target.value })} /></Field>
              <Field label="Leo thang tới vai trò" hint="Báo khi quá 2 lần SLA"><Select value={s.escalateRoleId} onChange={e => setStep(i, { escalateRoleId: e.target.value })}>
                <option value="">— Không leo thang —</option>{roleOptions}</Select></Field>
              <div className="flex items-end pb-2"><Checkbox label="Cho phép ủy quyền" checked={s.allowDelegate} onChange={v => setStep(i, { allowDelegate: v })} /></div>
              <div className="flex items-end pb-2 sm:col-span-2"><Checkbox label="Tự bỏ qua nếu người duyệt đã duyệt ở bước trước" checked={s.skipIfApproved}
                onChange={v => setStep(i, { skipIfApproved: v })} /></div>
              <div className="flex items-end pb-2"><Checkbox label="Cho phép trả lại người trình" checked={s.allowReturn} onChange={v => setStep(i, { allowReturn: v })} /></div>
              <div className="flex items-end pb-2"><Checkbox label="Bắt buộc ghi lý do khi từ chối" checked={s.requireCommentOnReject} onChange={v => setStep(i, { requireCommentOnReject: v })} /></div>
            </div>
            <div className="mt-3"><ConditionEditor fields={fields.data ?? []} value={s.conditions} stepNo={i + 1} onChange={v => setStep(i, { conditions: v })} /></div>
          </li>
        ))}
      </ol>
      <Button className="mt-3" size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={steps.length >= 10} onClick={() => setSteps(s => [...s, newStep()])}>Thêm bước</Button>
    </Modal>
    {/* the editor stays mounted (and keeps its state) while the draft is simulated */}
    {simDraft && <SimulationDialog open draft={simDraft} onClose={() => setSimDraft(null)} />}
    </>
  );
}

export default function WorkflowConfigPage() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['wf-definitions'], queryFn: workflowConfigApi.definitions });
  const [showOld, setShowOld] = useState(false);
  const [dialog, setDialog] = useState<{ open: boolean; d?: DefinitionDto }>({ open: false });
  const [deactivating, setDeactivating] = useState<DefinitionDto>();
  const [simulate, setSimulate] = useState(false);
  const groups = useMemo(() => {
    const m = new Map<string, DefinitionDto[]>();
    for (const d of (q.data ?? []).filter(x => showOld || x.isActive)) m.set(d.documentType, [...(m.get(d.documentType) ?? []), d]);
    return [...m.entries()].sort((a, b) => (documentType[a[0]] ?? a[0]).localeCompare(documentType[b[0]] ?? b[0], 'vi'));
  }, [q.data, showOld]);
  const scope = (d: DefinitionDto) => (d.projectId ? `Dự án #${d.projectId}` : d.branchId ? `Chi nhánh #${d.branchId}` : 'Toàn công ty');
  const range = (d: DefinitionDto) => (d.minAmount == null && d.maxAmount == null ? 'Mọi giá trị' : `${d.minAmount != null ? `từ ${fmtMoney(d.minAmount)}` : ''}${d.maxAmount != null ? ` đến ${fmtMoney(d.maxAmount)}` : ''}`.trim());
  return (
    <>
      <PageHeader title="Quy trình duyệt" subtitle="Cấu hình các bước duyệt theo loại chứng từ, phạm vi và giá trị – không cần sửa mã nguồn hay cơ sở dữ liệu."
        actions={<>
          <Button variant="secondary" icon={<PlayCircle className="h-4 w-4" />} onClick={() => setSimulate(true)}>Mô phỏng</Button>
          <Button icon={<Plus className="h-4 w-4" />} onClick={() => setDialog({ open: true })}>Thêm quy trình</Button>
        </>} />
      <div className="mb-3"><Checkbox label="Hiện cả phiên bản cũ / đã tắt" checked={showOld} onChange={setShowOld} /></div>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : groups.length === 0
        ? <Card><EmptyState icon={<GitBranch className="h-6 w-6" />} title="Chưa có quy trình" /></Card> : (
          <div className="space-y-4">
            {groups.map(([type, defs]) => (
              <Card key={type}>
                <CardHeader title={documentType[type] ?? type} subtitle={`${defs.filter(d => d.isActive).length} quy trình đang dùng`} />
                <ul className="divide-y divide-line">
                  {defs.map(d => (
                    <li key={d.id} className="px-4 py-3 sm:px-5">
                      <div className="flex flex-wrap items-center gap-2">
                        <p className="min-w-0 flex-1 font-medium text-ink">{d.workflowName} <span className="text-sm font-normal text-ink-muted">({d.workflowCode} · v{d.versionNo})</span></p>
                        {d.isActive ? <Badge tone="success">Đang dùng</Badge> : <Badge>Đã tắt</Badge>}
                        {d.isActive && <>
                          <Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setDialog({ open: true, d })}>Sửa</Button>
                          <Button size="sm" variant="ghost" icon={<Power className="h-4 w-4" />} onClick={() => setDeactivating(d)}>Tắt</Button>
                        </>}
                      </div>
                      <p className="mt-1 text-sm text-ink-muted">{scope(d)} · {range(d)} · ưu tiên {d.priority}</p>
                      <ol className="mt-2 flex flex-wrap gap-2 text-sm" aria-label="Các bước">
                        {d.steps.map(s => (
                          <li key={s.id} className="rounded-md bg-slate-50 px-2 py-1 text-ink">
                            {s.stepNo}. {s.stepName} – {s.approverType === 'ROLE' ? s.approverRoleName : s.approverType === 'USER' ? s.approverUserName
                              : s.approverType === 'LINE_MANAGER' ? `Quản lý trực tiếp cấp ${s.managerLevel ?? 1}` : approverType[s.approverType]}
                            {s.approvalMode === 'QUORUM' && <span className="text-ink-muted"> (đủ {s.quorumCount} người)</span>}
                            {s.approvalMode === 'ALL' && <span className="text-ink-muted"> (tất cả)</span>}
                            {s.minAmount != null && <span className="text-ink-muted"> (≥ {fmtMoney(s.minAmount)})</span>}
                            {s.slaHours != null && <span className="text-ink-muted"> · {s.slaHours}h</span>}
                            {s.skipIfApproved && <span className="text-ink-muted"> · bỏ qua nếu đã duyệt</span>}
                            {s.conditionText && <span className="text-ink-muted"> · khi {s.conditionText}</span>}
                            {s.allowReturn === false && <span className="text-ink-muted"> · không trả lại</span>}
                          </li>
                        ))}
                      </ol>
                    </li>
                  ))}
                </ul>
              </Card>
            ))}
          </div>
        )}
      <DefinitionDialog open={dialog.open} initial={dialog.d} onClose={() => setDialog({ open: false })} />
      {simulate && <SimulationDialog open onClose={() => setSimulate(false)} />}
      <ConfirmDialog open={!!deactivating} onClose={() => setDeactivating(undefined)} title="Tắt quy trình" confirmLabel="Tắt quy trình" tone="danger"
        message={`Tắt “${deactivating?.workflowName ?? ''}”? Chứng từ mới sẽ dùng quy trình khác còn phù hợp – nếu không còn quy trình nào, loại chứng từ này không trình duyệt được. Chứng từ đang duyệt không bị ảnh hưởng.`}
        onConfirm={async () => { await workflowConfigApi.deactivate(deactivating!.id); toast.success('Đã tắt quy trình.'); void qc.invalidateQueries({ queryKey: ['wf-definitions'] }); }} />
    </>
  );
}
