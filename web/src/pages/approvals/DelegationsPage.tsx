import { useLayoutEffect, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus, UserCheck, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, Checkbox, Field, Input, Modal, Select, Tabs, toast } from '../../design-system';
import { DataTable, type Column } from '../../components/DataTable';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { EntityPicker } from '../../components/EntityPicker';
import { useListState } from '../../hooks/useListState';
import { useCan } from '../../hooks/usePermission';
import { HttpError } from '../../services/http';
import { workflowConfigApi } from '../../services/platformApi';
import { useAuth } from '../../stores/authStore';
import { P } from '../../types/permissions';
import type { DelegationDto } from '../../types/platform';
import { fmtDate } from '../../utils/format';
import { documentType } from '../../utils/labels';

const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const pickUsers = async (q: string) => (await workflowConfigApi.candidates(q)).map(u => ({ id: u.id, label: u.fullName, sub: u.userName }));

function delegationState(d: DelegationDto): { label: string; tone: 'success' | 'neutral' | 'info' } {
  if (!d.isActive) return { label: 'Đã hủy', tone: 'neutral' };
  const t = today();
  if (d.endDate < t) return { label: 'Hết hạn', tone: 'neutral' };
  if (d.startDate > t) return { label: 'Sắp hiệu lực', tone: 'info' };
  return { label: 'Đang hiệu lực', tone: 'success' };
}

function DelegateDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const canManage = useCan(P.wf.delegationManage);
  const types = useQuery({ queryKey: ['wf-doc-types'], queryFn: workflowConfigApi.documentTypes, enabled: open, staleTime: 3_600_000 });
  const empty = { fromId: null as number | null, fromName: null as string | null, toId: null as number | null, toName: null as string | null, type: '', start: today(), end: '' };
  const [f, setF] = useState(empty);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setF(empty); setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const save = async () => {
    if (!f.toId) return setErr('Chọn người nhận ủy quyền.');
    if (!f.start || !f.end) return setErr('Nhập thời gian ủy quyền.');
    setBusy(true); setErr(undefined);
    try {
      await workflowConfigApi.delegate({ fromUserId: f.fromId, toUserId: f.toId, documentType: f.type || null, startDate: f.start, endDate: f.end });
      toast.success('Đã ủy quyền phê duyệt.'); void qc.invalidateQueries({ queryKey: ['delegations'] }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Ủy quyền phê duyệt"
      description="Trong thời gian ủy quyền, các bước duyệt MỚI giao cho người ủy quyền sẽ chuyển cho người nhận. Việc đang chờ không tự chuyển – dùng nút “Ủy quyền” trên từng việc."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Ủy quyền</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      <div className="grid gap-4 sm:grid-cols-2">
        {canManage && (
          <Field label="Người ủy quyền" hint="Để trống = chính bạn" className="sm:col-span-2">
            <EntityPicker queryKey="wf-delegate-from" search={pickUsers} value={f.fromId} valueLabel={f.fromName} placeholder="Tìm theo tên…"
              onChange={(id, label) => setF({ ...f, fromId: id, fromName: label })} />
          </Field>
        )}
        <Field label="Người nhận ủy quyền" required className="sm:col-span-2">
          <EntityPicker queryKey="wf-delegate-to" search={pickUsers} value={f.toId} valueLabel={f.toName} placeholder="Tìm đồng nghiệp…"
            onChange={(id, label) => setF({ ...f, toId: id, toName: label })} />
        </Field>
        <Field label="Loại chứng từ" className="sm:col-span-2"><Select value={f.type} onChange={e => setF({ ...f, type: e.target.value })}>
          <option value="">Tất cả loại chứng từ</option>
          {(types.data ?? []).map(t => <option key={t} value={t}>{documentType[t] ?? t}</option>)}
        </Select></Field>
        <Field label="Từ ngày" required><Input type="date" value={f.start} onChange={e => setF({ ...f, start: e.target.value })} /></Field>
        <Field label="Đến ngày" required hint="Tối đa 1 năm"><Input type="date" value={f.end} min={f.start} onChange={e => setF({ ...f, end: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

export default function DelegationsPage() {
  const qc = useQueryClient();
  const me = useAuth(s => s.me);
  const canManage = useCan(P.wf.delegationManage);
  const { params, update } = useListState();
  const [box, setBox] = useState('mine');
  const [activeOnly, setActiveOnly] = useState(true);
  const [creating, setCreating] = useState(false);
  const [cancelling, setCancelling] = useState<DelegationDto>();
  const q = useQuery({ queryKey: ['delegations', box, activeOnly, params], queryFn: () => workflowConfigApi.delegations({ ...params, box, activeOnly }), placeholderData: keepPreviousData });
  const canCancel = (d: DelegationDto) => d.isActive && d.endDate >= today() && (canManage || d.fromUserId === me?.userId);
  const columns: Column<DelegationDto>[] = [
    { key: 'from', header: 'Người ủy quyền', cell: d => d.fromUserName },
    { key: 'to', header: 'Người nhận', cell: d => d.toUserName },
    { key: 'type', header: 'Phạm vi', cell: d => (d.documentType ? documentType[d.documentType] ?? d.documentType : 'Tất cả chứng từ'), hideBelow: 'md' },
    { key: 'time', header: 'Thời gian', cell: d => `${fmtDate(d.startDate)} – ${fmtDate(d.endDate)}` },
    { key: 'state', header: 'Trạng thái', cell: d => { const s = delegationState(d); return <Badge tone={s.tone}>{s.label}</Badge>; } },
    { key: 'act', header: '', align: 'right', cell: d => canCancel(d) && <Button size="sm" variant="ghost" icon={<XCircle className="h-4 w-4" />} onClick={() => setCancelling(d)}>Hủy</Button> },
  ];
  return (
    <>
      <PageHeader title="Ủy quyền phê duyệt" subtitle="Giao quyền duyệt cho đồng nghiệp khi vắng mặt. Mọi ủy quyền được ghi nhật ký; người nhận không duyệt được chứng từ do chính họ trình."
        actions={<Button icon={<Plus className="h-4 w-4" />} onClick={() => setCreating(true)}>Ủy quyền mới</Button>} />
      {canManage && <div className="mb-4"><Tabs idPrefix="dlg" value={box} onChange={k => { setBox(k); update({ page: 1 }, false); }}
        items={[{ key: 'mine', label: 'Của tôi' }, { key: 'all', label: 'Toàn công ty' }]} /></div>}
      <Card>
        <div className="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
          <Checkbox label="Chỉ hiện ủy quyền còn hiệu lực" checked={activeOnly} onChange={v => { setActiveOnly(v); update({ page: 1 }, false); }} />
        </div>
        <DataTable caption="Danh sách ủy quyền phê duyệt" columns={columns} data={q.data} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()}
          rowKey={d => d.id} onPage={p => update({ page: p }, false)} onPageSize={s => update({ pageSize: s })}
          empty={<div className="py-10 text-center text-sm text-ink-muted"><UserCheck className="mx-auto mb-2 h-6 w-6" aria-hidden />Chưa có ủy quyền nào.</div>}
          mobileCard={d => {
            const s = delegationState(d);
            return (
              <div className="space-y-1">
                <div className="flex items-center justify-between gap-2"><p className="font-medium text-ink">{d.fromUserName} → {d.toUserName}</p><Badge tone={s.tone}>{s.label}</Badge></div>
                <p className="text-sm text-ink-muted">{d.documentType ? documentType[d.documentType] ?? d.documentType : 'Tất cả chứng từ'} · {fmtDate(d.startDate)} – {fmtDate(d.endDate)}</p>
                {canCancel(d) && <Button size="sm" variant="ghost" icon={<XCircle className="h-4 w-4" />} onClick={() => setCancelling(d)}>Hủy ủy quyền</Button>}
              </div>
            );
          }} />
      </Card>
      <DelegateDialog open={creating} onClose={() => setCreating(false)} />
      <ConfirmDialog open={!!cancelling} onClose={() => setCancelling(undefined)} title="Hủy ủy quyền" confirmLabel="Hủy ủy quyền" tone="danger"
        message={`Hủy ủy quyền cho ${cancelling?.toUserName ?? ''}? Các việc đã chuyển cho người nhận vẫn giữ nguyên; việc mới sẽ quay về ${cancelling?.fromUserName ?? ''}.`}
        onConfirm={async () => { await workflowConfigApi.cancelDelegation(cancelling!.id); toast.success('Đã hủy ủy quyền.'); void qc.invalidateQueries({ queryKey: ['delegations'] }); }} />
    </>
  );
}
