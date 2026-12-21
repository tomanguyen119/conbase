// D6-04 (BAD-030 §3.1–3.3): crews / shifts, crew attendance, work orders, company site policy and the subcontract site quantity of an acceptance.
import { useEffect, useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Edit3, Plus, Send, Trash2, UserPlus, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, Checkbox, EmptyState, ErrorState, Field, IconButton, Input, Modal, Select, Skeleton, Textarea, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { PartnerPicker } from '../../components/PartnerPicker';
import { EntityPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { boqApi } from '../../services/commercialApi';
import { contractApi } from '../../services/procurementApi';
import { hrOnlineApi } from '../../services/platformApi';
import { constructionApi } from '../../services/operationsApi';
import { acceptanceApi } from '../../services/financeApi';
import { attendanceApi, crewApi, sitePolicyApi, workOrderApi } from '../../services/siteResourcesApi';
import { today } from '../purchasing/shared';
import { P } from '../../types/permissions';
import type { AcceptanceDetail, QuantityCapRule } from '../../types/finance';
import type { CrewAttendanceDetail, CrewDetail, CrewMemberDto, CrewType, ShiftDto } from '../../types/siteResources';
import { fmtDate, fmtMoney, fmtNumber, parseNumber } from '../../utils/format';
import { attendanceLineErrors, attendanceStatus, attendanceSummary, contractSiteWarnings, costPreview, crewType, quantityCapRule, rateSource, workOrderProgress } from './siteResources';

const errMsg = (e: unknown) => (e instanceof HttpError ? e.message : String(e));
const fail = (e: unknown, set: (x: Record<string, string>) => void) => { if (e instanceof HttpError) set({ ...e.fieldErrors, _: e.message }); else toast.error(e); };

/** Subcontracts (and other cost contracts) of a project that are in force – for crews' piece-work contract and work orders. */
function useProjectContracts(projectId: number | null, enabled: boolean, onlySubcontract: boolean) {
  return useQuery({
    queryKey: ['contracts', 'site-resources', projectId, onlySubcontract], enabled: enabled && projectId != null,
    queryFn: async () => (await contractApi.list({ projectId: projectId!, pageSize: 200 })).items
      .filter(c => c.direction === 'COST' && (!onlySubcontract || c.contractType === 'SUBCONTRACT') && (c.status === 'ACTIVE' || c.status === 'COMPLETED')),
  });
}

// ---- company site policy -------------------------------------------------------------------------------------------------------

/** Company policy: subcontract acceptance cap (NONE / WARN / BLOCK, default WARN) and piece-rate crew labour costing (default off). */
export function SitePolicyCard() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['site-policy'], queryFn: sitePolicyApi.get });
  const save = async (i: { quantityCap?: QuantityCapRule; crewLaborCostEnabled?: boolean }) => {
    try { await sitePolicyApi.save(i); qc.invalidateQueries({ queryKey: ['site-policy'] }); toast.success('Đã lưu chính sách hiện trường.'); } catch (e) { toast.error(errMsg(e)); }
  };
  const p = q.data;
  return (
    <Card>
      <CardHeader title="Chính sách hiện trường – thầu phụ – tổ đội" subtitle="Áp cho chứng từ lập sau khi đổi; chứng từ đã lập giữ quy tắc lúc lập." />
      <CardBody className="space-y-4">
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !p ? <Skeleton className="h-16" /> : <>
          <Field label="Nghiệm thu thầu phụ vượt khối lượng hiện trường đã xác nhận của chính hợp đồng" hint={quantityCapRule[p.quantityCap].hint}>
            <Select value={p.quantityCap} disabled={!p.canManage} onChange={e => save({ quantityCap: e.target.value as QuantityCapRule })}>
              {(Object.keys(quantityCapRule) as QuantityCapRule[]).map(k => <option key={k} value={k}>{quantityCapRule[k].label}</option>)}</Select></Field>
          <Checkbox label="Ghi chi phí nhân công khoán khi duyệt bảng chấm công (không áp cho người có HĐ lao động – lương đi qua HrOnline)" checked={p.crewLaborCostEnabled}
            disabled={!p.canManage} onChange={v => save({ crewLaborCostEnabled: v })} />
        </>}
      </CardBody>
    </Card>
  );
}

// ---- subcontract site quantity on an acceptance ---------------------------------------------------------------------------------

/** Per BOQ item of a subcontract acceptance: quantity verified for this contract on site against its acceptances. */
export function AcceptanceContractSite({ a }: { a: AcceptanceDetail }) {
  const lines = a.contractSite ?? [];
  if (lines.length === 0) return null;
  const warnings = contractSiteWarnings(lines, a.quantityCapRule);
  return (
    <div className="space-y-2">
      <h3 className="text-sm font-semibold">Khối lượng hiện trường đã xác nhận theo hợp đồng {a.contractNo}
        <span className="ml-2 font-normal text-ink-muted">{a.quantityCapRule ? `Chính sách: ${quantityCapRule[a.quantityCapRule].label}` : 'Lập trước chính sách – không kiểm'}</span></h3>
      {warnings.map(w => <Alert key={w.text} tone={w.tone}>{w.text}</Alert>)}
      <div className="overflow-x-auto"><table className="w-full text-sm">
        <thead><tr className="text-left text-xs text-ink-muted"><th className="py-1">Công tác</th><th className="text-right">Đã xác nhận (HĐ)</th><th className="text-right">Đã duyệt</th><th className="text-right">Chờ duyệt</th><th className="text-right">Kỳ này</th></tr></thead>
        <tbody>{lines.map(l => (
          <tr key={l.boqItemId} className={l.exceeds ? 'text-danger' : undefined}><td className="py-1">{l.itemNo} – {l.description ?? ''}</td><td className="text-right tabular-nums">{fmtNumber(l.verified)}</td>
            <td className="text-right tabular-nums">{fmtNumber(l.accepted)}</td><td className="text-right tabular-nums">{fmtNumber(l.pending)}</td><td className="text-right tabular-nums">{fmtNumber(l.current)}</td></tr>))}</tbody>
      </table></div>
    </div>
  );
}

/** Contract overview for a new subcontract acceptance: what the site verified for the contract and what is still available to accept. */
export function ContractSiteOverviewPanel({ contractId }: { contractId: number | null }) {
  const q = useQuery({ queryKey: ['contract-site', contractId], queryFn: () => acceptanceApi.contractSite(contractId!), enabled: contractId != null });
  if (contractId == null || !q.data || q.data.lines.length === 0) return null;
  return (
    <Alert tone="info">
      <p className="font-medium">Khối lượng hiện trường đã xác nhận theo {q.data.contractNo} (chính sách: {quantityCapRule[q.data.quantityCap].label})</p>
      <ul className="mt-1 space-y-0.5">{q.data.lines.map(l => (
        <li key={l.contractLineId}>{l.itemNo}: đã xác nhận {fmtNumber(l.verified)} {l.uomCode ?? ''} · đã nghiệm thu {fmtNumber(l.accepted)} · chờ duyệt {fmtNumber(l.pending)} ·
          <b> còn được nghiệm thu {fmtNumber(l.available)}</b></li>))}</ul>
    </Alert>
  );
}

// ---- crews & shifts --------------------------------------------------------------------------------------------------------------

function ShiftDialog({ open, shift, onClose }: { open: boolean; shift?: ShiftDto; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ code: '', name: '', start: '', end: '', factor: '1', active: true });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setErrs({});
    setF(shift ? { code: shift.shiftCode, name: shift.shiftName, start: shift.startTime ?? '', end: shift.endTime ?? '', factor: String(shift.factor), active: shift.isActive }
      : { code: '', name: '', start: '', end: '', factor: '1', active: true });
  }, [open, shift]);
  const save = async () => {
    setBusy(true);
    try {
      const body = { shiftCode: f.code.trim(), shiftName: f.name.trim(), startTime: f.start || null, endTime: f.end || null, factor: parseNumber(f.factor), isActive: f.active, rowVersion: shift?.rowVersion ?? null };
      if (shift) await crewApi.updateShift(shift.id, body); else await crewApi.createShift(body);
      qc.invalidateQueries({ queryKey: ['shifts'] }); toast.success('Đã lưu ca làm việc.'); onClose();
    } catch (e) { fail(e, setErrs); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={shift ? 'Sửa ca làm việc' : 'Thêm ca làm việc'} description="Hệ số công do công ty tự khai báo (ví dụ ca đêm); không cài sẵn hệ số pháp định."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã ca" required error={errs.shiftCode}><Input value={f.code} maxLength={30} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên ca" required error={errs.shiftName}><Input value={f.name} maxLength={100} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Bắt đầu" error={errs.startTime}><Input type="time" value={f.start} onChange={e => setF({ ...f, start: e.target.value })} /></Field>
        <Field label="Kết thúc" error={errs.endTime}><Input type="time" value={f.end} onChange={e => setF({ ...f, end: e.target.value })} /></Field>
        <Field label="Hệ số công" error={errs.factor} hint="> 0 và ≤ 5"><Input inputMode="decimal" value={f.factor} onChange={e => setF({ ...f, factor: e.target.value })} /></Field>
        <div className="flex items-end"><Checkbox label="Đang sử dụng" checked={f.active} onChange={v => setF({ ...f, active: v })} /></div>
      </div>
    </Modal>
  );
}

function CrewDialog({ open, crew, projectId, onClose, onSaved }: { open: boolean; crew?: CrewDetail; projectId: number; onClose: () => void; onSaved: (c: CrewDetail) => void }) {
  const qc = useQueryClient();
  const empty = { code: '', name: '', type: 'INTERNAL' as CrewType, partnerId: null as number | null, partnerName: null as string | null, contractId: '', leader: '', phone: '', rate: '', active: true };
  const [f, setF] = useState(empty);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const contracts = useProjectContracts(projectId, open, false);
  useEffect(() => {
    if (!open) return;
    setErrs({});
    setF(crew ? { code: crew.crewCode, name: crew.crewName, type: crew.crewType, partnerId: crew.partnerId, partnerName: crew.partnerName, contractId: crew.contractId ? String(crew.contractId) : '',
      leader: crew.leaderName ?? '', phone: crew.leaderPhone ?? '', rate: crew.dailyRate == null ? '' : String(crew.dailyRate), active: crew.isActive } : empty);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, crew]);
  const options = (contracts.data ?? []).filter(c => f.partnerId == null || c.partnerId === f.partnerId);
  const save = async () => {
    setBusy(true);
    try {
      const body = { crewCode: f.code.trim(), crewName: f.name.trim(), crewType: f.type, partnerId: f.partnerId, contractId: f.contractId ? Number(f.contractId) : null,
        leaderName: f.leader.trim() || null, leaderPhone: f.phone.trim() || null, dailyRate: parseNumber(f.rate), costCodeId: crew?.costCodeId ?? null, isActive: f.active, rowVersion: crew?.rowVersion ?? null };
      const saved = crew ? await crewApi.update(crew.id, body) : await crewApi.create(body);
      qc.invalidateQueries({ queryKey: ['crews'] }); qc.invalidateQueries({ queryKey: ['crew', saved.id] }); toast.success('Đã lưu tổ đội.'); onSaved(saved); onClose();
    } catch (e) { fail(e, setErrs); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={crew ? `Sửa tổ đội ${crew.crewCode}` : 'Thêm tổ đội'}
      description="Đơn giá khoán dùng khi công ty bật ghi chi phí khoán; nếu tổ có HĐ khoán với dòng đơn vị Công trên dự án, đơn giá của HĐ được ưu tiên."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mã tổ đội" required error={errs.crewCode}><Input value={f.code} maxLength={30} onChange={e => setF({ ...f, code: e.target.value })} /></Field>
        <Field label="Tên tổ đội" required error={errs.crewName}><Input value={f.name} maxLength={200} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
        <Field label="Loại" error={errs.crewType}><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value as CrewType })}>
          {Object.entries(crewType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Thầu phụ" required={f.type === 'SUBCONTRACTOR'} error={errs.partnerId}>
          <PartnerPicker role="SUBCONTRACTOR" value={f.partnerId} valueLabel={f.partnerName} onChange={(id, l) => setF({ ...f, partnerId: id, partnerName: l, contractId: '' })} /></Field>
        <Field label="HĐ khoán (tùy chọn)" error={errs.contractId} className="sm:col-span-2"><Select value={f.contractId} onChange={e => setF({ ...f, contractId: e.target.value })}>
          <option value="">— Không —</option>{options.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.contractName} ({c.partnerName})</option>)}</Select></Field>
        <Field label="Tổ trưởng" error={errs.leaderName}><Input value={f.leader} maxLength={150} onChange={e => setF({ ...f, leader: e.target.value })} /></Field>
        <Field label="Điện thoại tổ trưởng" error={errs.leaderPhone}><Input value={f.phone} maxLength={30} onChange={e => setF({ ...f, phone: e.target.value })} /></Field>
        <Field label="Đơn giá công khoán của tổ (đ/công)" error={errs.dailyRate}><Input inputMode="decimal" value={f.rate} onChange={e => setF({ ...f, rate: e.target.value })} /></Field>
        <div className="flex items-end"><Checkbox label="Đang hoạt động" checked={f.active} onChange={v => setF({ ...f, active: v })} /></div>
      </div>
    </Modal>
  );
}

function MemberDialog({ crewId, member, open, onClose }: { crewId: number; member?: CrewMemberDto; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [hr, setHr] = useState(false);
  const [f, setF] = useState({ hrId: null as number | null, hrLabel: null as string | null, name: '', idNo: '', trade: '', joined: '', left: '', active: true });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    if (!open) return;
    setErrs({});
    setHr(!!member?.hrEmployeeId);
    setF({ hrId: member?.hrEmployeeId ?? null, hrLabel: member?.hrEmployeeId ? member.fullName : null, name: member?.hrEmployeeId ? '' : member?.fullName ?? '', idNo: member?.idNumber ?? '',
      trade: member?.tradeName ?? '', joined: member?.joinedOn ?? '', left: member?.leftOn ?? '', active: member?.isActive ?? true });
  }, [open, member]);
  const save = async () => {
    setBusy(true);
    try {
      const body = { hrEmployeeId: hr ? f.hrId : null, fullName: hr ? null : f.name.trim() || null, idNumber: hr ? null : f.idNo.trim() || null, tradeName: f.trade.trim() || null,
        joinedOn: f.joined || null, leftOn: f.left || null, isActive: f.active, rowVersion: member?.rowVersion ?? null };
      if (member) await crewApi.updateMember(crewId, member.id, body); else await crewApi.addMember(crewId, body);
      qc.invalidateQueries({ queryKey: ['crew', crewId] }); qc.invalidateQueries({ queryKey: ['crews'] }); toast.success('Đã lưu thành viên.'); onClose();
    } catch (e) { fail(e, setErrs); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={member ? 'Sửa thành viên' : 'Thêm thành viên'}
      description="Lưu tối thiểu: họ tên, số CCCD không bắt buộc, không lưu ảnh giấy tờ. Nhân viên HrOnline lấy tên từ danh sách nhân sự và không sinh chi phí khoán."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <div className="sm:col-span-2"><Checkbox label="Nhân viên có hợp đồng lao động (HrOnline)" checked={hr} disabled={!!member} onChange={setHr} /></div>
        {hr ? <Field label="Nhân viên HrOnline" required error={errs.hrEmployeeId} className="sm:col-span-2">
          <EntityPicker queryKey="hr-employee" value={f.hrId} valueLabel={f.hrLabel} onChange={(id, l) => setF({ ...f, hrId: id, hrLabel: l })} placeholder="Tìm nhân viên theo tên, mã…"
            search={async s => (await hrOnlineApi.employees({ search: s || undefined, pageSize: 20 })).items.map(x => ({ id: x.id, label: x.fullName, sub: [x.employeeCode, x.jobTitle].filter(Boolean).join(' · ') }))} /></Field>
          : <>
            <Field label="Họ tên" required error={errs.fullName}><Input value={f.name} maxLength={150} onChange={e => setF({ ...f, name: e.target.value })} /></Field>
            <Field label="Số CCCD (không bắt buộc)" error={errs.idNumber}><Input value={f.idNo} maxLength={20} onChange={e => setF({ ...f, idNo: e.target.value })} /></Field>
          </>}
        <Field label="Nghề" error={errs.tradeName}><Input value={f.trade} maxLength={100} onChange={e => setF({ ...f, trade: e.target.value })} /></Field>
        <div className="flex items-end"><Checkbox label="Đang làm việc" checked={f.active} onChange={v => setF({ ...f, active: v })} /></div>
        <Field label="Ngày vào tổ" error={errs.joinedOn}><Input type="date" value={f.joined} onChange={e => setF({ ...f, joined: e.target.value })} /></Field>
        <Field label="Ngày rời tổ" error={errs.leftOn}><Input type="date" value={f.left} onChange={e => setF({ ...f, left: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function CrewView({ id, projectId, onClose }: { id: number | null; projectId: number; onClose: () => void }) {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['crew', id], queryFn: () => crewApi.get(id!), enabled: id != null });
  const [edit, setEdit] = useState(false);
  const [member, setMember] = useState<{ m?: CrewMemberDto } | null>(null);
  const c = q.data;
  const remove = async (m: CrewMemberDto) => {
    try { await crewApi.removeMember(c!.id, m.id); qc.invalidateQueries({ queryKey: ['crew', id] }); toast.success('Đã xóa thành viên.'); } catch (e) { toast.error(errMsg(e)); }
  };
  return (
    <Modal open={id != null} onClose={onClose} size="lg" title={c ? `${c.crewCode} – ${c.crewName}` : 'Tổ đội'}
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !c ? <Skeleton className="h-24" /> : <div className="space-y-4">
        <dl className="grid gap-2 text-sm sm:grid-cols-2">
          <div><dt className="text-ink-muted">Loại</dt><dd>{crewType[c.crewType]}{c.partnerName ? ` – ${c.partnerName}` : ''}</dd></div>
          <div><dt className="text-ink-muted">Tổ trưởng</dt><dd>{[c.leaderName, c.leaderPhone].filter(Boolean).join(' · ') || '—'}</dd></div>
          <div><dt className="text-ink-muted">Đơn giá khoán của tổ</dt><dd className="tabular-nums">{c.dailyRate == null ? '—' : fmtMoney(c.dailyRate)}</dd></div>
          <div><dt className="text-ink-muted">HĐ khoán</dt><dd>{c.contractNo ?? '—'}{c.contractRate != null ? ` (đơn giá công ${fmtMoney(c.contractRate)})` : ''}</dd></div>
        </dl>
        <div className="flex items-center justify-between"><h3 className="text-sm font-semibold">Thành viên ({c.members.filter(m => m.isActive).length})</h3>
          {c.canManage && <div className="flex gap-2"><Button size="sm" variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa tổ</Button>
            <Button size="sm" icon={<UserPlus className="h-4 w-4" />} onClick={() => setMember({})}>Thêm người</Button></div>}</div>
        {c.members.length === 0 ? <EmptyState title="Chưa có thành viên" /> : <ul className="divide-y divide-line rounded-lg border border-line">{c.members.map(m => (
          <li key={m.id} className="flex flex-wrap items-center gap-2 px-3 py-2 text-sm">
            <span className="min-w-0 flex-1">{m.fullName}<span className="block text-xs text-ink-muted">{[m.employeeCode, m.tradeName, m.idNumber && `CCCD ${m.idNumber}`].filter(Boolean).join(' · ')}</span></span>
            {m.hasEmploymentContract && <Badge tone="info">HĐ lao động – không tính khoán</Badge>}
            {!m.isActive && <Badge>Ngừng</Badge>}
            {c.canManage && <><IconButton label={`Sửa ${m.fullName}`} onClick={() => setMember({ m })}><Edit3 className="h-4 w-4" /></IconButton>
              <IconButton label={`Xóa ${m.fullName}`} onClick={() => remove(m)}><Trash2 className="h-4 w-4" /></IconButton></>}
          </li>))}</ul>}
        <CrewDialog open={edit} crew={c} projectId={projectId} onClose={() => setEdit(false)} onSaved={() => undefined} />
        <MemberDialog crewId={c.id} member={member?.m} open={member != null} onClose={() => setMember(null)} />
      </div>}
    </Modal>
  );
}

export function CrewsCard({ projectId }: { projectId: number }) {
  const canManage = useCan(P.ops.crewManage);
  const [inactive, setInactive] = useState(false);
  const crews = useQuery({ queryKey: ['crews', inactive], queryFn: () => crewApi.list({ includeInactive: inactive }) });
  const shifts = useQuery({ queryKey: ['shifts', true], queryFn: () => crewApi.shifts(true) });
  const [crewOpen, setCrewOpen] = useState(false);
  const [view, setView] = useState<number | null>(null);
  const [shift, setShift] = useState<{ s?: ShiftDto } | null>(null);
  return (
    <Card>
      <CardHeader title="Tổ đội & ca làm việc" subtitle="Danh mục dùng chung của công ty."
        actions={canManage && <div className="flex gap-2"><Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setShift({})}>Thêm ca</Button>
          <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setCrewOpen(true)}>Thêm tổ đội</Button></div>} />
      <CardBody className="space-y-4">
        <div className="flex flex-wrap gap-2">{(shifts.data ?? []).map(s => (
          <button key={s.id} type="button" disabled={!canManage} onClick={() => setShift({ s })} className="rounded-full border border-line px-3 py-1 text-xs hover:bg-slate-50 disabled:cursor-default">
            {s.shiftCode} – {s.shiftName}{s.startTime ? ` ${s.startTime}–${s.endTime ?? ''}` : ''} · hệ số {fmtNumber(s.factor)}{s.isActive ? '' : ' (ngừng)'}</button>))}
          {shifts.data?.length === 0 && <span className="text-sm text-ink-muted">Chưa khai báo ca – chấm công không theo ca.</span>}</div>
        <Checkbox label="Hiện cả tổ đội ngừng hoạt động" checked={inactive} onChange={setInactive} />
        {crews.error ? <ErrorState error={crews.error} onRetry={() => crews.refetch()} /> : !crews.data ? <Skeleton className="h-16" /> : crews.data.length === 0 ? <EmptyState title="Chưa có tổ đội" /> : (
          <ul className="divide-y divide-line rounded-lg border border-line">{crews.data.map(c => (
            <li key={c.id}><button type="button" onClick={() => setView(c.id)} className="flex w-full flex-wrap items-center gap-3 px-3 py-2 text-left text-sm hover:bg-slate-50">
              <span className="min-w-0 flex-1 font-medium">{c.crewCode} – {c.crewName}<span className="block text-xs font-normal text-ink-muted">
                {[crewType[c.crewType], c.partnerName, c.contractNo && `HĐ ${c.contractNo}`, c.leaderName].filter(Boolean).join(' · ')}</span></span>
              <span className="text-xs text-ink-muted">{c.memberCount} người</span>{!c.isActive && <Badge>Ngừng</Badge>}
            </button></li>))}</ul>)}
      </CardBody>
      <CrewDialog open={crewOpen} projectId={projectId} onClose={() => setCrewOpen(false)} onSaved={c => setView(c.id)} />
      <CrewView id={view} projectId={projectId} onClose={() => setView(null)} />
      <ShiftDialog open={shift != null} shift={shift?.s} onClose={() => setShift(null)} />
    </Card>
  );
}

// ---- attendance ------------------------------------------------------------------------------------------------------------------

let lineSeq = 0;
interface AttLine { key: number; memberId: number | null; manDays: string }

function AttendanceDialog({ projectId, open, att, onClose, onSaved }: { projectId: number; open: boolean; att?: CrewAttendanceDetail; onClose: () => void; onSaved: (a: CrewAttendanceDetail) => void }) {
  const qc = useQueryClient();
  const crews = useQuery({ queryKey: ['crews', false], queryFn: () => crewApi.list({}), enabled: open });
  const shifts = useQuery({ queryKey: ['shifts', false], queryFn: () => crewApi.shifts(false), enabled: open });
  const wbs = useQuery({ queryKey: ['progress', projectId], queryFn: () => constructionApi.progress(projectId), enabled: open });
  const policy = useQuery({ queryKey: ['site-policy'], queryFn: sitePolicyApi.get, enabled: open });
  const [f, setF] = useState({ crewId: '', shiftId: '', wbsId: '', date: today(), note: '' });
  const [lines, setLines] = useState<AttLine[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const crew = useQuery({ queryKey: ['crew', Number(f.crewId)], queryFn: () => crewApi.get(Number(f.crewId)), enabled: open && !!f.crewId });
  useEffect(() => {
    if (!open) return;
    setErrs({});
    setF(att ? { crewId: String(att.crewId), shiftId: att.shiftId ? String(att.shiftId) : '', wbsId: att.wbsItemId ? String(att.wbsItemId) : '', date: att.workDate, note: att.note ?? '' }
      : { crewId: '', shiftId: '', wbsId: '', date: today(), note: '' });
    setLines(att ? att.lines.map(l => ({ key: ++lineSeq, memberId: l.memberId, manDays: String(l.manDays) })) : []);
  }, [open, att]);
  const members = (crew.data?.members ?? []).filter(m => m.isActive);
  const byId = new Map(members.map(m => [m.id, m]));
  const factor = shifts.data?.find(s => s.id === Number(f.shiftId))?.factor ?? 1;
  const sum = attendanceSummary(lines.map(l => ({ manDays: Number(l.manDays.replace(',', '.')), hasEmploymentContract: !!(l.memberId && byId.get(l.memberId)?.hasEmploymentContract) })), factor);
  const rate = crew.data ? crew.data.contractRate ?? crew.data.dailyRate : null;
  const preview = costPreview(sum.costed, rate, !!policy.data?.crewLaborCostEnabled);
  const leaves = (wbs.data?.items ?? []).filter(x => x.isLeaf && x.status === 'ACTIVE');
  const fillAll = () => setLines(members.map(m => ({ key: ++lineSeq, memberId: m.id, manDays: '1' })));
  const save = async () => {
    const fe = attendanceLineErrors(lines);
    if (!f.crewId) fe.crewId = 'Chọn tổ đội.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = { crewId: Number(f.crewId), shiftId: f.shiftId ? Number(f.shiftId) : null, wbsItemId: f.wbsId ? Number(f.wbsId) : null, workDate: f.date || null, note: f.note.trim() || null,
        lines: lines.map(l => ({ memberId: l.memberId!, manDays: Number(l.manDays.replace(',', '.')), note: null })), rowVersion: att?.rowVersion ?? null };
      const saved = att ? await attendanceApi.update(att.id, body) : await attendanceApi.create(projectId, body);
      qc.invalidateQueries({ queryKey: ['crew-attendance', projectId] }); qc.invalidateQueries({ queryKey: ['attendance', saved.id] });
      toast.success('Đã lưu bảng chấm công (nháp).'); onSaved(saved); onClose();
    } catch (e) { fail(e, setErrs); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={att ? `Sửa bảng chấm công ${att.attendanceNo}` : 'Chấm công tổ đội'}
      description="Một tổ, một ngày, một ca. Bảng chấm công được duyệt theo quy trình CREW_ATTENDANCE; nhật ký công trường lấy nhân lực từ chấm công."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-4">
        <Field label="Tổ đội" required error={errs.crewId} className="sm:col-span-2"><Select value={f.crewId} disabled={!!att} onChange={e => { setF({ ...f, crewId: e.target.value }); setLines([]); }}>
          <option value="">— Chọn —</option>{(crews.data ?? []).map(c => <option key={c.id} value={c.id}>{c.crewCode} – {c.crewName}</option>)}</Select></Field>
        <Field label="Ngày" error={errs.workDate}><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Ca" error={errs.shiftId}><Select value={f.shiftId} onChange={e => setF({ ...f, shiftId: e.target.value })}>
          <option value="">— Không theo ca —</option>{(shifts.data ?? []).map(s => <option key={s.id} value={s.id}>{s.shiftName} (hệ số {fmtNumber(s.factor)})</option>)}</Select></Field>
        <Field label="Hạng mục WBS (tùy chọn – chi phí khoán ghi vào hạng mục này)" error={errs.wbsItemId} className="sm:col-span-4"><Select value={f.wbsId} onChange={e => setF({ ...f, wbsId: e.target.value })}>
          <option value="">— Không —</option>{leaves.map(x => <option key={x.id} value={x.id}>{x.wbsCode} – {x.wbsName}</option>)}</Select></Field>
        <Field label="Ghi chú" error={errs.note} className="sm:col-span-4"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} maxLength={1000} /></Field>
      </div>
      <div className="mb-2 mt-5 flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-sm font-semibold">{sum.headCount} người · {fmtNumber(sum.total)} công{preview != null ? ` · chi phí khoán dự kiến ${fmtMoney(preview)}` : ''}
          {sum.hrExcluded > 0 && <span className="ml-2 font-normal text-ink-muted">({sum.hrExcluded} người có HĐ lao động không tính khoán)</span>}</h3>
        <div className="flex gap-2"><Button size="sm" variant="secondary" disabled={!crew.data} onClick={fillAll}>Cả tổ 1 công</Button>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} disabled={!crew.data} onClick={() => setLines(ls => [...ls, { key: ++lineSeq, memberId: null, manDays: '1' }])}>Thêm người</Button></div>
      </div>
      {errs.lines && <Alert tone="danger" className="mb-2">{errs.lines}</Alert>}
      <ul className="space-y-2">{lines.map((l, n) => (
        <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <Field label="Người lao động" className="sm:col-span-8" error={errs[`lines[${n}].memberId`]}><Select value={l.memberId ?? ''} onChange={e => setLines(ls => ls.map(x => x.key === l.key ? { ...x, memberId: e.target.value ? Number(e.target.value) : null } : x))}>
            <option value="">— Chọn —</option>{members.map(m => <option key={m.id} value={m.id}>{m.fullName}{m.hasEmploymentContract ? ' (HĐ lao động)' : ''}</option>)}</Select></Field>
          <Field label="Số công" className="sm:col-span-3" error={errs[`lines[${n}].manDays`]}><Input inputMode="decimal" value={l.manDays} onChange={e => setLines(ls => ls.map(x => x.key === l.key ? { ...x, manDays: e.target.value } : x))} /></Field>
          <div className="flex items-end sm:col-span-1"><IconButton label={`Bỏ dòng ${n + 1}`} onClick={() => setLines(ls => ls.filter(x => x.key !== l.key))}><X className="h-4 w-4" /></IconButton></div>
        </li>))}</ul>
    </Modal>
  );
}

function AttendanceView({ id, projectId, editable, onClose }: { id: number | null; projectId: number; editable: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const canManage = useCan(P.ops.attendanceManage);
  const q = useQuery({ queryKey: ['attendance', id], queryFn: () => attendanceApi.get(id!), enabled: id != null });
  const [edit, setEdit] = useState(false);
  const a = q.data;
  const act = async (fn: () => Promise<unknown>, ok: string) => {
    try { await fn(); toast.success(ok); qc.invalidateQueries({ queryKey: ['attendance', id] }); qc.invalidateQueries({ queryKey: ['crew-attendance', projectId] }); } catch (e) { toast.error(errMsg(e)); }
  };
  const draft = a?.status === 'DRAFT' && canManage && editable;
  return (
    <Modal open={id != null} onClose={onClose} size="lg" title={a ? `Bảng chấm công ${a.attendanceNo}` : 'Bảng chấm công'}
      footer={<>{draft && <><Button variant="secondary" icon={<Trash2 className="h-4 w-4" />} onClick={() => act(() => attendanceApi.cancel(a!.id), 'Đã hủy bảng chấm công.')}>Hủy bảng</Button>
        <Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button>
        <Button icon={<Send className="h-4 w-4" />} onClick={() => act(() => attendanceApi.submit(a!.id), 'Đã trình duyệt bảng chấm công.')}>Trình duyệt</Button></>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button></>}>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !a ? <Skeleton className="h-24" /> : <div className="space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-2"><LabelBadge map={attendanceStatus} status={a.status} />
          <span>{a.crewCode} – {a.crewName} · {fmtDate(a.workDate)}{a.shiftName ? ` · ${a.shiftName} (hệ số ${fmtNumber(a.shiftFactor)})` : ''}{a.wbsCode ? ` · WBS ${a.wbsCode}` : ''}</span></div>
        <p>{a.headCount} người · {fmtNumber(a.totalManDays)} công</p>
        {a.status === 'APPROVED' && a.rateSource && <Alert tone={a.costAmount ? 'success' : 'info'}>
          {rateSource[a.rateSource]}{a.costAmount != null ? `: ${fmtNumber(a.costedManDays)} công × ${fmtMoney(a.unitRate)} = ${fmtMoney(a.costAmount)} (chi phí thực tế dự án)` : ''}</Alert>}
        <ul className="divide-y divide-line rounded-lg border border-line">{a.lines.map(l => (
          <li key={l.id} className="flex items-center gap-2 px-3 py-1.5"><span className="flex-1">{l.fullName}</span>
            {l.hasEmploymentContract && <Badge tone="info">HĐ lao động</Badge>}<span className="tabular-nums">{fmtNumber(l.manDays)} công</span></li>))}</ul>
        <AttendanceDialog projectId={projectId} open={edit} att={a} onClose={() => setEdit(false)} onSaved={() => undefined} />
      </div>}
    </Modal>
  );
}

export function CrewAttendanceCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const canManage = useCan(P.ops.attendanceManage);
  const [size, setSize] = useState(20);
  const q = useQuery({ queryKey: ['crew-attendance', projectId, size], queryFn: () => attendanceApi.list(projectId, { pageSize: size }) });
  const [open, setOpen] = useState(false);
  const [view, setView] = useState<number | null>(null);
  return (
    <Card>
      <CardHeader title="Chấm công tổ đội" subtitle="Duyệt qua quy trình; chi phí khoán ghi khi duyệt nếu công ty bật."
        actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Chấm công</Button>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="m-4 h-16" /> : q.data.items.length === 0 ? <EmptyState title="Chưa có bảng chấm công" /> : (
        <ul className="divide-y divide-line">{q.data.items.map(a => (
          <li key={a.id}><button type="button" onClick={() => setView(a.id)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50">
            <span className="w-24 text-sm font-medium">{fmtDate(a.workDate)}</span>
            <span className="min-w-0 flex-1 truncate text-sm">{a.crewCode} – {a.crewName}<span className="block text-xs text-ink-muted">
              {[a.attendanceNo, a.shiftName, `${a.headCount} người · ${fmtNumber(a.totalManDays)} công`, a.costAmount != null && fmtMoney(a.costAmount)].filter(Boolean).join(' · ')}</span></span>
            <LabelBadge map={attendanceStatus} status={a.status} />
          </button></li>))}</ul>)}
      {q.data && q.data.total > q.data.items.length && <div className="border-t border-line p-3 text-center"><Button size="sm" variant="ghost" onClick={() => setSize(s => s + 20)}>Xem thêm</Button></div>}
      <AttendanceDialog projectId={projectId} open={open} onClose={() => setOpen(false)} onSaved={a => setView(a.id)} />
      <AttendanceView id={view} projectId={projectId} editable={editable} onClose={() => setView(null)} />
    </Card>
  );
}

// ---- work orders -----------------------------------------------------------------------------------------------------------------

function WorkOrderDialog({ projectId, open, onClose }: { projectId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ boqId: '', itemId: '', qty: '', to: 'CONTRACT' as 'CONTRACT' | 'CREW', contractId: '', crewId: '', title: '', due: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const boqs = useQuery({ queryKey: ['boqs', 'project', projectId], queryFn: () => boqApi.list({ projectId, pageSize: 50 }), enabled: open });
  const boq = useQuery({ queryKey: ['boq', Number(f.boqId)], queryFn: () => boqApi.get(Number(f.boqId)), enabled: open && !!f.boqId });
  const contracts = useQuery({
    queryKey: ['progress-contracts', projectId, Number(f.itemId)], enabled: open && !!f.itemId && f.to === 'CONTRACT',
    queryFn: () => constructionApi.progressContracts(projectId, Number(f.itemId)),
  });
  const crews = useQuery({ queryKey: ['crews', false], queryFn: () => crewApi.list({}), enabled: open && f.to === 'CREW' });
  useEffect(() => { if (open) { setErrs({}); setF({ boqId: '', itemId: '', qty: '', to: 'CONTRACT', contractId: '', crewId: '', title: '', due: '' }); } }, [open]);
  const approved = useMemo(() => (boqs.data?.items ?? []).filter(b => b.status === 'APPROVED'), [boqs.data]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.itemId) fe.boqItemId = 'Chọn công tác BOQ.';
    if (!(parseNumber(f.qty)! > 0)) fe.assignedQuantity = 'Nhập khối lượng giao.';
    if (f.to === 'CONTRACT' && !f.contractId) fe.contractId = 'Chọn hợp đồng thầu phụ.';
    if (f.to === 'CREW' && !f.crewId) fe.crewId = 'Chọn tổ đội.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      await workOrderApi.create({ projectId, boqItemId: Number(f.itemId), assignedQuantity: parseNumber(f.qty)!, contractId: f.to === 'CONTRACT' ? Number(f.contractId) : null,
        crewId: f.to === 'CREW' ? Number(f.crewId) : null, title: f.title.trim() || null, description: null, assigneeUserId: null, startDate: null, dueDate: f.due || null });
      qc.invalidateQueries({ queryKey: ['work-orders', projectId] }); qc.invalidateQueries({ queryKey: ['tasks'] });
      toast.success('Đã lập lệnh giao việc (công việc của dự án).'); onClose();
    } catch (e) { fail(e, setErrs); } finally { setBusy(false); }
  };
  const selected = contracts.data?.find(c => c.id === Number(f.contractId));
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Lệnh giao việc" description="Giao một công tác BOQ với khối lượng cho hợp đồng thầu phụ hoặc tổ đội. Lệnh là một công việc của dự án (bảng công việc, Gantt, bình luận…)."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập lệnh</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="BOQ đã duyệt"><Select value={f.boqId} onChange={e => setF({ ...f, boqId: e.target.value, itemId: '', contractId: '' })}>
          <option value="">— Chọn —</option>{approved.map(b => <option key={b.id} value={b.id}>{b.boqNo} – {b.boqName}</option>)}</Select></Field>
        <Field label="Công tác BOQ" required error={errs.boqItemId}><Select value={f.itemId} disabled={!f.boqId} onChange={e => setF({ ...f, itemId: e.target.value, contractId: '' })}>
          <option value="">— Chọn —</option>{(boq.data?.items ?? []).filter(i => i.itemType === 'WORK').map(i => <option key={i.id} value={i.id}>{i.itemNo} – {i.description} ({fmtNumber(i.quantity)} {i.uomCode ?? ''})</option>)}</Select></Field>
        <Field label="Giao cho"><Select value={f.to} onChange={e => setF({ ...f, to: e.target.value as 'CONTRACT' | 'CREW' })}>
          <option value="CONTRACT">Hợp đồng thầu phụ</option><option value="CREW">Tổ đội</option></Select></Field>
        {f.to === 'CONTRACT'
          ? <Field label="Hợp đồng thầu phụ" required error={errs.contractId} hint={selected ? `KL hợp đồng ${fmtNumber(selected.contractQuantity)} · đã xác nhận ${fmtNumber(selected.verified)}` : undefined}>
            <Select value={f.contractId} disabled={!f.itemId} onChange={e => setF({ ...f, contractId: e.target.value })}>
              <option value="">{f.itemId && contracts.data?.length === 0 ? '— Không có HĐ thầu phụ có dòng công tác này —' : '— Chọn —'}</option>
              {(contracts.data ?? []).map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.partnerName}</option>)}</Select></Field>
          : <Field label="Tổ đội" required error={errs.crewId}><Select value={f.crewId} onChange={e => setF({ ...f, crewId: e.target.value })}>
            <option value="">— Chọn —</option>{(crews.data ?? []).map(c => <option key={c.id} value={c.id}>{c.crewCode} – {c.crewName}</option>)}</Select></Field>}
        <Field label="Khối lượng giao" required error={errs.assignedQuantity}><Input inputMode="decimal" value={f.qty} onChange={e => setF({ ...f, qty: e.target.value })} /></Field>
        <Field label="Hạn hoàn thành" error={errs.dueDate}><Input type="date" value={f.due} onChange={e => setF({ ...f, due: e.target.value })} /></Field>
        <Field label="Tiêu đề (tự đặt nếu bỏ trống)" error={errs.title} className="sm:col-span-2"><Input value={f.title} maxLength={300} onChange={e => setF({ ...f, title: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function WorkOrdersCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const canManage = useCan(P.work.manage);
  const [openOnly, setOpenOnly] = useState(true);
  const q = useQuery({ queryKey: ['work-orders', projectId, openOnly], queryFn: () => workOrderApi.list({ projectId, openOnly, pageSize: 100 }) });
  const [open, setOpen] = useState(false);
  return (
    <Card>
      <CardHeader title="Lệnh giao việc" subtitle="Khối lượng giao – đã xác nhận tại hiện trường theo hợp đồng – đã nghiệm thu."
        actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Giao việc</Button>} />
      <CardBody className="pb-0"><Checkbox label="Chỉ lệnh đang mở" checked={openOnly} onChange={setOpenOnly} /></CardBody>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="m-4 h-16" /> : q.data.items.length === 0 ? <EmptyState title="Chưa có lệnh giao việc" /> : (
        <ul className="divide-y divide-line">{q.data.items.map(w => {
          const p = workOrderProgress(w);
          return (
            <li key={w.taskId} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
              <span className="min-w-0 flex-1">{w.taskNo} – {w.title}<span className="block text-xs text-ink-muted">
                {[`${w.itemNo ?? ''} ${w.boqDescription ?? ''}`.trim(), w.contractNo ? `HĐ ${w.contractNo} – ${w.partnerName ?? ''}` : `Tổ ${w.crewName ?? ''}`, w.dueDate && `hạn ${fmtDate(w.dueDate)}`].filter(Boolean).join(' · ')}</span></span>
              <span className="tabular-nums">Giao {fmtNumber(w.assignedQuantity)} {w.uomCode ?? ''}</span>
              {p.verifiedPct != null && <span className="tabular-nums text-ink-muted">Xác nhận {fmtNumber(w.verified)} ({p.verifiedPct}%) · Nghiệm thu {fmtNumber(w.accepted)}</span>}
              <Badge tone={w.category === 'DONE' ? 'success' : w.category === 'CANCELLED' ? 'neutral' : 'info'}>{w.statusName}</Badge>
            </li>);
        })}</ul>)}
      <WorkOrderDialog projectId={projectId} open={open} onClose={() => setOpen(false)} />
    </Card>
  );
}

/** Project tab "Tổ đội & giao việc": attendance of the project, work orders, the company's crews and shifts. */
export function ProjectCrewTab({ projectId, editable, canTask }: { projectId: number; editable: boolean; canTask: boolean }) {
  return (
    <div className="space-y-4">
      <CrewAttendanceCard projectId={projectId} editable={editable} />
      {canTask && <WorkOrdersCard projectId={projectId} editable={editable} />}
      <CrewsCard projectId={projectId} />
    </div>
  );
}
