import { useLayoutEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AlertTriangle, CalendarRange, ListTree, Plus, Trash2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, IconButton, Input, Modal, PageLoader, Select, Textarea } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { Money } from './shared';
import { useFinAction } from './hooks';
import { budgetApi, costAllocationApi, costControlApi, financeLookupApi } from '../../services/financeApi';
import { constructionApi } from '../../services/operationsApi';
import type { BudgetDetail, BudgetImportResult, BudgetOverrunRule, BudgetPeriod, CostControlRow, EacMethod, ForecastMethod } from '../../types/finance';
import { P } from '../../types/permissions';
import { fmtDate, fmtMoney, parseNumber } from '../../utils/format';
import { budgetOverrunRule, eacBasis, eacMethod, forecastMethod, ledgerSource } from '../../utils/labels';

// ---- pure helpers (same rules as the server) ---------------------------------------------------------------------------------

export interface PeriodRow { month: string; amount: string }
export interface BudgetRow { costCodeId: string; wbsItemId: string; description: string; amount: string; periods: PeriodRow[] }

const MONTH = /^\d{4}-(0[1-9]|1[0-2])$/;

/** Months "yyyy-MM" from <c>from</c> to <c>to</c> inclusive (empty when reversed or invalid; at most 120). */
export function monthsBetween(from: string, to: string): string[] {
  if (!MONTH.test(from) || !MONTH.test(to) || to < from) return [];
  const out: string[] = [];
  let [y, m] = from.split('-').map(Number);
  while (out.length < 120) {
    const k = `${y}-${String(m).padStart(2, '0')}`;
    out.push(k);
    if (k === to) break;
    m += 1;
    if (m > 12) { m = 1; y += 1; }
  }
  return out;
}

/** Spreads an amount evenly over months, rounded; the last month takes the remainder so the months add up to the amount. */
export function spreadEvenly(amount: number, months: string[], decimals = 0): BudgetPeriod[] {
  if (months.length === 0 || amount <= 0) return [];
  const f = 10 ** decimals;
  const each = Math.floor((amount / months.length) * f) / f;
  return months.map((month, i) => ({ month, amount: i === months.length - 1 ? Math.round((amount - each * (months.length - 1)) * f) / f : each }));
}

/** Checks the budget lines before saving (the server checks again): code, amount ≥ 0, (code, WBS) once, months valid / once / within the line. */
export function validateBudgetRows(rows: BudgetRow[]): string | null {
  const keys = new Set<string>();
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    const n = i + 1;
    if (!r.costCodeId) return `Dòng ${n}: chọn mã chi phí.`;
    const amount = parseNumber(r.amount);
    if (amount == null || amount < 0) return `Dòng ${n}: số tiền phải là số không âm.`;
    const key = `${r.costCodeId}|${r.wbsItemId}`;
    if (keys.has(key)) return `Dòng ${n}: mã chi phí và hạng mục WBS này đã có ở dòng khác.`;
    keys.add(key);
    const months = new Set<string>();
    let sum = 0;
    for (const p of r.periods) {
      if (!MONTH.test(p.month)) return `Dòng ${n}: tháng phân kỳ phải dạng yyyy-MM.`;
      if (months.has(p.month)) return `Dòng ${n}: tháng ${p.month} xuất hiện hai lần.`;
      months.add(p.month);
      const v = parseNumber(p.amount);
      if (v == null || v < 0) return `Dòng ${n}: số tiền tháng ${p.month} không hợp lệ.`;
      sum += v;
    }
    if (sum > amount + 1e-9) return `Dòng ${n}: tổng phân kỳ (${fmtMoney(sum)}) vượt số tiền dòng (${fmtMoney(amount)}).`;
  }
  return null;
}

/** Estimate to complete of a "remaining quantity × unit cost" forecast, rounded like the server (project currency, 0 decimals for VND). */
export function remainingQtyEtc(qty: number, unitCost: number, decimals = 0): number {
  const f = 10 ** decimals;
  return Math.round(qty * unitCost * f) / f;
}

function useCostCodes(enabled: boolean) {
  return useQuery({ queryKey: ['fin-cost-codes'], queryFn: financeLookupApi.costCodes, enabled, staleTime: 300_000 });
}
function useWbs(projectId: number, enabled: boolean) {
  return useQuery({ queryKey: ['wbs-progress', projectId], queryFn: () => constructionApi.progress(projectId), enabled, staleTime: 60_000 });
}

// ---- budget editor -----------------------------------------------------------------------------------------------------------

function PhasingEditor({ row, index, onChange }: { row: BudgetRow; index: number; onChange: (periods: PeriodRow[]) => void }) {
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const amount = parseNumber(row.amount) ?? 0;
  const phased = row.periods.reduce((s, p) => s + (parseNumber(p.amount) ?? 0), 0);
  const upd = (i: number, p: Partial<PeriodRow>) => onChange(row.periods.map((x, j) => (j === i ? { ...x, ...p } : x)));
  return (
    <fieldset className="space-y-2 rounded-lg border border-line bg-slate-50 p-3">
      <legend className="px-1 text-sm font-medium">Phân kỳ dòng {index + 1}</legend>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="Từ tháng"><Input type="month" value={from} onChange={e => setFrom(e.target.value)} /></Field>
        <Field label="Đến tháng"><Input type="month" value={to} onChange={e => setTo(e.target.value)} /></Field>
        <Button size="sm" variant="secondary" disabled={monthsBetween(from, to).length === 0 || amount <= 0}
          onClick={() => onChange(spreadEvenly(amount, monthsBetween(from, to)).map(p => ({ month: p.month, amount: String(p.amount) })))}>Chia đều</Button>
      </div>
      {row.periods.map((p, i) => (
        <div key={i} className="grid grid-cols-[10rem_1fr_2.5rem] items-center gap-2">
          <Input type="month" aria-label={`Tháng ${i + 1} của dòng ${index + 1}`} value={p.month} onChange={e => upd(i, { month: e.target.value })} />
          <Input aria-label={`Số tiền tháng ${i + 1} của dòng ${index + 1}`} inputMode="decimal" className="text-right" value={p.amount} onChange={e => upd(i, { amount: e.target.value })} />
          <IconButton label={`Xóa tháng ${i + 1} của dòng ${index + 1}`} onClick={() => onChange(row.periods.filter((_, j) => j !== i))}><Trash2 className="h-4 w-4" /></IconButton>
        </div>))}
      <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
        <Button variant="ghost" size="sm" icon={<Plus className="h-4 w-4" />} disabled={row.periods.length >= 120}
          onClick={() => onChange([...row.periods, { month: '', amount: '' }])}>Thêm tháng</Button>
        <span className={phased > amount ? 'font-medium text-danger' : 'text-ink-muted'}>Đã phân kỳ {fmtMoney(phased)} / {fmtMoney(amount)} · chưa phân kỳ {fmtMoney(Math.max(amount - phased, 0))}</span>
      </div>
    </fieldset>
  );
}

const toRows = (b: BudgetDetail): BudgetRow[] => b.lines.map(l => ({
  costCodeId: String(l.costCodeId), wbsItemId: l.wbsItemId ? String(l.wbsItemId) : '', description: l.description ?? '', amount: String(l.amount),
  periods: l.periods.map(p => ({ month: p.month, amount: String(p.amount) })),
}));
const emptyRow = (): BudgetRow => ({ costCodeId: '', wbsItemId: '', description: '', amount: '', periods: [] });

/** Budget lines by cost code × WBS item, each with an optional monthly phasing. Saving replaces all lines of the draft. */
export function BudgetEditor({ budget, open, onClose }: { budget: BudgetDetail; open: boolean; onClose: () => void }) {
  const codes = useCostCodes(open);
  const wbs = useWbs(budget.projectId, open);
  const a = useFinAction(onClose);
  const [rows, setRows] = useState<BudgetRow[]>([]);
  const [phasing, setPhasing] = useState<number | null>(null);
  useLayoutEffect(() => {
    if (!open) return;
    a.setErr(undefined);
    setPhasing(null);
    setRows(budget.lines.length ? toRows(budget) : [emptyRow()]);
  }, [open, budget]); // eslint-disable-line react-hooks/exhaustive-deps
  const upd = (i: number, p: Partial<BudgetRow>) => setRows(rows.map((x, j) => (j === i ? { ...x, ...p } : x)));
  const total = rows.reduce((s, r) => s + (parseNumber(r.amount) ?? 0), 0);
  const wbsItems = (wbs.data?.items ?? []).filter(w => w.status === 'ACTIVE' || rows.some(r => r.wbsItemId === String(w.id)));
  const save = () => {
    const used = rows.filter(r => r.costCodeId || r.amount || r.wbsItemId);
    const err = validateBudgetRows(used);
    if (err) return a.setErr(err);
    void a.run(() => budgetApi.update(budget.id, used.map(r => ({
      costCodeId: Number(r.costCodeId), wbsItemId: r.wbsItemId ? Number(r.wbsItemId) : null, description: r.description.trim() || null, amount: parseNumber(r.amount) ?? 0,
      periods: r.periods.map(p => ({ month: p.month, amount: parseNumber(p.amount) ?? 0 })).filter(p => p.amount > 0),
    })), budget.rowVersion), 'Đã lưu ngân sách.');
  };
  return (
    <Modal open={open} onClose={onClose} size="xl" title={`Ngân sách ${budget.budgetNo} (v${budget.versionNo})`}
      description="Ngân sách theo mã chi phí và hạng mục WBS, phân kỳ theo tháng (tùy chọn). Khi được duyệt, tổng ngân sách trở thành ngân sách của dự án."
      footer={<><span className="mr-auto text-sm">Tổng: <Money v={total} strong /></span><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={save}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-2">
        <div className="hidden gap-2 text-sm font-medium text-ink-muted lg:grid lg:grid-cols-[1fr_1fr_1fr_10rem_2.5rem_2.5rem]">
          <span>Mã chi phí</span><span>Hạng mục WBS</span><span>Diễn giải</span><span className="text-right">Số tiền</span><span /><span /></div>
        {rows.map((r, i) => (
          <div key={i} className="space-y-2">
            <div className="grid gap-2 lg:grid-cols-[1fr_1fr_1fr_10rem_2.5rem_2.5rem] lg:items-center">
              <Select aria-label={`Mã chi phí dòng ${i + 1}`} value={r.costCodeId} onChange={e => upd(i, { costCodeId: e.target.value })}>
                <option value="">Chọn mã chi phí…</option>{(codes.data ?? []).filter(c => c.isActive || String(c.id) === r.costCodeId).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select>
              <Select aria-label={`Hạng mục WBS dòng ${i + 1}`} value={r.wbsItemId} onChange={e => upd(i, { wbsItemId: e.target.value })}>
                <option value="">— Toàn dự án —</option>{wbsItems.map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select>
              <Input aria-label={`Diễn giải dòng ${i + 1}`} placeholder="Diễn giải" value={r.description} maxLength={500} onChange={e => upd(i, { description: e.target.value })} />
              <Input aria-label={`Số tiền dòng ${i + 1}`} inputMode="decimal" className="text-right" value={r.amount} onChange={e => upd(i, { amount: e.target.value })} />
              <IconButton label={`Phân kỳ dòng ${i + 1}${r.periods.length ? ` (${r.periods.length} tháng)` : ''}`} aria-expanded={phasing === i}
                onClick={() => setPhasing(phasing === i ? null : i)}><CalendarRange className={`h-4 w-4 ${r.periods.length ? 'text-primary' : ''}`} /></IconButton>
              <IconButton label={`Xóa dòng ${i + 1}`} onClick={() => { setRows(rows.filter((_, j) => j !== i)); setPhasing(null); }}><Trash2 className="h-4 w-4" /></IconButton>
            </div>
            {phasing === i && <PhasingEditor row={r} index={i} onChange={periods => upd(i, { periods })} />}
          </div>))}
        <Button variant="ghost" size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => setRows([...rows, emptyRow()])}>Thêm dòng</Button>
      </div>
    </Modal>
  );
}

// ---- from estimate / Excel ---------------------------------------------------------------------------------------------------

const DIRECT_COST = 'DIRECT_COST';
/** D4-01: the overhead line sent to the server – on a WBS item, allocated by direct cost, or (empty) on the project as a whole as before. */
export function overheadLine(lineCode: string, costCodeId: number, target: string) {
  return target === DIRECT_COST ? { lineCode: lineCode.trim(), costCodeId, allocation: DIRECT_COST as 'DIRECT_COST' }
    : target ? { lineCode: lineCode.trim(), costCodeId, wbsItemId: Number(target) } : { lineCode: lineCode.trim(), costCodeId };
}

export function BudgetFromEstimateDialog({ budget, open, onClose }: { budget: BudgetDetail; open: boolean; onClose: () => void }) {
  const estimates = useQuery({ queryKey: ['budget-estimates', budget.projectId], queryFn: () => budgetApi.estimates(budget.projectId), enabled: open });
  const codes = useCostCodes(open);
  const wbs = useWbs(budget.projectId, open);
  const a = useFinAction(onClose);
  const blank = { estimate: '', code: '', material: '', labor: '', equipment: '', other: '', ohLine: '', ohCode: '', ohWbs: '' };
  const [f, setF] = useState(blank);
  useLayoutEffect(() => { if (open) { setF(blank); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const id = (v: string) => (v ? Number(v) : null);
  const submit = () => {
    if (!f.estimate) return a.setErr('Chọn dự toán.');
    if (f.ohLine.trim() && !f.ohCode) return a.setErr('Chọn mã chi phí cho dòng chi phí chung.');
    void a.run(() => budgetApi.fromEstimate(budget.id, {
      estimateId: Number(f.estimate), defaultCostCodeId: id(f.code), rowVersion: budget.rowVersion,
      elementCostCodes: { material: id(f.material), labor: id(f.labor), equipment: id(f.equipment), other: id(f.other) },
      indirectLines: f.ohLine.trim() ? [overheadLine(f.ohLine, Number(f.ohCode), f.ohWbs)] : [],
    }), 'Đã lấy chi phí của dự toán vào ngân sách.');
  };
  // H-03: the cost code of each element of items priced by unit price analysis – only codes of that element (any code for "other")
  const elementSelect = (key: 'material' | 'labor' | 'equipment' | 'other', label: string, element: string | null) => (
    <Field label={label}>
      <Select aria-label={label} value={f[key]} onChange={e => setF({ ...f, [key]: e.target.value })}><option value="">— Không chọn —</option>
        {(codes.data ?? []).filter(c => c.isActive && (element === null || c.costElement === element)).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>);
  return (
    <Modal open={open} onClose={onClose} title="Lấy ngân sách từ dự toán"
      description="Chi phí trực tiếp của dự toán đã duyệt, gộp theo mã chi phí và hạng mục WBS của dòng BOQ; dòng có phân tích đơn giá được tách vật liệu / nhân công / máy theo mã chi phí của từng yếu tố. Thay toàn bộ dòng của bản nháp (kể cả phân kỳ). Lợi nhuận, VAT không đưa vào; chi phí chung chỉ đưa vào khi chọn dòng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Lấy vào ngân sách</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      {budget.lines.length > 0 && <Alert tone="warning" className="mb-3">Bản nháp đang có {budget.lines.length} dòng – sẽ được thay thế.</Alert>}
      <div className="space-y-4">
        <Field label="Dự toán đã duyệt" required hint={estimates.data?.length === 0 ? 'Dự án chưa có dự toán được duyệt.' : undefined}>
          <Select value={f.estimate} onChange={e => setF({ ...f, estimate: e.target.value })}><option value="">Chọn…</option>
            {(estimates.data ?? []).map(x => <option key={x.id} value={x.id}>{x.estimateNo} · v{x.versionNo} · {fmtMoney(x.directCost)}{x.approvedAt ? ` · duyệt ${fmtDate(x.approvedAt)}` : ''}</option>)}</Select></Field>
        <Field label="Mã chi phí cho dòng chưa gắn mã" hint="Bỏ trống: nếu dự toán có dòng chưa gắn mã chi phí, hệ thống sẽ báo số tiền cần gắn mã.">
          <Select value={f.code} onChange={e => setF({ ...f, code: e.target.value })}><option value="">— Không dùng —</option>
            {(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>
        <fieldset className="space-y-3 rounded-md border p-3">
          <legend className="px-1 text-sm font-medium">Mã chi phí theo yếu tố (dòng có phân tích đơn giá)</legend>
          <p className="text-xs text-muted-foreground">Bắt buộc với yếu tố có trong dự toán, trừ khi mã của dòng BOQ đã thuộc đúng yếu tố đó.</p>
          <div className="grid gap-3 sm:grid-cols-2">
            {elementSelect('material', 'Vật liệu', 'MATERIAL')}
            {elementSelect('labor', 'Nhân công', 'LABOR')}
            {elementSelect('equipment', 'Máy thi công', 'EQUIPMENT')}
            {elementSelect('other', 'Khác', null)}
          </div>
        </fieldset>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Dòng chi phí chung của dự toán (tùy chọn)" hint="Mã dòng trong bảng tổng hợp kinh phí, ví dụ C.">
            <Input value={f.ohLine} maxLength={20} onChange={e => setF({ ...f, ohLine: e.target.value })} /></Field>
          <Field label="Mã chi phí cho chi phí chung">
            <Select aria-label="Mã chi phí cho chi phí chung" value={f.ohCode} onChange={e => setF({ ...f, ohCode: e.target.value })}><option value="">— Không dùng —</option>
              {(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>
          <Field label="Chi phí chung vào hạng mục WBS" className="sm:col-span-2" hint="Mặc định đưa vào toàn dự án như trước; có thể chọn một hạng mục WBS hoặc phân bổ theo tỷ lệ chi phí trực tiếp của từng hạng mục.">
            <Select aria-label="Chi phí chung vào hạng mục WBS" value={f.ohWbs} onChange={e => setF({ ...f, ohWbs: e.target.value })}>
              <option value="">— Toàn dự án (không gắn WBS) —</option>
              <option value={DIRECT_COST}>Phân bổ theo chi phí trực tiếp của các hạng mục WBS</option>
              {(wbs.data?.items ?? []).filter(w => w.status === 'ACTIVE').map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        </div>
      </div>
    </Modal>
  );
}

export function BudgetImportDialog({ budget, open, onClose }: { budget: BudgetDetail; open: boolean; onClose: () => void }) {
  const a = useFinAction(onClose);
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<BudgetImportResult | null>(null);
  const [checking, setChecking] = useState(false);
  useLayoutEffect(() => { if (open) { setFile(null); setPreview(null); a.setErr(undefined); } }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const check = async () => {
    if (!file) return a.setErr('Chọn tệp Excel hoặc CSV.');
    setChecking(true); a.setErr(undefined);
    try { setPreview(await budgetApi.importExcel(budget.id, file, false, budget.rowVersion)); }
    catch (e) { a.setErr(e instanceof Error ? e.message : String(e)); } finally { setChecking(false); }
  };
  const ok = preview && preview.errors.length === 0 && preview.lines > 0;
  return (
    <Modal open={open} onClose={onClose} size="lg" title="Nhập ngân sách từ Excel"
      description="Dùng tệp xuất Excel làm mẫu: cột “Mã chi phí”, “Số tiền” bắt buộc; “Mã WBS”, “Diễn giải” tùy chọn; mỗi cột dạng yyyy-MM là phân kỳ của tháng đó. Tệp thay toàn bộ dòng của bản nháp; có lỗi thì không ghi dòng nào."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button>
        {ok ? <Button loading={a.busy} onClick={() => void a.run(() => budgetApi.importExcel(budget.id, file!, true, budget.rowVersion), 'Đã nhập ngân sách từ Excel.')}>Ghi vào ngân sách</Button>
          : <Button loading={checking} onClick={() => void check()}>Kiểm tra tệp</Button>}</>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <Field label="Tệp (.xlsx, .xls, .csv – tối đa 3.000 dòng)" required>
        <Input type="file" accept=".xlsx,.xls,.csv" onChange={e => { setFile(e.target.files?.[0] ?? null); setPreview(null); }} />
      </Field>
      {preview && (
        <div className="mt-4 space-y-3" aria-live="polite">
          <p className="text-sm">Kết quả kiểm tra: <strong>{preview.lines}</strong> dòng hợp lệ · tổng <strong>{fmtMoney(preview.total)}</strong> · {preview.phasedLines} dòng có phân kỳ.</p>
          {preview.errors.length > 0
            ? <Alert tone="danger">Có {preview.errors.length} lỗi – sửa tệp rồi kiểm tra lại.
                <ul className="mt-2 max-h-56 list-disc space-y-0.5 overflow-y-auto pl-5">{preview.errors.map((e, i) => <li key={i}>Dòng {e.row}: {e.message}</li>)}</ul></Alert>
            : preview.lines === 0 ? <Alert tone="warning">Tệp không có dòng ngân sách nào.</Alert>
              : <Alert tone="success">Tệp hợp lệ – bấm “Ghi vào ngân sách” để thay các dòng của bản nháp.</Alert>}
        </div>)}
    </Modal>
  );
}

// ---- forecast ----------------------------------------------------------------------------------------------------------------

export function ForecastDialog({ projectId, open, onClose, costCodeId, wbsItemId = null }: {
  projectId: number; open: boolean; onClose: () => void; costCodeId: number | null; wbsItemId?: number | null;
}) {
  const codes = useCostCodes(open);
  const wbs = useWbs(projectId, open);
  const a = useFinAction(onClose);
  const [f, setF] = useState({ code: '', wbs: '', method: 'MANUAL' as ForecastMethod, etc: '', qty: '', unit: '', note: '' });
  useLayoutEffect(() => {
    if (!open) return;
    setF({ code: costCodeId ? String(costCodeId) : '', wbs: wbsItemId ? String(wbsItemId) : '', method: 'MANUAL', etc: '', qty: '', unit: '', note: '' });
    a.setErr(undefined);
  }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const qty = parseNumber(f.qty), unit = parseNumber(f.unit);
  const submit = () => {
    if (!f.code) return a.setErr('Chọn mã chi phí.');
    let etc = parseNumber(f.etc);
    if (f.method === 'REMAINING_QTY') {
      if (qty == null || qty < 0 || unit == null || unit < 0) return a.setErr('Khối lượng còn lại và đơn giá phải là số không âm.');
      etc = remainingQtyEtc(qty, unit);
    } else if (etc == null || etc < 0) return a.setErr('Chi phí còn lại phải là số không âm.');
    void a.run(() => budgetApi.addForecast(projectId, {
      costCodeId: Number(f.code), wbsItemId: f.wbs ? Number(f.wbs) : null, estimateToComplete: etc!, note: f.note.trim() || null, method: f.method,
      remainingQuantity: f.method === 'REMAINING_QTY' ? qty : null, unitCost: f.method === 'REMAINING_QTY' ? unit : null,
    }), 'Đã cập nhật dự báo.');
  };
  return (
    <Modal open={open} onClose={onClose} size="sm" title="Dự báo chi phí còn lại"
      description="EAC = chi phí thực hiện + chi phí dự kiến còn lại (ETC). Mỗi ngày một giá trị cho mỗi mã chi phí / hạng mục WBS; dự báo thay cho phương pháp EAC của dự án ở dòng đó."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={a.busy} onClick={submit}>Lưu</Button></>}>
      {a.err && <Alert tone="danger" className="mb-3">{a.err}</Alert>}
      <div className="space-y-4">
        <Field label="Mã chi phí" required><Select value={f.code} onChange={e => setF({ ...f, code: e.target.value })}><option value="">Chọn…</option>
          {(codes.data ?? []).filter(c => c.isActive).map(c => <option key={c.id} value={c.id}>{c.costCode} – {c.costName}</option>)}</Select></Field>
        <Field label="Hạng mục WBS" hint="Bỏ trống: dự báo cho phần chi phí của mã chưa phân bổ WBS (như trước đây)."><Select value={f.wbs} onChange={e => setF({ ...f, wbs: e.target.value })}>
          <option value="">— Không theo WBS —</option>{(wbs.data?.items ?? []).filter(w => w.status === 'ACTIVE').map(w => <option key={w.id} value={w.id}>{w.wbsCode} – {w.wbsName}</option>)}</Select></Field>
        <Field label="Cách dự báo"><Select value={f.method} onChange={e => setF({ ...f, method: e.target.value as ForecastMethod })}>
          {Object.entries(forecastMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        {f.method === 'MANUAL'
          ? <Field label="Chi phí dự kiến còn lại (ETC)" required><Input inputMode="decimal" value={f.etc} onChange={e => setF({ ...f, etc: e.target.value })} /></Field>
          : <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Khối lượng còn lại" required><Input inputMode="decimal" value={f.qty} onChange={e => setF({ ...f, qty: e.target.value })} /></Field>
              <Field label="Đơn giá" required><Input inputMode="decimal" value={f.unit} onChange={e => setF({ ...f, unit: e.target.value })} /></Field>
              <p className="text-sm text-ink-muted sm:col-span-2" aria-live="polite">ETC = {qty != null && unit != null ? fmtMoney(remainingQtyEtc(qty, unit)) : '—'}</p>
            </div>}
        <Field label="Ghi chú"><Textarea value={f.note} maxLength={1000} onChange={e => setF({ ...f, note: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}

// ---- cost control ------------------------------------------------------------------------------------------------------------

const rowTitle = (r: CostControlRow) => `${r.wbsItemId ? `${r.wbsCode} – ${r.wbsName}` : 'Chưa phân bổ WBS'} / ${r.costCodeId ? r.costCode : 'chưa gán mã'}`;

function EntriesDialog({ projectId, row, onClose }: { projectId: number; row: CostControlRow | null; onClose: () => void }) {
  const q = useQuery({ queryKey: ['cost-control-entries', projectId, row?.wbsItemId ?? 0, row?.costCodeId ?? 0],
    queryFn: () => costControlApi.entries(projectId, row!.wbsItemId, row!.costCodeId), enabled: row != null });
  return (
    <Modal open={row != null} onClose={onClose} size="xl" title={row ? `Chứng từ – ${rowTitle(row)}` : ''}
      description="Các bút toán chi phí (sau phân bổ) tạo nên ô này. Tối đa 500 dòng mới nhất."
      footer={<Button variant="secondary" onClick={onClose}>Đóng</Button>}>
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (q.data ?? []).length === 0 ? <EmptyState title="Chưa có chi phí" /> : (
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Chứng từ chi phí</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            {['Ngày', 'Giai đoạn', 'Chứng từ', 'Đối tác', 'Cách tính', 'Số tiền'].map((h, i) => <th key={h} scope="col" className={`px-3 py-2 ${i === 5 ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
          <tbody>{q.data!.map(e => (
            <tr key={`${e.entryId}-${e.basis}`} className="border-t border-line">
              <td className="px-3 py-2">{fmtDate(e.entryDate)}</td>
              <td className="px-3 py-2">{e.stage === 'COMMITTED' ? 'Cam kết' : 'Thực hiện'}</td>
              <td className="px-3 py-2"><span className="font-medium">{ledgerSource[e.sourceType] ?? e.sourceType} {e.sourceNo ?? `#${e.sourceId}`}</span>
                {e.description && <span className="block text-xs text-ink-muted">{e.description}</span>}</td>
              <td className="px-3 py-2">{e.partnerName ?? '—'}</td>
              <td className="px-3 py-2">{e.basis === 'OWN' ? 'Phân bổ riêng' : e.basis === 'CONTRACT' ? 'Theo hợp đồng' : e.basis === 'DOCUMENT' ? 'WBS trên chứng từ' : 'Chưa phân bổ'}</td>
              <td className="px-3 py-2 text-right"><Money v={e.amount} /></td>
            </tr>))}</tbody>
        </table></div>)}
    </Modal>
  );
}

/**
 * Cost control by WBS × cost code: budget, commitment, actual, estimate to complete and at completion (by forecast or the project's EAC method), variance,
 * earned value / CPI from WBS progress, and planned vs actual by month. A row opens the documents behind it (ledger readers).
 */
export function ProjectCostControlCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['cost-control', projectId], queryFn: () => costControlApi.get(projectId) });
  const policy = useQuery({ queryKey: ['cost-policy', projectId], queryFn: () => costAllocationApi.policy(projectId) });
  const canManage = useCan(P.fin.budgetManage);
  const canLedger = useCan(P.fin.ledgerView);
  const pol = useFinAction();
  const [view, setView] = useState<CostControlRow | null>(null);
  const [forecast, setForecast] = useState<CostControlRow | null>(null);
  const [onlyOver, setOnlyOver] = useState(false);
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const c = q.data;
  const p = policy.data;
  const save = (patch: { eacMethod?: EacMethod; budgetOverrunRule?: BudgetOverrunRule }) => p &&
    void pol.run(() => costAllocationApi.savePolicy(projectId, { missingWbsRule: p.missingWbsRule, rowVersion: p.rowVersion, ...patch }), 'Đã cập nhật chính sách.');
  const rows = onlyOver ? c.rows.filter(r => r.overBudget) : c.rows;
  return (
    <Card>
      <CardHeader title={`Kiểm soát chi phí theo WBS × mã chi phí${c.budgetNo ? ` (ngân sách ${c.budgetNo})` : ''}`}
        actions={c.budgetOverrunRule !== 'NONE' && <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="h-4 w-4" checked={onlyOver} onChange={e => setOnlyOver(e.target.checked)} />Chỉ dòng vượt ngân sách</label>} />
      <CardBody className="space-y-3">
        {pol.err && <Alert tone="danger">{pol.err}</Alert>}
        <div className="grid gap-3 md:grid-cols-2">
          <Field label="Cách tính dự báo hoàn thành (EAC) khi chưa có dự báo">
            <Select value={c.eacMethod} disabled={!canManage || pol.busy || !p} onChange={e => save({ eacMethod: e.target.value as EacMethod })}>
              {Object.entries(eacMethod).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
          <Field label="Khi vượt ngân sách" hint={c.budgetOverrunRule === 'BLOCK' ? 'Đơn hàng, hợp đồng, phát sinh… làm cam kết của mã chi phí hoặc của dự án vượt ngân sách hiện hành sẽ không được duyệt.' : undefined}>
            <Select value={c.budgetOverrunRule} disabled={!canManage || pol.busy || !p} onChange={e => save({ budgetOverrunRule: e.target.value as BudgetOverrunRule })}>
              {Object.entries(budgetOverrunRule).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</Select></Field>
        </div>
        {!c.budgetId && <Alert tone="warning">Dự án chưa có ngân sách được duyệt – chênh lệch được tính so với 0.</Alert>}
        {c.overBudgetRows > 0 && (
          <Alert tone="warning"><span className="inline-flex items-center gap-1"><AlertTriangle className="h-4 w-4" aria-hidden />
            {c.overBudgetRows} dòng có dự báo hoàn thành hoặc cam kết vượt ngân sách.</span></Alert>)}
        <dl className="grid gap-3 text-sm sm:grid-cols-3 lg:grid-cols-6">
          {([['Ngân sách', c.budget], ['Cam kết', c.committed], ['Thực hiện', c.incurred], ['Còn lại (ETC)', c.estimateToComplete], ['Dự báo hoàn thành (EAC)', c.estimateAtCompletion], ['Chênh lệch', c.variance]] as const).map(([l, v]) => (
            <div key={l}><dt className="text-ink-muted">{l}</dt><dd className={`font-semibold tabular-nums ${l === 'Chênh lệch' && v < 0 ? 'text-danger' : ''}`}>{fmtMoney(v, c.currencyCode)}</dd></div>))}
        </dl>
      </CardBody>
      {rows.length === 0 ? <EmptyState title={onlyOver ? 'Không có dòng vượt ngân sách' : 'Chưa có ngân sách hoặc chi phí'} /> : (
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Kiểm soát chi phí theo hạng mục WBS và mã chi phí</caption>
          <thead className="bg-slate-50 text-left text-ink-muted"><tr>
            {['Hạng mục WBS', 'Mã chi phí', 'Ngân sách', 'Cam kết', 'Thực hiện', 'Tiến độ / CPI', 'Còn lại (ETC)', 'EAC', 'Chênh lệch', ''].map((h, i) =>
              <th key={i} scope="col" className={`px-3 py-2 ${i >= 2 && i <= 8 ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
          <tbody>{rows.map(r => (
            <tr key={`${r.wbsItemId ?? 0}-${r.costCodeId ?? 0}`} className={`border-t border-line ${r.overBudget ? 'bg-danger-soft/40' : ''}`}>
              <td className="px-3 py-2">{r.wbsItemId ? `${r.wbsCode} – ${r.wbsName}` : <span className="text-amber-800">Chưa phân bổ WBS</span>}</td>
              <td className="px-3 py-2">{r.costCodeId ? `${r.costCode} – ${r.costName}` : <span className="text-ink-muted">Chưa gán mã</span>}</td>
              <td className="px-3 py-2 text-right"><Money v={r.budget} /></td>
              <td className="px-3 py-2 text-right"><Money v={r.committed} /></td>
              <td className="px-3 py-2 text-right"><Money v={r.incurred} /></td>
              <td className="px-3 py-2 text-right tabular-nums">{r.progressPercent != null && r.wbsItemId ? `${r.progressPercent}%` : '—'}{r.cpi != null && <span className="block text-xs text-ink-muted">CPI {r.cpi.toFixed(2)}</span>}</td>
              <td className="px-3 py-2 text-right"><Money v={r.estimateToComplete} /></td>
              <td className="px-3 py-2 text-right"><Money v={r.estimateAtCompletion} /><span className="block"><LabelBadge map={eacBasis} status={r.eacBasis} /></span></td>
              <td className={`px-3 py-2 text-right ${r.variance < 0 ? 'text-danger' : ''}`}><Money v={r.variance} />
                {r.overBudget && <span className="mt-0.5 flex items-center justify-end gap-1 text-xs font-medium text-danger"><AlertTriangle className="h-3.5 w-3.5" aria-hidden />Vượt ngân sách</span>}</td>
              <td className="px-3 py-2 text-right"><div className="flex justify-end gap-1">
                {canManage && r.costCodeId && <Button size="sm" variant="ghost" onClick={() => setForecast(r)} aria-label={`Dự báo ${rowTitle(r)}`}>Dự báo</Button>}
                {canLedger && <IconButton label={`Chứng từ ${rowTitle(r)}`} onClick={() => setView(r)}><ListTree className="h-4 w-4" /></IconButton>}</div></td>
            </tr>))}</tbody>
          <tfoot><tr className="border-t border-line font-semibold"><td colSpan={2} className="px-3 py-2 text-right">Tổng</td>
            <td className="px-3 py-2 text-right"><Money v={c.budget} /></td><td className="px-3 py-2 text-right"><Money v={c.committed} /></td>
            <td className="px-3 py-2 text-right"><Money v={c.incurred} /></td><td />
            <td className="px-3 py-2 text-right"><Money v={c.estimateToComplete} /></td><td className="px-3 py-2 text-right"><Money v={c.estimateAtCompletion} /></td>
            <td className={`px-3 py-2 text-right ${c.variance < 0 ? 'text-danger' : ''}`}><Money v={c.variance} /></td><td /></tr></tfoot>
        </table></div>)}
      {c.months.length > 0 && (
        <CardBody>
          <h3 className="mb-2 text-sm font-medium">Kế hoạch – thực hiện theo tháng{c.unphasedBudget > 0 && <Badge className="ml-2">Chưa phân kỳ {fmtMoney(c.unphasedBudget)}</Badge>}</h3>
          <div className="overflow-x-auto"><table className="w-full text-sm">
            <caption className="sr-only">Ngân sách phân kỳ và chi phí thực hiện theo tháng</caption>
            <thead className="bg-slate-50 text-left text-ink-muted"><tr>
              {['Tháng', 'Kế hoạch', 'Thực hiện', 'Lũy kế kế hoạch', 'Lũy kế thực hiện', 'Chênh lệch lũy kế'].map((h, i) => <th key={h} scope="col" className={`px-3 py-2 ${i ? 'text-right' : ''}`}>{h}</th>)}</tr></thead>
            <tbody>{c.months.map(m => (
              <tr key={m.month} className="border-t border-line">
                <td className="px-3 py-2">{m.month.slice(5)}/{m.month.slice(0, 4)}</td>
                <td className="px-3 py-2 text-right"><Money v={m.planned} /></td><td className="px-3 py-2 text-right"><Money v={m.incurred} /></td>
                <td className="px-3 py-2 text-right"><Money v={m.cumulativePlanned} /></td><td className="px-3 py-2 text-right"><Money v={m.cumulativeIncurred} /></td>
                <td className={`px-3 py-2 text-right ${m.cumulativeIncurred > m.cumulativePlanned ? 'text-danger' : ''}`}><Money v={m.cumulativePlanned - m.cumulativeIncurred} /></td>
              </tr>))}</tbody>
          </table></div>
        </CardBody>)}
      <EntriesDialog projectId={projectId} row={view} onClose={() => setView(null)} />
      <ForecastDialog projectId={projectId} open={forecast != null} costCodeId={forecast?.costCodeId ?? null} wbsItemId={forecast?.wbsItemId ?? null} onClose={() => setForecast(null)} />
    </Card>
  );
}
