import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Box, Plus } from 'lucide-react';
import { Badge, Button, Card, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { bimApi } from '../../services/bimApi';
import { HttpError } from '../../services/http';
import type { Discipline } from '../../types/bim';
import { P } from '../../types/permissions';
import { fmtNumber } from '../../utils/format';
import { disciplineLabel, versionStatus } from './labels';

/** BIM models of a project: list and create. A model is then opened in the viewer page. */
export function ProjectBimTab({ projectId, editable }: { projectId: number; editable: boolean }) {
  const nav = useNavigate();
  const qc = useQueryClient();
  const canManage = useCan(P.bim.manage);
  const q = useQuery({ queryKey: ['bim-models', projectId], queryFn: () => bimApi.models(projectId) });
  const [open, setOpen] = useState(false);
  const [form, setForm] = useState({ modelCode: '', modelName: '', discipline: 'ARCHITECTURE' as Discipline, description: '' });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const create = async () => {
    const e: Record<string, string> = {};
    if (!form.modelCode.trim()) e.modelCode = 'Nhập mã mô hình.';
    if (!form.modelName.trim()) e.modelName = 'Nhập tên mô hình.';
    setErrors(e);
    if (Object.keys(e).length) return;
    setBusy(true);
    try {
      const m = await bimApi.createModel(projectId, { modelCode: form.modelCode.trim(), modelName: form.modelName.trim(), discipline: form.discipline, description: form.description.trim() || null });
      qc.invalidateQueries({ queryKey: ['bim-models', projectId] });
      toast.success('Đã tạo mô hình. Hãy tải tệp IFC lên.');
      nav(`/bim/models/${m.id}`);
    } catch (err) {
      if (err instanceof HttpError) setErrors(err.fieldErrors);
      toast.error(err);
    } finally { setBusy(false); }
  };
  if (q.isLoading) return <PageLoader />;
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const items = q.data?.items ?? [];
  return (
    <Card>
      <CardHeader title="Mô hình BIM (Digital Twin)" subtitle="Tệp IFC2x3/IFC4, liên kết cấu kiện với WBS, BOQ, chi phí, vật tư, hợp đồng, chất lượng, nghiệm thu…"
        actions={canManage && editable && <Button icon={<Plus className="h-4 w-4" />} onClick={() => setOpen(true)}>Thêm mô hình</Button>} />
      {items.length === 0 ? <EmptyState icon={<Box className="h-6 w-6" />} title="Chưa có mô hình BIM" description="Thêm mô hình rồi tải tệp IFC lên để xem và liên kết với dữ liệu ERP." /> : (
        <ul className="divide-y divide-line">
          {items.map(m => (
            <li key={m.id}>
              <button type="button" onClick={() => nav(`/bim/models/${m.id}`)} className="flex w-full flex-wrap items-center justify-between gap-2 px-4 py-3 text-left hover:bg-slate-50">
                <span><span className="font-medium">{m.modelCode}</span> – {m.modelName} <span className="text-sm text-ink-muted">· {disciplineLabel[m.discipline]}</span></span>
                <span className="flex items-center gap-2 text-sm">
                  {m.currentVersionNo ? <Badge tone="primary">v{m.currentVersionNo} · {fmtNumber(m.elementCount)} cấu kiện</Badge> : <Badge>Chưa có phiên bản</Badge>}
                  {m.latestVersionStatus && m.latestVersionStatus !== 'READY' && <LabelBadge map={versionStatus} status={m.latestVersionStatus} />}
                  {m.status === 'ARCHIVED' && <Badge>Lưu trữ</Badge>}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
      <Modal open={open} onClose={() => setOpen(false)} title="Thêm mô hình BIM"
        footer={<><Button variant="secondary" onClick={() => setOpen(false)}>Hủy</Button><Button loading={busy} onClick={create}>Tạo mô hình</Button></>}>
        <div className="space-y-3">
          <Field label="Mã mô hình" required error={errors.modelCode}><Input value={form.modelCode} maxLength={50} onChange={e => setForm({ ...form, modelCode: e.target.value })} /></Field>
          <Field label="Tên mô hình" required error={errors.modelName}><Input value={form.modelName} maxLength={255} onChange={e => setForm({ ...form, modelName: e.target.value })} /></Field>
          <Field label="Bộ môn" error={errors.discipline}>
            <Select value={form.discipline} onChange={e => setForm({ ...form, discipline: e.target.value as Discipline })}>
              {(Object.keys(disciplineLabel) as Discipline[]).map(d => <option key={d} value={d}>{disciplineLabel[d]}</option>)}
            </Select>
          </Field>
          <Field label="Mô tả" error={errors.description}><Textarea value={form.description} onChange={e => setForm({ ...form, description: e.target.value })} /></Field>
        </div>
      </Modal>
    </Card>
  );
}
