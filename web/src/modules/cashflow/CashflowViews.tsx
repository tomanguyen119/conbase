import { useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bar, CartesianGrid, ComposedChart, Legend, Line, ReferenceLine, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { BarChart3, Plus, Table2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Textarea, cx, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { cashflowApi } from '../../services/cashflowApi';
import { HttpError } from '../../services/http';
import type {
  AdjustmentInput, AdjustmentType, CashflowForecast, CashflowItem, CashflowLine, CashflowScenario, DataGap, Direction, Grain, WorkingCapital,
} from '../../types/cashflow';
import { P } from '../../types/permissions';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, parseNumber } from '../../utils/format';
import { adjustmentLabel, agingLabel, categoryLabel, chartRows, dataTypeLabel, describeAdjustment, grainLabel, itemCategories } from './labels';

// Categorical slots 1–2 of the validated analytics palette (blue, orange) for "thu" / "chi"; the balance line wears the ink colour.
const IN_COLOR = '#2563eb', OUT_COLOR = '#f47230', BALANCE_COLOR = '#172033';
const axis = { fontSize: 12, fill: '#64748B' };
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

export function DataTypeBadge({ t }: { t: CashflowLine['dataType'] }) {
  const d = dataTypeLabel[t];
  return <span title={d.hint}><Badge tone={d.tone}>{d.label}</Badge></span>;
}

export function DataGaps({ gaps }: { gaps: DataGap[] }) {
  if (gaps.length === 0) return null;
  const tone = (s: DataGap['severity']) => (s === 'CRITICAL' ? 'danger' : s === 'WARNING' ? 'warning' : 'info');
  return (
    <Card>
      <CardHeader title="Thiếu dữ liệu & giới hạn của dự báo" subtitle="Hệ thống không tự điền số khi thiếu dữ liệu – các mục dưới đây làm giảm độ tin cậy." />
      <ul className="divide-y divide-line text-sm" data-testid="data-gaps">
        {gaps.map(g => (
          <li key={g.code} className="flex flex-wrap items-start gap-2 px-4 py-2.5 sm:px-5">
            <Badge tone={tone(g.severity)}>{g.severity === 'CRITICAL' ? 'Nghiêm trọng' : g.severity === 'WARNING' ? 'Cảnh báo' : 'Lưu ý'}</Badge>
            <span className="min-w-0 flex-1">{g.message}</span>
            {(g.count > 1 || g.amount > 0) && <span className="whitespace-nowrap text-xs text-ink-muted">{g.count} mục{g.amount > 0 ? ` · ${fmtMoney(g.amount)}` : ''}</span>}
          </li>))}
      </ul>
    </Card>
  );
}

function Tile({ label, value, hint, danger }: { label: string; value: string; hint?: string; danger?: boolean }) {
  return (
    <div className="rounded-card border border-line bg-surface p-3 shadow-card">
      <p className="text-xs text-ink-muted">{label}</p>
      <p className={cx('mt-0.5 text-lg font-semibold tabular-nums', danger && 'text-danger')}>{value}</p>
      {hint && <p className="text-xs text-ink-muted">{hint}</p>}
    </div>
  );
}

/** Opening / in / out / net / closing / minimum / funding gap – the seven figures the CFO asks for. */
export function ForecastSummary({ f }: { f: CashflowForecast }) {
  const c = f.currencyCode;
  return (
    <div className="grid grid-cols-2 gap-3 md:grid-cols-4" data-testid="cf-summary">
      <Tile label={f.scope === 'PROJECT' ? 'Tiền của dự án (đã thu − đã chi)' : 'Số dư đầu kỳ'} value={f.openingBalance == null ? 'Chưa xác định' : fmtMoney(f.openingBalance, c)}
        hint={f.openingBalance == null ? 'Chưa có tài khoản ngân hàng/quỹ' : `ngày ${fmtDate(f.from)}`} danger={f.openingBalance == null} />
      <Tile label="Tiền thu" value={fmtMoney(f.totalIn, c)} />
      <Tile label="Tiền chi" value={fmtMoney(f.totalOut, c)} />
      <Tile label="Dòng tiền thuần" value={fmtMoney(f.net, c)} danger={f.net < 0} />
      <Tile label="Số dư cuối kỳ" value={fmtMoney(f.closingBalance, c)} hint={`ngày ${fmtDate(f.to)}`} danger={(f.closingBalance ?? 0) < 0} />
      <Tile label="Mức tiền tối thiểu" value={fmtMoney(f.minimumCash, c)} hint={f.scope === 'PROJECT' ? 'Dự án: giữ không âm' : 'Tổng mức tối thiểu các tài khoản'} />
      <Tile label="Thiếu hụt vốn (funding gap)" value={f.fundingGap == null ? 'Không tính được' : fmtMoney(f.fundingGap, c)}
        hint={f.firstShortfallDate ? `Thiếu từ ${fmtDate(f.firstShortfallDate)}` : f.fundingGap == null ? 'Thiếu số dư đầu kỳ' : 'Không thiếu trong kỳ'}
        danger={(f.fundingGap ?? 0) > 0} />
    </div>
  );
}

export function ForecastChart({ f }: { f: CashflowForecast }) {
  const [asTable, setAsTable] = useState(false);
  const rows = chartRows(f.periods);
  const c = f.currencyCode;
  return (
    <Card>
      <CardHeader title={`Dòng tiền theo ${grainLabel[f.grain].toLowerCase()}`} subtitle="Cột: tiền thu, tiền chi; đường: số dư cuối kỳ. Đường đứt nét: mức tối thiểu."
        actions={<button type="button" onClick={() => setAsTable(v => !v)} aria-pressed={asTable}
          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-ink-muted hover:bg-slate-100 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
          {asTable ? <><BarChart3 className="h-3.5 w-3.5" aria-hidden />Xem biểu đồ</> : <><Table2 className="h-3.5 w-3.5" aria-hidden />Xem dạng bảng</>}</button>} />
      <CardBody>
        {asTable || f.periods.length === 0 ? <PeriodTable f={f} /> : (
          <div style={{ height: 300 }} role="img" aria-label={`Biểu đồ dòng tiền ${f.periods.length} kỳ, tổng thu ${fmtMoney(f.totalIn, c)}, tổng chi ${fmtMoney(f.totalOut, c)}`}>
            <ResponsiveContainer width="100%" height="100%">
              <ComposedChart data={rows} margin={{ top: 8, right: 12, left: 4, bottom: 0 }} barGap={2}>
                <CartesianGrid stroke="#E2E8F0" vertical={false} />
                <XAxis dataKey="name" tick={axis} axisLine={false} tickLine={false} minTickGap={8} />
                <YAxis tick={axis} axisLine={false} tickLine={false} tickFormatter={v => fmtCompactMoney(Number(v))} width={64} />
                <Tooltip formatter={(v: number, n: string) => [fmtMoney(v, c), n]} contentStyle={{ borderRadius: 8, borderColor: '#E2E8F0', fontSize: 12 }} />
                <Legend wrapperStyle={{ fontSize: 12 }} />
                {f.openingBalance != null && <ReferenceLine y={f.minimumCash} stroke="#DC2626" strokeDasharray="4 4" />}
                <ReferenceLine y={0} stroke="#94A3B8" />
                <Bar dataKey="in" name="Tiền thu" fill={IN_COLOR} radius={[4, 4, 0, 0]} maxBarSize={32} isAnimationActive={false} />
                <Bar dataKey="out" name="Tiền chi" fill={OUT_COLOR} radius={[4, 4, 0, 0]} maxBarSize={32} isAnimationActive={false} />
                {f.openingBalance != null && <Line dataKey="closing" name="Số dư cuối kỳ" stroke={BALANCE_COLOR} strokeWidth={2} dot={{ r: 3 }} isAnimationActive={false} />}
              </ComposedChart>
            </ResponsiveContainer>
          </div>)}
      </CardBody>
    </Card>
  );
}

export function PeriodTable({ f }: { f: CashflowForecast }) {
  const c = f.currencyCode;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid="cf-periods">
        <caption className="sr-only">Dòng tiền theo kỳ</caption>
        <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted">
          <tr>{['Kỳ', 'Đầu kỳ', 'Thu', 'Chi', 'Thuần', 'Cuối kỳ', 'Thấp nhất', 'Thiếu hụt'].map((h, i) => <th key={h} scope="col" className={cx('whitespace-nowrap px-3 py-2', i > 0 && 'text-right')}>{h}</th>)}</tr>
        </thead>
        <tbody className="divide-y divide-line">
          {f.periods.map(p => (
            <tr key={p.start}>
              <th scope="row" className="whitespace-nowrap px-3 py-2 text-left font-medium">{p.label}</th>
              <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.opening, c)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.cashIn, c)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(p.cashOut, c)}</td>
              <td className={cx('px-3 py-2 text-right tabular-nums', p.net < 0 && 'text-danger')}>{fmtMoney(p.net, c)}</td>
              <td className={cx('px-3 py-2 text-right tabular-nums', p.closing < 0 && 'text-danger')}>{fmtMoney(p.closing, c)}</td>
              <td className="px-3 py-2 text-right tabular-nums" title={fmtDate(p.lowestDate)}>{fmtMoney(p.lowestBalance, c)}</td>
              <td className={cx('px-3 py-2 text-right tabular-nums', (p.fundingGap ?? 0) > 0 && 'font-semibold text-danger')}>{p.fundingGap == null ? '—' : fmtMoney(p.fundingGap, c)}</td>
            </tr>))}
        </tbody>
      </table>
      {f.openingBalance == null && <p className="mt-2 text-xs text-ink-muted">Số dư tính từ 0 vì chưa có số dư đầu kỳ – chỉ dùng để xem chênh lệch thu/chi, không phải số dư thật.</p>}
    </div>
  );
}

function LineList({ lines, currency, empty }: { lines: CashflowLine[]; currency: string; empty: string }) {
  if (lines.length === 0) return <p className="px-4 py-3 text-sm text-ink-muted sm:px-5">{empty}</p>;
  return (
    <ul className="divide-y divide-line text-sm">
      {lines.map((l, i) => (
        <li key={`${l.sourceType}-${l.sourceId}-${l.date}-${i}`} className="grid grid-cols-[auto_1fr_auto] items-start gap-x-3 gap-y-0.5 px-4 py-2 sm:px-5" data-testid="cf-line">
          <span className="w-20 whitespace-nowrap text-xs text-ink-muted">{l.date ? fmtDate(l.date) : 'Chưa có ngày'}</span>
          <span className="min-w-0">
            <span className="flex flex-wrap items-center gap-1.5"><DataTypeBadge t={l.dataType} /><span className="font-medium">{categoryLabel[l.category] ?? l.category}</span>
              {l.projectCode && <Badge>{l.projectCode}</Badge>}</span>
            <span className="block text-xs text-ink-muted">{l.description}{l.counterparty ? ` · ${l.counterparty}` : ''} · nguồn {l.sourceRef}</span>
          </span>
          <span className={cx('whitespace-nowrap text-right font-medium tabular-nums', l.direction === 'OUT' && 'text-danger')}>{l.direction === 'OUT' ? '−' : '+'}{fmtMoney(l.amount, currency)}</span>
        </li>))}
    </ul>
  );
}

export function ForecastDetails({ f }: { f: CashflowForecast }) {
  const [dir, setDir] = useState<'' | Direction>('');
  const lines = f.lines.filter(l => !dir || l.direction === dir);
  return (
    <div className="grid gap-4 xl:grid-cols-3">
      <Card className="xl:col-span-2">
        <CardHeader title="Các khoản thu/chi dự kiến" subtitle="Mỗi khoản ghi rõ loại dữ liệu và chứng từ nguồn."
          actions={<Select aria-label="Lọc chiều" value={dir} onChange={e => setDir(e.target.value as typeof dir)} className="w-auto">
            <option value="">Tất cả</option><option value="IN">Tiền thu</option><option value="OUT">Tiền chi</option></Select>} />
        <div className="max-h-[480px] overflow-y-auto"><LineList lines={lines} currency={f.currencyCode} empty="Không có khoản nào trong kỳ." /></div>
        {f.linesTruncated && <p className="px-4 py-2 text-xs text-ink-muted sm:px-5">Chỉ hiển thị các khoản đầu tiên – hãy rút ngắn kỳ dự báo để xem đầy đủ.</p>}
      </Card>
      <div className="space-y-4">
        <Card>
          <CardHeader title="Theo nhóm" subtitle="Tách theo loại dữ liệu" />
          <ul className="divide-y divide-line text-sm">
            {f.categories.map(c => (
              <li key={c.direction + c.category} className="px-4 py-2 sm:px-5">
                <div className="flex justify-between gap-2"><span>{c.direction === 'IN' ? 'Thu' : 'Chi'} · {categoryLabel[c.category] ?? c.category}</span>
                  <span className="font-medium tabular-nums">{fmtMoney(c.amount, f.currencyCode)}</span></div>
                <p className="text-xs text-ink-muted">Thực tế {fmtCompactMoney(c.actual)} · đã xác nhận {fmtCompactMoney(c.userConfirmed)} · dự báo {fmtCompactMoney(c.forecast)}{c.scenario ? ` · kịch bản ${fmtCompactMoney(c.scenario)}` : ''}</p>
              </li>))}
            {f.categories.length === 0 && <li className="px-4 py-3 text-ink-muted sm:px-5">Chưa có dữ liệu.</li>}
          </ul>
        </Card>
        <Card>
          <CardHeader title="Chưa xếp được vào kỳ" subtitle={`Thu ${fmtMoney(f.unscheduledIn, f.currencyCode)} · chi ${fmtMoney(f.unscheduledOut, f.currencyCode)} – không tính vào số dư từng kỳ`} />
          <div className="max-h-64 overflow-y-auto"><LineList lines={f.unscheduled} currency={f.currencyCode} empty="Mọi khoản đều có ngày." /></div>
          <p className="px-4 pb-3 text-xs text-ink-muted sm:px-5">Sau kỳ dự báo: thu {fmtMoney(f.afterHorizonIn, f.currencyCode)}, chi {fmtMoney(f.afterHorizonOut, f.currencyCode)}. Tỷ lệ giá trị đã có ngày: {f.scheduledSharePct}%.</p>
        </Card>
      </div>
    </div>
  );
}

export function ForecastControls({ grain, horizon, onGrain, onHorizon, scenarios, scenarioId, onScenario }: {
  grain: Grain; horizon: number; onGrain: (g: Grain) => void; onHorizon: (d: number) => void;
  scenarios?: CashflowScenario[]; scenarioId?: number | null; onScenario?: (id: number | null) => void;
}) {
  return (
    <div className="flex flex-wrap items-end gap-3">
      <Field label="Chu kỳ" className="w-32"><Select value={grain} onChange={e => { const g = e.target.value as Grain; onGrain(g); if (g === 'DAY' && horizon > 120) onHorizon(90); }}>
        {(Object.keys(grainLabel) as Grain[]).map(g => <option key={g} value={g}>{grainLabel[g]}</option>)}</Select></Field>
      <Field label="Kỳ dự báo" className="w-36"><Select value={horizon} onChange={e => onHorizon(Number(e.target.value))}>
        {[30, 60, 90, 180, 365, 730].filter(d => grain !== 'DAY' || d <= 120).map(d => <option key={d} value={d}>{d} ngày</option>)}</Select></Field>
      {scenarios && onScenario && (
        <Field label="Kịch bản" className="w-64"><Select value={scenarioId ?? ''} onChange={e => onScenario(e.target.value ? Number(e.target.value) : null)}>
          <option value="">Kế hoạch gốc</option>{scenarios.filter(s => s.status === 'ACTIVE').map(s => <option key={s.id} value={s.id}>{s.scenarioName}</option>)}</Select></Field>)}
    </div>
  );
}

/** Project tab "Dòng tiền": the same forecast restricted to the project; opening = the project's own cash position. */
export function ProjectCashflowTab({ projectId }: { projectId: number }) {
  const [grain, setGrain] = useState<Grain>('MONTH'); const [horizon, setHorizon] = useState(180);
  const q = useQuery({ queryKey: ['cashflow', 'project', projectId, grain, horizon], queryFn: () => cashflowApi.projectForecast(projectId, { grain, horizonDays: horizon }), placeholderData: keepPreviousData });
  return (
    <div className="space-y-4">
      <ForecastControls grain={grain} horizon={horizon} onGrain={setGrain} onHorizon={setHorizon} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : (
        <>
          <p className="text-sm text-ink-muted">Cập nhật {fmtDateTime(q.data.asOf)}. Thiếu hụt của dự án = số tiền cần ứng thêm để dòng tiền dự án không âm.</p>
          <ForecastSummary f={q.data} />
          <ForecastChart f={q.data} />
          <DataGaps gaps={q.data.dataGaps} />
          <ForecastDetails f={q.data} />
          <ItemsCard projectId={projectId} />
        </>)}
    </div>
  );
}

// ---------------------------------------------------------------- expected items
function ItemDialog({ open, onClose, projectId, item }: { open: boolean; onClose: () => void; projectId?: number; item?: CashflowItem | null }) {
  const qc = useQueryClient();
  const [direction, setDirection] = useState<Direction>(item?.direction ?? 'OUT');
  const [category, setCategory] = useState(item?.category ?? 'SITE');
  const [description, setDescription] = useState(item?.description ?? '');
  const [amount, setAmount] = useState(item ? String(item.amount) : '');
  const [startDate, setStartDate] = useState(item?.startDate ?? today());
  const [recurrence, setRecurrence] = useState<string>(item?.recurrence ?? 'NONE');
  const [endDate, setEndDate] = useState(item?.endDate ?? '');
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const save = async () => {
    const a = parseNumber(amount);
    if (!description.trim()) return setErr('Nhập nội dung khoản thu/chi.');
    if (a == null || a <= 0) return setErr('Số tiền phải lớn hơn 0.');
    setBusy(true); setErr(undefined);
    const input = { projectId: item?.projectId ?? projectId ?? null, direction, category, description: description.trim(), amount: a, startDate, recurrence,
      endDate: recurrence === 'NONE' ? null : endDate || null, rowVersion: item?.rowVersion };
    try {
      if (item) await cashflowApi.updateItem(item.id, input); else await cashflowApi.createItem(input);
      toast.success('Đã lưu khoản dự kiến.');
      qc.invalidateQueries({ queryKey: ['cashflow'] });
      onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title={item ? 'Sửa khoản dự kiến' : 'Thêm khoản thu/chi dự kiến'}
      description="Dùng cho khoản chưa có chứng từ (lương, thuế, chi phí quản lý, vốn vay…). Khoản đã phát sinh hãy ghi vào công nợ hoặc ngân hàng."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        {err && <Alert tone="danger" className="sm:col-span-2">{err}</Alert>}
        <Field label="Chiều"><Select value={direction} onChange={e => { const d = e.target.value as Direction; setDirection(d); setCategory(itemCategories[d][0][0]); }}>
          <option value="OUT">Chi</option><option value="IN">Thu</option></Select></Field>
        <Field label="Nhóm"><Select value={category} onChange={e => setCategory(e.target.value)}>
          {itemCategories[direction].map(([k, l]) => <option key={k} value={k}>{l}</option>)}</Select></Field>
        <Field label="Nội dung" required className="sm:col-span-2"><Textarea rows={2} value={description} onChange={e => setDescription(e.target.value)} /></Field>
        <Field label="Số tiền" required><Input inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} /></Field>
        <Field label="Ngày dự kiến" required><Input type="date" value={startDate} onChange={e => setStartDate(e.target.value)} /></Field>
        <Field label="Lặp lại"><Select value={recurrence} onChange={e => setRecurrence(e.target.value)}>
          <option value="NONE">Một lần</option><option value="MONTHLY">Hằng tháng</option><option value="QUARTERLY">Hằng quý</option></Select></Field>
        {recurrence !== 'NONE' && <Field label="Đến ngày" required><Input type="date" value={endDate} onChange={e => setEndDate(e.target.value)} /></Field>}
      </div>
    </Modal>
  );
}

export function ItemsCard({ projectId }: { projectId?: number }) {
  const qc = useQueryClient();
  const canManage = useCan(P.fin.cashflowManage);
  const [open, setOpen] = useState(false); const [edit, setEdit] = useState<CashflowItem | null>(null);
  const [cancel, setCancel] = useState<CashflowItem | null>(null); const [reason, setReason] = useState(''); const [err, setErr] = useState<string>();
  const q = useQuery({ queryKey: ['cashflow', 'items', projectId ?? 0], queryFn: () => cashflowApi.items({ projectId, pageSize: 100 }) });
  const doCancel = async () => {
    if (!cancel) return;
    if (!reason.trim()) return setErr('Ghi rõ lý do hủy.');
    try {
      await cashflowApi.cancelItem(cancel.id, reason.trim(), cancel.rowVersion);
      toast.success('Đã hủy khoản dự kiến.'); qc.invalidateQueries({ queryKey: ['cashflow'] }); setCancel(null); setReason(''); setErr(undefined);
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); }
  };
  return (
    <Card>
      <CardHeader title="Khoản thu/chi dự kiến do người nhập" subtitle="Loại dữ liệu: Đã xác nhận. Hủy cần lý do; lịch sử được lưu."
        actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => { setEdit(null); setOpen(true); }}>Thêm khoản</Button>} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : q.data.items.length === 0
        ? <EmptyState title="Chưa có khoản dự kiến" description="Thêm các khoản chưa có chứng từ như lương văn phòng, thuế, trả nợ vay để dự báo sát hơn." />
        : (
          <ul className="divide-y divide-line text-sm" data-testid="cf-items">
            {q.data.items.map(i => (
              <li key={i.id} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
                <span className="min-w-0 flex-1"><span className="font-medium">{i.description}</span>
                  <span className="block text-xs text-ink-muted">{i.direction === 'IN' ? 'Thu' : 'Chi'} · {categoryLabel[i.category === 'CUSTOMER' ? 'CUSTOMER_OTHER' : i.category] ?? i.category} · {fmtDate(i.startDate)}
                    {i.recurrence !== 'NONE' ? ` → ${fmtDate(i.endDate)} (${i.recurrence === 'MONTHLY' ? 'hằng tháng' : 'hằng quý'})` : ''}{i.projectCode ? ` · ${i.projectCode}` : ''}</span></span>
                <span className={cx('whitespace-nowrap font-medium tabular-nums', i.direction === 'OUT' && 'text-danger')}>{fmtMoney(i.amount)}</span>
                {canManage && <><Button size="sm" variant="secondary" onClick={() => { setEdit(i); setOpen(true); }}>Sửa</Button>
                  <Button size="sm" variant="secondary" onClick={() => setCancel(i)}>Hủy</Button></>}
              </li>))}
          </ul>)}
      {open && <ItemDialog open onClose={() => setOpen(false)} projectId={projectId} item={edit} />}
      <Modal open={!!cancel} onClose={() => setCancel(null)} title="Hủy khoản dự kiến" footer={<><Button variant="secondary" onClick={() => setCancel(null)}>Đóng</Button><Button variant="danger" onClick={doCancel}>Hủy khoản</Button></>}>
        {err && <Alert tone="danger" className="mb-2">{err}</Alert>}
        <Field label="Lý do" required><Textarea value={reason} onChange={e => setReason(e.target.value)} /></Field>
      </Modal>
    </Card>
  );
}

// ---------------------------------------------------------------- scenarios
const emptyAdj = (t: AdjustmentType): AdjustmentInput => ({ adjustmentType: t, projectId: null, days: t === 'CUSTOMER_DELAY' ? 30 : t === 'MATERIAL_PRICE' || t === 'EXTRA_COST' ? null : 15,
  percent: t === 'MATERIAL_PRICE' ? 10 : null, amount: null, effectiveDate: t === 'EXTRA_COST' ? today() : null, note: null });

export function ScenarioDialog({ open, onClose, scenario }: { open: boolean; onClose: () => void; scenario?: CashflowScenario | null }) {
  const qc = useQueryClient();
  const [name, setName] = useState(scenario?.scenarioName ?? ''); const [description, setDescription] = useState(scenario?.description ?? '');
  const [adj, setAdj] = useState<AdjustmentInput[]>(scenario?.adjustments.map(a => ({ ...a })) ?? [emptyAdj('CUSTOMER_DELAY')]);
  const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const set = (i: number, patch: Partial<AdjustmentInput>) => setAdj(a => a.map((x, j) => (j === i ? { ...x, ...patch } : x)));
  const save = async () => {
    if (!name.trim()) return setErr('Đặt tên kịch bản.');
    setBusy(true); setErr(undefined);
    const input = { scenarioName: name.trim(), description: description.trim() || null, adjustments: adj, rowVersion: scenario?.rowVersion };
    try {
      if (scenario) await cashflowApi.updateScenario(scenario.id, input); else await cashflowApi.createScenario(input);
      toast.success('Đã lưu kịch bản.'); qc.invalidateQueries({ queryKey: ['cashflow'] }); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={scenario ? 'Sửa kịch bản' : 'Kịch bản dòng tiền mới'}
      description="Kịch bản là giả định để so sánh với kế hoạch gốc – không thay đổi công nợ, kế hoạch chi hay sổ sách."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button loading={busy} onClick={save}>Lưu kịch bản</Button></>}>
      <div className="space-y-3">
        {err && <Alert tone="danger">{err}</Alert>}
        <Field label="Tên kịch bản" required><Input value={name} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Mô tả"><Textarea rows={2} value={description} onChange={e => setDescription(e.target.value)} /></Field>
        {adj.map((a, i) => (
          <fieldset key={i} className="grid gap-2 rounded-card border border-line p-3 sm:grid-cols-[1.4fr_1fr_auto]" data-testid="cf-adj">
            <legend className="sr-only">Giả định {i + 1}</legend>
            <Field label="Giả định"><Select value={a.adjustmentType} onChange={e => set(i, emptyAdj(e.target.value as AdjustmentType))}>
              {(Object.keys(adjustmentLabel) as AdjustmentType[]).map(t => <option key={t} value={t}>{adjustmentLabel[t]}</option>)}</Select></Field>
            {a.adjustmentType === 'MATERIAL_PRICE' ? (
              <Field label="Thay đổi giá (%)"><Input inputMode="decimal" value={a.percent ?? ''} onChange={e => set(i, { percent: parseNumber(e.target.value) })} /></Field>
            ) : a.adjustmentType === 'EXTRA_COST' ? (
              <div className="grid grid-cols-2 gap-2">
                <Field label="Số tiền"><Input inputMode="decimal" value={a.amount ?? ''} onChange={e => set(i, { amount: parseNumber(e.target.value) })} /></Field>
                <Field label="Ngày chi"><Input type="date" value={a.effectiveDate ?? ''} onChange={e => set(i, { effectiveDate: e.target.value || null })} /></Field>
              </div>
            ) : (
              <Field label="Số ngày"><Input inputMode="numeric" value={a.days ?? ''} onChange={e => set(i, { days: parseNumber(e.target.value) })} /></Field>
            )}
            <div className="flex items-end"><Button variant="secondary" size="sm" disabled={adj.length === 1} onClick={() => setAdj(x => x.filter((_, j) => j !== i))}>Bỏ</Button></div>
          </fieldset>))}
        <Button variant="secondary" size="sm" icon={<Plus className="h-4 w-4" />} disabled={adj.length >= 20} onClick={() => setAdj(a => [...a, emptyAdj('MATERIAL_PRICE')])}>Thêm giả định</Button>
      </div>
    </Modal>
  );
}

export function ScenarioCompare({ scenarioId, grain, horizon }: { scenarioId: number; grain: Grain; horizon: number }) {
  const q = useQuery({ queryKey: ['cashflow', 'compare', scenarioId, grain, horizon], queryFn: () => cashflowApi.compare(scenarioId, { grain, horizonDays: horizon }) });
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!q.data) return <PageLoader />;
  const d = q.data;
  const row = (label: string, b: string, s: string, worse: boolean) => (
    <tr key={label}><th scope="row" className="px-3 py-2 text-left font-normal text-ink-muted">{label}</th><td className="px-3 py-2 text-right tabular-nums">{b}</td>
      <td className={cx('px-3 py-2 text-right tabular-nums', worse && 'font-semibold text-danger')}>{s}</td></tr>);
  return (
    <Card data-testid="cf-compare">
      <CardHeader title={`So sánh: ${d.scenarioName}`} subtitle={d.adjustments.map(a => describeAdjustment(a, v => fmtMoney(v))).join(' · ')} />
      <CardBody className="space-y-3">
        <ul className="list-disc space-y-1 pl-5 text-sm">{d.findings.map(f => <li key={f}>{f}</li>)}</ul>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">So sánh kế hoạch gốc và kịch bản</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-3 py-2 text-left" scope="col">Chỉ tiêu</th><th className="px-3 py-2 text-right" scope="col">Kế hoạch gốc</th><th className="px-3 py-2 text-right" scope="col">Kịch bản</th></tr></thead>
            <tbody className="divide-y divide-line">
              {row('Tiền thu trong kỳ', fmtMoney(d.baseIn), fmtMoney(d.scenarioIn), d.scenarioIn < d.baseIn)}
              {row('Tiền chi trong kỳ', fmtMoney(d.baseOut), fmtMoney(d.scenarioOut), d.scenarioOut > d.baseOut)}
              {row('Số dư thấp nhất', fmtMoney(d.baseLowest), fmtMoney(d.scenarioLowest), (d.scenarioLowest ?? 0) < (d.baseLowest ?? 0))}
              {row('Thiếu hụt vốn', fmtMoney(d.baseFundingGap), fmtMoney(d.scenarioFundingGap), (d.scenarioFundingGap ?? 0) > (d.baseFundingGap ?? 0))}
              {row('Bắt đầu thiếu tiền', fmtDate(d.baseFirstShortfall), fmtDate(d.scenarioFirstShortfall), !!d.scenarioFirstShortfall && (!d.baseFirstShortfall || d.scenarioFirstShortfall < d.baseFirstShortfall))}
            </tbody>
          </table>
        </div>
      </CardBody>
    </Card>
  );
}

// ---------------------------------------------------------------- working capital
export function WorkingCapitalView({ w }: { w: WorkingCapital }) {
  const c = w.currencyCode;
  const metric = (label: string, m: WorkingCapital['dso']) => (
    <div className="rounded-card border border-line p-3">
      <p className="text-xs text-ink-muted">{label}</p>
      <p className="text-lg font-semibold tabular-nums">{m.value == null ? 'Chưa tính' : `${m.value} ngày`}</p>
      <p className="text-xs text-ink-muted">{m.reason ?? m.formula}</p>
    </div>);
  const aging = (title: string, rows: WorkingCapital['receivableAging']) => (
    <div><p className="mb-1 text-sm font-medium">{title}</p>
      <ul className="divide-y divide-line rounded-card border border-line text-sm">{rows.map(r => (
        <li key={r.bucket} className="flex justify-between px-3 py-1.5"><span className={cx(r.bucket !== 'CURRENT' && r.amount > 0 && 'text-danger')}>{agingLabel[r.bucket] ?? r.bucket} ({r.count})</span>
          <span className="tabular-nums">{fmtMoney(r.amount, c)}</span></li>))}</ul></div>);
  return (
    <div className="space-y-4" data-testid="cf-wc">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        <Tile label="Tiền" value={w.cash == null ? 'Chưa xác định' : fmtMoney(w.cash, c)} danger={w.cash == null} />
        <Tile label="Phải thu còn mở" value={fmtMoney(w.receivablesOpen, c)} hint={`Quá hạn ${fmtMoney(w.receivablesOverdue, c)}`} />
        <Tile label="Phải trả còn mở" value={fmtMoney(w.payablesOpen, c)} hint={`Quá hạn ${fmtMoney(w.payablesOverdue, c)}`} />
        <Tile label="Vốn lưu động" value={w.workingCapital == null ? 'Không tính được' : fmtMoney(w.workingCapital, c)} danger={(w.workingCapital ?? 0) < 0} />
        <Tile label="Giữ lại – CĐT đang giữ của ta" value={fmtMoney(w.retentionHeldByCustomers, c)} />
        <Tile label="Giữ lại – ta đang giữ của NTP/NCC" value={fmtMoney(w.retentionWeHold, c)} />
        <Tile label="Tạm ứng đã nhận chưa khấu trừ" value={fmtMoney(w.advancesReceivedUnrecovered, c)} />
        <Tile label="Vốn bị chiếm dụng" value={fmtMoney(w.tiedUp, c)} hint="Phải thu quá hạn + giữ lại bảo hành" danger={w.tiedUp > 0} />
      </div>
      <div className="grid gap-3 md:grid-cols-2">{metric('DSO – số ngày thu tiền bình quân', w.dso)}{metric('DPO – số ngày trả tiền bình quân', w.dpo)}</div>
      <div className="grid gap-4 md:grid-cols-2">{aging('Tuổi nợ phải thu', w.receivableAging)}{aging('Tuổi nợ phải trả', w.payableAging)}</div>
      <ul className="list-disc pl-5 text-xs text-ink-muted">{w.notes.map(n => <li key={n}>{n}</li>)}</ul>
    </div>
  );
}
