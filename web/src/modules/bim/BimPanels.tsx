import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Link2Off, Plus, RefreshCcw, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { bimApi } from '../../services/bimApi';
import { HttpError } from '../../services/http';
import type { BimModelDetail, CostRowDto, GroupBy, MappingDto, OrphanDto } from '../../types/bim';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtFileSize, fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';
import { fmtQty, fourDStatus, ifcTypeLabel, mappingStatus, quantityFlag, targetLabel, versionStatus } from './labels';

const errText = (e: unknown) => (e instanceof HttpError ? e.message : e instanceof Error ? e.message : 'Đã có lỗi.');

// ---------------------------------------------------------------- versions & compare
export function VersionsPanel({ detail }: { detail: BimModelDetail }) {
  const qc = useQueryClient();
  const canManage = useCan(P.bim.manage);
  const ready = detail.versions.filter(v => v.status === 'READY');
  const [from, setFrom] = useState<number | ''>(ready[1]?.id ?? '');
  const [to, setTo] = useState<number | ''>(ready[0]?.id ?? '');
  const [change, setChange] = useState('');
  const cmp = useQuery({
    queryKey: ['bim-compare', detail.model.id, from, to, change], enabled: !!from && !!to && from !== to,
    queryFn: () => bimApi.compare(detail.model.id, Number(from), Number(to), change || undefined),
  });
  const retry = async (versionId: number) => {
    try { await bimApi.retry(detail.model.id, versionId); toast.success('Đã đưa phiên bản vào hàng đợi xử lý lại.'); qc.invalidateQueries({ queryKey: ['bim-model', detail.model.id] }); }
    catch (e) { toast.error(errText(e)); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Phiên bản mô hình" subtitle="Tệp IFC được xử lý ở nền, không xử lý trong lúc tải lên. Liên kết ERP được giữ theo GlobalId khi có phiên bản mới." />
        <ul className="divide-y divide-line" aria-label="Danh sách phiên bản">
          {detail.versions.map(v => (
            <li key={v.id} className="space-y-1 px-4 py-3 text-sm">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-semibold">Phiên bản {v.versionNo}</span>
                <LabelBadge map={versionStatus} status={v.status} dot />
                {v.isCurrent && <Badge tone="primary">Hiện hành</Badge>}
                {v.ifcSchema && <Badge>{v.ifcSchema}</Badge>}
                <span className="text-ink-muted">{v.fileName} · {fmtFileSize(v.fileSize)} · {fmtDateTime(v.createdAt)}{v.createdByName ? ` · ${v.createdByName}` : ''}</span>
                {canManage && v.status === 'FAILED' && <Button size="sm" variant="secondary" icon={<RefreshCcw className="h-4 w-4" />} onClick={() => retry(v.id)}>Xử lý lại</Button>}
              </div>
              {v.status === 'READY' && <p className="text-ink-muted tabular-nums">{fmtNumber(v.elementCount)} cấu kiện · {v.storeyCount} tầng · {fmtNumber(v.propertyCount)} thuộc tính · đơn vị {v.lengthUnit ?? '—'}</p>}
              {(v.status === 'PENDING' || v.status === 'PROCESSING') && <p className="text-ink-muted">Đang chờ/đang xử lý{v.jobStage ? ` (${v.jobStage})` : ''}, lần thử {v.jobAttempts}. Trang tự cập nhật.</p>}
              {v.error && <Alert tone="danger">{v.error}</Alert>}
              {v.changeNote && <p>Ghi chú: {v.changeNote}</p>}
              {v.warnings.length > 0 && (
                <details><summary className="cursor-pointer text-amber-700">{v.warnings.length} cảnh báo khi đọc tệp</summary>
                  <ul className="ml-5 list-disc text-xs">{v.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul>
                </details>
              )}
            </li>
          ))}
        </ul>
      </Card>
      <Card>
        <CardHeader title="So sánh phiên bản" subtitle="Theo GlobalId: thêm mới, bị xóa, thay đổi (thuộc tính, khối lượng, tầng, tên)." />
        <CardBody className="space-y-3">
          {ready.length < 2 ? <p className="text-sm text-ink-muted">Cần ít nhất hai phiên bản đã xử lý xong.</p> : (
            <>
              <div className="grid gap-3 sm:grid-cols-3">
                <Field label="Từ phiên bản"><Select value={from} onChange={e => setFrom(Number(e.target.value))}>{ready.map(v => <option key={v.id} value={v.id}>v{v.versionNo}</option>)}</Select></Field>
                <Field label="Đến phiên bản"><Select value={to} onChange={e => setTo(Number(e.target.value))}>{ready.map(v => <option key={v.id} value={v.id}>v{v.versionNo}</option>)}</Select></Field>
                <Field label="Loại thay đổi"><Select value={change} onChange={e => setChange(e.target.value)}>
                  <option value="">Tất cả</option><option value="ADDED">Thêm mới</option><option value="REMOVED">Bị xóa</option><option value="CHANGED">Thay đổi</option>
                </Select></Field>
              </div>
              {cmp.error && <ErrorState error={cmp.error} />}
              {cmp.data && (
                <>
                  <ul className="flex flex-wrap gap-2 text-sm" aria-label="Tổng hợp thay đổi">
                    <li><Badge tone="success">+{cmp.data.added} thêm mới</Badge></li>
                    <li><Badge tone="danger">−{cmp.data.removed} bị xóa</Badge></li>
                    <li><Badge tone="warning">{cmp.data.changed} thay đổi</Badge></li>
                    <li><Badge>{cmp.data.unchanged} không đổi</Badge></li>
                    {cmp.data.mappingsOnRemoved > 0 && <li><Badge tone="danger">{cmp.data.mappingsOnRemoved} liên kết ERP trên cấu kiện bị xóa</Badge></li>}
                  </ul>
                  <div className="overflow-x-auto">
                    <table className="w-full text-sm">
                      <caption className="sr-only">Cấu kiện thay đổi giữa hai phiên bản</caption>
                      <thead><tr className="border-b border-line text-left text-ink-muted"><th className="py-2 pr-3">Thay đổi</th><th className="pr-3">Cấu kiện</th><th className="pr-3">Loại</th><th className="pr-3">Tầng</th><th className="text-right">Liên kết</th></tr></thead>
                      <tbody>
                        {cmp.data.items.map(i => (
                          <tr key={i.change + i.globalId} className="border-b border-line">
                            <td className="py-1.5 pr-3">{i.change === 'ADDED' ? 'Thêm mới' : i.change === 'REMOVED' ? 'Bị xóa' : 'Thay đổi'}</td>
                            <td className="pr-3">{i.name ?? i.globalId} {i.tag && <span className="text-ink-muted">· {i.tag}</span>}</td>
                            <td className="pr-3">{ifcTypeLabel(i.ifcType)}</td><td className="pr-3">{i.storeyName ?? '—'}</td>
                            <td className="text-right tabular-nums">{i.activeMappings}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                  {cmp.data.truncated && <p className="text-xs text-ink-muted">Chỉ hiện 1 000 dòng đầu.</p>}
                </>
              )}
            </>
          )}
        </CardBody>
      </Card>
    </div>
  );
}

// ---------------------------------------------------------------- links & lost links
function OrphanRow({ o, modelId, canMap, onDone }: { o: OrphanDto; modelId: number; canMap: boolean; onDone: () => void }) {
  // nothing is preselected: the person picks the replacement element on purpose
  const [guid, setGuid] = useState('');
  const [reason, setReason] = useState('');
  const [removeOpen, setRemoveOpen] = useState(false);
  const remap = async () => {
    try { await bimApi.remap(o.mapping.id, guid.trim(), null); toast.success('Đã gán lại liên kết.'); onDone(); } catch (e) { toast.error(errText(e)); }
  };
  const remove = async () => {
    try { await bimApi.remove(o.mapping.id, reason.trim()); toast.success('Đã gỡ liên kết (lịch sử được giữ lại).'); setRemoveOpen(false); onDone(); } catch (e) { toast.error(errText(e)); }
  };
  void modelId;
  return (
    <li className="space-y-2 px-4 py-3 text-sm">
      <p><span className="font-medium">{targetLabel[o.mapping.targetType]}:</span> {o.mapping.hidden ? '(không có quyền xem)' : `${o.mapping.targetCode} – ${o.mapping.targetName}`}</p>
      <p className="text-ink-muted">Cấu kiện cũ: {o.lastSeen ? `${o.lastSeen.name ?? ''} ${o.lastSeen.tag ? `· ${o.lastSeen.tag}` : ''} (${ifcTypeLabel(o.lastSeen.ifcType)}, ${o.lastSeen.storeyName ?? '—'})` : o.mapping.globalId} – thấy lần cuối ở phiên bản {o.mapping.lastSeenVersionNo}</p>
      {canMap && (
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Gán lại cho cấu kiện" className="min-w-[16rem] flex-1">
            <Select value={guid} onChange={e => setGuid(e.target.value)}>
              <option value="">— Chọn gợi ý —</option>
              {o.suggestions.map(s => <option key={s.globalId} value={s.globalId}>{s.name ?? s.globalId} {s.tag ? `· ${s.tag}` : ''} ({s.storeyName ?? '—'})</option>)}
            </Select>
          </Field>
          <Button size="sm" disabled={!guid} onClick={remap}>Gán lại</Button>
          <Button size="sm" variant="secondary" icon={<Link2Off className="h-4 w-4" />} onClick={() => setRemoveOpen(true)}>Gỡ liên kết</Button>
        </div>
      )}
      <p className="text-xs text-ink-muted">Gợi ý chỉ dựa trên cùng loại, tên, mã, tầng – hệ thống không tự gán lại.</p>
      <Modal open={removeOpen} onClose={() => setRemoveOpen(false)} title="Gỡ liên kết" description="Liên kết không bị xóa khỏi lịch sử; cần nêu lý do."
        footer={<><Button variant="secondary" onClick={() => setRemoveOpen(false)}>Hủy</Button><Button variant="danger" disabled={!reason.trim()} onClick={remove}>Gỡ liên kết</Button></>}>
        <Field label="Lý do" required><Textarea value={reason} onChange={e => setReason(e.target.value)} /></Field>
      </Modal>
    </li>
  );
}

export function LinksPanel({ detail }: { detail: BimModelDetail }) {
  const qc = useQueryClient();
  const canMap = useCan(P.bim.mappingManage);
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const modelId = detail.model.id;
  const list = useQuery({
    queryKey: ['bim-mapping-list', modelId, status, page],
    queryFn: () => bimApi.mappings(detail.model.projectId, { modelId, status: status || undefined, page, pageSize: 50 }),
  });
  const orphans = useQuery({ queryKey: ['bim-orphans', modelId], queryFn: () => bimApi.orphans(modelId), enabled: detail.model.currentVersionId != null });
  const refresh = () => { qc.invalidateQueries({ queryKey: ['bim-orphans', modelId] }); qc.invalidateQueries({ queryKey: ['bim-mapping-list', modelId] }); qc.invalidateQueries({ queryKey: ['bim-model', modelId] }); };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Liên kết bị mất sau khi cập nhật mô hình" subtitle="Cấu kiện không còn trong phiên bản hiện hành; liên kết được giữ ở trạng thái “Mất cấu kiện” chờ người phụ trách xử lý." />
        {orphans.isLoading ? <PageLoader /> : orphans.data?.length ? (
          <ul className="divide-y divide-line" aria-label="Liên kết bị mất">
            {orphans.data.map(o => <OrphanRow key={o.mapping.id} o={o} modelId={modelId} canMap={canMap} onDone={refresh} />)}
          </ul>
        ) : <CardBody><p className="text-sm text-ink-muted">Không có liên kết bị mất.</p></CardBody>}
      </Card>
      <Card>
        <CardHeader title="Tất cả liên kết ERP" actions={
          <Select aria-label="Lọc trạng thái" className="w-auto" value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
            <option value="">Chưa gỡ (đang liên kết và mất cấu kiện)</option><option value="ACTIVE">Đang liên kết</option><option value="ORPHANED">Mất cấu kiện</option><option value="REMOVED">Đã gỡ</option>
          </Select>} />
        {list.error ? <ErrorState error={list.error} /> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Liên kết giữa cấu kiện và dữ liệu ERP</caption>
              <thead><tr className="border-b border-line text-left text-ink-muted"><th className="px-4 py-2">Cấu kiện</th><th className="pr-3">Đối tượng ERP</th><th className="pr-3">Trạng thái</th><th className="pr-3">Phiên bản</th><th className="pr-4">Người tạo</th></tr></thead>
              <tbody>
                {list.data?.items.map((m: MappingDto) => (
                  <tr key={m.id} className="border-b border-line">
                    <td className="px-4 py-1.5">{m.elementName ?? m.globalId} <span className="text-xs text-ink-muted">{m.ifcType ? ifcTypeLabel(m.ifcType) : ''}</span></td>
                    <td className="pr-3">{targetLabel[m.targetType]}: {m.hidden ? <span className="text-ink-muted">(không có quyền xem)</span> : `${m.targetCode} – ${m.targetName}`}</td>
                    <td className="pr-3"><LabelBadge map={mappingStatus} status={m.status} /></td>
                    <td className="pr-3 tabular-nums">v{m.validFromVersionNo}–v{m.lastSeenVersionNo}</td>
                    <td className="pr-4">{m.createdByName ?? '—'} · {fmtDate(m.createdAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {list.data && list.data.total === 0 && <p className="p-4 text-sm text-ink-muted">Chưa có liên kết.</p>}
            {list.data && list.data.total > list.data.pageSize && (
              <div className="flex justify-end gap-2 p-3">
                <Button size="sm" variant="secondary" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Trước</Button>
                <Button size="sm" variant="secondary" disabled={page * list.data.pageSize >= list.data.total} onClick={() => setPage(p => p + 1)}>Sau</Button>
              </div>
            )}
          </div>
        )}
      </Card>
    </div>
  );
}

// ---------------------------------------------------------------- 4D
export function FourDPanel({ detail }: { detail: BimModelDetail }) {
  const qc = useQueryClient();
  const canWbs = useCan(P.ops.wbsManage);
  const projectId = detail.model.projectId, modelId = detail.model.id;
  const [date, setDate] = useState('');
  const q = useQuery({ queryKey: ['bim-4d', projectId, modelId, date], queryFn: () => bimApi.progress(projectId, modelId, date || undefined), retry: false });
  const deps = useQuery({ queryKey: ['wbs-deps', projectId], queryFn: () => bimApi.dependencies(projectId) });
  const [dep, setDep] = useState({ predecessorId: '', successorId: '', dependencyType: 'FS', lagDays: '0' });
  const add = async () => {
    try {
      await bimApi.addDependency(projectId, { predecessorId: Number(dep.predecessorId), successorId: Number(dep.successorId), dependencyType: dep.dependencyType, lagDays: Number(dep.lagDays) || 0 });
      toast.success('Đã thêm quan hệ phụ thuộc.');
      qc.invalidateQueries({ queryKey: ['wbs-deps', projectId] }); qc.invalidateQueries({ queryKey: ['bim-4d', projectId] });
    } catch (e) { toast.error(errText(e)); }
  };
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Tiến độ 4D" subtitle="Kế hoạch theo WBS so với tiến độ đã được xác nhận tại hiện trường. Không suy tiến độ từ hình dạng mô hình."
          actions={<div className="flex items-center gap-2"><label htmlFor="fourd-date" className="text-sm">Ngày</label>
            <Input id="fourd-date" type="date" className="w-auto" value={date || d.date} min={d.scheduleStart ?? undefined} max={d.scheduleEnd ?? undefined} onChange={e => setDate(e.target.value)} /></div>} />
        <CardBody className="space-y-3">
          {d.scheduleMessage && <Alert tone="warning">{d.scheduleMessage}</Alert>}
          {d.notes.map((n, i) => <Alert key={i} tone="info">{n}</Alert>)}
          {d.scheduleStart && d.scheduleEnd && (
            <div>
              <label htmlFor="fourd-slider" className="text-sm">Thanh thời gian: {fmtDate(d.scheduleStart)} – {fmtDate(d.scheduleEnd)}</label>
              <input id="fourd-slider" type="range" className="w-full" min={Date.parse(d.scheduleStart) / 86_400_000} max={Date.parse(d.scheduleEnd) / 86_400_000}
                value={Math.round(Date.parse(date || d.date) / 86_400_000)} aria-valuetext={fmtDate(date || d.date)}
                onChange={e => setDate(new Date(Number(e.target.value) * 86_400_000).toISOString().slice(0, 10))} />
            </div>
          )}
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Trạng thái tiến độ theo hạng mục WBS</caption>
              <thead><tr className="border-b border-line text-left text-ink-muted"><th className="py-2 pr-3">WBS</th><th className="pr-3">Kế hoạch</th><th className="pr-3 text-right">KH %</th><th className="pr-3 text-right">Thực tế %</th><th className="pr-3">Trạng thái</th><th className="pr-3 text-right">Cấu kiện</th><th>Găng</th></tr></thead>
              <tbody>
                {d.wbs.map(w => (
                  <tr key={w.id} className="border-b border-line">
                    <td className="py-1.5 pr-3">{w.wbsCode} – {w.wbsName}</td>
                    <td className="pr-3">{fmtDate(w.plannedStart)} – {fmtDate(w.plannedEnd)}</td>
                    <td className="pr-3 text-right tabular-nums">{fmtPercent(w.plannedPct)}</td>
                    <td className="pr-3 text-right tabular-nums">{fmtPercent(w.actualPct)} <span className="text-xs text-ink-muted">({w.verifiedEntries} xác nhận)</span></td>
                    <td className="pr-3"><Badge tone={fourDStatus[w.status].tone} dot>{fourDStatus[w.status].label}</Badge></td>
                    <td className="pr-3 text-right tabular-nums">{w.elementCount}</td>
                    <td>{w.critical ? <Badge tone="danger">Găng</Badge> : w.totalFloatDays != null ? `dự trữ ${w.totalFloatDays} ngày` : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {d.wbs.length === 0 && <EmptyState title="Dự án chưa có WBS" description="Lập WBS ở tab Tiến độ của dự án rồi gán cấu kiện vào hạng mục." />}
          </div>
        </CardBody>
      </Card>
      <Card>
        <CardHeader title="Quan hệ phụ thuộc giữa hạng mục" subtitle="Dùng để tính đường găng (FS, SS, FF, SF, có độ trễ theo ngày)." />
        <CardBody className="space-y-3">
          <ul className="space-y-1 text-sm">
            {deps.data?.map(x => (
              <li key={x.id} className="flex items-center justify-between gap-2">
                <span>{x.predecessorCode} → {x.successorCode} ({x.dependencyType}{x.lagDays ? `, trễ ${x.lagDays} ngày` : ''})</span>
                {canWbs && <IconButton label={`Xóa quan hệ ${x.predecessorCode} → ${x.successorCode}`} onClick={() => bimApi.deleteDependency(x.id)
                  .then(() => { qc.invalidateQueries({ queryKey: ['wbs-deps', projectId] }); qc.invalidateQueries({ queryKey: ['bim-4d', projectId] }); })
                  .catch(e => toast.error(errText(e)))}><Trash2 className="h-4 w-4" /></IconButton>}
              </li>
            ))}
            {deps.data?.length === 0 && <li className="text-ink-muted">Chưa có quan hệ phụ thuộc.</li>}
          </ul>
          {canWbs && d.wbs.length > 1 && (
            <div className="grid items-end gap-2 sm:grid-cols-5">
              <Field label="Hạng mục trước"><Select value={dep.predecessorId} onChange={e => setDep({ ...dep, predecessorId: e.target.value })}><option value="">—</option>{d.wbs.map(w => <option key={w.id} value={w.id}>{w.wbsCode}</option>)}</Select></Field>
              <Field label="Hạng mục sau"><Select value={dep.successorId} onChange={e => setDep({ ...dep, successorId: e.target.value })}><option value="">—</option>{d.wbs.map(w => <option key={w.id} value={w.id}>{w.wbsCode}</option>)}</Select></Field>
              <Field label="Kiểu"><Select value={dep.dependencyType} onChange={e => setDep({ ...dep, dependencyType: e.target.value })}>{['FS', 'SS', 'FF', 'SF'].map(t => <option key={t}>{t}</option>)}</Select></Field>
              <Field label="Độ trễ (ngày)"><Input type="number" min={-365} max={365} value={dep.lagDays} onChange={e => setDep({ ...dep, lagDays: e.target.value })} /></Field>
              <Button icon={<Plus className="h-4 w-4" />} disabled={!dep.predecessorId || !dep.successorId} onClick={add}>Thêm</Button>
            </div>
          )}
        </CardBody>
      </Card>
    </div>
  );
}

// ---------------------------------------------------------------- 5D
const money = (v: number | null) => (v == null ? '—' : fmtMoney(v));
function CostCells({ r }: { r: CostRowDto }) {
  return (<>
    <td className="pr-3 text-right tabular-nums">{money(r.boqValue)}</td><td className="pr-3 text-right tabular-nums">{money(r.budget)}</td>
    <td className="pr-3 text-right tabular-nums">{money(r.committed)}</td><td className="pr-3 text-right tabular-nums">{money(r.actual)}</td>
    <td className="pr-3 text-right tabular-nums">{money(r.forecast)}</td>
    <td className={`pr-3 text-right tabular-nums ${r.variance != null && r.variance < 0 ? 'text-red-700' : ''}`}>{money(r.variance)}</td>
  </>);
}
export function FiveDPanel({ detail }: { detail: BimModelDetail }) {
  const [groupBy, setGroupBy] = useState<GroupBy>('STOREY');
  const q = useQuery({ queryKey: ['bim-5d', detail.model.id, groupBy], queryFn: () => bimApi.cost(detail.model.projectId, detail.model.id, groupBy), retry: false });
  return (
    <Card>
      <CardHeader title="Chi phí 5D trên mô hình" subtitle="Mỗi khoản ERP chỉ được tính một lần: phân bổ lên cấu kiện theo liên kết, phần còn lại ở dòng “Chưa phân bổ”."
        actions={<Select aria-label="Nhóm theo" className="w-auto" value={groupBy} onChange={e => setGroupBy(e.target.value as GroupBy)}>
          <option value="STOREY">Theo tầng</option><option value="IFC_TYPE">Theo loại cấu kiện</option><option value="WBS">Theo WBS</option><option value="ELEMENT">Theo cấu kiện</option>
        </Select>} />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <CardBody><ErrorState error={q.error} /></CardBody> : (
        <CardBody className="space-y-3">
          {q.data.notes.map((n, i) => <Alert key={i} tone="info">{n}</Alert>)}
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Chi phí theo nhóm</caption>
              <thead><tr className="border-b border-line text-left text-ink-muted">
                <th className="py-2 pr-3">Nhóm</th><th className="pr-3 text-right">Cấu kiện</th><th className="pr-3 text-right">BOQ</th><th className="pr-3 text-right">Ngân sách</th>
                <th className="pr-3 text-right">Cam kết</th><th className="pr-3 text-right">Thực chi</th><th className="pr-3 text-right">Dự báo</th><th className="pr-3 text-right">Chênh lệch</th>
              </tr></thead>
              <tbody>
                {q.data.rows.map(r => <tr key={r.key} className="border-b border-line"><td className="py-1.5 pr-3">{groupBy === 'IFC_TYPE' ? ifcTypeLabel(r.label) : r.label}</td><td className="pr-3 text-right tabular-nums">{r.elementCount}</td><CostCells r={r} /></tr>)}
              </tbody>
              <tfoot className="font-medium">
                <tr className="border-t-2 border-line"><td className="py-1.5 pr-3">Đã phân bổ lên mô hình</td><td className="pr-3 text-right tabular-nums">{q.data.mappedElements}</td><CostCells r={q.data.allocated} /></tr>
                <tr><td className="py-1.5 pr-3">Chưa phân bổ</td><td /><CostCells r={q.data.unallocated} /></tr>
                <tr className="border-t border-line"><td className="py-1.5 pr-3">Tổng dự án (ERP)</td><td /><CostCells r={q.data.projectTotal} /></tr>
              </tfoot>
            </table>
          </div>
          {q.data.rowsTruncated && <p className="text-xs text-ink-muted">Chỉ hiện 500 nhóm lớn nhất; tổng vẫn đầy đủ.</p>}
        </CardBody>
      )}
    </Card>
  );
}

// ---------------------------------------------------------------- quantities
export function QuantityPanel({ detail }: { detail: BimModelDetail }) {
  const q = useQuery({ queryKey: ['bim-qty', detail.model.id], queryFn: () => bimApi.quantityCheck(detail.model.id), retry: false });
  return (
    <Card>
      <CardHeader title="Đối chiếu khối lượng mô hình – BOQ" subtitle="Chỉ là đối chiếu tham khảo cho QS; không phải khối lượng nghiệm thu." />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <CardBody><ErrorState error={q.error} /></CardBody> : (
        <CardBody className="space-y-3">
          {q.data.notes.map((n, i) => <Alert key={i} tone="info">{n}</Alert>)}
          {q.data.lines.length === 0 ? <EmptyState title="Chưa có dòng BOQ nào được gán cấu kiện" /> : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <caption className="sr-only">Khối lượng mô hình so với BOQ</caption>
                <thead><tr className="border-b border-line text-left text-ink-muted"><th className="py-2 pr-3">Dòng BOQ</th><th className="pr-3">ĐVT</th><th className="pr-3 text-right">BOQ</th><th className="pr-3 text-right">Mô hình</th><th className="pr-3 text-right">Lệch</th><th className="pr-3">Đánh giá</th></tr></thead>
                <tbody>
                  {q.data.lines.map(l => (
                    <tr key={l.boqItemId} className="border-b border-line">
                      <td className="py-1.5 pr-3">{l.boqNo} / {l.itemNo} – {l.description} <span className="text-xs text-ink-muted">({l.elementCount} cấu kiện)</span></td>
                      <td className="pr-3">{l.uom ?? '—'}</td>
                      <td className="pr-3 text-right tabular-nums">{fmtQty(l.boqQuantity)}</td>
                      <td className="pr-3 text-right tabular-nums">{fmtQty(l.modelQuantity)}</td>
                      <td className="pr-3 text-right tabular-nums">{l.differencePct == null ? '—' : fmtPercent(l.differencePct)}</td>
                      <td className="pr-3"><LabelBadge map={quantityFlag} status={l.flag} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </CardBody>
      )}
    </Card>
  );
}

