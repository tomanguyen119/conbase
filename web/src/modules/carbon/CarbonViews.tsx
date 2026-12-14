import { useState } from 'react';
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { BarChart3, CheckCircle2, Factory, Gauge, Leaf, Table2 } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, Field, Input, Modal, Select, Textarea, toast } from '../../design-system';
import { StatCard } from '../../components/StatCard';
import { DocumentPicker, EntityPicker } from '../../components/EntityPicker';
import { PartnerPicker } from '../../components/PartnerPicker';
import { carbonApi } from '../../services/carbonApi';
import { HttpError } from '../../services/http';
import { useAuth } from '../../stores/authStore';
import type { ActivityDetail, ActivityDto, ActivityInput, CarbonCatalog, DashboardDto, NamedTotal } from '../../types/carbon';
import { fmtDate, fmtDateTime, fmtPercent } from '../../utils/format';
import { SCOPE_COLOR, activityTypeLabel, calcStatusLabel, calcStatusTone, fmtCo2, fmtQty, fmtTonnes, scopeHints, scopeLabel, sourceTypeLabel } from './labels';

const axis = { fontSize: 12, fill: '#64748b' };
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

// ------------------------------------------------------------------ dashboard
export function DashboardView({ d, company = false }: { d: DashboardDto; company?: boolean }) {
  const scope = (s: number) => d.byScope.find(x => x.scope === s)?.emissionKg ?? 0;
  const c = d.completeness;
  return (
    <div className="space-y-4" data-testid="esg-dashboard">
      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <StatCard label="Tổng phát thải đã tính" value={<span data-testid="esg-total">{fmtCo2(d.totalKg)}</span>} icon={<Leaf className="h-5 w-5" />}
          hint={c.notCalculated > 0 ? `${c.notCalculated} bản ghi chưa tính – không nằm trong tổng` : 'Tất cả bản ghi đã tính'} tone={c.notCalculated > 0 ? 'warning' : 'success'} />
        <StatCard label="Scope 1 / 2 / 3 (t CO2e)" value={`${fmtTonnes(scope(1))} / ${fmtTonnes(scope(2))} / ${fmtTonnes(scope(3))}`} icon={<Factory className="h-5 w-5" />} tone="info" />
        <StatCard label="Phát thải trên m² sàn" value={d.kgPerM2 == null ? '—' : `${fmtQty(d.kgPerM2)} kg/m²`} icon={<Gauge className="h-5 w-5" />}
          hint={d.grossFloorArea ? `Diện tích ${fmtQty(d.grossFloorArea)} m²` : 'Chưa khai báo diện tích sàn'} />
        <StatCard label="Mức đầy đủ dữ liệu" value={<span data-testid="esg-completeness">{fmtPercent(c.calculatedPct)} đã tính</span>} icon={<CheckCircle2 className="h-5 w-5" />}
          hint={`${c.calculated}/${c.total} bản ghi · ${fmtPercent(c.verifiedPct)} đã xác minh · ${fmtPercent(c.estimatedSharePct)} ước tính`} tone={c.calculatedPct >= 90 ? 'success' : 'warning'} />
      </div>
      <Alert tone="info">{d.disclaimer}</Alert>

      {d.missingFactors.length > 0 && (
        <Card>
          <CardHeader title="Bản ghi chưa tính vì thiếu hệ số" subtitle="Không tính bằng 0. Người phụ trách ESG cần nhập hệ số kèm nguồn công bố." />
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="esg-missing-factors">
              <caption className="sr-only">Nhóm bản ghi thiếu hệ số phát thải</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                {['Loại', 'Đối tượng', 'Số bản ghi', 'Khối lượng', 'Khoảng thời gian'].map((h, i) => <th key={h} scope="col" className={i >= 2 && i < 4 ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
              </tr></thead>
              <tbody className="divide-y divide-line">{d.missingFactors.map(m => (
                <tr key={m.key + m.unit}>
                  <td className="px-3 py-2">{activityTypeLabel[m.activityType] ?? m.activityType}</td>
                  <th scope="row" className="px-3 py-2 text-left font-medium">{m.keyName}</th>
                  <td className="px-3 py-2 text-right tabular-nums">{m.records}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtQty(m.quantity)} {m.unit}</td>
                  <td className="px-3 py-2">{fmtDate(m.firstDate)} – {fmtDate(m.lastDate)}</td>
                </tr>))}</tbody>
            </table>
          </div>
        </Card>)}

      <MonthlyChart d={d} />

      <div className="grid gap-4 lg:grid-cols-2">
        <TotalsCard title="Theo nguồn phát thải" rows={d.byCategory} total={d.totalKg} testId="esg-by-category" />
        {company ? <IntensityCard d={d} /> : <TotalsCard title="Theo vật liệu" rows={d.byMaterial} total={d.totalKg} testId="esg-by-material" />}
        {company && <TotalsCard title="Theo vật liệu" rows={d.byMaterial} total={d.totalKg} testId="esg-by-material" />}
        <TotalsCard title="Theo thiết bị" rows={d.byEquipment} total={d.totalKg} testId="esg-by-equipment" />
        <TotalsCard title="Theo nhà thầu phụ" rows={d.bySubcontractor} total={d.totalKg} testId="esg-by-subcontractor" />
      </div>

      {d.targets.length > 0 && (
        <Card>
          <CardHeader title="Tiến độ so với mục tiêu" />
          <ul className="divide-y divide-line">{d.targets.map(t => (
            <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm sm:px-5">
              <span>Năm {t.targetYear} · {t.scope ? `Scope ${t.scope}` : 'Tất cả scope'} · {t.targetType === 'ABSOLUTE' ? `tối đa ${fmtQty(t.targetValue)} t CO2e` : `tối đa ${fmtQty(t.targetValue)} kg CO2e/m²`}</span>
              <span className="tabular-nums">Thực tế: {t.actual == null ? 'chưa tính được' : fmtQty(t.actual)} {t.pctOfTarget != null && <Badge tone={t.pctOfTarget > 100 ? 'danger' : 'success'}>{fmtPercent(t.pctOfTarget)} mục tiêu</Badge>}</span>
            </li>))}</ul>
        </Card>)}

      <Card>
        <CardHeader title="Giả định & phương pháp" />
        <CardBody><ul className="list-disc space-y-1 pl-5 text-sm text-ink-muted" data-testid="esg-assumptions">{d.assumptions.map(a => <li key={a}>{a}</li>)}</ul></CardBody>
      </Card>
    </div>
  );
}

function MonthlyChart({ d }: { d: DashboardDto }) {
  const [asTable, setAsTable] = useState(false);
  const rows = d.monthly.map(m => ({ name: m.month, s1: m.scope1Kg / 1000, s2: m.scope2Kg / 1000, s3: m.scope3Kg / 1000 }));
  return (
    <Card>
      <CardHeader title="Xu hướng theo tháng" subtitle="t CO2e đã tính, cộng dồn theo Scope."
        actions={rows.length > 0 && <button type="button" onClick={() => setAsTable(v => !v)} aria-pressed={asTable}
          className="inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-ink-muted hover:bg-slate-100 focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
          {asTable ? <><BarChart3 className="h-3.5 w-3.5" aria-hidden />Xem biểu đồ</> : <><Table2 className="h-3.5 w-3.5" aria-hidden />Xem dạng bảng</>}</button>} />
      <CardBody>
        {rows.length === 0 ? <p className="text-sm text-ink-muted">Chưa có phát thải đã tính.</p> : asTable ? (
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="esg-monthly">
              <caption className="sr-only">Phát thải theo tháng và Scope (t CO2e)</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                {['Tháng', 'Scope 1', 'Scope 2', 'Scope 3', 'Tổng'].map((h, i) => <th key={h} scope="col" className={i ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
              </tr></thead>
              <tbody className="divide-y divide-line">{d.monthly.map(m => (
                <tr key={m.month}>
                  <th scope="row" className="px-3 py-2 text-left font-normal">{m.month}</th>
                  {[m.scope1Kg, m.scope2Kg, m.scope3Kg, m.scope1Kg + m.scope2Kg + m.scope3Kg].map((v, i) => <td key={i} className="px-3 py-2 text-right tabular-nums">{fmtTonnes(v)}</td>)}
                </tr>))}</tbody>
            </table>
          </div>
        ) : (
          <div style={{ height: 280 }} role="img" aria-label={`Biểu đồ phát thải ${rows.length} tháng theo Scope, tổng ${fmtCo2(d.totalKg)}`}>
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={rows} margin={{ top: 8, right: 12, left: 4, bottom: 0 }}>
                <CartesianGrid stroke="#E2E8F0" vertical={false} />
                <XAxis dataKey="name" tick={axis} axisLine={false} tickLine={false} />
                <YAxis tick={axis} axisLine={false} tickLine={false} width={56} tickFormatter={v => fmtQty(Number(v))} />
                <Tooltip formatter={(v: number, n: string) => [`${fmtQty(v)} t CO2e`, n]} contentStyle={{ borderRadius: 8, borderColor: '#E2E8F0', fontSize: 12 }} />
                <Legend wrapperStyle={{ fontSize: 12 }} />
                {[1, 2, 3].map(s => <Bar key={s} dataKey={`s${s}`} name={scopeLabel[s]} stackId="a" fill={SCOPE_COLOR[s]} stroke="#fff" strokeWidth={1}
                  maxBarSize={36} isAnimationActive={false} radius={s === 3 ? [4, 4, 0, 0] : undefined} />)}
              </BarChart>
            </ResponsiveContainer>
          </div>)}
      </CardBody>
    </Card>
  );
}

function TotalsCard({ title, rows, total, testId }: { title: string; rows: NamedTotal[]; total: number; testId: string }) {
  return (
    <Card>
      <CardHeader title={title} />
      {rows.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Chưa có phát thải đã tính.</p> : (
        <ul className="divide-y divide-line" data-testid={testId}>{rows.slice(0, 10).map(r => {
          const share = total > 0 ? Math.max(0, (r.emissionKg / total) * 100) : 0;
          return (
            <li key={`${r.id ?? ''}-${r.code}`} className="px-4 py-2.5 text-sm sm:px-5">
              <div className="flex items-baseline justify-between gap-3">
                <span className="min-w-0 truncate" title={r.name}>{r.id != null && <span className="text-ink-muted">{r.code} · </span>}{r.name}</span>
                <span className="shrink-0 tabular-nums">{fmtCo2(r.emissionKg)} <span className="text-xs text-ink-muted">({fmtPercent(share)})</span></span>
              </div>
              <div className="mt-1 h-1.5 rounded-full bg-slate-100" aria-hidden><div className="h-1.5 rounded-full bg-[#257de0]" style={{ width: `${Math.min(100, share)}%` }} /></div>
            </li>);
        })}</ul>)}
    </Card>
  );
}

function IntensityCard({ d }: { d: DashboardDto }) {
  return (
    <Card>
      <CardHeader title="Theo công trình" subtitle="Cường độ = phát thải đã tính / diện tích sàn khai báo." />
      {d.intensity.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Chưa có phát thải đã tính.</p> : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="esg-by-project">
            <caption className="sr-only">Phát thải theo công trình</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
              {['Công trình', 'Phát thải', 'Diện tích', 'kg/m²'].map((h, i) => <th key={h} scope="col" className={i ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
            </tr></thead>
            <tbody className="divide-y divide-line">{d.intensity.map(p => (
              <tr key={p.projectId}>
                <th scope="row" className="px-3 py-2 text-left font-normal">{p.projectCode} – {p.projectName}</th>
                <td className="px-3 py-2 text-right tabular-nums">{fmtCo2(p.emissionKg)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{p.grossFloorArea == null ? '—' : `${fmtQty(p.grossFloorArea)} m²`}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtQty(p.kgPerM2)}</td>
              </tr>))}</tbody>
          </table>
        </div>)}
    </Card>
  );
}

// ------------------------------------------------------------------ activities
export function ActivityTable({ items, onOpen }: { items: ActivityDto[]; onOpen: (a: ActivityDto) => void }) {
  if (items.length === 0) return <EmptyState title="Chưa có dữ liệu hoạt động" description="Đồng bộ vật tư xuất kho và nhiên liệu thiết bị, hoặc nhập điện, nước, vận chuyển, chất thải…" />;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid="esg-activities">
        <caption className="sr-only">Dữ liệu hoạt động phát thải</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
          {['Số', 'Ngày', 'Nguồn', 'Đối tượng', 'Khối lượng', 'Scope', 'Phát thải', 'Trạng thái'].map((h, i) => <th key={h} scope="col" className={i === 4 || i === 6 ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
        </tr></thead>
        <tbody className="divide-y divide-line">{items.map(a => (
          <tr key={a.id} data-testid={`esg-activity-${a.recordNo}`} className={a.status === 'VOID' ? 'text-ink-muted line-through' : undefined}>
            <th scope="row" className="px-3 py-2 text-left font-normal">
              <button type="button" className="text-primary hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary" onClick={() => onOpen(a)}>{a.recordNo}</button>
            </th>
            <td className="px-3 py-2">{fmtDate(a.activityDate)}</td>
            <td className="px-3 py-2">{sourceTypeLabel[a.sourceType] ?? a.sourceType}{a.sourceRef && <span className="block text-xs text-ink-muted">{a.sourceRef}</span>}</td>
            <td className="px-3 py-2">{a.materialName ?? a.equipmentCode ?? a.subType ?? a.fuelType ?? a.activityType}</td>
            <td className="px-3 py-2 text-right tabular-nums">{fmtQty(a.quantity)} {a.unit}</td>
            <td className="px-3 py-2">{a.scope}</td>
            <td className="px-3 py-2 text-right tabular-nums">{fmtCo2(a.emissionKg)}</td>
            <td className="px-3 py-2"><div className="flex flex-wrap gap-1">
              <Badge tone={calcStatusTone(a.calcStatus)}>{calcStatusLabel[a.calcStatus]}</Badge>
              {a.verificationStatus === 'VERIFIED' && <Badge tone="success">Đã xác minh</Badge>}
              {a.status === 'VOID' && <Badge tone="neutral">Đã hủy</Badge>}
            </div></td>
          </tr>))}</tbody>
      </table>
    </div>
  );
}

type Form = {
  activityType: string; scopeHint: string; activityDate: string; periodFrom: string; periodTo: string; quantity: string; unit: string; hours: string; fuelType: string;
  subType: string; partnerId: number | null; partnerLabel: string | null; equipmentId: number | null; equipmentLabel: string | null; location: string; description: string;
  documentId: number | null; documentLabel: string | null; dataQuality: string;
};

const fromActivity = (a?: ActivityDto): Form => ({
  activityType: a?.activityType ?? 'ELECTRICITY', scopeHint: a?.scopeCategory === 'S2_OFFICE_ELECTRICITY' ? 'OFFICE' : a?.scopeCategory === 'S1_STATIONARY_FUEL' ? 'STATIONARY'
    : a?.scopeCategory === 'S3_RENTED_EQUIPMENT' && a.activityType === 'FUEL' ? 'RENTED' : '',
  activityDate: a?.activityDate ?? today(), periodFrom: a?.periodFrom ?? '', periodTo: a?.periodTo ?? '', quantity: a ? String(a.quantity) : '', unit: a?.unit ?? 'KWH',
  hours: a?.hours != null ? String(a.hours) : '', fuelType: a?.fuelType ?? '', subType: a?.subType ?? '', partnerId: a?.partnerId ?? null, partnerLabel: a?.partnerName ?? null,
  equipmentId: a?.equipmentId ?? null, equipmentLabel: a?.equipmentCode ?? null, location: a?.location ?? '', description: a?.description ?? '',
  documentId: a?.documentId ?? null, documentLabel: a?.documentNo ?? null, dataQuality: a?.dataQuality ?? 'ESTIMATED',
});

/** Create / edit a typed-in record (electricity, water, fuel not from equipment logs, transport, waste, subcontract, rented equipment). */
export function ActivityDialog({ open, onClose, projectId, catalog, edit, onSaved }: {
  open: boolean; onClose: () => void; projectId: number; catalog: CarbonCatalog; edit?: ActivityDto; onSaved: (d: ActivityDetail) => void;
}) {
  const [f, setF] = useState<Form>(() => fromActivity(edit));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setF(s => ({ ...s, [k]: v }));
  const isFuel = f.activityType === 'FUEL';
  const subTypes = catalog.subTypes.filter(s => s.activityType === f.activityType);
  const hints = scopeHints[f.activityType];
  const save = async () => {
    const e: Record<string, string> = {};
    const qty = Number(f.quantity.replace(',', '.'));
    if (!f.activityDate) e.activityDate = 'Cần ngày phát sinh.';
    if (!f.quantity || !(qty > 0)) e.quantity = 'Khối lượng phải lớn hơn 0.';
    if (isFuel && !f.fuelType) e.fuelType = 'Cần loại nhiên liệu.';
    if (!isFuel && !f.subType.trim()) e.subType = 'Cần loại chi tiết (khớp với hệ số phát thải).';
    if (f.activityType === 'SUBCONTRACT' && !f.partnerId) e.partnerId = 'Cần chọn nhà thầu phụ.';
    if (f.dataQuality !== 'ESTIMATED' && !f.documentId) e.documentId = 'Dữ liệu đo đếm / theo hóa đơn cần chứng từ.';
    setErrors(e);
    if (Object.keys(e).length) return;
    const input: ActivityInput = {
      activityType: f.activityType, scopeHint: f.scopeHint || null, activityDate: f.activityDate, periodFrom: f.periodFrom || null, periodTo: f.periodTo || null,
      quantity: qty, unit: f.unit, hours: f.hours ? Number(f.hours.replace(',', '.')) : null, fuelType: isFuel ? f.fuelType : null,
      subType: isFuel ? null : f.subType.trim().toUpperCase(), partnerId: f.partnerId, equipmentId: f.equipmentId, location: f.location.trim() || null,
      description: f.description.trim() || null, documentId: f.documentId, dataQuality: f.dataQuality,
    };
    setBusy(true);
    try {
      const r = edit ? await carbonApi.updateActivity(edit.id, input) : await carbonApi.createActivity(projectId, input);
      toast.success(r.activity.calcStatus === 'CALCULATED' ? `Đã lưu ${r.activity.recordNo}: ${fmtCo2(r.activity.emissionKg)}.`
        : `Đã lưu ${r.activity.recordNo} – chưa tính: ${calcStatusLabel[r.activity.calcStatus].toLowerCase()}.`);
      onSaved(r); onClose();
    } catch (err) {
      if (err instanceof HttpError && err.fieldErrors) setErrors(err.fieldErrors); else toast.error(err);
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} size="lg" title={edit ? `Sửa ${edit.recordNo}` : 'Nhập dữ liệu hoạt động'}
      description="Vật liệu và nhiên liệu máy được lấy tự động từ phiếu xuất kho và nhật ký thiết bị – không nhập lại tại đây."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button onClick={save} loading={busy}>Lưu</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Loại hoạt động" required>
          <Select value={f.activityType} onChange={e => { const t = e.target.value; setF(s => ({ ...s, activityType: t, scopeHint: '', subType: '', unit: t === 'FUEL' ? 'L' : t === 'ELECTRICITY' ? 'KWH' : s.unit })); }}>
            {catalog.manualTypes.map(t => <option key={t} value={t}>{catalog.activityTypes.find(x => x.code === t)?.name ?? t}</option>)}
          </Select>
        </Field>
        {hints ? (
          <Field label="Phân loại">
            <Select value={f.scopeHint} onChange={e => set('scopeHint', e.target.value)}>{hints.map(h => <option key={h.code} value={h.code}>{h.name}</option>)}</Select>
          </Field>) : <div />}
        {isFuel ? (
          <Field label="Loại nhiên liệu" required error={errors.fuelType}>
            <Select value={f.fuelType} onChange={e => set('fuelType', e.target.value)}>
              <option value="">— Chọn —</option>{catalog.fuelTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}
            </Select>
          </Field>
        ) : (
          <Field label="Loại chi tiết" required error={errors.subType} hint={subTypes.length ? `Đã có hệ số: ${subTypes.map(s => `${s.subType} (${s.unit})`).join(', ')}` : 'Chưa có hệ số nào cho loại này – bản ghi sẽ ở trạng thái thiếu hệ số.'}>
            <Input value={f.subType} maxLength={50} list="esg-subtypes" onChange={e => set('subType', e.target.value)} />
            <datalist id="esg-subtypes">{subTypes.map(s => <option key={s.subType} value={s.subType} />)}</datalist>
          </Field>)}
        <Field label="Ngày phát sinh" required error={errors.activityDate}><Input type="date" value={f.activityDate} max={today()} onChange={e => set('activityDate', e.target.value)} /></Field>
        <Field label="Khối lượng" required error={errors.quantity}><Input inputMode="decimal" value={f.quantity} onChange={e => set('quantity', e.target.value)} /></Field>
        <Field label="Đơn vị" required>
          <Select value={f.unit} onChange={e => set('unit', e.target.value)}>{catalog.units.map(u => <option key={u.code} value={u.code}>{u.name}</option>)}</Select>
        </Field>
        <Field label="Kỳ từ"><Input type="date" value={f.periodFrom} onChange={e => set('periodFrom', e.target.value)} /></Field>
        <Field label="Kỳ đến" error={errors.periodTo}><Input type="date" value={f.periodTo} onChange={e => set('periodTo', e.target.value)} /></Field>
        {isFuel && <Field label="Số giờ hoạt động"><Input inputMode="decimal" value={f.hours} onChange={e => set('hours', e.target.value)} /></Field>}
        {(f.activityType === 'SUBCONTRACT' || f.activityType === 'TRANSPORT' || f.activityType === 'EQUIPMENT_RENTAL' || f.activityType === 'WASTE') && (
          <Field label={f.activityType === 'SUBCONTRACT' ? 'Nhà thầu phụ' : 'Đơn vị thực hiện'} required={f.activityType === 'SUBCONTRACT'} error={errors.partnerId}>
            <PartnerPicker value={f.partnerId} valueLabel={f.partnerLabel} role={f.activityType === 'SUBCONTRACT' ? 'SUBCONTRACTOR' : undefined}
              onChange={(id, label) => setF(s => ({ ...s, partnerId: id, partnerLabel: label }))} />
          </Field>)}
        {isFuel && (
          <Field label="Thiết bị">
            <EntityPicker value={f.equipmentId} valueLabel={f.equipmentLabel} queryKey="esg-equipment" placeholder="Tìm thiết bị…"
              search={async q => (await carbonApi.equipment()).filter(e => !q || `${e.equipmentCode} ${e.equipmentName}`.toLowerCase().includes(q.toLowerCase()))
                .slice(0, 20).map(e => ({ id: e.id, label: `${e.equipmentCode} – ${e.equipmentName}` }))}
              onChange={(id, label) => setF(s => ({ ...s, equipmentId: id, equipmentLabel: label }))} />
          </Field>)}
        <Field label="Mức tin cậy" required>
          <Select value={f.dataQuality} onChange={e => set('dataQuality', e.target.value)}>{catalog.dataQualities.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
        </Field>
        <Field label="Chứng từ" error={errors.documentId} required={f.dataQuality !== 'ESTIMATED'}>
          <DocumentPicker projectId={projectId} value={f.documentId} valueLabel={f.documentLabel} onChange={(id, label) => setF(s => ({ ...s, documentId: id, documentLabel: label }))} />
        </Field>
        <Field label="Khu vực / vị trí"><Input value={f.location} maxLength={255} onChange={e => set('location', e.target.value)} /></Field>
        <div className="sm:col-span-2"><Field label="Mô tả"><Textarea rows={2} value={f.description} maxLength={500} onChange={e => set('description', e.target.value)} /></Field></div>
      </div>
    </Modal>
  );
}

export function ActivityDetailDialog({ detail, onClose, canManage, canVerify, onEdit, onChanged }: {
  detail: ActivityDetail; onClose: () => void; canManage: boolean; canVerify: boolean; onEdit: () => void; onChanged: (d: ActivityDetail) => void;
}) {
  const a = detail.activity;
  const userId = useAuth(s => s.me?.userId);
  const own = a.createdBy != null && a.createdBy === userId;
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState<string | null>(null);
  const run = async (key: string, fn: () => Promise<ActivityDetail>, ok: string) => {
    setBusy(key);
    try { const r = await fn(); toast.success(ok); onChanged(r); } catch (err) { toast.error(err); } finally { setBusy(null); }
  };
  const editable = a.status === 'ACTIVE' && a.sourceType === 'MANUAL' && a.verificationStatus === 'UNVERIFIED';
  return (
    <Modal open onClose={onClose} size="lg" title={`Bản ghi ${a.recordNo}`} description={`${a.projectCode} · ${sourceTypeLabel[a.sourceType] ?? a.sourceType}${a.sourceRef ? ` ${a.sourceRef}` : ''}`}
      footer={<>
        {canManage && editable && <Button variant="secondary" onClick={onEdit}>Sửa</Button>}
        {canVerify && !own && a.status === 'ACTIVE' && a.verificationStatus === 'UNVERIFIED' &&
          <Button variant="success" loading={busy === 'verify'} onClick={() => run('verify', () => carbonApi.verifyActivity(a.id), 'Đã xác minh bản ghi.')}>Xác minh</Button>}
        <Button variant="secondary" onClick={onClose}>Đóng</Button>
      </>}>
      <dl className="grid gap-x-4 gap-y-2 text-sm sm:grid-cols-2">
        {([
          ['Loại', activityTypeLabel[a.activityType] ?? a.activityType], ['Scope', `${a.scope} · ${a.scopeCategory}`], ['Ngày', fmtDate(a.activityDate)], ['Khối lượng', `${fmtQty(a.quantity)} ${a.unit}`],
          ['Đối tượng', a.materialName ?? a.equipmentName ?? a.subType ?? a.fuelType ?? '—'], ['Chứng từ', a.documentNo ?? a.sourceRef ?? '—'],
          ['Trạng thái tính', calcStatusLabel[a.calcStatus]], ['Phát thải', fmtCo2(a.emissionKg)], ['Hệ số', a.factorCode ?? '—'],
          ['Xác minh', a.verificationStatus === 'VERIFIED' ? `${a.verifiedByName ?? ''} · ${fmtDateTime(a.verifiedAt)}` : 'Chưa xác minh'],
        ] as const).map(([k, v]) => <div key={k}><dt className="text-ink-muted">{k}</dt><dd className="font-medium">{v}</dd></div>)}
      </dl>
      {canVerify && own && a.status === 'ACTIVE' && a.verificationStatus === 'UNVERIFIED' &&
        <p className="mt-3 text-sm text-ink-muted" data-testid="esg-own-record">Bạn đã nhập bản ghi này nên không thể tự xác minh – cần người khác đối chiếu với chứng từ.</p>}
      {a.calcNote && <Alert tone="warning" className="mt-3">{a.calcNote}</Alert>}
      {a.status === 'VOID' && <Alert tone="info" className="mt-3">Đã hủy: {a.voidReason}</Alert>}
      <h3 className="mt-4 text-sm font-semibold">Lịch sử tính</h3>
      {detail.history.length === 0 ? <p className="text-sm text-ink-muted">Chưa có lần tính nào.</p> : (
        <ul className="mt-1 space-y-1 text-sm" data-testid="esg-history">{detail.history.map(h => (
          <li key={h.id} className={h.isCurrent ? '' : 'text-ink-muted'}>
            {fmtDateTime(h.calculatedAt)} · {h.method} = <strong>{fmtCo2(h.emissionKg)}</strong>
            <span className="block text-xs">Nguồn hệ số: {h.factorSource} ({h.factorSourceYear}, {h.factorVersion}){h.isCurrent ? '' : ' · không còn hiệu lực'}</span>
          </li>))}</ul>)}
      {canManage && a.status === 'ACTIVE' && a.sourceType === 'MANUAL' && (
        <div className="mt-4 flex flex-wrap items-end gap-2 border-t border-line pt-3">
          <div className="min-w-[14rem] flex-1"><Field label="Lý do hủy"><Input value={reason} maxLength={500} onChange={e => setReason(e.target.value)} /></Field></div>
          <Button variant="danger" disabled={!reason.trim()} loading={busy === 'void'}
            onClick={() => run('void', () => carbonApi.voidActivity(a.id, reason.trim()), 'Đã hủy bản ghi (vẫn lưu lịch sử).')}>Hủy bản ghi</Button>
        </div>)}
    </Modal>
  );
}
