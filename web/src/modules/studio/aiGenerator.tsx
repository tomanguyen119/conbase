import { useEffect, useState } from 'react';
import { useMutation, useQuery } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { Alert, Badge, Button, Checkbox, Field, Modal, Textarea } from '../../design-system';
import { studioApi } from '../../services/studioApi';
import { lineageText } from './aiText';
import type { AiTargetKind, StudioAiResult, StudioDashboardDefinition, StudioReportDefinition } from '../../types/studio';

const confidenceLabel = { HIGH: 'chắc chắn', MEDIUM: 'trung bình', LOW: 'thấp' } as const;
const confidenceTone = { HIGH: 'success', MEDIUM: 'warning', LOW: 'danger' } as const;
const statusText: Record<string, string> = {
  NO_PROVIDER: 'Chưa cấu hình AI', BUDGET: 'Hết ngân sách AI', REFUSED: 'AI từ chối', ERROR: 'Lỗi nhà cung cấp AI', INVALID: 'Chưa có cấu hình hợp lệ',
};

interface Props {
  open: boolean;
  onClose: () => void;
  kind: AiTargetKind;
  /** The builder's current definition when it already has content (offered for an incremental change). */
  current: StudioReportDefinition | StudioDashboardDefinition | null;
  onApply: (r: StudioAiResult) => void;
}

/**
 * Natural-language request → a draft from the AI generator. The dialog shows what the server checked (warnings, how each term was read,
 * terms with no data, the change list, the source of every measure) before the user applies the draft to the builder; nothing is saved here.
 */
export function AiGeneratorDialog({ open, onClose, kind, current, onApply }: Props) {
  const [prompt, setPrompt] = useState('');
  const [refine, setRefine] = useState(true);
  const noun = kind === 'REPORT' ? 'báo cáo' : 'dashboard';
  const history = useQuery({ queryKey: ['studio-ai-history'], queryFn: studioApi.aiHistory, enabled: open });
  const gen = useMutation({
    mutationFn: () => studioApi.aiGenerate({
      kind, prompt: prompt.trim(),
      ...(refine && current ? (kind === 'REPORT' ? { currentReport: current as StudioReportDefinition } : { currentDashboard: current as StudioDashboardDefinition }) : {}),
    }),
    onSettled: () => history.refetch(),
  });
  useEffect(() => { if (!open) gen.reset(); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const r = gen.data;
  const ok = r?.status === 'OK';

  return (
    <Modal open={open} onClose={onClose} size="lg" title={`Tạo ${noun} bằng AI`}
      description={`AI chỉ đề xuất cấu hình từ phần mô hình dữ liệu bạn được xem. Số liệu do máy chủ tính theo quyền của bạn; không có gì được lưu cho đến khi bạn bấm Lưu.`}
      footer={<>
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
        <Button disabled={!ok} onClick={() => r && onApply(r)}>Áp dụng vào trình dựng</Button>
      </>}>
      <div className="space-y-4">
        <Field label="Yêu cầu cho AI" hint={`Ví dụ: “${kind === 'REPORT' ? 'Báo cáo chi phí cam kết so với ngân sách theo dự án và mã chi phí, lọc theo dự án' : 'Dashboard chi phí cam kết theo dự án, đi sâu theo mã chi phí, có bộ lọc dự án'}”`}>
          <Textarea rows={3} maxLength={2000} value={prompt} onChange={e => setPrompt(e.target.value)} />
        </Field>
        {current && <Checkbox label={`Sửa trên ${noun} đang dựng (giữ phần không nhắc tới)`} checked={refine} onChange={setRefine} />}
        <div className="flex justify-end">
          <Button icon={<Sparkles className="h-4 w-4" />} loading={gen.isPending} disabled={!prompt.trim()} onClick={() => gen.mutate()}>Tạo bằng AI</Button>
        </div>

        {r && !ok && <Alert tone={r.status === 'INVALID' ? 'warning' : 'danger'}><strong>{statusText[r.status] ?? r.status}:</strong> {r.message}</Alert>}
        {r && ok && (
          <section className="space-y-3" aria-label="Kết quả của AI" data-testid="ai-result">
            <p className="text-sm text-ink">
              <strong>{r.title ?? `Bản nháp ${noun}`}</strong>{' '}
              <Badge>{r.mode === 'REFINE' ? 'Sửa cấu hình hiện tại' : 'Tạo mới'}</Badge>{' '}
              <span className="text-xs text-ink-muted">{r.model} · {r.attempts} lượt · {r.tokensIn + r.tokensOut} token</span>
            </p>
            {r.warnings.length > 0 && (
              <Alert tone="warning">
                <p className="font-medium">Cần kiểm tra trước khi dùng:</p>
                <ul className="ml-4 list-disc" data-testid="ai-warnings">{r.warnings.map(w => <li key={w}>{w}</li>)}</ul>
              </Alert>
            )}
            {r.previewError && <Alert tone="warning">Xem trước chưa chạy được: {r.previewError}</Alert>}
            <div>
              <h3 className="text-sm font-semibold text-ink">{r.mode === 'REFINE' ? 'Thay đổi' : 'Nội dung'}</h3>
              <ul className="ml-4 list-disc text-sm" data-testid="ai-changes">{r.changes.map(c => <li key={c}>{c}</li>)}</ul>
            </div>
            {r.mappings.length > 0 && (
              <div>
                <h3 className="text-sm font-semibold text-ink">AI hiểu yêu cầu như sau</h3>
                <ul className="space-y-1 text-sm" data-testid="ai-mappings">
                  {r.mappings.map(m => (
                    <li key={`${m.term}-${m.code}`} className="flex flex-wrap items-center gap-2">
                      <span>“{m.term}”</span><span aria-hidden>→</span>
                      {m.known ? <span className="font-medium">{m.name}</span> : <span className="text-danger">{m.code} (không có trong mô hình)</span>}
                      <Badge tone={confidenceTone[m.confidence]}>{confidenceLabel[m.confidence]}</Badge>
                    </li>
                  ))}
                </ul>
              </div>
            )}
            {r.unmapped.length > 0 && <p className="text-sm"><span className="font-semibold">Không có dữ liệu trong mô hình:</span> {r.unmapped.join('; ')}</p>}
            {r.assumptions.length > 0 && (
              <div><h3 className="text-sm font-semibold text-ink">Giả định của AI</h3><ul className="ml-4 list-disc text-sm">{r.assumptions.map(a => <li key={a}>{a}</li>)}</ul></div>
            )}
            {r.explanation && <p className="text-sm"><span className="font-semibold">Mô tả của AI:</span> {r.explanation}</p>}
            {r.lineage.length > 0 && (
              <div>
                <h3 className="text-sm font-semibold text-ink">Nguồn số liệu (từ mô hình dữ liệu)</h3>
                <ul className="space-y-1 text-sm" data-testid="ai-lineage">
                  {r.lineage.map(l => <li key={l.code}><span className="font-medium">{l.name}</span> <span className="text-ink-muted">– {lineageText(l)}</span></li>)}
                </ul>
              </div>
            )}
            <p className="text-xs text-ink-muted">Bấm “Áp dụng vào trình dựng” để xem số liệu xem trước và chỉnh tiếp; chỉ khi bạn lưu, {noun} mới được tạo.</p>
          </section>
        )}

        {!r && (history.data?.length ?? 0) > 0 && (
          <div>
            <h3 className="text-sm font-semibold text-ink">Yêu cầu gần đây</h3>
            <ul className="mt-1 space-y-1 text-sm">
              {history.data!.slice(0, 5).map(h => (
                <li key={h.id} className="flex items-center gap-2">
                  <Badge tone={h.status === 'OK' ? 'success' : 'warning'}>{h.status === 'OK' ? 'Thành công' : statusText[h.status] ?? h.status}</Badge>
                  <button type="button" className="min-w-0 truncate text-left text-primary hover:underline" onClick={() => setPrompt(h.prompt)}>{h.prompt}</button>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>
    </Modal>
  );
}
