import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Lock, Plus } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, Select, Skeleton, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { boqApi } from '../../services/commercialApi';
import { HttpError } from '../../services/http';
import { P } from '../../types/permissions';
import { fmtMoney } from '../../utils/format';
import { boqStatus, boqType } from '../../utils/labels';

/** BOQs of one project or one tender package (exactly one owner – enforced by the API). */
export function BoqListCard({ projectId, tenderPackageId, editable = true }: { projectId?: number; tenderPackageId?: number; editable?: boolean }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.est.boqManage);
  const params = { projectId, tenderPackageId, pageSize: 100 };
  const q = useQuery({ queryKey: ['boqs', params], queryFn: () => boqApi.list(params) });
  const [open, setOpen] = useState(false);
  const [f, setF] = useState({ boqName: '', boqType: tenderPackageId ? 'TENDER' : 'CONTRACT' });
  const [errs, setErrs] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const create = async () => {
    setBusy(true); setErrs({});
    try {
      const b = await boqApi.create({ boqName: f.boqName.trim(), boqType: f.boqType, projectId: projectId ?? null, tenderPackageId: tenderPackageId ?? null, currencyCode: 'VND' });
      qc.invalidateQueries({ queryKey: ['boqs'] }); toast.success(`Đã tạo ${b.boqNo}.`); nav(`/boqs/${b.id}`);
    } catch (e) { if (e instanceof HttpError) setErrs({ ...e.fieldErrors, _: e.message }); else toast.error(e); } finally { setBusy(false); }
  };
  const types = tenderPackageId ? ['TENDER'] : ['CONTRACT', 'BASELINE', 'VARIATION'];
  return (
    <Card>
      <CardHeader title="Khối lượng & dự toán (BOQ)" subtitle="Mỗi BOQ có phiên bản; bản đã duyệt bị khóa sửa, thay đổi tạo phiên bản mới."
        actions={canManage && editable && <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Tạo BOQ</Button>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.isLoading ? <div className="space-y-2 p-4"><Skeleton className="h-4 w-2/3" /><Skeleton className="h-4 w-1/2" /></div>
        : !q.data?.items.length ? <EmptyState title="Chưa có BOQ" /> : (
          <ul className="divide-y divide-line">{q.data.items.map(b => (
            <li key={b.id}><button type="button" onClick={() => nav(`/boqs/${b.id}`)} className="flex w-full flex-wrap items-center gap-3 px-4 py-3 text-left hover:bg-slate-50">
              <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium">{b.boqName}</p>
                <p className="text-xs text-ink-muted">{b.boqNo} · v{b.versionNo} · {boqType[b.boqType] ?? b.boqType} · {b.items} dòng</p></div>
              <span className="text-sm font-medium tabular-nums">{fmtMoney(b.totalAmount, b.currencyCode)}</span>
              <Badge tone={boqStatus[b.status]?.tone}>{b.isLocked && <Lock className="h-3 w-3" aria-hidden />}{boqStatus[b.status]?.label ?? b.status}</Badge>
            </button></li>))}</ul>
        )}
      <Modal open={open} onClose={() => setOpen(false)} size="sm" title="Tạo BOQ" footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button loading={busy} onClick={create}>Tạo</Button></>}>
        {errs._ && <Alert tone="danger" className="mb-3">{errs._}</Alert>}
        <div className="grid gap-4">
          <Field label="Tên BOQ" required error={errs.boqName}><Input value={f.boqName} onChange={e => setF({ ...f, boqName: e.target.value })} /></Field>
          <Field label="Loại" error={errs.boqType}><Select value={f.boqType} onChange={e => setF({ ...f, boqType: e.target.value })}>{types.map(t => <option key={t} value={t}>{boqType[t]}</option>)}</Select></Field>
        </div>
      </Modal>
    </Card>
  );
}
