import { useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { FileSpreadsheet, Image as ImageIcon, RefreshCw, Trash2, Upload, Wand2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, Field, IconButton, Input, Select, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { SectionView } from '../../modules/studio/report';
import { lineageText } from '../../modules/studio/aiText';
import { mappingValue, parseMappingValue } from '../../modules/studio/templateMapping';
import { HttpError } from '../../services/http';
import { studioApi } from '../../services/studioApi';
import { useCan } from '../../hooks/usePermission';
import { useCrumb } from '../../stores/breadcrumbStore';
import { P } from '../../types/permissions';
import type {
  ModelDimension, ModelMeasure, TemplateAnalysis, TemplateBlock, TemplateConfidence, TemplateDraftState, TemplateMapping,
} from '../../types/studio';
import { fmtDateTime } from '../../utils/format';

const MAX_EXCEL_MB = 10, MAX_IMAGE_MB = 5;
const kindLabel = { TABLE: 'Bảng', KPI: 'Thẻ KPI', CHART: 'Biểu đồ' } as const;
const confLabel: Record<TemplateConfidence, string> = { HIGH: 'Chắc chắn', MEDIUM: 'Trung bình', LOW: 'Thấp', NONE: 'Không khớp', USER: 'Bạn chọn' };
const confTone: Record<TemplateConfidence, 'success' | 'warning' | 'danger' | 'neutral' | 'info'> = { HIGH: 'success', MEDIUM: 'warning', LOW: 'danger', NONE: 'neutral', USER: 'info' };
const buckets = [['MONTH', 'tháng'], ['QUARTER', 'quý'], ['YEAR', 'năm'], ['DAY', 'ngày']] as const;

/**
 * Excel / image template → report draft. The server reads the layout (no macro, no formula is executed; a picture is described by the AI as labels
 * only), maps every column to the semantic model with a confidence the user sees and can change, and previews the draft with the user's rights.
 * Nothing is saved as a report here: “Mở trong trình dựng” hands the draft to the builder, where the user saves it.
 */
export default function StudioTemplatePage() {
  useCrumb('/studio/templates', 'Mẫu báo cáo');
  const nav = useNavigate();
  const qc = useQueryClient();
  const canAi = useCan(P.ai.use);
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<File | null>(null);
  const [fileError, setFileError] = useState<string | null>(null);
  const [current, setCurrent] = useState<TemplateAnalysis | null>(null);
  const [changes, setChanges] = useState<Record<string, string>>({});
  const [toDelete, setToDelete] = useState<number | null>(null);
  const list = useQuery({ queryKey: ['studio-templates'], queryFn: studioApi.templates });
  const model = useQuery({ queryKey: ['studio-model'], queryFn: studioApi.model, staleTime: 60_000 });

  const show = (a: TemplateAnalysis) => { setCurrent(a); setChanges({}); };
  const upload = useMutation({
    mutationFn: (f: File) => studioApi.uploadTemplate(f),
    onSuccess: a => {
      show(a); setFile(null); if (input.current) input.current.value = '';
      qc.invalidateQueries({ queryKey: ['studio-templates'] });
      if (a.status === 'ANALYZED') toast.success('Đã đọc bố cục mẫu. Kiểm tra cách ánh xạ từng cột.');
    },
  });
  const open = useMutation({ mutationFn: (id: number) => studioApi.template(id), onSuccess: show });
  const redraft = useMutation({
    mutationFn: () => studioApi.templateDraft(current!.id, Object.entries(changes).map(([k, v]) => {
      const i = k.lastIndexOf(':');
      return parseMappingValue(k.slice(0, i), Number(k.slice(i + 1)), v);
    })),
    onSuccess: a => { show(a); toast.success('Đã tạo lại bản nháp theo ánh xạ mới.'); },
  });
  const remove = useMutation({
    mutationFn: (id: number) => studioApi.deleteTemplate(id),
    onSuccess: (_, id) => { if (current?.id === id) setCurrent(null); qc.invalidateQueries({ queryKey: ['studio-templates'] }); toast.success('Đã xóa mẫu.'); },
  });

  const pick = (f: File | null) => {
    setFileError(null); setFile(f);
    if (!f) return;
    const ext = f.name.toLowerCase().split('.').pop() ?? '';
    if (['xlsm', 'xlsb', 'xltm'].includes(ext)) setFileError('File Excel có macro không được nhận. Lưu lại dạng .xlsx (không macro).');
    else if (ext === 'xlsx') { if (f.size > MAX_EXCEL_MB * 1024 * 1024) setFileError(`File Excel tối đa ${MAX_EXCEL_MB} MB.`); }
    else if (['png', 'jpg', 'jpeg', 'webp'].includes(ext)) {
      if (!canAi) setFileError('Đọc mẫu từ ảnh cần quyền dùng trợ lý AI. Hãy dùng mẫu Excel (.xlsx).');
      else if (f.size > MAX_IMAGE_MB * 1024 * 1024) setFileError(`Ảnh tối đa ${MAX_IMAGE_MB} MB.`);
    } else setFileError('Chỉ nhận mẫu Excel (.xlsx) hoặc ảnh (.png, .jpg, .webp).');
  };

  const measures = useMemo(() => (model.data?.measures ?? []).filter(m => m.accessible && m.status === 'ACTIVE'), [model.data]);
  const dims = useMemo(() => (model.data?.dimensions ?? []).filter(d => d.isActive), [model.data]);
  const draft = current?.draft;
  const err = (e: unknown, fallback: string) => (e instanceof HttpError ? e.message : fallback);

  return (
    <>
      <PageHeader title="Báo cáo từ mẫu Excel / ảnh"
        subtitle="Tải lên mẫu báo cáo đang dùng. Hệ thống đọc bố cục, ánh xạ từng cột vào mô hình dữ liệu và dựng bản nháp – số liệu luôn tính lại từ chứng từ theo quyền của bạn, không lấy số trong mẫu." />

      <div className="grid gap-4 lg:grid-cols-3">
        <Card className="lg:col-span-2">
          <CardHeader title="Tải mẫu lên" />
          <CardBody className="space-y-3">
            <Field label="File mẫu" required error={fileError ?? undefined}
              hint={`Excel .xlsx tối đa ${MAX_EXCEL_MB} MB (không macro; công thức chỉ được đọc, không chạy)${canAi ? `, hoặc ảnh .png/.jpg/.webp tối đa ${MAX_IMAGE_MB} MB (AI chỉ đọc nhãn, bỏ qua số liệu trong ảnh)` : ''}.`}>
              <Input ref={input} type="file" accept={canAi ? '.xlsx,.png,.jpg,.jpeg,.webp' : '.xlsx'} onChange={e => pick(e.target.files?.[0] ?? null)} />
            </Field>
            {upload.error && <Alert tone="danger">{err(upload.error, 'Không đọc được mẫu.')}</Alert>}
            <div className="flex justify-end">
              <Button icon={<Upload className="h-4 w-4" />} loading={upload.isPending} disabled={!file || !!fileError} onClick={() => file && upload.mutate(file)}>Phân tích mẫu</Button>
            </div>
          </CardBody>
        </Card>
        <Card>
          <CardHeader title="Mẫu của tôi" />
          <CardBody>
            {(list.data?.length ?? 0) === 0 ? <p className="text-sm text-ink-muted">Chưa có mẫu nào.</p> : (
              <ul className="space-y-2" aria-label="Mẫu đã tải lên">
                {list.data!.map(t => (
                  <li key={t.id} className="flex items-center gap-2">
                    {t.sourceKind === 'EXCEL' ? <FileSpreadsheet className="h-4 w-4 shrink-0 text-success" aria-hidden /> : <ImageIcon className="h-4 w-4 shrink-0 text-info" aria-hidden />}
                    <button type="button" className="min-w-0 flex-1 truncate text-left text-sm text-primary hover:underline" aria-current={current?.id === t.id} onClick={() => open.mutate(t.id)}>
                      {t.fileName}
                    </button>
                    {t.status === 'FAILED' ? <Badge tone="warning">Lỗi đọc</Badge> : <span className="text-xs text-ink-muted">{t.blockCount} khối</span>}
                    <IconButton label={`Xóa mẫu ${t.fileName}`} onClick={() => setToDelete(t.id)}><Trash2 className="h-4 w-4" /></IconButton>
                  </li>
                ))}
              </ul>
            )}
          </CardBody>
        </Card>
      </div>

      {!current && <div className="mt-4"><EmptyState icon={<FileSpreadsheet className="h-6 w-6" />} title="Chưa chọn mẫu" description="Tải lên một mẫu Excel hoặc chọn mẫu đã tải để xem cách hệ thống hiểu nó." /></div>}

      {current && (
        <section className="mt-4 space-y-4" aria-label={`Phân tích mẫu ${current.fileName}`} data-testid="template-analysis">
          <p className="text-sm text-ink">
            <strong>{current.fileName}</strong>{' '}
            <Badge tone={current.sourceKind === 'EXCEL' ? 'success' : 'info'}>{current.sourceKind === 'EXCEL' ? 'Excel' : 'Ảnh (AI đọc nhãn)'}</Badge>{' '}
            <span className="text-xs text-ink-muted">{fmtDateTime(current.createdAt)}{current.model ? ` · ${current.model} · ${current.tokensIn + current.tokensOut} token` : ''}</span>
          </p>
          {current.status === 'FAILED' && <Alert tone="warning"><strong>Chưa đọc được bố cục:</strong> {current.message}</Alert>}
          {current.layout.notes.length > 0 && <ul className="ml-4 list-disc text-sm text-ink-muted">{current.layout.notes.map(n => <li key={n}>{n}</li>)}</ul>}

          {current.layout.blocks.map(b => (
            <BlockMapping key={b.id} block={b} mappings={current.mappings.filter(m => m.blockId === b.id)} measures={measures} dims={dims}
              note={draft?.blocks.find(n => n.blockId === b.id)} changes={changes}
              onChange={(col, v) => setChanges(c => ({ ...c, [`${b.id}:${col}`]: v }))} />
          ))}

          {current.status === 'ANALYZED' && (
            <div className="flex flex-wrap justify-end gap-2">
              <Button variant="secondary" icon={<RefreshCw className="h-4 w-4" />} loading={redraft.isPending} disabled={Object.keys(changes).length === 0} onClick={() => redraft.mutate()}>
                Tạo lại bản nháp ({Object.keys(changes).length} thay đổi)
              </Button>
              <Button icon={<Wand2 className="h-4 w-4" />} disabled={!draft?.definition}
                onClick={() => {
                  const state: TemplateDraftState = { templateDraft: { definition: draft!.definition!, name: current.fileName.replace(/\.[^.]+$/, ''), preview: draft!.preview } };
                  nav('/studio/reports/new', { state });
                }}>Mở trong trình dựng</Button>
            </div>
          )}
          {redraft.error && <Alert tone="danger">{err(redraft.error, 'Không tạo lại được bản nháp.')}</Alert>}

          {draft && (
            <Card>
              <CardHeader title="Bản nháp báo cáo" subtitle="Số liệu xem trước tính lúc này theo quyền của bạn. Chưa có gì được lưu." />
              <CardBody className="space-y-3">
                {!draft.definition && <Alert tone="warning">Chưa dựng được phần nào: hãy ánh xạ ít nhất một cột chỉ tiêu.</Alert>}
                {draft.warnings.length > 0 && (
                  <Alert tone="warning">
                    <p className="font-medium">Cần kiểm tra trước khi dùng:</p>
                    <ul className="ml-4 list-disc" data-testid="template-warnings">{draft.warnings.map(w => <li key={w}>{w}</li>)}</ul>
                  </Alert>
                )}
                {draft.previewError && <Alert tone="warning">Xem trước chưa chạy được: {draft.previewError}</Alert>}
                {draft.lineage.length > 0 && (
                  <div>
                    <h3 className="text-sm font-semibold text-ink">Nguồn số liệu</h3>
                    <ul className="space-y-1 text-sm" data-testid="template-lineage">
                      {draft.lineage.map(l => <li key={l.code}><span className="font-medium">{l.name}</span> <span className="text-ink-muted">– {lineageText(l)}</span></li>)}
                    </ul>
                  </div>
                )}
                {draft.preview && (
                  <div className="grid gap-4 lg:grid-cols-2" data-testid="template-preview">
                    {draft.preview.sections.map(s => <SectionView key={s.id} s={s} />)}
                  </div>
                )}
              </CardBody>
            </Card>
          )}
        </section>
      )}

      <ConfirmDialog open={toDelete != null} title="Xóa mẫu?" message="Mẫu và cách ánh xạ của nó sẽ bị xóa. Báo cáo đã lưu từ mẫu không bị ảnh hưởng."
        confirmLabel="Xóa" tone="danger" onConfirm={() => remove.mutateAsync(toDelete!)} onClose={() => setToDelete(null)} />
    </>
  );
}

function BlockMapping({ block, mappings, measures, dims, note, changes, onChange }: {
  block: TemplateBlock; mappings: TemplateMapping[]; measures: ModelMeasure[]; dims: ModelDimension[];
  note?: { status: 'OK' | 'DROPPED'; message: string }; changes: Record<string, string>; onChange: (column: number, value: string) => void;
}) {
  const title = block.title ?? `${kindLabel[block.kind]} ở sheet “${block.sheet}”`;
  return (
    <Card>
      <CardHeader title={<span className="flex flex-wrap items-center gap-2">{title} <Badge>{kindLabel[block.kind]}{block.chartType ? ` · ${block.chartType}` : ''}</Badge>{block.hasTotalRow && <Badge tone="info">Có dòng tổng</Badge>}</span>}
        subtitle={note ? <span className={note.status === 'OK' ? 'text-success' : 'text-danger'}>{note.message}</span> : undefined} />
      <CardBody>
        <div className="overflow-x-auto">
          <table className="w-full min-w-[640px] text-sm">
            <caption className="sr-only">Ánh xạ cột của {title}</caption>
            <thead><tr className="border-b border-line text-left text-xs text-ink-muted">
              <th scope="col" className="py-2 pr-2">Ô</th><th scope="col" className="py-2 pr-2">Tiêu đề trong mẫu</th><th scope="col" className="py-2 pr-2">Dữ liệu tương ứng</th>
              <th scope="col" className="py-2 pr-2">Độ chắc chắn</th><th scope="col" className="py-2">Ghi chú</th>
            </tr></thead>
            <tbody>
              {block.columns.map(c => {
                const m = mappings.find(x => x.column === c.index);
                if (!m) return null;
                const key = `${block.id}:${c.index}`;
                const value = changes[key] ?? mappingValue(m);
                return (
                  <tr key={c.index} className="border-b border-line/60 align-top">
                    <td className="py-2 pr-2 font-mono text-xs">{c.letter}</td>
                    <td className="py-2 pr-2">{c.header}{c.formula && <span className="block font-mono text-xs text-ink-muted">={c.formula}</span>}</td>
                    <td className="py-2 pr-2">
                      <Select aria-label={`Dữ liệu cho cột “${c.header}”`} value={value} onChange={e => onChange(c.index, e.target.value)}>
                        <option value="NONE">— Chưa ánh xạ —</option>
                        <option value="IGNORE">Bỏ qua cột này</option>
                        {c.formula && block.kind !== 'KPI' && <option value="CALCULATION">Theo công thức của mẫu</option>}
                        <optgroup label="Chỉ tiêu">{measures.map(x => <option key={x.measureCode} value={`M:${x.measureCode}`}>{x.displayName}</option>)}</optgroup>
                        {block.kind !== 'KPI' && (
                          <optgroup label="Chiều phân tích">
                            {dims.flatMap(d => (d.dimensionType === 'TIME'
                              ? buckets.map(([b, label]) => <option key={`${d.dimensionCode}:${b}`} value={`D:${d.dimensionCode}:${b}`}>{d.displayName} ({label})</option>)
                              : [<option key={d.dimensionCode} value={`D:${d.dimensionCode}`}>{d.displayName}</option>]))}
                          </optgroup>
                        )}
                      </Select>
                    </td>
                    <td className="py-2 pr-2">{changes[key] ? <Badge tone="info">Đã đổi</Badge> : <Badge tone={confTone[m.confidence]}>{confLabel[m.confidence]}</Badge>}</td>
                    <td className="py-2 text-xs text-ink-muted">{m.note}{m.alternatives.length > 0 && <span className="block">Khác: {m.alternatives.join(', ')}</span>}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        {block.rowLabels.length > 0 && <p className="mt-2 text-xs text-ink-muted">Dòng trong mẫu: {block.rowLabels.slice(0, 8).join(', ')}{block.rowLabels.length > 8 ? '…' : ''} (chỉ để đối chiếu, không dùng làm số liệu)</p>}
      </CardBody>
    </Card>
  );
}
