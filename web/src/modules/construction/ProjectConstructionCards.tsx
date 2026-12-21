import { useLayoutEffect, useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, CheckCircle2, CircleDollarSign, CornerDownRight, Edit3, Flag, Pause, Play, Plus, Send, ShieldAlert, Trash2, Undo2, Wand2, X } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, ProgressBar, Select, Skeleton, Textarea, toast } from '../../design-system';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { PartnerPicker } from '../../components/PartnerPicker';
import { UserPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { useAuth } from '../../stores/authStore';
import { boqApi } from '../../services/commercialApi';
import { constructionApi, warehouseApi, wbsApi } from '../../services/operationsApi';
import { WbsBuilderToolbar, WbsMoveDialog, dropBatch, reorderBatch } from './WbsBuilder';
import { ncrDefaultWbs, ncrWbsLabel, ncrWbsOptions } from './ncrWbs';
import { holdPointNotice, inspectionStepOptions, inspectionTypeForStep, ncrPrefill } from './itp';
import { ProjectItpCard } from './ItpCard';
import { itpApi } from '../../services/itpApi';
import type { NcrSuggestion } from '../../types/quality';
import { HttpError } from '../../services/http';
import { StockDocTable, WarehouseFormDialog } from '../../pages/inventory/InventoryPages';
import { today } from '../purchasing/shared';
import type { ListParams } from '../../types/api';
import type { DiaryDetail, DiaryListItem, IncidentDto, InspectionDto, NcrDto, ProgressEntryDto, SafetyDto, WbsItemDto } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtNumber, fmtPercent, parseNumber } from '../../utils/format';
import {
  diaryStatus, incidentSeverity, incidentStatus, incidentTransitions, incidentType, inspectionResult, inspectionType, ncrSeverity, ncrStatus, ncrTransitions, openClosed,
  progressStatus, safetySeverity, safetyType, warehouseStatus, warehouseType,
} from '../../utils/labels';
import { RecordTasksButton } from '../work/RecordTasksPanel';
import { DiaryEquipmentEditor, DiaryEquipmentList, equipmentBody, linesFromDiary, type DiaryEquipmentLine } from './DiaryEquipment';
import { manpowerRows } from './siteResources';
import { attendanceApi } from '../../services/siteResourcesApi';

const errMsg = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

/** A paged list in a card: first page plus "xem thêm" (keeps the project tabs light). */
function usePaged<T>(key: unknown[], fn: (p: ListParams) => Promise<{ items: T[]; total: number }>, extra: ListParams = {}) {
  const [size, setSize] = useState(20);
  const q = useQuery({ queryKey: [...key, extra, size], queryFn: () => fn({ page: 1, pageSize: size, ...extra }), placeholderData: keepPreviousData });
  return { q, more: q.data && q.data.total > q.data.items.length ? () => setSize(s => s + 20) : undefined };
}
function More({ onClick }: { onClick?: () => void }) {
  return onClick ? <div className="border-t border-line p-3 text-center"><Button size="sm" variant="ghost" onClick={onClick}>Xem thêm</Button></div> : null;
}

// ---- WBS & progress ----------------------------------------------------------------------------------------------------------

function WbsDialog({ projectId, open, onClose, item, parent, items }: { projectId: number; open: boolean; onClose: () => void; item?: WbsItemDto; parent?: WbsItemDto | null; items: WbsItemDto[] }) {
  const qc = useQueryClient();
  // Mounted only while open (see caller), so the form starts from the props with no stale state from a previous opening.
  const [f, setF] = useState(() => item
    ? { parentId: item.parentId ? String(item.parentId) : '', code: item.wbsCode, name: item.wbsName, start: item.plannedStart ?? '', end: item.plannedEnd ?? '', weight: String(item.weight), milestone: item.isMilestone, sort: String(item.sortOrder), nodeType: item.nodeType ?? '', description: item.description ?? '' }
    : { parentId: parent ? String(parent.id) : '', code: '', name: '', start: '', end: '', weight: '1', milestone: false, sort: '', nodeType: '', description: '' });
  const [resp, setResp] = useState<{ id: number | null; label: string | null }>(() => ({ id: item?.responsibleUserId ?? null, label: item?.responsibleName ?? null }));
  const [suggesting, setSuggesting] = useState(false);
  const suggest = async () => {
    setSuggesting(true);
    try { const r = await wbsApi.nextCode(projectId, f.parentId ? Number(f.parentId) : null); setF(x => ({ ...x, code: r.code })); } catch (e) { toast.error(errMsg(e)); } finally { setSuggesting(false); }
  };
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.code.trim()) fe.wbsCode = 'Nhập mã WBS.';
    if (!f.name.trim()) fe.wbsName = 'Nhập tên hạng mục.';
    const w = parseNumber(f.weight);
    if (w == null || w < 0) fe.weight = 'Trọng số ≥ 0.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = { parentId: f.parentId ? Number(f.parentId) : null, wbsCode: f.code.trim(), wbsName: f.name.trim(), sortOrder: parseNumber(f.sort), plannedStart: f.start || null, plannedEnd: f.end || null, weight: w!, responsibleUserId: resp.id, isMilestone: f.milestone, nodeType: f.nodeType.trim() || null, description: f.description.trim() || null };
      if (item) await constructionApi.updateWbs(projectId, item.id, body); else await constructionApi.createWbs(projectId, body);
      qc.invalidateQueries({ queryKey: ['progress', projectId] }); qc.invalidateQueries({ queryKey: ['project', projectId] });
      toast.success(item ? 'Đã cập nhật hạng mục.' : 'Đã thêm hạng mục.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  // a new parent must be active (the current one stays listed so an edit does not move the item)
  const parents = items.filter(x => x.id !== item?.id && (x.status === 'ACTIVE' || x.id === item?.parentId));
  return (
    <Modal open={open} onClose={onClose} title={item ? `Sửa ${item.wbsCode}` : 'Thêm hạng mục WBS'} size="lg"
      description="Tiến độ hạng mục cha được tính theo trọng số các hạng mục con; chỉ hạng mục lá được báo cáo tiến độ."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Hạng mục cha" error={errs.parentId} className="sm:col-span-2"><Select value={f.parentId} onChange={e => setF({ ...f, parentId: e.target.value })}>
          <option value="">— Gốc dự án —</option>{parents.map(x => <option key={x.id} value={x.id}>{' '.repeat((x.level - 1) * 3)}{x.wbsCode} – {x.wbsName}</option>)}</Select></Field>
        <Field label="Mã WBS" required error={errs.wbsCode}><div className="flex gap-2"><Input value={f.code} onChange={e => setF({ ...f, code: e.target.value })} maxLength={50} />
          <Button variant="secondary" loading={suggesting} icon={<Wand2 className="h-4 w-4" />} onClick={suggest} aria-label="Gợi ý mã tiếp theo">Gợi ý</Button></div></Field>
        <Field label="Trọng số" required error={errs.weight} hint="Tỷ trọng trong hạng mục cha"><Input inputMode="decimal" value={f.weight} onChange={e => setF({ ...f, weight: e.target.value })} /></Field>
        <Field label="Tên hạng mục" required error={errs.wbsName} className="sm:col-span-2"><Input value={f.name} onChange={e => setF({ ...f, name: e.target.value })} maxLength={255} /></Field>
        <Field label="Loại nút" error={errs.nodeType} hint="vd. Giai đoạn, Hạng mục, Công việc"><Input value={f.nodeType} list="wbs-node-types" onChange={e => setF({ ...f, nodeType: e.target.value })} maxLength={30} />
          <datalist id="wbs-node-types"><option value="Giai đoạn" /><option value="Hạng mục" /><option value="Công việc" /><option value="Gói thầu" /></datalist></Field>
        <Field label="Bắt đầu kế hoạch" error={errs.plannedStart}><Input type="date" value={f.start} onChange={e => setF({ ...f, start: e.target.value })} /></Field>
        <Field label="Kết thúc kế hoạch" error={errs.plannedEnd}><Input type="date" value={f.end} onChange={e => setF({ ...f, end: e.target.value })} /></Field>
        <Field label="Người phụ trách" error={errs.responsibleUserId}><UserPicker value={resp.id} valueLabel={resp.label} onChange={(id, label) => setResp({ id, label })} /></Field>
        <Field label="Thứ tự" error={errs.sortOrder}><Input inputMode="numeric" value={f.sort} onChange={e => setF({ ...f, sort: e.target.value })} /></Field>
        <label className="flex items-center gap-2 self-end pb-2 text-sm"><input type="checkbox" className="h-4 w-4 rounded border-line" checked={f.milestone} onChange={e => setF({ ...f, milestone: e.target.checked })} />Mốc quan trọng</label>
        <Field label="Mô tả" error={errs.description} className="sm:col-span-2"><Textarea value={f.description} maxLength={1000} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function ProgressDialog({ projectId, open, onClose, entry, leaf, leaves }: { projectId: number; open: boolean; onClose: () => void; entry?: ProgressEntryDto; leaf?: WbsItemDto; leaves: WbsItemDto[] }) {
  const qc = useQueryClient();
  const canBoq = useCan(P.est.boqView);
  const [f, setF] = useState(() => entry
    ? { wbsId: String(entry.wbsItemId), boqId: '', boqItemId: entry.boqItemId ? String(entry.boqItemId) : '', date: entry.entryDate, pct: String(entry.progressPercent), qty: entry.quantity ? String(entry.quantity) : '', note: entry.note ?? '', contractId: entry.contractId ? String(entry.contractId) : '' }
    : { wbsId: leaf ? String(leaf.id) : '', boqId: '', boqItemId: '', date: today(), pct: leaf ? String(leaf.progressPercent) : '', qty: '', note: '', contractId: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const boqs = useQuery({ queryKey: ['boqs', 'project', projectId], queryFn: () => boqApi.list({ projectId, pageSize: 50 }), enabled: open && canBoq });
  const boq = useQuery({ queryKey: ['boq', Number(f.boqId)], queryFn: () => boqApi.get(Number(f.boqId)), enabled: open && !!f.boqId });
  // D6-04 (BAD-P28): the subcontract that executed this quantity (only subcontracts of the project with a line on the BOQ item)
  const subcontracts = useQuery({ queryKey: ['progress-contracts', projectId, Number(f.boqItemId)], queryFn: () => constructionApi.progressContracts(projectId, Number(f.boqItemId)), enabled: open && !!f.boqItemId });
  const current = leaves.find(x => x.id === Number(f.wbsId));
  // D6-05: ITP hold points of the item at the reported progress (warning, or blocking when the company setting is BLOCK)
  const checkPct = parseNumber(f.pct);
  const holdCheck = useQuery({
    queryKey: ['itp-check', projectId, Number(f.wbsId), checkPct, entry?.id ?? null],
    queryFn: () => itpApi.checkProgress(projectId, Number(f.wbsId), checkPct!, entry?.id ?? null),
    enabled: open && !!f.wbsId && checkPct != null && checkPct >= 0 && checkPct <= 100, retry: false,
  });
  const notice = holdPointNotice(holdCheck.data);
  const save = async () => {
    const fe: Record<string, string> = {};
    const pct = parseNumber(f.pct);
    if (!f.wbsId) fe.wbsItemId = 'Chọn hạng mục.';
    if (pct == null || pct < 0 || pct > 100) fe.progressPercent = 'Từ 0 đến 100.';
    if (f.boqItemId && !(parseNumber(f.qty)! > 0)) fe.quantity = 'Nhập khối lượng thực hiện.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = { wbsItemId: Number(f.wbsId), boqItemId: f.boqItemId ? Number(f.boqItemId) : null, entryDate: f.date || null, quantity: f.boqItemId ? parseNumber(f.qty) : null, progressPercent: pct!, siteDiaryId: entry?.siteDiaryId ?? null, note: f.note.trim() || null,
        contractId: f.boqItemId && f.contractId ? Number(f.contractId) : null };
      if (entry) await constructionApi.updateEntry(entry.id, body); else await constructionApi.createEntry(projectId, body);
      qc.invalidateQueries({ queryKey: ['progress-entries', projectId] }); qc.invalidateQueries({ queryKey: ['progress', projectId] });
      toast.success('Đã lưu báo cáo tiến độ (nháp) – gửi xác nhận để được tính vào tiến độ.'); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={entry ? 'Sửa báo cáo tiến độ' : 'Báo cáo tiến độ'} size="lg"
      description="Nhập % hoàn thành lũy kế của hạng mục. Báo cáo chỉ được tính vào tiến độ dự án sau khi một người khác xác nhận."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      {notice && <Alert tone={notice.tone} className="mb-3"><p className="font-medium">{notice.title}</p><ul className="mt-1 list-disc pl-5 text-sm">{notice.lines.map(l => <li key={l}>{l}</li>)}</ul></Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Hạng mục (WBS lá)" required error={errs.wbsItemId} className="sm:col-span-2"><Select value={f.wbsId} disabled={!!entry} onChange={e => setF({ ...f, wbsId: e.target.value, pct: String(leaves.find(x => x.id === Number(e.target.value))?.progressPercent ?? '') })}>
          <option value="">— Chọn —</option>{leaves.map(x => <option key={x.id} value={x.id}>{x.wbsCode} – {x.wbsName} ({fmtPercent(x.progressPercent)})</option>)}</Select></Field>
        <Field label="Ngày" error={errs.entryDate}><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="% hoàn thành lũy kế" required error={errs.progressPercent} hint={current ? `Đã xác nhận: ${fmtPercent(current.progressPercent)} – không được thấp hơn` : undefined}>
          <Input inputMode="decimal" value={f.pct} onChange={e => setF({ ...f, pct: e.target.value })} /></Field>
        {canBoq && <>
          <Field label="BOQ (tùy chọn)"><Select value={f.boqId} onChange={e => setF({ ...f, boqId: e.target.value, boqItemId: '' })}><option value="">— Không gắn khối lượng —</option>{boqs.data?.items.map(b => <option key={b.id} value={b.id}>{b.boqNo} – {b.boqName}</option>)}</Select></Field>
          <Field label="Công tác BOQ" error={errs.boqItemId}><Select value={f.boqItemId} disabled={!f.boqId && !f.boqItemId} onChange={e => setF({ ...f, boqItemId: e.target.value, contractId: '' })}>
            <option value="">{entry?.boqItemNo && !f.boqId ? entry.boqItemNo : '— Chọn —'}</option>{boq.data?.items.filter(i => i.itemType !== 'GROUP').map(i => <option key={i.id} value={i.id}>{i.itemNo} – {i.description} ({fmtNumber(i.quantity)} {i.uomCode ?? ''})</option>)}</Select></Field>
          {f.boqItemId && <Field label="Khối lượng thực hiện kỳ này" required error={errs.quantity} hint="Lũy kế không vượt khối lượng BOQ"><Input inputMode="decimal" value={f.qty} onChange={e => setF({ ...f, qty: e.target.value })} /></Field>}
          {f.boqItemId && <Field label="Thầu phụ thực hiện (tùy chọn)" error={errs.contractId}
            hint="Khối lượng ghi theo hợp đồng thầu phụ được dùng để đối chiếu khi nghiệm thu thầu phụ.">
            <Select value={f.contractId} onChange={e => setF({ ...f, contractId: e.target.value })}>
              <option value="">{entry?.contractNo && !subcontracts.data ? entry.contractNo : '— Lực lượng của công ty / không ghi —'}</option>
              {subcontracts.data?.map(c => <option key={c.id} value={c.id}>{c.contractNo} – {c.partnerName ?? ''} (KL HĐ {fmtNumber(c.contractQuantity)}, đã xác nhận {fmtNumber(c.verified)})</option>)}</Select></Field>}
        </>}
        <Field label="Ghi chú" className="sm:col-span-2"><Textarea value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function ProjectProgressCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const qc = useQueryClient();
  const userId = useAuth(s => s.me?.userId);
  const canWbs = useCan(P.ops.wbsManage), canReport = useCan(P.ops.diaryManage), canVerify = useCan(P.ops.progressVerify);
  const q = useQuery({ queryKey: ['progress', projectId], queryFn: () => constructionApi.progress(projectId) });
  const [status, setStatus] = useState('');
  const entries = usePaged(['progress-entries', projectId], p => constructionApi.entries(projectId, p), status ? { status } : {});
  const [wbs, setWbs] = useState<{ item?: WbsItemDto; parent?: WbsItemDto | null } | null>(null);
  const [del, setDel] = useState<WbsItemDto>();
  const [rep, setRep] = useState<{ entry?: ProgressEntryDto; leaf?: WbsItemDto } | null>(null);
  const [reject, setReject] = useState<ProgressEntryDto>();
  const [delEntry, setDelEntry] = useState<ProgressEntryDto>();
  const leaves = useMemo(() => (q.data?.items ?? []).filter(x => x.isLeaf && x.status === 'ACTIVE'), [q.data]);
  const [showInactive, setShowInactive] = useState(false);
  const [moving, setMoving] = useState<WbsItemDto>();
  const [stop, setStop] = useState<WbsItemDto>();
  // V069 drag and drop: the item being dragged and the drop target under the pointer ('root' = top level)
  const [drag, setDrag] = useState<WbsItemDto>();
  const [over, setOver] = useState<number | 'root'>();
  const refresh = () => { qc.invalidateQueries({ queryKey: ['progress', projectId] }); qc.invalidateQueries({ queryKey: ['progress-entries', projectId] }); qc.invalidateQueries({ queryKey: ['project', projectId] }); };
  const act = async (fn: () => Promise<unknown>, ok: string) => { try { await fn(); toast.success(ok); refresh(); } catch (e) { toast.error(errMsg(e)); } };
  if (q.isLoading) return <Skeleton className="h-48 w-full" />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const pr = q.data;
  const shown = showInactive ? pr.items : pr.items.filter(x => x.status === 'ACTIVE');
  const inactiveCount = pr.items.length - pr.items.filter(x => x.status === 'ACTIVE').length;
  const manage = canWbs && editable;
  const reorder = (x: WbsItemDto, dir: -1 | 1) => { const b = reorderBatch(pr.items, x, dir); if (b) act(() => wbsApi.move(projectId, b), 'Đã đổi thứ tự.'); };
  const dropTo = (targetId: number | null) => {
    const b = drag ? dropBatch(pr.items, drag, targetId) : null;
    if (b && drag) act(() => wbsApi.move(projectId, b), `Đã chuyển ${drag.wbsCode}${targetId == null ? ' lên cấp gốc' : ` vào ${pr.items.find(i => i.id === targetId)?.wbsCode ?? ''}`}.`);
    setDrag(undefined); setOver(undefined);
  };
  const canDrop = (targetId: number | null) => !!drag && dropBatch(pr.items, drag, targetId) != null;
  return (
    <div className="space-y-4">
      <Card><CardBody>
        <div className="flex flex-wrap items-end gap-6">
          <div className="min-w-48 flex-1">
            <div className="mb-1.5 flex justify-between text-sm"><span className="text-ink-muted">Tiến độ dự án (từ báo cáo đã xác nhận)</span><span className="font-semibold tabular-nums">{fmtPercent(pr.progressPercent)}</span></div>
            <ProgressBar value={pr.progressPercent} />
          </div>
          <p className="text-sm text-ink-muted">{pr.leafCount} hạng mục lá · {pr.verifiedEntries} báo cáo đã xác nhận</p>
          {pr.reconciled ? <Badge tone="success">Khớp tính toán WBS</Badge> : <Badge tone="danger">Lệch: tính lại {fmtPercent(pr.computedPercent)}</Badge>}
        </div>
      </CardBody></Card>

      <Card>
        <CardHeader title="Cấu trúc công việc (WBS)" subtitle="Tiến độ hạng mục lá = báo cáo đã xác nhận gần nhất; hạng mục cha = bình quân theo trọng số."
          actions={<>
            {canReport && editable && leaves.length > 0 && <Button size="sm" variant="secondary" icon={<Flag className="h-4 w-4" />} onClick={() => setRep({})}>Báo cáo tiến độ</Button>}
            {canWbs && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setWbs({ parent: null })}>Thêm hạng mục</Button>}
          </>} />
        <WbsBuilderToolbar projectId={projectId} items={pr.items} editable={editable} />
        {inactiveCount > 0 && <label className="flex items-center gap-2 border-b border-line px-4 py-2 text-sm"><input type="checkbox" className="h-4 w-4 rounded border-line" checked={showInactive} onChange={e => setShowInactive(e.target.checked)} />Hiện {inactiveCount} hạng mục ngừng sử dụng</label>}
        {pr.items.length === 0 ? <EmptyState title="Chưa có WBS" description="Lập cấu trúc công việc, sao chép từ dự án / mẫu, tạo từ BOQ hoặc nhập Excel để theo dõi tiến độ dự án từ báo cáo thực tế." /> : (
          <><ul className="divide-y divide-line">{shown.map(x => (
            <li key={x.id} className={`flex flex-wrap items-center gap-3 px-4 py-2.5 ${over === x.id ? 'bg-primary-soft ring-2 ring-inset ring-primary' : ''} ${drag?.id === x.id ? 'opacity-50' : ''}`}
              style={{ paddingLeft: `${1 + (x.level - 1) * 1.25}rem` }}
              draggable={manage && x.status === 'ACTIVE'}
              title={manage && x.status === 'ACTIVE' ? 'Kéo thả vào hạng mục khác để chuyển cả nhánh (hoặc dùng nút Chuyển)' : undefined}
              onDragStart={e => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', String(x.id)); setDrag(x); }}
              onDragEnd={() => { setDrag(undefined); setOver(undefined); }}
              onDragOver={e => { if (canDrop(x.id)) { e.preventDefault(); e.dataTransfer.dropEffect = 'move'; setOver(x.id); } }}
              onDragLeave={() => setOver(o => (o === x.id ? undefined : o))}
              onDrop={e => { e.preventDefault(); dropTo(x.id); }}>
              <div className="min-w-0 flex-1">
                <p className={`text-sm ${x.isLeaf ? '' : 'font-semibold'} ${x.status === 'ACTIVE' ? '' : 'text-ink-muted line-through decoration-ink-muted/50'}`}>{x.wbsCode} · {x.wbsName}{x.nodeType && <Badge className="ml-2">{x.nodeType}</Badge>}{x.status !== 'ACTIVE' && <Badge tone="danger" className="ml-2">Ngừng sử dụng</Badge>}{x.isMilestone && <Badge tone="info" className="ml-2">Mốc</Badge>}{x.isCostBearing === false && <Badge tone="warning" className="ml-2">Không nhận chi phí</Badge>}{x.pendingEntries > 0 && <Badge tone="warning" className="ml-2">{x.pendingEntries} chờ xác nhận</Badge>}</p>
                <p className="text-xs text-ink-muted">{[x.plannedStart && `${fmtDate(x.plannedStart)} → ${fmtDate(x.plannedEnd)}`, `trọng số ${fmtNumber(x.weight)}`, x.actualStart && `thực tế từ ${fmtDate(x.actualStart)}`].filter(Boolean).join(' · ')}</p>
              </div>
              <div className="flex w-40 items-center gap-2"><div className="flex-1"><ProgressBar value={x.progressPercent} /></div><span className="w-14 text-right text-sm tabular-nums">{fmtPercent(x.progressPercent)}</span></div>
              <div className="flex gap-1">
                {canReport && editable && x.isLeaf && x.status === 'ACTIVE' && <IconButton label={`Báo cáo tiến độ ${x.wbsCode}`} onClick={() => setRep({ leaf: x })}><Flag className="h-4 w-4" /></IconButton>}
                {manage && <>
                  <IconButton label={`Đưa ${x.wbsCode} lên trên`} onClick={() => reorder(x, -1)}><ArrowUp className="h-4 w-4" /></IconButton>
                  <IconButton label={`Đưa ${x.wbsCode} xuống dưới`} onClick={() => reorder(x, 1)}><ArrowDown className="h-4 w-4" /></IconButton>
                  <IconButton label={`Chuyển ${x.wbsCode} sang hạng mục cha khác`} onClick={() => setMoving(x)}><CornerDownRight className="h-4 w-4" /></IconButton>
                  {x.status === 'ACTIVE' && x.verifiedEntries === 0 && x.pendingEntries === 0 && <IconButton label={`Thêm hạng mục con của ${x.wbsCode}`} onClick={() => setWbs({ parent: x })}><Plus className="h-4 w-4" /></IconButton>}
                  <IconButton label={`Sửa ${x.wbsCode}`} onClick={() => setWbs({ item: x })}><Edit3 className="h-4 w-4" /></IconButton>
                  <IconButton label={x.isCostBearing === false ? `Cho ${x.wbsCode} nhận chi phí` : `Đặt ${x.wbsCode} không nhận chi phí (nhóm)`}
                    onClick={() => act(() => wbsApi.setCostBearing(projectId, x.id, x.isCostBearing === false),
                      x.isCostBearing === false ? `${x.wbsCode} nhận chi phí trở lại.` : `${x.wbsCode} không nhận chi phí – phân bổ và ghi sổ vào hạng mục này sẽ bị từ chối.`)}>
                    <CircleDollarSign className={`h-4 w-4 ${x.isCostBearing === false ? 'text-ink-muted' : ''}`} /></IconButton>
                  {x.status === 'ACTIVE'
                    ? <IconButton label={`Ngừng sử dụng ${x.wbsCode}`} onClick={() => setStop(x)}><Pause className="h-4 w-4" /></IconButton>
                    : <IconButton label={`Dùng lại ${x.wbsCode}`} onClick={() => act(() => wbsApi.setStatus(projectId, x.id, 'ACTIVE'), `Đã dùng lại ${x.wbsCode}.`)}><Play className="h-4 w-4" /></IconButton>}
                  {x.isLeaf && x.verifiedEntries === 0 && x.pendingEntries === 0 && <IconButton label={`Xóa ${x.wbsCode}`} onClick={() => setDel(x)}><Trash2 className="h-4 w-4" /></IconButton>}
                </>}
              </div>
            </li>))}</ul>
          {manage && drag && drag.parentId != null && (
            <div className={`mx-4 my-2 rounded-lg border-2 border-dashed px-3 py-2 text-center text-sm ${over === 'root' ? 'border-primary bg-primary-soft' : 'border-line text-ink-muted'}`}
              onDragOver={e => { if (canDrop(null)) { e.preventDefault(); setOver('root'); } }} onDragLeave={() => setOver(undefined)} onDrop={e => { e.preventDefault(); dropTo(null); }}>
              Thả vào đây để đưa {drag.wbsCode} lên cấp gốc</div>)}
          </>)}
      </Card>

      <Card>
        <CardHeader title="Báo cáo tiến độ" subtitle="Người báo cáo không tự xác nhận báo cáo của mình."
          actions={<Select aria-label="Lọc trạng thái báo cáo" value={status} onChange={e => setStatus(e.target.value)} className="w-44"><option value="">Mọi trạng thái</option>{Object.entries(progressStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>} />
        {entries.q.error ? <ErrorState error={entries.q.error} onRetry={() => entries.q.refetch()} /> : !entries.q.data ? <Skeleton className="m-4 h-16" /> : entries.q.data.items.length === 0 ? <EmptyState title="Chưa có báo cáo tiến độ" /> : (
          <ul className="divide-y divide-line">{entries.q.data.items.map(en => {
            const mine = en.reportedBy === userId;
            return (
              <li key={en.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
                <span className="w-24 text-sm">{fmtDate(en.entryDate)}</span>
                <div className="min-w-0 flex-1">
                  <p className="text-sm font-medium">{en.wbsCode} · {en.wbsName} → <span className="tabular-nums">{fmtPercent(en.progressPercent)}</span>{en.boqItemNo ? <span className="font-normal text-ink-muted"> · BOQ {en.boqItemNo}: {fmtNumber(en.quantity)} {en.uomCode ?? ''}</span> : null}</p>
                  <p className="text-xs text-ink-muted">{en.reportedByName}{en.verifiedByName ? ` · xác nhận: ${en.verifiedByName}` : ''}{en.note ? ` · ${en.note}` : ''}</p>
                </div>
                <LabelBadge map={progressStatus} status={en.status} />
                {editable && (en.status === 'DRAFT' || en.status === 'REJECTED') && mine && canReport && <>
                  <IconButton label="Sửa báo cáo" onClick={() => setRep({ entry: en })}><Edit3 className="h-4 w-4" /></IconButton>
                  {en.status === 'DRAFT' && <IconButton label="Xóa báo cáo nháp" onClick={() => setDelEntry(en)}><Trash2 className="h-4 w-4" /></IconButton>}
                  <Button size="sm" icon={<Send className="h-4 w-4" />} onClick={() => act(() => constructionApi.submitEntry(en.id), 'Đã gửi xác nhận.')}>Gửi</Button>
                </>}
                {en.status === 'SUBMITTED' && canVerify && !mine && <>
                  <Button size="sm" variant="secondary" icon={<X className="h-4 w-4" />} onClick={() => setReject(en)}>Từ chối</Button>
                  <Button size="sm" icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => act(() => constructionApi.verifyEntry(en.id), 'Đã xác nhận – tiến độ được cập nhật.')}>Xác nhận</Button>
                </>}
              </li>);
          })}</ul>)}
        <More onClick={entries.more} />
      </Card>

      {wbs && <WbsDialog projectId={projectId} open onClose={() => setWbs(null)} item={wbs.item} parent={wbs.parent} items={pr.items} />}
      {rep && <ProgressDialog projectId={projectId} open onClose={() => setRep(null)} entry={rep.entry} leaf={rep.leaf} leaves={leaves} />}
      {moving && <WbsMoveDialog projectId={projectId} item={moving} items={pr.items} onClose={() => setMoving(undefined)} />}
      <ConfirmDialog open={!!stop} onClose={() => setStop(undefined)} title={`Ngừng sử dụng ${stop?.wbsCode ?? ''}`} confirmLabel="Ngừng sử dụng"
        message="Cả nhánh con cũng ngừng: không báo cáo tiến độ, không gắn chứng từ mới. Số liệu và chứng từ cũ giữ nguyên; có thể dùng lại sau."
        onConfirm={async () => { await wbsApi.setStatus(projectId, stop!.id, 'INACTIVE'); toast.success(`Đã ngừng sử dụng ${stop!.wbsCode}.`); refresh(); }} />
      <ConfirmDialog open={!!del} onClose={() => setDel(undefined)} title={`Xóa ${del?.wbsCode ?? ''}`} tone="danger" confirmLabel="Xóa" message="Chỉ xóa được hạng mục lá chưa có báo cáo tiến độ và chưa gắn chứng từ nào (nếu đã dùng, hãy ngừng sử dụng)."
        onConfirm={async () => { await constructionApi.deleteWbs(projectId, del!.id); toast.success('Đã xóa hạng mục.'); refresh(); }} />
      <ConfirmDialog open={!!delEntry} onClose={() => setDelEntry(undefined)} title="Xóa báo cáo nháp" tone="danger" confirmLabel="Xóa" message="Báo cáo nháp chưa ảnh hưởng tiến độ."
        onConfirm={async () => { await constructionApi.deleteEntry(delEntry!.id); toast.success('Đã xóa.'); refresh(); }} />
      <ConfirmDialog open={!!reject} onClose={() => setReject(undefined)} title="Từ chối báo cáo tiến độ" tone="danger" confirmLabel="Từ chối" requireReason
        message="Người báo cáo sẽ sửa và gửi lại." onConfirm={async r => { await constructionApi.rejectEntry(reject!.id, r!); toast.success('Đã từ chối.'); refresh(); }} />
    </div>
  );
}

// ---- site diary --------------------------------------------------------------------------------------------------------------

interface Crew { key: number; partnerId: number | null; partnerName: string | null; trade: string; count: string }
let crewSeq = 0;

function DiaryDialog({ projectId, open, onClose, diary, onSaved }: { projectId: number; open: boolean; onClose: () => void; diary?: DiaryDetail; onSaved: (d: DiaryDetail) => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ date: '', wm: '', wa: '', temp: '', equipment: '', work: '', issues: '', instructions: '' });
  const [crew, setCrew] = useState<Crew[]>([]);
  const [eqLines, setEqLines] = useState<DiaryEquipmentLine[]>([]);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    setErrs({});
    setF(diary ? { date: diary.diaryDate, wm: diary.weatherMorning ?? '', wa: diary.weatherAfternoon ?? '', temp: diary.temperatureC == null ? '' : String(diary.temperatureC), equipment: diary.equipmentSummary ?? '', work: diary.workSummary ?? '', issues: diary.issues ?? '', instructions: diary.instructions ?? '' }
      : { date: today(), wm: '', wa: '', temp: '', equipment: '', work: '', issues: '', instructions: '' });
    setCrew(diary ? diary.manpower.map(m => ({ key: ++crewSeq, partnerId: m.partnerId, partnerName: m.partnerName, trade: m.tradeName, count: String(m.headCount) })) : []);
    setEqLines(linesFromDiary(diary?.equipment));
  }, [open, diary]);
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.date) fe.diaryDate = 'Chọn ngày.';
    crew.forEach((c, n) => { if (!c.trade.trim()) fe[`manpower[${n}].tradeName`] = 'Nhập tổ/nghề'; if (!(Number(c.count) >= 0)) fe[`manpower[${n}].headCount`] = 'Số người ≥ 0'; });
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true);
    try {
      const body = { diaryDate: f.date, weatherMorning: f.wm.trim() || null, weatherAfternoon: f.wa.trim() || null, temperatureC: parseNumber(f.temp), equipmentSummary: f.equipment.trim() || null, workSummary: f.work.trim() || null,
        issues: f.issues.trim() || null, instructions: f.instructions.trim() || null, manpower: crew.map(c => ({ partnerId: c.partnerId, tradeName: c.trade.trim(), headCount: Number(c.count) || 0 })), rowVersion: diary?.rowVersion ?? null,
        equipment: equipmentBody(eqLines) };
      const saved = diary ? await constructionApi.updateDiary(diary.id, body) : await constructionApi.createDiary(projectId, body);
      qc.invalidateQueries({ queryKey: ['diaries', projectId] }); qc.invalidateQueries({ queryKey: ['diary', saved.id] });
      qc.invalidateQueries({ queryKey: ['diary-equipment', projectId] });
      toast.success('Đã lưu nhật ký.'); saved.warnings?.forEach(w => toast.info(w)); onSaved(saved); onClose();
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={diary ? `Sửa nhật ký ${fmtDate(diary.diaryDate)}` : 'Lập nhật ký thi công'} description="Mỗi ngày một nhật ký; sau khi gửi, chỉ huy/giám sát khác người lập xác nhận."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu nháp</Button></>}>
      {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
      <div className="grid gap-4 sm:grid-cols-4">
        <Field label="Ngày" required error={errs.diaryDate}><Input type="date" value={f.date} max={today()} disabled={!!diary} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Thời tiết sáng" error={errs.weatherMorning}><Input value={f.wm} onChange={e => setF({ ...f, wm: e.target.value })} maxLength={50} /></Field>
        <Field label="Thời tiết chiều" error={errs.weatherAfternoon}><Input value={f.wa} onChange={e => setF({ ...f, wa: e.target.value })} maxLength={50} /></Field>
        <Field label="Nhiệt độ (°C)" error={errs.temperatureC}><Input inputMode="decimal" value={f.temp} onChange={e => setF({ ...f, temp: e.target.value })} /></Field>
        <Field label="Công việc thực hiện" error={errs.workSummary} className="sm:col-span-4"><Textarea rows={3} value={f.work} onChange={e => setF({ ...f, work: e.target.value })} /></Field>
        <Field label="Máy móc thiết bị (ghi chú tự do)" error={errs.equipmentSummary} className="sm:col-span-2"><Textarea value={f.equipment} onChange={e => setF({ ...f, equipment: e.target.value })} /></Field>
        <Field label="Vướng mắc / sự việc" error={errs.issues} className="sm:col-span-2"><Textarea value={f.issues} onChange={e => setF({ ...f, issues: e.target.value })} /></Field>
        <Field label="Chỉ đạo / ý kiến giám sát" error={errs.instructions} className="sm:col-span-4"><Textarea value={f.instructions} onChange={e => setF({ ...f, instructions: e.target.value })} /></Field>
      </div>
      <div className="mb-2 mt-5 flex items-center justify-between"><h3 className="text-sm font-semibold">Nhân lực ({crew.reduce((s, c) => s + (Number(c.count) || 0), 0)} người)</h3>
        <div className="flex gap-2"><Button size="sm" variant="secondary" disabled={!f.date} onClick={async () => {
          // D6-04: the day's crew attendance (approved / waiting) replaces the lines; they stay editable
          try { const rows = manpowerRows(await attendanceApi.manpower(projectId, f.date), () => ++crewSeq); if (rows.length === 0) toast.info('Chưa có chấm công tổ đội ngày này.'); else setCrew(rows); }
          catch (e) { toast.error(errMsg(e)); }
        }}>Lấy từ chấm công</Button>
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setCrew(c => [...c, { key: ++crewSeq, partnerId: null, partnerName: null, trade: '', count: '' }])}>Thêm tổ đội</Button></div></div>
      <ul className="space-y-2">{crew.map((c, n) => (
        <li key={c.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <Field label="Tổ / nghề" className="sm:col-span-4" error={errs[`manpower[${n}].tradeName`]}><Input value={c.trade} onChange={e => setCrew(cs => cs.map(x => x.key === c.key ? { ...x, trade: e.target.value } : x))} maxLength={100} /></Field>
          <Field label="Nhà thầu phụ" className="sm:col-span-5"><PartnerPicker role="SUBCONTRACTOR" value={c.partnerId} valueLabel={c.partnerName} onChange={(id, l) => setCrew(cs => cs.map(x => x.key === c.key ? { ...x, partnerId: id, partnerName: l } : x))} /></Field>
          <Field label="Số người" className="sm:col-span-2" error={errs[`manpower[${n}].headCount`]}><Input inputMode="numeric" value={c.count} onChange={e => setCrew(cs => cs.map(x => x.key === c.key ? { ...x, count: e.target.value } : x))} /></Field>
          <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa tổ đội ${n + 1}`} onClick={() => setCrew(cs => cs.filter(x => x.key !== c.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
        </li>))}</ul>
      <DiaryEquipmentEditor projectId={projectId} date={f.date} lines={eqLines} onChange={setEqLines} errors={errs} />
    </Modal>
  );
}

function DiaryView({ id, editable, onClose }: { id: number | null; editable: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const userId = useAuth(s => s.me?.userId);
  const canManage = useCan(P.ops.diaryManage), canConfirm = useCan(P.ops.diaryConfirm);
  const q = useQuery({ queryKey: ['diary', id], queryFn: () => constructionApi.diary(id!), enabled: id != null });
  const [edit, setEdit] = useState(false);
  const [ret, setRet] = useState(false);
  const d = q.data;
  const refresh = () => { qc.invalidateQueries({ queryKey: ['diary', id] }); if (d) qc.invalidateQueries({ queryKey: ['diaries', d.projectId] }); };
  const act = async (fn: () => Promise<unknown>, ok: string) => { try { await fn(); toast.success(ok); refresh(); } catch (e) { toast.error(errMsg(e)); } };
  return (
    <Modal open={id != null} onClose={onClose} size="xl" title={d ? `Nhật ký ngày ${fmtDate(d.diaryDate)}` : 'Nhật ký'}
      footer={d && <>
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
        {editable && d.status === 'DRAFT' && canManage && <><Button variant="secondary" icon={<Edit3 className="h-4 w-4" />} onClick={() => setEdit(true)}>Sửa</Button><Button icon={<Send className="h-4 w-4" />} onClick={() => act(() => constructionApi.submitDiary(d.id), 'Đã gửi xác nhận.')}>Gửi xác nhận</Button></>}
        {d.status === 'SUBMITTED' && canConfirm && d.createdBy !== userId && <><Button variant="secondary" icon={<Undo2 className="h-4 w-4" />} onClick={() => setRet(true)}>Trả lại</Button><Button icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => act(() => constructionApi.confirmDiary(d.id), 'Đã xác nhận nhật ký.')}>Xác nhận</Button></>}
      </>}>
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !d ? <Skeleton className="h-40 w-full" /> : (
        <div className="space-y-4 text-sm">
          <div className="flex flex-wrap items-center gap-2"><LabelBadge map={diaryStatus} status={d.status} /><span className="text-ink-muted">Lập: {d.createdByName}{d.confirmedByName ? ` · xác nhận: ${d.confirmedByName} (${fmtDateTime(d.confirmedAt)})` : ''}</span></div>
          {d.status === 'SUBMITTED' && d.createdBy === userId && <Alert tone="info">Nhật ký do bạn lập – cần một người khác có quyền xác nhận.</Alert>}
          <dl className="grid gap-3 sm:grid-cols-3">
            <div><dt className="text-ink-muted">Thời tiết</dt><dd>{[d.weatherMorning && `Sáng: ${d.weatherMorning}`, d.weatherAfternoon && `Chiều: ${d.weatherAfternoon}`].filter(Boolean).join(' · ') || '—'}</dd></div>
            <div><dt className="text-ink-muted">Nhiệt độ</dt><dd>{d.temperatureC == null ? '—' : `${fmtNumber(d.temperatureC)} °C`}</dd></div>
            <div><dt className="text-ink-muted">Nhân lực</dt><dd>{d.manpowerCount} người</dd></div>
          </dl>
          {[['Công việc thực hiện', d.workSummary], ['Máy móc thiết bị', d.equipmentSummary], ['Vướng mắc', d.issues], ['Chỉ đạo', d.instructions]].map(([l, v]) => v ? <div key={l}><p className="text-ink-muted">{l}</p><p className="whitespace-pre-line">{v}</p></div> : null)}
          {d.manpower.length > 0 && <div><p className="mb-1 text-ink-muted">Tổ đội</p><ul className="divide-y divide-line rounded-lg border border-line">{d.manpower.map(m => <li key={m.id} className="flex justify-between px-3 py-2"><span>{m.tradeName}{m.partnerName ? ` · ${m.partnerName}` : ''}</span><span className="tabular-nums">{m.headCount}</span></li>)}</ul></div>}
          <DiaryEquipmentList equipment={d.equipment} warnings={d.warnings} />
          {d.progress.length > 0 && <div><p className="mb-1 text-ink-muted">Báo cáo tiến độ gắn nhật ký</p><ul className="divide-y divide-line rounded-lg border border-line">{d.progress.map(p => <li key={p.id} className="flex justify-between px-3 py-2"><span>{p.wbsCode} · {p.wbsName}</span><span>{fmtPercent(p.progressPercent)} <LabelBadge map={progressStatus} status={p.status} /></span></li>)}</ul></div>}
        </div>)}
      {d && <DiaryDialog projectId={d.projectId} open={edit} onClose={() => setEdit(false)} diary={d} onSaved={() => refresh()} />}
      <ConfirmDialog open={ret} onClose={() => setRet(false)} title="Trả lại nhật ký" tone="danger" confirmLabel="Trả lại" requireReason message="Nhật ký quay về nháp để người lập bổ sung."
        onConfirm={async r => { await constructionApi.returnDiary(d!.id, r!); toast.success('Đã trả lại.'); refresh(); }} />
    </Modal>
  );
}

export function ProjectDiaryCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const canManage = useCan(P.ops.diaryManage);
  const { q, more } = usePaged<DiaryListItem>(['diaries', projectId], p => constructionApi.diaries(projectId, p));
  const [open, setOpen] = useState(false);
  const [view, setView] = useState<number | null>(null);
  return (
    <Card>
      <CardHeader title="Nhật ký thi công" subtitle="Thời tiết, nhân lực, công việc, vướng mắc theo ngày."
        actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Lập nhật ký</Button>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="m-4 h-16" /> : q.data.items.length === 0 ? <EmptyState title="Chưa có nhật ký" /> : (
        <ul className="divide-y divide-line">{q.data.items.map(d => (
          <li key={d.id}><button type="button" onClick={() => setView(d.id)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50 focus-visible:bg-slate-50 focus-visible:outline-none">
            <span className="w-24 text-sm font-medium">{fmtDate(d.diaryDate)}</span>
            <span className="min-w-0 flex-1 truncate text-sm">{d.workSummary ?? '—'}<span className="block text-xs text-ink-muted">{[d.weatherMorning, `${d.manpowerCount} người`, d.createdByName].filter(Boolean).join(' · ')}</span></span>
            <LabelBadge map={diaryStatus} status={d.status} />
          </button></li>))}</ul>)}
      <More onClick={more} />
      <DiaryDialog projectId={projectId} open={open} onClose={() => setOpen(false)} onSaved={d => setView(d.id)} />
      <DiaryView id={view} editable={editable} onClose={() => setView(null)} />
    </Card>
  );
}

// ---- quality: inspections + NCR ----------------------------------------------------------------------------------------------

function InspectionDialog({ projectId, open, onClose, leaves }: { projectId: number; open: boolean; onClose: () => void; leaves: WbsItemDto[] }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ type: 'WORK', wbsId: '', date: '', findings: '', stepId: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ type: 'WORK', wbsId: '', date: today(), findings: '', stepId: '' }); setErr(undefined); } }, [open]);
  // D6-05: the ITP steps of the chosen item (active plans) – the inspection records the result of one step
  const steps = useQuery({ queryKey: ['itp-status', projectId, f.wbsId], queryFn: () => itpApi.status(projectId, Number(f.wbsId)), enabled: open && !!f.wbsId });
  const stepOptions = inspectionStepOptions(steps.data ?? [], f.wbsId ? Number(f.wbsId) : null);
  const save = async () => {
    setBusy(true); setErr(undefined);
    try {
      await constructionApi.createInspection(projectId, { inspectionType: f.type, wbsItemId: f.wbsId ? Number(f.wbsId) : null, stockDocumentId: null, inspectionDate: f.date || null, inspectorUserId: null, findings: f.findings.trim() || null, itpItemId: f.stepId ? Number(f.stepId) : null });
      qc.invalidateQueries({ queryKey: ['itp-status', projectId] });
      qc.invalidateQueries({ queryKey: ['inspections', projectId] }); toast.success('Đã lập phiếu kiểm tra.'); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Lập phiếu kiểm tra chất lượng" size="md"
      description="Kiểm tra vật liệu đầu vào được lập từ phiếu nhập kho; kết quả cập nhật trạng thái QC của lô hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập phiếu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại kiểm tra" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(inspectionType).filter(([k]) => k !== 'MATERIAL_INCOMING').map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Ngày"><Input type="date" value={f.date} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Hạng mục WBS" className="sm:col-span-2"><Select value={f.wbsId} onChange={e => setF({ ...f, wbsId: e.target.value, stepId: '' })}><option value="">— Không gắn —</option>{leaves.map(x => <option key={x.id} value={x.id}>{x.wbsCode} – {x.wbsName}</option>)}</Select></Field>
        {stepOptions.length > 0 && <Field label="Bước kiểm ITP" className="sm:col-span-2" hint="Kết quả phiếu này là kết quả của bước kiểm đã chọn (điểm dừng chỉ được coi là đạt khi phiếu có kết quả Đạt / Đạt có điều kiện).">
          <Select aria-label="Bước kiểm ITP" value={f.stepId} onChange={e => { const o = stepOptions.find(x => String(x.value) === e.target.value); setF({ ...f, stepId: e.target.value, type: inspectionTypeForStep(o?.pointType, f.type) }); }}>
            <option value="">— Không gắn bước kiểm —</option>{stepOptions.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}</Select></Field>}
        <Field label="Nội dung kiểm tra" className="sm:col-span-2"><Textarea value={f.findings} onChange={e => setF({ ...f, findings: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function CompleteInspectionDialog({ insp, onClose, onNcrSuggested }: { insp?: InspectionDto; onClose: () => void; onNcrSuggested?: (insp: InspectionDto, s: NcrSuggestion) => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ result: 'PASS', findings: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (insp) { setF({ result: 'PASS', findings: insp.findings ?? '' }); setErr(undefined); } }, [insp]);
  const save = async () => {
    if (f.result !== 'PASS' && !f.findings.trim()) { setErr('Ghi rõ phát hiện khi kết quả không đạt hoặc đạt có điều kiện.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const done = await constructionApi.completeInspection(insp!.id, { result: f.result, findings: f.findings.trim() || null });
      qc.invalidateQueries({ queryKey: ['inspections'] }); qc.invalidateQueries({ queryKey: ['stock-doc'] }); qc.invalidateQueries({ queryKey: ['itp-status'] }); toast.success('Đã ghi kết quả.'); onClose();
      // D6-05: a failed inspection – the server suggests an NCR (never creates it); the user reviews and confirms it in the NCR form
      if (f.result === 'FAIL' && onNcrSuggested) {
        const s = await itpApi.ncrSuggestion(done.id).catch(() => null);
        if (s?.suggested) onNcrSuggested(done, s);
      }
    }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!insp} onClose={onClose} title={`Kết quả ${insp?.inspectionNo ?? ''}`} size="md"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Ghi kết quả</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Kết quả" required><Select value={f.result} onChange={e => setF({ ...f, result: e.target.value })}>{['PASS', 'CONDITIONAL', 'FAIL'].map(k => <option key={k} value={k}>{inspectionResult[k].label}</option>)}</Select></Field>
        <Field label="Phát hiện"><Textarea rows={4} value={f.findings} onChange={e => setF({ ...f, findings: e.target.value })} /></Field>
        {f.result === 'FAIL' && <Alert tone="warning">Sau khi ghi kết quả Không đạt, hệ thống gợi ý lập phiếu NCR (bạn xem lại và xác nhận) để theo dõi khắc phục.</Alert>}
      </div>
    </Modal>
  );
}

function NcrDialog({ projectId, open, onClose, inspection, wbs, suggestion }: { projectId: number; open: boolean; onClose: () => void; inspection?: InspectionDto; wbs: WbsItemDto[]; suggestion?: NcrSuggestion }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ desc: '', severity: 'MINOR', partnerId: null as number | null, partner: null as string | null, due: '', wbsId: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => {
    if (!open) return;
    const pre = ncrPrefill(suggestion);
    setF({ desc: pre?.description ?? inspection?.findings ?? '', severity: pre?.severity ?? 'MINOR', partnerId: null, partner: null, due: '', wbsId: pre?.wbsId || ncrDefaultWbs(inspection) });
    setErr(undefined);
  }, [open, inspection, suggestion]);
  const save = async () => {
    if (!f.desc.trim()) { setErr('Mô tả sự không phù hợp.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await constructionApi.createNcr(projectId, { inspectionId: inspection?.id ?? null, description: f.desc.trim(), severity: f.severity, responsiblePartnerId: f.partnerId, dueDate: f.due || null, wbsItemId: f.wbsId ? Number(f.wbsId) : null });
      qc.invalidateQueries({ queryKey: ['ncrs', projectId] }); qc.invalidateQueries({ queryKey: ['inspections', projectId] }); toast.success('Đã lập NCR.'); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={`Lập phiếu không phù hợp (NCR)${inspection ? ` từ ${inspection.inspectionNo}` : ''}`} size="md"
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập NCR</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {suggestion?.suggested && <Alert tone="info" className="mb-3">Gợi ý từ phiếu kiểm tra không đạt{suggestion.stepName ? ` (bước kiểm “${suggestion.stepName}”)` : ''}: kiểm tra lại nội dung rồi bấm Lập NCR – hệ thống không tự lập.</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Mô tả" required className="sm:col-span-2"><Textarea rows={4} value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
        <Field label="Mức độ" required><Select value={f.severity} onChange={e => setF({ ...f, severity: e.target.value })}>{Object.entries(ncrSeverity).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Hạn khắc phục"><Input type="date" value={f.due} onChange={e => setF({ ...f, due: e.target.value })} /></Field>
        <Field label="Hạng mục WBS" className="sm:col-span-2" hint="NCR mở trên hạng mục này được xét khi nghiệm thu hạng mục (theo chính sách chất lượng của dự án). Lập từ phiếu kiểm tra: mặc định WBS của phiếu.">
          <Select aria-label="Hạng mục WBS của NCR" value={f.wbsId} onChange={e => setF({ ...f, wbsId: e.target.value })}>
            <option value="">— Không chọn —</option>{ncrWbsOptions(wbs).map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Field label="Đơn vị chịu trách nhiệm" className="sm:col-span-2"><PartnerPicker value={f.partnerId} valueLabel={f.partner} onChange={(id, l) => setF({ ...f, partnerId: id, partner: l })} /></Field>
      </div>
    </Modal>
  );
}

export function ProjectQualityCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const qc = useQueryClient();
  const canManage = useCan(P.ops.qualityManage);
  const progress = useQuery({ queryKey: ['progress', projectId], queryFn: () => constructionApi.progress(projectId) });
  const leaves = (progress.data?.items ?? []).filter(x => x.isLeaf && x.status === 'ACTIVE');
  const insp = usePaged<InspectionDto>(['inspections', projectId], p => constructionApi.inspections(projectId, p));
  const ncrs = usePaged<NcrDto>(['ncrs', projectId], p => constructionApi.ncrs(projectId, p));
  const [newInsp, setNewInsp] = useState(false);
  const [complete, setComplete] = useState<InspectionDto>();
  const [ncrFor, setNcrFor] = useState<{ inspection?: InspectionDto; suggestion?: NcrSuggestion } | null>(null);
  const move = async (n: NcrDto, s: string) => { try { await constructionApi.ncrStatus(n.id, s); toast.success('Đã cập nhật NCR.'); qc.invalidateQueries({ queryKey: ['ncrs', projectId] }); qc.invalidateQueries({ queryKey: ['inspections', projectId] }); } catch (e) { toast.error(errMsg(e)); } };
  return (
    <div className="space-y-4">
      <ProjectItpCard projectId={projectId} editable={editable} wbs={progress.data?.items ?? []} />
      <Card>
        <CardHeader title="Kiểm tra chất lượng" subtitle="Vật liệu đầu vào, công việc, điểm dừng, nghiệm thu hoàn thành."
          actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setNewInsp(true)}>Lập phiếu kiểm tra</Button>} />
        {insp.q.error ? <ErrorState error={insp.q.error} onRetry={() => insp.q.refetch()} /> : !insp.q.data ? <Skeleton className="m-4 h-16" /> : insp.q.data.items.length === 0 ? <EmptyState title="Chưa có phiếu kiểm tra" /> : (
          <ul className="divide-y divide-line">{insp.q.data.items.map(i => (
            <li key={i.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1">
                <p className="text-sm font-medium">{i.inspectionNo} · {inspectionType[i.inspectionType]}{i.wbsCode ? ` · ${i.wbsCode}` : ''}{i.stockDocNo ? <> · <Link className="text-primary hover:underline" to={`/stock-documents/${i.stockDocumentId}`}>{i.stockDocNo}</Link></> : null}</p>
                <p className="text-xs text-ink-muted">{fmtDate(i.inspectionDate)} · {i.inspectorName}{i.findings ? ` · ${i.findings}` : ''}{i.openNcrs ? ` · ${i.openNcrs} NCR mở` : ''}</p>
              </div>
              <LabelBadge map={inspectionResult} status={i.result} />
              {canManage && i.status === 'OPEN' && <Button size="sm" onClick={() => setComplete(i)}>Ghi kết quả</Button>}
              {canManage && editable && (i.result === 'FAIL' || i.result === 'CONDITIONAL') && <Button size="sm" variant="secondary" onClick={() => setNcrFor({ inspection: i })}>Lập NCR</Button>}
            </li>))}</ul>)}
        <More onClick={insp.more} />
      </Card>
      <Card>
        <CardHeader title="Sự không phù hợp (NCR)" actions={canManage && editable && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setNcrFor({})}>Lập NCR</Button>} />
        {ncrs.q.error ? <ErrorState error={ncrs.q.error} onRetry={() => ncrs.q.refetch()} /> : !ncrs.q.data ? <Skeleton className="m-4 h-16" /> : ncrs.q.data.items.length === 0 ? <EmptyState title="Không có NCR" /> : (
          <ul className="divide-y divide-line">{ncrs.q.data.items.map(n => (
            <li key={n.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1">
                <p className="text-sm font-medium">{n.ncrNo}{n.inspectionNo ? ` · từ ${n.inspectionNo}` : ''}{ncrWbsLabel(n) ? ` · ${ncrWbsLabel(n)}` : ''} <LabelBadge map={ncrSeverity} status={n.severity} /></p>
                <p className="text-sm">{n.description}</p>
                <p className="text-xs text-ink-muted">{n.responsiblePartnerName ?? 'Chưa giao'}{n.dueDate ? ` · hạn ${fmtDate(n.dueDate)}` : ''}{n.closedAt ? ` · đóng ${fmtDateTime(n.closedAt)}` : ''}</p>
              </div>
              {n.overdue && <Badge tone="danger">Quá hạn</Badge>}
              <LabelBadge map={ncrStatus} status={n.status} />
              {/* Work Management phase 6: tasks linked to this NCR */}
              <RecordTasksButton entityName="ops.NonConformance" entityId={n.id} label={n.ncrNo} />
              {canManage && (ncrTransitions[n.status] ?? []).map(s => <Button key={s} size="sm" variant={s === 'CLOSED' ? 'primary' : 'secondary'} onClick={() => move(n, s)}>{s === 'CLOSED' ? 'Đóng NCR' : 'Bắt đầu khắc phục'}</Button>)}
            </li>))}</ul>)}
        <More onClick={ncrs.more} />
      </Card>
      <InspectionDialog projectId={projectId} open={newInsp} onClose={() => setNewInsp(false)} leaves={leaves} />
      <CompleteInspectionDialog insp={complete} onClose={() => setComplete(undefined)} onNcrSuggested={editable ? (i, s) => setNcrFor({ inspection: i, suggestion: s }) : undefined} />
      <NcrDialog projectId={projectId} open={!!ncrFor} onClose={() => setNcrFor(null)} inspection={ncrFor?.inspection} suggestion={ncrFor?.suggestion} wbs={progress.data?.items ?? []} />
    </div>
  );
}

// ---- safety + incidents -------------------------------------------------------------------------------------------------------

function SafetyDialog({ projectId, open, onClose }: { projectId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ type: 'INSPECTION', date: '', desc: '', severity: '', partnerId: null as number | null, partner: null as string | null, action: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ type: 'INSPECTION', date: today(), desc: '', severity: '', partnerId: null, partner: null, action: '' }); setErr(undefined); } }, [open]);
  const save = async () => {
    if (!f.desc.trim()) { setErr('Nhập nội dung.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await constructionApi.createSafety(projectId, { recordType: f.type, recordDate: f.date || null, description: f.desc.trim(), severity: f.severity || null, responsiblePartnerId: f.partnerId, correctiveAction: f.action.trim() || null });
      qc.invalidateQueries({ queryKey: ['safety', projectId] }); toast.success('Đã ghi hồ sơ an toàn.'); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Ghi hồ sơ an toàn" size="md" description="Vi phạm và kiểm tra an toàn được mở để theo dõi đến khi khắc phục xong."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Loại" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(safetyType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Ngày"><Input type="date" value={f.date} max={today()} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Nội dung" required className="sm:col-span-2"><Textarea rows={3} value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
        <Field label="Mức độ"><Select value={f.severity} onChange={e => setF({ ...f, severity: e.target.value })}><option value="">—</option>{Object.entries(safetySeverity).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Đơn vị liên quan"><PartnerPicker value={f.partnerId} valueLabel={f.partner} onChange={(id, l) => setF({ ...f, partnerId: id, partner: l })} /></Field>
        <Field label="Biện pháp khắc phục" className="sm:col-span-2"><Textarea value={f.action} onChange={e => setF({ ...f, action: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function IncidentDialog({ projectId, open, onClose }: { projectId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const nowLocal = () => { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16); };
  const [f, setF] = useState({ at: '', type: 'NEAR_MISS', severity: 'LOW', location: '', desc: '', injured: '0' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ at: nowLocal(), type: 'NEAR_MISS', severity: 'LOW', location: '', desc: '', injured: '0' }); setErr(undefined); } }, [open]);
  const save = async () => {
    if (!f.desc.trim() || !f.at) { setErr('Nhập thời điểm và mô tả sự cố.'); return; }
    const injured = Number(f.injured);
    if (!Number.isInteger(injured) || injured < 0) { setErr('Số người bị thương không hợp lệ.'); return; }
    setBusy(true); setErr(undefined);
    try {
      await constructionApi.reportIncident(projectId, { incidentAt: new Date(f.at).toISOString(), incidentType: f.type, severity: f.severity, location: f.location.trim() || null, description: f.desc.trim(), injuredCount: injured });
      qc.invalidateQueries({ queryKey: ['incidents', projectId] }); toast.success('Đã báo cáo sự cố.'); onClose();
    } catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Báo cáo sự cố" size="md" description="Sự cố mức Cao/Nghiêm trọng hoặc có người bị thương được thông báo ngay cho quản lý dự án."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button variant="danger" loading={busy} onClick={save}>Báo cáo</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Thời điểm" required><Input type="datetime-local" value={f.at} onChange={e => setF({ ...f, at: e.target.value })} /></Field>
        <Field label="Loại" required><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>{Object.entries(incidentType).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        <Field label="Mức độ" required><Select value={f.severity} onChange={e => setF({ ...f, severity: e.target.value })}>{Object.entries(incidentSeverity).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>
        <Field label="Số người bị thương"><Input inputMode="numeric" value={f.injured} onChange={e => setF({ ...f, injured: e.target.value })} /></Field>
        <Field label="Vị trí" className="sm:col-span-2"><Input value={f.location} onChange={e => setF({ ...f, location: e.target.value })} maxLength={255} /></Field>
        <Field label="Mô tả" required className="sm:col-span-2"><Textarea rows={4} value={f.desc} onChange={e => setF({ ...f, desc: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

function IncidentStatusDialog({ inc, to, onClose }: { inc?: IncidentDto; to?: string; onClose: () => void }) {
  const qc = useQueryClient();
  const [f, setF] = useState({ root: '', action: '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (inc) { setF({ root: inc.rootCause ?? '', action: inc.correctiveAction ?? '' }); setErr(undefined); } }, [inc]);
  const save = async () => {
    if (to === 'RESOLVED' && (!f.root.trim() || !f.action.trim())) { setErr('Cần ghi nguyên nhân gốc và biện pháp khắc phục trước khi chuyển Đã xử lý.'); return; }
    setBusy(true); setErr(undefined);
    try { await constructionApi.incidentStatus(inc!.id, { status: to!, rootCause: f.root.trim() || null, correctiveAction: f.action.trim() || null }); qc.invalidateQueries({ queryKey: ['incidents'] }); toast.success('Đã cập nhật sự cố.'); onClose(); }
    catch (e) { setErr(errMsg(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!inc} onClose={onClose} size="md" title={`${inc?.incidentNo ?? ''} → ${to ? incidentStatus[to]?.label : ''}`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="space-y-4">
        <Field label="Nguyên nhân gốc" required={to === 'RESOLVED'}><Textarea value={f.root} onChange={e => setF({ ...f, root: e.target.value })} /></Field>
        <Field label="Biện pháp khắc phục / phòng ngừa" required={to === 'RESOLVED'}><Textarea value={f.action} onChange={e => setF({ ...f, action: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export function ProjectSafetyCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const qc = useQueryClient();
  const canManage = useCan(P.ops.safetyManage), canReport = useCan(P.ops.incidentReport);
  const safety = usePaged<SafetyDto>(['safety', projectId], p => constructionApi.safety(projectId, p));
  const inc = usePaged<IncidentDto>(['incidents', projectId], p => constructionApi.incidents(projectId, p));
  const [newSafety, setNewSafety] = useState(false);
  const [newInc, setNewInc] = useState(false);
  const [closeRec, setCloseRec] = useState<SafetyDto>();
  const [move, setMove] = useState<{ inc: IncidentDto; to: string }>();
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Sự cố" subtitle="Tai nạn, suýt xảy ra, hư hỏng, môi trường."
          actions={canReport && editable && <Button size="sm" variant="danger" icon={<ShieldAlert className="h-4 w-4" />} onClick={() => setNewInc(true)}>Báo cáo sự cố</Button>} />
        {inc.q.error ? <ErrorState error={inc.q.error} onRetry={() => inc.q.refetch()} /> : !inc.q.data ? <Skeleton className="m-4 h-16" /> : inc.q.data.items.length === 0 ? <EmptyState title="Không có sự cố" /> : (
          <ul className="divide-y divide-line">{inc.q.data.items.map(i => (
            <li key={i.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <div className="min-w-0 flex-1">
                <p className="text-sm font-medium">{i.incidentNo} · {incidentType[i.incidentType]} <LabelBadge map={incidentSeverity} status={i.severity} />{i.injuredCount > 0 && <Badge tone="danger" className="ml-2">{i.injuredCount} người bị thương</Badge>}</p>
                <p className="text-sm">{i.description}</p>
                <p className="text-xs text-ink-muted">{fmtDateTime(i.incidentAt)}{i.location ? ` · ${i.location}` : ''} · {i.reportedByName}{i.rootCause ? ` · nguyên nhân: ${i.rootCause}` : ''}</p>
              </div>
              <LabelBadge map={incidentStatus} status={i.status} />
              {canManage && (incidentTransitions[i.status] ?? []).map(s => <Button key={s} size="sm" variant="secondary" onClick={() => setMove({ inc: i, to: s })}>{incidentStatus[s].label}</Button>)}
            </li>))}</ul>)}
        <More onClick={inc.more} />
      </Card>
      <Card>
        <CardHeader title="Hồ sơ an toàn" subtitle="Kiểm tra, họp đầu ca, vi phạm, huấn luyện, giấy phép làm việc."
          actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setNewSafety(true)}>Ghi hồ sơ</Button>} />
        {safety.q.error ? <ErrorState error={safety.q.error} onRetry={() => safety.q.refetch()} /> : !safety.q.data ? <Skeleton className="m-4 h-16" /> : safety.q.data.items.length === 0 ? <EmptyState title="Chưa có hồ sơ an toàn" /> : (
          <ul className="divide-y divide-line">{safety.q.data.items.map(s => (
            <li key={s.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <span className="w-24 text-sm">{fmtDate(s.recordDate)}</span>
              <div className="min-w-0 flex-1">
                <p className="text-sm font-medium">{safetyType[s.recordType]}{s.severity && <> <LabelBadge map={safetySeverity} status={s.severity} /></>}</p>
                <p className="text-sm">{s.description}</p>
                <p className="text-xs text-ink-muted">{[s.responsiblePartnerName, s.correctiveAction && `khắc phục: ${s.correctiveAction}`, s.createdByName].filter(Boolean).join(' · ')}</p>
              </div>
              <LabelBadge map={openClosed} status={s.status} />
              {canManage && s.status === 'OPEN' && <Button size="sm" onClick={() => setCloseRec(s)}>Đóng</Button>}
            </li>))}</ul>)}
        <More onClick={safety.more} />
      </Card>
      <SafetyDialog projectId={projectId} open={newSafety} onClose={() => setNewSafety(false)} />
      <IncidentDialog projectId={projectId} open={newInc} onClose={() => setNewInc(false)} />
      <IncidentStatusDialog inc={move?.inc} to={move?.to} onClose={() => setMove(undefined)} />
      <ConfirmDialog open={!!closeRec} onClose={() => setCloseRec(undefined)} title="Đóng hồ sơ an toàn" confirmLabel="Đóng" requireReason reasonLabel="Biện pháp đã khắc phục"
        message="Ghi lại biện pháp khắc phục đã thực hiện." onConfirm={async r => { await constructionApi.closeSafety(closeRec!.id, r!); toast.success('Đã đóng.'); qc.invalidateQueries({ queryKey: ['safety', projectId] }); }} />
    </div>
  );
}

// ---- site warehouses ------------------------------------------------------------------------------------------------------------

export function ProjectWarehouseCard({ projectId, editable }: { projectId: number; editable: boolean }) {
  const nav = useNavigate();
  const canManage = useCan(P.inv.warehouseManage);
  const q = useQuery({ queryKey: ['warehouses', { projectId }], queryFn: () => warehouseApi.list({ projectId, pageSize: 50 }) });
  const [open, setOpen] = useState(false);
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Kho công trình" subtitle="Vật tư xuất dùng cho dự án được ghi vào chi phí phát sinh theo giá bình quân."
          actions={canManage && editable && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo kho công trình</Button>} />
        {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <Skeleton className="m-4 h-12" /> : q.data.items.length === 0 ? <EmptyState title="Dự án chưa có kho công trình" /> : (
          <ul className="divide-y divide-line">{q.data.items.map(w => (
            <li key={w.id} className="flex flex-wrap items-center gap-3 px-4 py-3">
              <Link to={`/warehouses/${w.id}`} className="min-w-0 flex-1 text-sm font-medium text-primary hover:underline">{w.warehouseCode} · {w.warehouseName}</Link>
              <span className="text-xs text-ink-muted">{warehouseType[w.warehouseType]} · {fmtNumber(w.materials)} mặt hàng</span>
              <span className="whitespace-nowrap text-sm tabular-nums">{fmtMoney(w.stockValue)}</span>
              <LabelBadge map={warehouseStatus} status={w.status} />
            </li>))}</ul>)}
      </Card>
      <Card><CardHeader title="Chứng từ kho của dự án" subtitle="Gồm xuất từ kho tổng cho dự án và chứng từ của kho công trình." /><StockDocTable params={{ projectId }} /></Card>
      <WarehouseFormDialog open={open} onClose={() => setOpen(false)} projectId={projectId} onSaved={w => nav(`/warehouses/${w.id}`)} />
    </div>
  );
}
