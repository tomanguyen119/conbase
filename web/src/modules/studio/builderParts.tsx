import { useEffect, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { Button, Checkbox, Field, IconButton, Input, Modal, Select, Textarea } from '../../design-system';
import { paramOpLabel, unitLabel } from './format';
import type { ModelDimension, ReportParameter, SemanticCalculation } from '../../types/studio';

const PARAM_OPS = ['EQ', 'IN', 'BETWEEN', 'GTE', 'LTE', 'LAST_DAYS', 'THIS_MONTH', 'THIS_YEAR'];
const TIME_PARAM_OPS = ['BETWEEN', 'GTE', 'LTE', 'LAST_DAYS', 'THIS_MONTH', 'THIS_YEAR', 'EQ'];

/** Calculated field shared by report and dashboard builders: a formula over measures, evaluated after aggregation (never run as code). */
export function CalculationDialog({ open, initial, onClose, onSave }: {
  open: boolean; initial: SemanticCalculation | null; onClose: () => void; onSave: (c: SemanticCalculation) => void;
}) {
  const [c, setC] = useState<SemanticCalculation>({ code: '', label: '', expression: '', unit: 'NUMBER', decimals: 2, nullRule: 'NULL' });
  useEffect(() => { if (open) setC(initial ?? { code: '', label: '', expression: '', unit: 'NUMBER', decimals: 2, nullRule: 'NULL' }); }, [open, initial]);
  const ok = /^[A-Z][A-Z0-9_]{1,49}$/.test(c.code) && c.label.trim() && c.expression.trim();
  return (
    <Modal open={open} onClose={onClose} title={initial ? 'Sửa trường tính' : 'Thêm trường tính'}
      description="Công thức trên các chỉ số (ví dụ [BUDGET_APPROVED] - [COST_COMMITTED]); tính sau khi gộp, kiểm tra khi xem trước và khi lưu."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button disabled={!ok} onClick={() => onSave({ ...c, label: c.label.trim(), expression: c.expression.trim() })}>Lưu trường tính</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Mã trường tính" required hint="Chữ in hoa, số, dấu _"><Input value={c.code} disabled={!!initial} onChange={e => setC({ ...c, code: e.target.value.toUpperCase().replace(/[^A-Z0-9_]/g, '') })} /></Field>
        <Field label="Tên hiển thị" required><Input value={c.label} onChange={e => setC({ ...c, label: e.target.value })} /></Field>
        <Field label="Công thức trường tính" required className="sm:col-span-2"><Textarea rows={3} className="font-mono" value={c.expression} onChange={e => setC({ ...c, expression: e.target.value })} /></Field>
        <Field label="Đơn vị trường tính">
          <Select value={c.unit} onChange={e => setC({ ...c, unit: e.target.value })}>{Object.entries(unitLabel).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select>
        </Field>
        <Field label="Số chữ số thập phân">
          <Select value={c.decimals} onChange={e => setC({ ...c, decimals: Number(e.target.value) })}>{[0, 1, 2, 3, 4].map(n => <option key={n} value={n}>{n}</option>)}</Select>
        </Field>
        <Field label="Khi không tính được" className="sm:col-span-2">
          <Select value={c.nullRule} onChange={e => setC({ ...c, nullRule: e.target.value as 'ZERO' | 'NULL' })}>
            <option value="NULL">Để trống (khuyên dùng cho tỷ lệ)</option><option value="ZERO">Tính là 0</option>
          </Select>
        </Field>
      </div>
    </Modal>
  );
}

/** A reader-facing filter (report parameter / dashboard global filter): the author fixes dimension and operator. */
export function ParameterRow({ p, dims, index, onChange, onRemove, noun = 'tham số', allowRequired = true }: { p: ReportParameter; dims: ModelDimension[]; index: number; onChange: (p: ReportParameter) => void; onRemove: () => void; noun?: string; allowRequired?: boolean }) {
  const time = dims.find(d => d.dimensionCode === p.dimension)?.dimensionType === 'TIME';
  const ops = time ? TIME_PARAM_OPS : PARAM_OPS.filter(o => ['EQ', 'IN'].includes(o));
  return (
    <li className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-2 lg:grid-cols-[1fr_1fr_1fr_1.2fr_auto_auto] lg:items-end">
      <Field label={`Tên ${noun} ${index + 1}`}><Input value={p.label} onChange={e => onChange({ ...p, label: e.target.value })} /></Field>
      <Field label="Chiều">
        <Select value={p.dimension} onChange={e => {
          const t = dims.find(d => d.dimensionCode === e.target.value)?.dimensionType === 'TIME';
          onChange({ ...p, dimension: e.target.value, op: t ? 'BETWEEN' : 'IN', defaultValue: null, defaultValue2: null, defaultValues: null });
        }}>{dims.map(d => <option key={d.dimensionCode} value={d.dimensionCode}>{d.displayName}</option>)}</Select>
      </Field>
      <Field label="Cách lọc">
        <Select value={p.op} onChange={e => onChange({ ...p, op: e.target.value })}>{ops.map(o => <option key={o} value={o}>{paramOpLabel[o]}</option>)}</Select>
      </Field>
      <Field label="Giá trị mặc định" hint={p.op === 'IN' ? 'Phân tách bằng dấu phẩy' : undefined}>
        {p.op === 'IN'
          ? <Input value={(p.defaultValues ?? []).join(', ')} onChange={e => onChange({ ...p, defaultValues: e.target.value.split(',').map(x => x.trim()).filter(Boolean) })} />
          : p.op === 'BETWEEN'
            ? <div className="grid grid-cols-2 gap-1"><Input type="date" aria-label="Từ ngày mặc định" value={p.defaultValue ?? ''} onChange={e => onChange({ ...p, defaultValue: e.target.value || null })} />
                <Input type="date" aria-label="Đến ngày mặc định" value={p.defaultValue2 ?? ''} onChange={e => onChange({ ...p, defaultValue2: e.target.value || null })} /></div>
            : ['THIS_MONTH', 'THIS_YEAR'].includes(p.op) ? <p className="py-2 text-sm text-ink-muted">Không cần</p>
              : <Input type={time && p.op !== 'LAST_DAYS' ? 'date' : 'text'} value={p.defaultValue ?? ''} onChange={e => onChange({ ...p, defaultValue: e.target.value || null })} />}
      </Field>
      {allowRequired ? <div className="pb-2"><Checkbox label="Bắt buộc" checked={p.required} onChange={v => onChange({ ...p, required: v })} /></div> : <span />}
      <IconButton label={`Xóa ${noun} ${index + 1}`} onClick={onRemove} className="self-end"><Trash2 className="h-4 w-4" /></IconButton>
    </li>
  );
}
