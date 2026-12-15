import { useLayoutEffect, useState, type ReactNode } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Ban, CheckCircle2, ClipboardList, Plus, Printer } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { SearchBox } from '../../components/SearchBox';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { LabelBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { Can } from '../../components/Can';
import { useCan } from '../../hooks/usePermission';
import { useListState } from '../../hooks/useListState';
import { Info, today } from '../../modules/purchasing/shared';
import { WarehouseSelect } from '../../modules/equipment/AssetPickers';
import { countLineError, RESOLUTION_ACTIONS, resolutionActions, resolutionErrors } from '../../modules/equipment/assets';
import { assetCountApi, equipmentApi } from '../../services/operationsApi';
import { HttpError } from '../../services/http';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { AssetCountDetail, AssetCountLineDto, AssetCountListItem } from '../../types/operations';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import { assetCountResult, assetCountStatus, disposalMethod, equipmentCondition, equipmentType } from '../../utils/labels';

const COUNT_CONDITIONS = ['AVAILABLE', 'IN_USE', 'MAINTENANCE', 'BROKEN'];
const errText = (e: unknown) => (e instanceof HttpError ? e.message : String(e));

function scopeOf(c: { warehouseName: string | null; projectCode: string | null }) {
  return c.warehouseName ? `Kho ${c.warehouseName}` : c.projectCode ? `Dự án ${c.projectCode}` : 'Toàn công ty';
}

// ------------------------------------------------------------------ create
function AssetCountFormDialog({ open, onClose, onSaved }: { open: boolean; onClose: () => void; onSaved: (x: AssetCountDetail) => void }) {
  const blank = { date: '', scope: 'ALL', warehouseId: '', projectId: null as number | null, project: null as string | null, members: '', note: '' };
  const [f, setF] = useState(blank);
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF({ ...blank, date: today() }); setErrs({}); setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = async () => {
    const fe: Record<string, string> = {};
    if (!f.date) fe.countDate = 'Chọn ngày kiểm kê.'; else if (f.date > today()) fe.countDate = 'Ngày kiểm kê không được ở tương lai.';
    if (f.scope === 'WAREHOUSE' && !f.warehouseId) fe.warehouseId = 'Chọn kho.';
    if (f.scope === 'PROJECT' && !f.projectId) fe.projectId = 'Chọn dự án.';
    setErrs(fe); if (Object.keys(fe).length) return;
    setBusy(true); setErr(undefined);
    try {
      const x = await assetCountApi.create({ countDate: f.date, warehouseId: f.scope === 'WAREHOUSE' ? Number(f.warehouseId) : null, projectId: f.scope === 'PROJECT' ? f.projectId : null,
        members: f.members.trim() || null, note: f.note.trim() || null });
      toast.success(`Đã lập biên bản ${x.countNo} – ${x.lines.length} tài sản cần kiểm.`); onSaved(x); onClose();
    } catch (e) { if (e instanceof HttpError) { setErrs(e.fieldErrors ?? {}); setErr(e.message); } else setErr(String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="md" title="Lập biên bản kiểm kê tài sản"
      description="Hệ thống chốt danh sách tài sản đang sử dụng trong phạm vi đã chọn; sau đó đánh dấu từng tài sản có mặt / không tìm thấy / ở nơi khác. Kiểm kê không tự thay đổi tài sản."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lập biên bản</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        <Field label="Ngày kiểm kê" required error={errs.countDate}><Input type="date" max={today()} value={f.date} invalid={!!errs.countDate} onChange={e => setF({ ...f, date: e.target.value })} /></Field>
        <Field label="Phạm vi" required>
          <Select value={f.scope} onChange={e => setF({ ...f, scope: e.target.value })}>
            <option value="ALL">Toàn bộ tài sản công ty</option><option value="WAREHOUSE">Tài sản tại một kho</option><option value="PROJECT">Tài sản đang ở một dự án</option>
          </Select>
        </Field>
        {f.scope === 'WAREHOUSE' && <Field label="Kho" required error={errs.warehouseId} className="sm:col-span-2">
          <WarehouseSelect value={f.warehouseId} placeholder="— Chọn kho —" invalid={!!errs.warehouseId} onChange={v => setF({ ...f, warehouseId: v })} /></Field>}
        {f.scope === 'PROJECT' && <Field label="Dự án" required error={errs.projectId} className="sm:col-span-2">
          <ProjectPicker value={f.projectId} valueLabel={f.project} invalid={!!errs.projectId} onChange={(id, l) => setF({ ...f, projectId: id, project: l })} /></Field>}
        <Field label="Ban kiểm kê" hint="Mỗi người một dòng: Ông/Bà … – chức vụ" className="sm:col-span-2" error={errs.members}>
          <Textarea rows={3} maxLength={1000} value={f.members} onChange={e => setF({ ...f, members: e.target.value })} /></Field>
        <Field label="Ghi chú" className="sm:col-span-2" error={errs.note}><Textarea rows={2} maxLength={2000} value={f.note} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ------------------------------------------------------------------ list
export default function AssetCountListPage() {
  const nav = useNavigate();
  const { params, update, toggleSort } = useListState();
  const q = useQuery({ queryKey: ['asset-counts', params], queryFn: () => assetCountApi.list(params), placeholderData: keepPreviousData });
  const [creating, setCreating] = useState(false);
  const columns: Column<AssetCountListItem>[] = [
    { key: 'no', header: 'Số biên bản', cell: r => <div><p className="font-medium text-primary">{r.countNo}</p><p className="text-xs text-ink-muted">{fmtDate(r.countDate)}</p></div> },
    { key: 'scope', header: 'Phạm vi', cell: r => scopeOf(r), hideBelow: 'md' },
    { key: 'prog', header: 'Đã kiểm', align: 'right', cell: r => <span className="tabular-nums">{r.checked}/{r.lines}</span> },
    { key: 'diff', header: 'Chênh lệch', hideBelow: 'md', cell: r => (r.missing || r.elsewhere || r.conditionChanged
      ? <span className="text-sm">{[r.missing && `${r.missing} không thấy`, r.elsewhere && `${r.elsewhere} ở nơi khác`, r.conditionChanged && `${r.conditionChanged} đổi tình trạng`].filter(Boolean).join(' · ')}</span>
      : <span className="text-ink-muted">Không</span>) },
    { key: 'open', header: 'Chưa xử lý', align: 'right', hideBelow: 'lg', cell: r => (r.unresolved ? <Badge tone="warning">{r.unresolved}</Badge> : <span className="text-ink-muted">–</span>) },
    { key: 'st', header: 'Trạng thái', cell: r => <LabelBadge map={assetCountStatus} status={r.status} dot /> },
  ];
  return (
    <>
      <PageHeader title="Kiểm kê tài sản" subtitle="Biên bản kiểm kê TSCĐ (mẫu 05-TSCĐ): đối chiếu sổ theo dõi tài sản với thực tế tại kho, công trường."
        actions={<Can perm={P.eqp.manage}><Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Lập biên bản kiểm kê</Button></Can>} />
      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-4 lg:flex-row lg:flex-wrap lg:items-center">
          <SearchBox value={(params.search as string) ?? ''} onChange={v => update({ search: v })} placeholder="Số biên bản, kho, dự án…" label="Tìm biên bản kiểm kê" />
          <Select aria-label="Lọc theo trạng thái" value={(params.status as string) ?? ''} onChange={e => update({ status: e.target.value })} className="lg:w-44">
            <option value="">Mọi trạng thái</option>{Object.entries(assetCountStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <div className="flex items-center gap-2">
            <Input type="date" aria-label="Từ ngày" value={(params.from as string) ?? ''} onChange={e => update({ from: e.target.value })} className="lg:w-40" />
            <span className="text-ink-muted" aria-hidden>–</span>
            <Input type="date" aria-label="Đến ngày" value={(params.to as string) ?? ''} min={(params.from as string) || undefined} onChange={e => update({ to: e.target.value })} className="lg:w-40" />
          </div>
        </div>
        <DataTable caption="Danh sách biên bản kiểm kê tài sản" columns={columns} data={q.data} loading={q.isFetching} error={q.error} onRetry={() => q.refetch()} rowKey={r => r.id}
          onRowClick={r => nav(`/asset-counts/${r.id}`)} sort={params.sort as string} desc={params.desc as boolean} onSort={toggleSort}
          onPage={p => update({ page: p }, false)} onPageSize={x => update({ pageSize: x })}
          empty={<EmptyState icon={<ClipboardList className="h-6 w-6" />} title="Chưa có biên bản kiểm kê tài sản" description="Kiểm kê định kỳ (thường cuối năm) để đối chiếu tài sản thực tế với sổ theo dõi." />}
          mobileCard={r => (
            <div>
              <div className="flex justify-between gap-2"><p className="font-medium">{r.countNo}</p><LabelBadge map={assetCountStatus} status={r.status} /></div>
              <p className="text-xs text-ink-muted">{fmtDate(r.countDate)} · {scopeOf(r)} · đã kiểm {r.checked}/{r.lines}</p>
            </div>
          )} />
      </Card>
      <AssetCountFormDialog open={creating} onClose={() => setCreating(false)} onSaved={x => nav(`/asset-counts/${x.id}`)} />
    </>
  );
}

// ------------------------------------------------------------------ detail
function CountLine({ c, l, editable, onSaved, onResolve }: {
  c: AssetCountDetail; l: AssetCountLineDto; editable: boolean; onSaved: (x: AssetCountDetail) => void; onResolve?: (l: AssetCountLineDto) => void;
}) {
  const [f, setF] = useState({ result: l.result ?? '', condition: l.actualCondition ?? '', note: l.note ?? '' });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const dirty = f.result !== (l.result ?? '') || f.condition !== (l.actualCondition ?? '') || f.note !== (l.note ?? '');
  const save = async () => {
    const e = countLineError(f.result || null, f.condition || null, f.note);
    setErr(e); if (e) return;
    setBusy(true);
    try { onSaved(await assetCountApi.line(c.id, l.id, { result: f.result || null, actualCondition: f.condition || null, note: f.note.trim() || null })); }
    catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const where = l.expectedProjectCode ? `Dự án ${l.expectedProjectCode}` : l.expectedWarehouseName ? `Kho ${l.expectedWarehouseName}` : 'Chưa xác định';
  return (
    <li className="px-4 py-3" aria-label={`${l.equipmentCode} ${l.equipmentName}`}>
      <div className="flex flex-wrap items-start gap-3">
        <div className="min-w-0 flex-1">
          <Link to={`/equipment/${l.equipmentId}`} className="text-sm font-medium text-primary hover:underline">{l.equipmentCode} – {l.equipmentName}</Link>
          <p className="text-xs text-ink-muted">{equipmentType[l.equipmentType] ?? l.equipmentType}{[l.model, l.serialNo, l.plateNo].filter(Boolean).length ? ` · ${[l.model, l.serialNo, l.plateNo].filter(Boolean).join(' · ')}` : ''}</p>
          <p className="text-xs text-ink-muted">Theo sổ: {where} · {equipmentCondition[l.expectedCondition]?.label ?? l.expectedCondition}{l.originalCost ? ` · NG ${fmtMoney(l.originalCost)}` : ''}</p>
        </div>
        {!editable && (l.result ? <div className="text-right"><LabelBadge map={assetCountResult} status={l.result} />
          {l.conditionChanged && <Badge tone="warning" className="ml-1">Đổi tình trạng: {equipmentCondition[l.actualCondition!]?.label}</Badge>}
          {l.note && <p className="mt-1 text-xs text-ink-muted">{l.note}</p>}
          {l.resolvedAction ? <p className="mt-1 text-xs text-success">Đã xử lý: {RESOLUTION_ACTIONS[l.resolvedAction] ?? l.resolvedAction}{l.resolutionNote ? ` – ${l.resolutionNote}` : ''}
            <span className="block text-ink-muted">{l.resolvedByName} · {fmtDateTime(l.resolvedAt!)}</span></p>
            : c.status === 'COMPLETED' && l.hasDifference && (onResolve
              ? <Button size="sm" variant="secondary" className="mt-1" onClick={() => onResolve(l)} aria-label={`Xử lý chênh lệch ${l.equipmentCode}`}>Xử lý</Button>
              : <Badge tone="warning" className="mt-1">Chưa xử lý</Badge>)}</div> : <Badge>Chưa kiểm</Badge>)}
      </div>
      {editable && (
        <div className="mt-2 grid gap-2 sm:grid-cols-[10rem_10rem_1fr_auto] sm:items-start">
          <Select aria-label={`Kết quả ${l.equipmentCode}`} value={f.result} onChange={e => setF({ ...f, result: e.target.value, condition: e.target.value === 'MISSING' ? '' : f.condition })}>
            <option value="">Chưa kiểm</option>{Object.entries(assetCountResult).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select>
          <Select aria-label={`Tình trạng thực tế ${l.equipmentCode}`} value={f.condition} disabled={!f.result || f.result === 'MISSING'} onChange={e => setF({ ...f, condition: e.target.value })}>
            <option value="">Tình trạng…</option>{COUNT_CONDITIONS.map(k => <option key={k} value={k}>{equipmentCondition[k].label}</option>)}
          </Select>
          <Input aria-label={`Ghi chú ${l.equipmentCode}`} placeholder={f.result === 'ELSEWHERE' ? 'Đang ở đâu? (bắt buộc)' : 'Ghi chú'} maxLength={500} value={f.note} onChange={e => setF({ ...f, note: e.target.value })} />
          <Button size="sm" variant={dirty ? 'primary' : 'secondary'} disabled={!dirty} loading={busy} onClick={save} aria-label={`Lưu ${l.equipmentCode}`}>Lưu</Button>
          {err && <p role="alert" className="text-xs text-danger sm:col-span-4">{err}</p>}
        </div>
      )}
    </li>
  );
}

function ResolveDialog({ c, line, onClose, onSaved }: { c: AssetCountDetail; line?: AssetCountLineDto; onClose: () => void; onSaved: (x: AssetCountDetail) => void }) {
  const [f, setF] = useState({ action: '', warehouseId: '', note: '' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const actions = line ? resolutionActions(line) : [];
  useLayoutEffect(() => {
    if (line) { setF({ action: actions.length === 1 ? actions[0] : '', warehouseId: '', note: '' }); setErrs({}); setErr(undefined); }
  }, [line]); // eslint-disable-line react-hooks/exhaustive-deps
  if (!line) return null;
  const save = async () => {
    const e = resolutionErrors(f); setErrs(e);
    if (Object.keys(e).length) return;
    setBusy(true); setErr(undefined);
    try {
      onSaved(await assetCountApi.resolve(c.id, line.id, { action: f.action, warehouseId: f.action === 'TRANSFER' ? Number(f.warehouseId) : null, note: f.note.trim() || null }));
      toast.success('Đã xử lý chênh lệch.');
    } catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  const found = line.result ? assetCountResult[line.result]?.label : '';
  return (
    <Modal open onClose={onClose} size="md" title={`Xử lý chênh lệch – ${line.equipmentCode}`}
      description={`${line.equipmentName} · kiểm kê: ${found}${line.conditionChanged ? `, tình trạng ${equipmentCondition[line.actualCondition!]?.label}` : ''}${line.note ? ` · ${line.note}` : ''}`}
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Xác nhận xử lý</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {line.equipmentStatus !== 'ACTIVE' && <Alert tone="info" className="mb-3">Tài sản đã thanh lý – chỉ ghi nhận đóng chênh lệch, không điều chỉnh sổ.</Alert>}
      <div className="grid gap-4">
        <Field label="Cách xử lý" required error={errs.action}>
          <Select value={f.action} invalid={!!errs.action} onChange={e => { setF({ ...f, action: e.target.value }); setErrs({}); }}>
            <option value="">Chọn…</option>{actions.map(a => <option key={a} value={a}>{RESOLUTION_ACTIONS[a]}</option>)}
          </Select>
        </Field>
        {f.action === 'TRANSFER' && <Field label="Kho đang giữ tài sản" required error={errs.warehouseId}
          hint={line.conditionChanged ? 'Tình trạng thực tế cũng được cập nhật theo kiểm kê.' : undefined}>
          <WarehouseSelect value={f.warehouseId} invalid={!!errs.warehouseId} placeholder="Chọn kho…" onChange={v => setF({ ...f, warehouseId: v })} />
        </Field>}
        {f.action === 'DISPOSE' && <Alert tone="warning">Lập biên bản thanh lý hình thức “{disposalMethod.LOSS}” ngày hôm nay: tài sản chuyển sang đã thanh lý, giá trị còn lại ghi nhận tổn thất.</Alert>}
        <Field label="Ghi chú / lý do" required={f.action === 'DISPOSE' || f.action === 'NO_ACTION'} error={errs.note}>
          <Textarea rows={3} maxLength={500} value={f.note} invalid={!!errs.note} onChange={e => setF({ ...f, note: e.target.value })} />
        </Field>
      </div>
    </Modal>
  );
}

export function AssetCountDetailPage() {
  const id = Number(useParams().id);
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['asset-count', id], queryFn: () => assetCountApi.get(id), enabled: Number.isFinite(id) });
  const canManage = useCan(P.eqp.manage);
  const [dlg, setDlg] = useState<null | 'complete' | 'cancel'>(null);
  const [resolving, setResolving] = useState<AssetCountLineDto>();
  const [show, setShow] = useState('ALL');
  const [conclusion, setConclusion] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useCrumb(`/asset-counts/${id}`, q.data?.countNo);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const draft = c.status === 'DRAFT';
  const editable = draft && canManage;
  const unchecked = c.lines.length - c.checked;
  const put = (x: AssetCountDetail) => { qc.setQueryData(['asset-count', id], x); qc.invalidateQueries({ queryKey: ['asset-counts'] }); };
  const lines = c.lines.filter(l => show === 'ALL' || (show === 'TODO' ? !l.result : show === 'DIFF' ? l.result === 'MISSING' || l.result === 'ELSEWHERE' || l.conditionChanged : true));
  const complete = async () => {
    setBusy(true); setErr(undefined);
    try { put(await assetCountApi.complete(c.id, { conclusion: conclusion.trim() || null, rowVersion: c.rowVersion })); toast.success('Đã hoàn thành kiểm kê.'); setDlg(null); }
    catch (x) { setErr(errText(x)); } finally { setBusy(false); }
  };
  return (
    <>
      <PageHeader title={`Kiểm kê tài sản ${c.countNo}`} meta={<LabelBadge map={assetCountStatus} status={c.status} dot />}
        subtitle={`${scopeOf(c)} · ngày ${fmtDate(c.countDate)}`}
        actions={<>
          <Button variant="secondary" icon={<Printer className="h-4 w-4" />} onClick={() => window.open(`/print/asset-counts/${c.id}`, '_blank', 'noopener')}>In biên bản</Button>
          {editable && <Button variant="secondary" icon={<Ban className="h-4 w-4" />} onClick={() => setDlg('cancel')}>Hủy biên bản</Button>}
          {editable && <Button icon={<CheckCircle2 className="h-4 w-4" />} onClick={() => { setConclusion(c.conclusion ?? ''); setErr(undefined); setDlg('complete'); }}>Hoàn thành kiểm kê</Button>}
        </>} />
      {c.status === 'CANCELLED' && <Alert tone="info" className="mb-4">Biên bản đã hủy{c.cancelReason ? `: ${c.cancelReason}` : '.'}</Alert>}
      {c.status === 'COMPLETED' && c.unresolved > 0 && <Alert tone="warning" className="mb-4">
        Còn {c.unresolved} chênh lệch chưa xử lý. Hệ thống không tự sửa tài sản – bấm “Xử lý” ở từng tài sản: chuyển kho về nơi tìm thấy, đổi tình trạng,
        thanh lý ({disposalMethod.LOSS.toLowerCase()}) hoặc ghi lý do không điều chỉnh.</Alert>}
      {c.status === 'COMPLETED' && c.unresolved === 0 && (c.missing > 0 || c.elsewhere > 0 || c.conditionChanged > 0) && <Alert tone="success" className="mb-4">
        Mọi chênh lệch của biên bản đã được xử lý.</Alert>}
      <Card className="mb-4"><CardBody><dl className="grid gap-4 sm:grid-cols-3 lg:grid-cols-6">
        <Info label="Tài sản cần kiểm"><span className="tabular-nums">{c.lines.length}</span></Info>
        <Info label="Đã kiểm"><span className="tabular-nums">{c.checked}</span></Info>
        <Info label="Có mặt"><span className="tabular-nums">{c.found}</span></Info>
        <Info label="Không tìm thấy"><span className={`tabular-nums ${c.missing ? 'text-danger' : ''}`}>{c.missing}{c.missingCost ? ` · NG ${fmtMoney(c.missingCost)}` : ''}</span></Info>
        <Info label="Ở nơi khác"><span className="tabular-nums">{c.elsewhere}</span></Info>
        <Info label="Đổi tình trạng"><span className="tabular-nums">{c.conditionChanged}</span></Info>
        <Info label="Ban kiểm kê"><span className="whitespace-pre-line">{c.members}</span></Info>
        <Info label="Ghi chú"><span className="whitespace-pre-line">{c.note}</span></Info>
        <Info label="Kết luận"><span className="whitespace-pre-line">{c.conclusion}</span></Info>
        <Info label="Người lập">{c.createdByName} · {fmtDateTime(c.createdAt)}</Info>
        {c.completedAt && <Info label="Hoàn thành">{c.completedByName} · {fmtDateTime(c.completedAt)}</Info>}
      </dl></CardBody></Card>
      <Card>
        <CardHeader title="Danh sách tài sản" subtitle={draft ? `Còn ${unchecked} tài sản chưa kiểm.` : undefined}
          actions={<Select aria-label="Hiển thị" value={show} onChange={e => setShow(e.target.value)} className="w-44">
            <option value="ALL">Tất cả</option><option value="TODO">Chưa kiểm</option><option value="DIFF">Có chênh lệch</option></Select>} />
        {lines.length === 0 ? <EmptyState title="Không có tài sản phù hợp" /> : <ul className="divide-y divide-line">
          {lines.map(l => <CountLine key={`${l.id}-${l.checkedAt ?? ''}`} c={c} l={l} editable={editable} onSaved={put} onResolve={canManage ? setResolving : undefined} />)}</ul>}
      </Card>
      <ResolveDialog c={c} line={resolving} onClose={() => setResolving(undefined)} onSaved={x => { put(x); setResolving(undefined); qc.invalidateQueries({ queryKey: ['equipment'] }); }} />
      <Modal open={dlg === 'complete'} onClose={() => setDlg(null)} size="md" title="Hoàn thành kiểm kê"
        description="Biên bản được chốt, không sửa được nữa. Tài sản không tự thay đổi theo kết quả kiểm kê."
        footer={<><Button variant="secondary" onClick={() => setDlg(null)}>Hủy</Button><Button loading={busy} disabled={unchecked > 0} onClick={complete}>Hoàn thành</Button></>}>
        {unchecked > 0 && <Alert tone="warning" className="mb-3">Còn {unchecked} tài sản chưa kiểm – kiểm hết trước khi hoàn thành.</Alert>}
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <Field label="Kết luận và kiến nghị xử lý"><Textarea rows={4} maxLength={2000} value={conclusion} onChange={e => setConclusion(e.target.value)} /></Field>
      </Modal>
      <ConfirmDialog open={dlg === 'cancel'} onClose={() => setDlg(null)} title="Hủy biên bản kiểm kê" tone="danger" confirmLabel="Hủy biên bản" requireReason
        message="Biên bản được đánh dấu đã hủy (không xóa); số biên bản không dùng lại."
        onConfirm={async r => { put(await assetCountApi.cancel(c.id, r!)); toast.success('Đã hủy biên bản.'); }} />
    </>
  );
}

// ------------------------------------------------------------------ print (mẫu 05-TSCĐ)
const td = 'border border-black px-1.5 py-1';
const tdn = `${td} whitespace-nowrap text-right`;

function PrintShell({ children }: { children: ReactNode }) {
  return (
    <div className="min-h-screen bg-white text-[13px] leading-relaxed text-black">
      <div className="mx-auto max-w-[297mm] p-[10mm] print:p-0">
        <div className="mb-4 flex justify-end gap-2 print:hidden"><Button icon={<Printer className="h-4 w-4" />} onClick={() => window.print()}>In</Button></div>
        {children}
      </div>
    </div>
  );
}

function Heading({ company, address, taxCode, form }: { company: string; address?: string | null; taxCode?: string | null; form: string }) {
  return (
    <div className="flex justify-between gap-6">
      <div><p className="font-semibold uppercase">{company}</p>{address && <p>{address}</p>}{taxCode && <p>MST: {taxCode}</p>}</div>
      <div className="text-center"><p className="font-semibold">Mẫu số {form}</p><p className="text-xs italic">(Ban hành theo Thông tư số 200/2014/TT-BTC)</p></div>
    </div>
  );
}

const memberList = (s: string | null) => (s ?? '').split('\n').map(x => x.trim()).filter(Boolean);

export function AssetCountPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['asset-count', id], queryFn: () => assetCountApi.get(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const c = q.data;
  const [y, m, d] = c.countDate.split('-');
  const members = memberList(c.members);
  const counted = (l: AssetCountLineDto) => (l.result === 'FOUND' || l.result === 'ELSEWHERE' ? 1 : 0);
  return (
    <PrintShell>
      <Heading company={c.companyName} form="05 – TSCĐ" />
      <div className="mt-6 text-center">
        <h1 className="text-xl font-bold uppercase tracking-wide">Biên bản kiểm kê tài sản cố định</h1>
        <p>Thời điểm kiểm kê: ngày {d} tháng {m} năm {y} · Số: <span className="font-semibold">{c.countNo}</span>
          {c.status === 'CANCELLED' && <span className="ml-2 font-semibold text-red-700">(ĐÃ HỦY)</span>}
          {c.status === 'DRAFT' && <span className="ml-2 font-semibold">(ĐANG KIỂM KÊ)</span>}</p>
        <p>Phạm vi: {scopeOf(c)}</p>
      </div>
      <p className="mt-4">Ban kiểm kê gồm:</p>
      {members.length ? <ul className="ml-6 list-disc">{members.map(x => <li key={x}>{x}</li>)}</ul>
        : <p className="ml-6">– Ông/Bà: …………………………… Trưởng ban<br />– Ông/Bà: …………………………… Ủy viên<br />– Ông/Bà: …………………………… Ủy viên</p>}
      <p className="mt-2">Đã kiểm kê TSCĐ, kết quả như sau:</p>
      <table className="mt-2 w-full border-collapse text-[12px]">
        <thead>
          <tr><th rowSpan={2} className={td}>STT</th><th rowSpan={2} className={td}>Tên TSCĐ</th><th rowSpan={2} className={td}>Mã số</th><th rowSpan={2} className={td}>Nơi sử dụng (theo sổ)</th>
            <th colSpan={2} className={td}>Theo sổ</th><th colSpan={2} className={td}>Theo kiểm kê</th><th colSpan={2} className={td}>Chênh lệch</th><th rowSpan={2} className={td}>Ghi chú</th></tr>
          <tr>{['Số lượng', 'Nguyên giá', 'Số lượng', 'Nguyên giá', 'Số lượng', 'Nguyên giá'].map((h, i) => <th key={i} className={td}>{h}</th>)}</tr>
        </thead>
        <tbody>{c.lines.map((l, i) => {
          const n = counted(l);
          return (
            <tr key={l.id}>
              <td className={`${td} text-center`}>{i + 1}</td><td className={td}>{l.equipmentName}</td><td className={td}>{l.equipmentCode}</td>
              <td className={td}>{l.expectedProjectCode ? `Dự án ${l.expectedProjectCode}` : l.expectedWarehouseName ? `Kho ${l.expectedWarehouseName}` : ''}</td>
              <td className={`${td} text-right`}>1</td><td className={tdn}>{fmtMoney(l.originalCost)}</td>
              <td className={`${td} text-right`}>{l.result ? n : ''}</td><td className={tdn}>{l.result ? fmtMoney(n * l.originalCost) : ''}</td>
              <td className={`${td} text-right`}>{l.result ? (n === 1 ? 0 : -1) : ''}</td><td className={tdn}>{l.result ? fmtMoney(n === 1 ? 0 : -l.originalCost) : ''}</td>
              <td className={td}>{[l.result ? assetCountResult[l.result].label : 'Chưa kiểm', l.conditionChanged ? `tình trạng: ${equipmentCondition[l.actualCondition!]?.label}` : null, l.note].filter(Boolean).join('; ')}</td>
            </tr>);
        })}</tbody>
        <tfoot><tr><th colSpan={4} className={`${td} text-left`}>Cộng</th><td className={`${td} text-right`}>{c.lines.length}</td>
          <td className={tdn}>{fmtMoney(c.lines.reduce((s, l) => s + l.originalCost, 0))}</td>
          <td className={`${td} text-right`}>{c.found + c.elsewhere}</td><td className={tdn}>{fmtMoney(c.lines.reduce((s, l) => s + counted(l) * l.originalCost, 0))}</td>
          <td className={`${td} text-right`}>{c.missing ? -c.missing : 0}</td><td className={tdn}>{fmtMoney(c.missingCost ? -c.missingCost : 0)}</td><td className={td} /></tr></tfoot>
      </table>
      <p className="mt-3">Ý kiến giải quyết số chênh lệch: {c.conclusion ?? '…………………………………………………………………………'}</p>
      <div className="mt-10 grid grid-cols-3 gap-2 text-center text-[12px]">
        {['Giám đốc', 'Kế toán trưởng', 'Trưởng Ban kiểm kê'].map(t => <div key={t}><p className="font-semibold">{t}</p><p className="italic">(Ký, họ tên{t === 'Giám đốc' ? ', đóng dấu' : ''})</p><div className="h-20" /></div>)}
      </div>
    </PrintShell>
  );
}

// ------------------------------------------------------------------ disposal print (mẫu 02-TSCĐ)
export function DisposalPrintPage() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['equipment-disposal', id], queryFn: () => equipmentApi.disposal(id) });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <div className="p-6"><ErrorState error={q.error} onRetry={() => q.refetch()} /></div>;
  const p = q.data; const x = p.disposal;
  const [y, m, d] = x.disposalDate.split('-');
  const members = memberList(x.members);
  return (
    <PrintShell>
      <div className="mx-auto max-w-[190mm]">
        <Heading company={p.companyName} address={p.companyAddress} taxCode={p.companyTaxCode} form="02 – TSCĐ" />
        <div className="mt-6 text-center">
          <h1 className="text-xl font-bold uppercase tracking-wide">Biên bản thanh lý TSCĐ</h1>
          <p>Ngày {d} tháng {m} năm {y} · Số: <span className="font-semibold">{x.disposalNo}</span></p>
        </div>
        <p className="mt-4">Căn cứ: {x.reason}</p>
        <h2 className="mt-3 font-semibold">I. Ban thanh lý TSCĐ gồm:</h2>
        {members.length ? <ul className="ml-6 list-disc">{members.map(s => <li key={s}>{s}</li>)}</ul>
          : <p className="ml-6">– Ông/Bà: …………………………… Trưởng ban<br />– Ông/Bà: …………………………… Ủy viên</p>}
        <h2 className="mt-3 font-semibold">II. Tiến hành thanh lý TSCĐ:</h2>
        <table className="mt-1 w-full"><tbody>
          {([
            ['Tên, ký mã hiệu, quy cách TSCĐ', `${p.equipmentName} (${equipmentType[p.equipmentType] ?? p.equipmentType})${p.model ? ` – ${p.model}` : ''}`],
            ['Số hiệu TSCĐ', p.equipmentCode], ['Số serial / biển số', [p.serialNo, p.plateNo].filter(Boolean).join(' / ') || '……………'],
            ['Năm đưa vào sử dụng', p.purchaseDate ? p.purchaseDate.slice(0, 4) : '……………'], ['Hợp đồng mua', p.contractNo ?? '……………'],
            ['Nguyên giá TSCĐ', fmtMoney(x.originalCost)], ['Giá trị hao mòn đã trích đến thời điểm thanh lý', fmtMoney(x.accumulatedDepreciation)],
            ['Giá trị còn lại của TSCĐ', fmtMoney(x.bookValue)],
          ] as const).map(([k, v]) => <tr key={k}><td className="w-1/2 py-0.5 pr-2">– {k}:</td><td className="py-0.5">{v}</td></tr>)}
        </tbody></table>
        <h2 className="mt-3 font-semibold">III. Kết luận của Ban thanh lý TSCĐ:</h2>
        <p>Hình thức thanh lý: {disposalMethod[x.method] ?? x.method}{x.buyerName ? ` – bên mua / nhận: ${x.buyerName}` : ''}.</p>
        <p className="mt-2 text-right italic">Ngày {d} tháng {m} năm {y} · Trưởng Ban thanh lý (Ký, họ tên)</p>
        <h2 className="mt-3 font-semibold">IV. Kết quả thanh lý TSCĐ:</h2>
        <table className="mt-1 w-full"><tbody>
          <tr><td className="w-1/2 py-0.5">– Chi phí thanh lý TSCĐ:</td><td>{fmtMoney(x.disposalCost)}</td></tr>
          <tr><td className="py-0.5">– Giá trị thu hồi:</td><td>{fmtMoney(x.proceeds)}</td></tr>
          <tr><td className="py-0.5">– Chênh lệch (thu hồi − chi phí − giá trị còn lại):</td><td className="font-semibold">{fmtMoney(x.gainLoss)}</td></tr>
          <tr><td className="py-0.5">– Đã ghi giảm sổ TSCĐ ngày … tháng … năm …</td><td /></tr>
        </tbody></table>
        <div className="mt-10 grid grid-cols-2 gap-2 text-center text-[12px]">
          {['Giám đốc', 'Kế toán trưởng'].map(t => <div key={t}><p className="font-semibold">{t}</p><p className="italic">(Ký, họ tên{t === 'Giám đốc' ? ', đóng dấu' : ''})</p><div className="h-20" /></div>)}
        </div>
      </div>
    </PrintShell>
  );
}
