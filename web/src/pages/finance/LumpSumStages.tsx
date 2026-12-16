import { Plus, Trash2 } from 'lucide-react';
import { Alert, Button, Field, IconButton, Input } from '../../design-system';
import { Money } from '../../modules/finance/shared';
import type { AcceptanceLineDto, AcceptanceLineInput } from '../../types/finance';
import type { ContractDetail } from '../../types/procurement';
import { parseNumber } from '../../utils/format';

export interface Stage { key: number; description: string; value: string }
let seq = 0;
export const newStage = (description = '', value = ''): Stage => ({ key: ++seq, description, value });
export const toStages = (lines: AcceptanceLineDto[]): Stage[] => lines.length ? lines.map(l => newStage(l.description, String(l.currentQuantity))) : [newStage()];

/** Lines to send, or the first problem found (each stage needs a description and a value > 0). */
export function stageLines(stages: Stage[]): AcceptanceLineInput[] | string {
  const used = stages.filter(s => s.description.trim() || s.value.trim());
  if (used.length === 0) return 'Nhập ít nhất một giai đoạn nghiệm thu.';
  for (const [n, s] of used.entries()) {
    if (!s.description.trim()) return `Giai đoạn ${n + 1}: nhập nội dung nghiệm thu.`;
    if (!((parseNumber(s.value) ?? 0) > 0)) return `Giai đoạn ${n + 1}: giá trị phải > 0.`;
  }
  return used.map(s => ({ boqItemId: null, quantity: parseNumber(s.value)!, note: null, description: s.description.trim() }));
}

/** V072: acceptance of a contract without BOQ lines – each stage accepted with its value (before VAT), within the contract value still open. */
export function LumpSumStages({ contract, stages, onChange }: { contract: ContractDetail; stages: Stage[]; onChange: (s: Stage[]) => void }) {
  const accepted = contract.lumpSumAccepted ?? 0;
  const now = stages.reduce((s, x) => s + (parseNumber(x.value) ?? 0), 0);
  const left = contract.currentValue - accepted;
  const upd = (key: number, p: Partial<Stage>) => onChange(stages.map(s => (s.key === key ? { ...s, ...p } : s)));
  return (
    <div className="mt-4 space-y-3">
      <Alert tone="info">Hợp đồng trọn gói không có bảng khối lượng: nghiệm thu theo <strong>giá trị từng giai đoạn</strong>. Giá trị hợp đồng <Money v={contract.currentValue} />,
        đã nghiệm thu <Money v={accepted} />, còn lại <Money v={left} /> (các biên bản đang chờ duyệt cũng được tính khi lưu).</Alert>
      <ol className="space-y-2">{stages.map((s, n) => (
        <li key={s.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <Field label={`Giai đoạn ${n + 1}`} className="sm:col-span-7"><Input value={s.description} maxLength={500} placeholder="Ví dụ: Hoàn thành phần thô tầng 1–3"
            onChange={e => upd(s.key, { description: e.target.value })} /></Field>
          <Field label={`Giá trị giai đoạn ${n + 1} (chưa VAT)`} className="sm:col-span-4"><Input inputMode="decimal" className="text-right" value={s.value}
            onChange={e => upd(s.key, { value: e.target.value })} /></Field>
          <div className="flex items-end sm:col-span-1"><IconButton label={`Xóa giai đoạn ${n + 1}`} disabled={stages.length === 1} onClick={() => onChange(stages.filter(x => x.key !== s.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
        </li>))}</ol>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={() => onChange([...stages, newStage()])}>Thêm giai đoạn</Button>
        <p className="text-sm font-semibold">Giá trị đợt này (chưa VAT): <Money v={now} /></p>
      </div>
      {now > left + 1e-6 && <Alert tone="danger">Giá trị đợt này vượt giá trị hợp đồng còn lại.</Alert>}
    </div>
  );
}
