import { useLayoutEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Download } from 'lucide-react';
import { Alert, Badge, Button, Field, Modal, Select, Spinner, toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import type { ExportFormat, ExportJobDto, ParamValue } from '../../types/studio';
import { fmtFileSize } from '../../utils/format';
import { FORMATS, STATUS, isFinished } from './distribution';

/**
 * Export of a saved report: the file is produced in the background with YOUR rights at that moment (the same numbers as on screen) and only you
 * can download it. Excel on a template uses one of your own analysed Excel templates.
 */
export function ExportDialog({ open, onClose, reportId, parameters, canUseTemplates }: {
  open: boolean; onClose: () => void; reportId: number; parameters: Record<string, ParamValue>; canUseTemplates: boolean;
}) {
  const [format, setFormat] = useState<ExportFormat>('XLSX');
  const [templateId, setTemplateId] = useState<number | null>(null);
  const [jobId, setJobId] = useState<number | null>(null);
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  useLayoutEffect(() => { if (open) { setJobId(null); setErr(undefined); } }, [open]);
  const templates = useQuery({ queryKey: ['studio-templates'], queryFn: studioApi.templates, enabled: open && canUseTemplates });
  const excel = (templates.data ?? []).filter(t => t.sourceKind === 'EXCEL' && t.status === 'ANALYZED');
  const job = useQuery({
    queryKey: ['studio-export', jobId], queryFn: () => studioApi.exportJob(jobId!), enabled: jobId != null,
    refetchInterval: q => (q.state.data && isFinished(q.state.data.status) ? false : 2000),
  });
  const formats = FORMATS.filter(f => f.value !== 'XLSX_TEMPLATE' || canUseTemplates);
  const submit = async () => {
    if (format === 'XLSX_TEMPLATE' && !templateId) { setErr('Chọn mẫu Excel để điền số liệu.'); return; }
    setBusy(true); setErr(undefined);
    try {
      const j = await studioApi.requestExport(reportId, { format, parameters, templateId: format === 'XLSX_TEMPLATE' ? templateId : null });
      setJobId(j.id);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); }
    finally { setBusy(false); }
  };
  const j: ExportJobDto | undefined = job.data;
  const download = async () => {
    try { await studioApi.downloadExport(j!); }
    catch (e) { toast.error(e instanceof HttpError ? e.message : 'Không tải được tệp.'); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Xuất báo cáo ra tệp"
      description="Tệp được lập ở chế độ nền theo quyền xem dữ liệu của bạn tại thời điểm lập, với các tham số đang chọn. Chỉ bạn tải được tệp này."
      footer={jobId == null
        ? <><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={submit}>Lập tệp</Button></>
        : <><Link to="/studio/exports" className="mr-auto self-center text-sm text-primary underline-offset-2 hover:underline">Tệp xuất của tôi</Link>
            <Button variant="secondary" onClick={onClose}>Đóng</Button>
            <Button icon={<Download className="h-4 w-4" />} disabled={!j?.canDownload} onClick={download}>Tải tệp</Button></>}>
      {err && <Alert tone="danger" className="mb-3">{err}</Alert>}
      {jobId == null ? (
        <div className="space-y-4">
          <fieldset>
            <legend className="mb-2 text-sm font-medium text-ink">Định dạng</legend>
            <div className="grid gap-2 sm:grid-cols-2">
              {formats.map(f => (
                <label key={f.value} className={`flex cursor-pointer gap-2 rounded-lg p-3 ring-1 ${format === f.value ? 'bg-primary-50 ring-primary' : 'ring-line hover:bg-slate-50'}`}>
                  <input type="radio" name="export-format" className="mt-1" value={f.value} checked={format === f.value} onChange={() => setFormat(f.value)} />
                  <span><span className="block text-sm font-medium text-ink">{f.label}</span><span className="block text-xs text-ink-muted">{f.hint}</span></span>
                </label>
              ))}
            </div>
          </fieldset>
          {format === 'XLSX_TEMPLATE' && (
            <Field label="Mẫu Excel" hint="Báo cáo nên được dựng từ chính mẫu này (các phần khớp với khối của mẫu)." required>
              <Select value={templateId ?? ''} onChange={e => setTemplateId(e.target.value ? Number(e.target.value) : null)}>
                <option value="">— Chọn mẫu —</option>
                {excel.map(t => <option key={t.id} value={t.id}>{t.fileName}</option>)}
              </Select>
            </Field>
          )}
          {format === 'XLSX_TEMPLATE' && templates.isSuccess && excel.length === 0 && (
            <Alert tone="info">Bạn chưa có mẫu Excel nào. <Link className="underline" to="/studio/templates">Tải mẫu lên</Link> trước.</Alert>
          )}
        </div>
      ) : (
        <div role="status" aria-live="polite" className="space-y-3">
          {!j ? <Spinner /> : (
            <>
              <div className="flex items-center gap-2">
                <Badge tone={STATUS[j.status].tone} dot>{STATUS[j.status].label}</Badge>
                {!isFinished(j.status) && <span className="flex items-center gap-2 text-sm text-ink-muted"><Spinner /> Đang lập tệp…</span>}
                {j.status === 'DONE' && <span className="text-sm text-ink">{j.fileName} · {fmtFileSize(j.fileSize)}</span>}
              </div>
              {j.message && <Alert tone={j.status === 'DONE' ? 'warning' : 'danger'}>{j.message}</Alert>}
            </>
          )}
        </div>
      )}
    </Modal>
  );
}
