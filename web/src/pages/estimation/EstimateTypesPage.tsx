import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, ErrorState, Field, Input, Modal, PageLoader, Textarea, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { useEstimateTypes } from '../../modules/estimation/EstimateFileDialogs';
import { estimateFileApi } from '../../services/estimationApi';
import { HttpError } from '../../services/http';
import type { EstimateTypeDto } from '../../types/estimation';
import { boqType } from '../../utils/labels';

/**
 * Loại hồ sơ dự toán of the company (est.config.manage): switch a type on/off, rename it, allow variants, show the takeoff.
 * Tổng mức đầu tư is off by default. Switching a type off hides it for new dossiers only – existing dossiers stay as they are.
 */
export default function EstimateTypesPage() {
  const qc = useQueryClient();
  const q = useEstimateTypes();
  const [edit, setEdit] = useState<EstimateTypeDto | null>(null);
  const [f, setF] = useState({ isEnabled: true, displayName: '', description: '', showTakeoff: true, allowVariants: true });
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const open = (t: EstimateTypeDto) => { setEdit(t); setErr(undefined); setF({ isEnabled: t.isEnabled, displayName: t.displayName, description: t.description ?? '', showTakeoff: t.showTakeoff, allowVariants: t.allowVariants }); };
  const save = async () => {
    if (!edit) return;
    setBusy(true); setErr(undefined);
    try {
      const r = await estimateFileApi.updateType(edit.fileType, { ...f, displayName: f.displayName.trim() || null, description: f.description.trim() || null });
      qc.setQueryData(['estimate-types'], r); toast.success('Đã lưu cấu hình loại hồ sơ.'); setEdit(null);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <>
      <PageHeader title="Loại hồ sơ dự toán" subtitle="Bật/tắt và đặt tên các loại hồ sơ dự toán của công ty. Tắt một loại chỉ ẩn khi tạo hồ sơ mới; hồ sơ đã có giữ nguyên." />
      <Card>
        <CardHeader title="Các loại hồ sơ" />
        <ul className="divide-y divide-line">{q.data.map(t => (
          <li key={t.fileType} className="flex flex-wrap items-center gap-3 px-4 py-3">
            <div className="min-w-0 flex-1">
              <p className="font-medium">{t.displayName} {t.displayName !== t.defaultName && <span className="text-xs font-normal text-ink-muted">({t.defaultName})</span>}</p>
              <p className="text-xs text-ink-muted">Cấu trúc BOQ: {boqType[t.boqType] ?? t.boqType} · {t.allowVariants ? 'Có phương án' : 'Một phương án'} · {t.showTakeoff ? 'Có diễn giải khối lượng' : 'Không diễn giải'}{t.description ? ` · ${t.description}` : ''}</p>
            </div>
            <Badge tone={t.isEnabled ? 'success' : 'neutral'}>{t.isEnabled ? 'Đang bật' : 'Đang tắt'}</Badge>
            <Button size="sm" variant="secondary" onClick={() => open(t)}>Cấu hình</Button>
          </li>))}</ul>
      </Card>
      <Modal open={!!edit} onClose={() => setEdit(null)} size="md" title={edit ? `Cấu hình: ${edit.defaultName}` : ''}
        footer={<><Button variant="secondary" onClick={() => setEdit(null)}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
        {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
        <div className="grid gap-4">
          <Checkbox label="Bật loại hồ sơ này" checked={f.isEnabled} onChange={v => setF({ ...f, isEnabled: v })} />
          <Field label="Tên hiển thị" hint={`Để trống dùng tên mặc định “${edit?.defaultName ?? ''}”.`}><Input value={f.displayName} maxLength={150} onChange={e => setF({ ...f, displayName: e.target.value })} /></Field>
          <Field label="Mô tả"><Textarea value={f.description} maxLength={500} onChange={e => setF({ ...f, description: e.target.value })} /></Field>
          <Checkbox label="Cho phép nhiều phương án (A, B…)" checked={f.allowVariants} onChange={v => setF({ ...f, allowVariants: v })} />
          <Checkbox label="Dùng diễn giải khối lượng" checked={f.showTakeoff} onChange={v => setF({ ...f, showTakeoff: v })} />
        </div>
      </Modal>
    </>
  );
}
