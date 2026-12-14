import { useState } from 'react';
import { Link, useParams, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Upload } from 'lucide-react';
import { Alert, Badge, Button, ErrorState, Field, Input, Modal, PageLoader, Tabs, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useCan } from '../../hooks/usePermission';
import { useCrumb } from '../../stores/breadcrumbStore';
import { bimApi } from '../../services/bimApi';
import { P } from '../../types/permissions';
import { BimViewer } from '../../modules/bim/BimViewer';
import { FiveDPanel, FourDPanel, LinksPanel, QuantityPanel, VersionsPanel } from '../../modules/bim/BimPanels';
import { disciplineLabel } from '../../modules/bim/labels';

const MAX_MB = 2048;

function UploadDialog({ modelId, open, onClose }: { modelId: number; open: boolean; onClose: () => void }) {
  const qc = useQueryClient();
  const [file, setFile] = useState<File | null>(null);
  const [note, setNote] = useState('');
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (!file) { setErr('Chọn tệp IFC.'); return; }
    if (!file.name.toLowerCase().endsWith('.ifc')) { setErr('Chỉ nhận tệp .ifc (IFC2x3, IFC4). Tệp Revit (.rvt) cần xuất sang IFC trước.'); return; }
    if (file.size > MAX_MB * 1024 * 1024) { setErr(`Tệp vượt quá ${MAX_MB} MB.`); return; }
    setBusy(true); setErr(undefined);
    try {
      await bimApi.upload(modelId, file, note.trim() || null);
      toast.success('Đã tải lên. Tệp đang được xử lý ở nền – bạn sẽ nhận thông báo khi xong.');
      qc.invalidateQueries({ queryKey: ['bim-model', modelId] });
      setFile(null); setNote(''); onClose();
    } catch (e) { setErr(e instanceof Error ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Tải phiên bản IFC mới" description="Liên kết ERP hiện có được giữ theo GlobalId; cấu kiện không còn sẽ được đánh dấu để xử lý."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={submit} icon={<Upload className="h-4 w-4" />}>Tải lên</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tệp IFC" required hint={`Tối đa ${MAX_MB} MB`}>
          <Input type="file" accept=".ifc" onChange={e => setFile(e.target.files?.[0] ?? null)} />
        </Field>
        <Field label="Ghi chú thay đổi"><Textarea value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

export function BimModelPage() {
  const id = Number(useParams().id);
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'viewer';
  const [uploadOpen, setUploadOpen] = useState(false);
  const canManage = useCan(P.bim.manage);
  const canCost = useCan(P.est.boqView, P.fin.budgetView, P.fin.ledgerView);
  const canBoq = useCan(P.est.boqView);
  const q = useQuery({
    queryKey: ['bim-model', id], queryFn: () => bimApi.model(id), enabled: Number.isFinite(id),
    // poll only while a version is waiting for the background job
    refetchInterval: d => (d.state.data?.versions.some(v => v.status === 'PENDING' || v.status === 'PROCESSING') ? 3000 : false),
  });
  useCrumb(`/bim/models/${id}`, q.data?.model.modelCode);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data, m = d.model;
  const lost = d.mappings.filter(s => s.status === 'ORPHANED').reduce((a, s) => a + s.count, 0);
  const tabs = [
    { key: 'viewer', label: 'Mô hình 3D' }, { key: 'versions', label: 'Phiên bản', count: d.versions.length },
    { key: 'links', label: 'Liên kết ERP', count: lost || undefined }, { key: 'fourd', label: 'Tiến độ 4D' },
    ...(canCost ? [{ key: 'fived', label: 'Chi phí 5D' }] : []), ...(canBoq ? [{ key: 'qty', label: 'Khối lượng' }] : []),
  ];
  return (
    <>
      <PageHeader title={`${m.modelCode} – ${m.modelName}`}
        meta={<>
          <Link to={`/projects/${m.projectId}?tab=bim`} className="text-sm text-primary-700 underline">{m.projectCode} – {m.projectName}</Link>
          <Badge>{disciplineLabel[m.discipline]}</Badge>
          {m.currentVersionNo ? <Badge tone="primary">Phiên bản hiện hành v{m.currentVersionNo}</Badge> : <Badge>Chưa có phiên bản</Badge>}
          <span className="text-sm text-ink-muted">{d.mappedElements} cấu kiện đã liên kết ERP</span>
        </>}
        actions={canManage && m.status === 'ACTIVE' && <Button icon={<Upload className="h-4 w-4" />} onClick={() => setUploadOpen(true)}>Tải IFC</Button>} />
      {lost > 0 && <Alert tone="warning" className="mb-3">{lost} liên kết ERP bị mất vì cấu kiện không còn trong phiên bản mới – xem tab Liên kết ERP để gán lại hoặc gỡ.</Alert>}
      {d.versions.some(v => v.status === 'PENDING' || v.status === 'PROCESSING') && <Alert tone="info" className="mb-3">Có phiên bản đang được xử lý ở nền. Trang tự cập nhật.</Alert>}
      <div className="mb-4">
        <Tabs idPrefix="bim" value={tab} onChange={k => setSp(s => { s.set('tab', k); return s; }, { replace: true })} items={tabs} />
      </div>
      <div role="tabpanel" id={`bim-panel-${tab}`} aria-labelledby={`bim-${tab}`}>
        {/* the viewer stays mounted so switching tabs does not reload the model */}
        <div hidden={tab !== 'viewer'}><BimViewer detail={d} projectId={m.projectId} /></div>
        {tab === 'versions' && <VersionsPanel detail={d} />}
        {tab === 'links' && <LinksPanel detail={d} />}
        {tab === 'fourd' && <FourDPanel detail={d} />}
        {tab === 'fived' && canCost && <FiveDPanel detail={d} />}
        {tab === 'qty' && canBoq && <QuantityPanel detail={d} />}
      </div>
      <UploadDialog modelId={m.id} open={uploadOpen} onClose={() => setUploadOpen(false)} />
    </>
  );
}
export default BimModelPage;
