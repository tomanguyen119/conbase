import { Fragment, useState } from 'react';
import { ChevronDown, ChevronRight, Info, Lock } from 'lucide-react';
import { Alert, Badge, Button, Card, CardHeader, Checkbox, Field, Input, Modal, Select, Textarea, cx, toast } from '../../design-system';
import { LabelBadge } from '../../components/StatusBadge';
import { benchmarkApi } from '../../services/benchmarkApi';
import { HttpError } from '../../services/http';
import type { CompareResult, DefinitionCatalog, DefinitionDto, MetricResult, ProfileDto } from '../../types/benchmark';
import { fmtDate, fmtMoney, fmtNumber } from '../../utils/format';
import { directionLabel, fmtValue, groupLabel, groupOrder, industryTone, positionLabel, pricingLabel } from './labels';

/** The seven facts every metric carries: definition, formula, unit, source, period, comparison condition (+ minimum sample). */
export function DefinitionFacts({ d }: { d: DefinitionDto }) {
  const rows: [string, string][] = [
    ['Định nghĩa', d.definition], ['Công thức', d.formula], ['Đơn vị', d.unit], ['Nguồn dữ liệu', d.dataSource], ['Kỳ dữ liệu', d.dataPeriod],
    ['Điều kiện so sánh', d.comparisonCondition], ['Hướng đánh giá', directionLabel[d.direction]],
    ['Mẫu tối thiểu', `${d.minSample} dự án${d.completedOnly ? ' · chỉ dự án đã hoàn thành' : ''}${d.requiresArea ? ' · cần diện tích sàn' : ''}`],
  ];
  return (
    <dl className="grid gap-x-4 gap-y-1.5 text-sm sm:grid-cols-[10rem_1fr]">
      {rows.map(([k, v]) => <Fragment key={k}><dt className="text-ink-muted">{k}</dt><dd>{v}</dd></Fragment>)}
    </dl>
  );
}

function MetricDetail({ m }: { m: MetricResult }) {
  const d = m.definition;
  return (
    <div className="space-y-3 bg-slate-50 px-4 py-3 sm:px-5" data-testid={`bmk-detail-${d.code}`}>
      <DefinitionFacts d={d} />
      {m.subject?.status === 'EXCLUDED' && <Alert tone="warning">Dự án này không có số liệu hợp lệ: {m.subject.exclusionReason}</Alert>}
      {m.subject?.status === 'VALID' && m.subject.numerator != null && (
        <p className="text-sm text-ink-muted">Số liệu của dự án: tử số {fmtNumber(m.subject.numerator)}, mẫu số {fmtNumber(m.subject.denominator)} · {m.subject.sourceCount} chứng từ nguồn.</p>)}
      {m.stats && (
        <p className="text-sm">Phân bố nhóm (n = {m.stats.n}): P25 {fmtValue(m.stats.p25, d.unit)} · trung vị {fmtValue(m.stats.median, d.unit)} · P75 {fmtValue(m.stats.p75, d.unit)} · trung bình {fmtValue(m.stats.mean, d.unit)}
          {m.stats.min != null && m.stats.max != null ? ` · thấp nhất ${fmtValue(m.stats.min, d.unit)} · cao nhất ${fmtValue(m.stats.max, d.unit)}` : ''}</p>)}
      {m.restricted && <p className="flex items-center gap-1.5 text-sm text-ink-muted"><Lock className="h-4 w-4" aria-hidden /> Nhóm có dự án ngoài phạm vi bạn được xem: chỉ hiện số tổng hợp (ẩn giá trị thấp nhất/cao nhất và tên dự án), cần tối thiểu {m.requiredSample} mẫu.</p>}
      {m.peers.length > 0 && (
        <div>
          <p className="mb-1 text-sm font-medium">Dự án tương đồng bạn được xem{m.hiddenPeers > 0 ? ` (+${m.hiddenPeers} dự án khác chỉ tính vào số tổng hợp)` : ''}</p>
          <ul className="grid gap-1 text-sm sm:grid-cols-2">{m.peers.map(p => (
            <li key={p.projectId} className="flex justify-between gap-2 rounded border border-line bg-white px-2 py-1"><span className="truncate">{p.projectCode} – {p.projectName}</span><span className="tabular-nums">{fmtValue(p.value, d.unit)}</span></li>))}</ul>
        </div>)}
      {m.excludedReasons.length > 0 && (
        <div>
          <p className="mb-1 text-sm font-medium">Dự án cùng nhóm bị loại khỏi mẫu ({m.excludedCount})</p>
          <ul className="list-disc pl-5 text-sm text-ink-muted">{m.excludedReasons.map(r => <li key={r.reason}>{r.reason}: {r.count}</li>)}</ul>
        </div>)}
      {m.industry && (
        <p className="text-sm"><Badge tone={industryTone[m.industry.status] ?? 'neutral'}>Ngành</Badge>{' '}
          {m.industry.status === 'OK' ? `P25 ${fmtValue(m.industry.p25, d.unit)} · trung vị ${fmtValue(m.industry.median, d.unit)} · P75 ${fmtValue(m.industry.p75, d.unit)} (${m.industry.projectCount} dự án, ẩn danh)` : m.industry.message}</p>)}
    </div>
  );
}

/** Metric-by-metric comparison grouped A–F. Each row states its sample size; an insufficient sample shows the reason, never a number. */
export function ComparisonTable({ r, showSubject }: { r: CompareResult; showSubject: boolean }) {
  const [open, setOpen] = useState<Record<string, boolean>>({});
  const groups = groupOrder.filter(g => r.metrics.some(m => m.definition.metricGroup === g));
  const cols = showSubject ? 6 : 5;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm" data-testid="bmk-table">
        <caption className="sr-only">So sánh chỉ số benchmark với nhóm dự án tương đồng</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted">
          <tr>
            <th scope="col" className="px-3 py-2 text-left">Chỉ số</th>
            {showSubject && <th scope="col" className="px-3 py-2 text-right">Dự án</th>}
            <th scope="col" className="px-3 py-2 text-right">Trung vị nhóm</th>
            <th scope="col" className="px-3 py-2 text-right">Khoảng P25–P75</th>
            <th scope="col" className="px-3 py-2 text-left">Đánh giá</th>
            <th scope="col" className="px-3 py-2 text-right">Mẫu</th>
          </tr>
        </thead>
        {groups.map(g => (
          <tbody key={g} className="divide-y divide-line">
            <tr className="bg-white"><th scope="colgroup" colSpan={cols} className="px-3 pb-1 pt-3 text-left text-xs font-semibold uppercase tracking-wide text-ink-muted">{groupLabel[g]}</th></tr>
            {r.metrics.filter(m => m.definition.metricGroup === g).map(m => {
              const d = m.definition; const isOpen = !!open[d.code];
              return (
                <Fragment key={d.code}>
                  <tr data-testid={`bmk-row-${d.code}`} className={cx(!m.sufficient && 'bg-amber-50/40')}>
                    <th scope="row" className="px-3 py-2 text-left font-normal">
                      <button type="button" className="inline-flex items-start gap-1 text-left font-medium hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary"
                        aria-expanded={isOpen} aria-controls={`bmk-d-${d.code}`} onClick={() => setOpen(o => ({ ...o, [d.code]: !o[d.code] }))}>
                        {isOpen ? <ChevronDown className="mt-0.5 h-4 w-4 shrink-0" aria-hidden /> : <ChevronRight className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />}
                        <span>{d.name} <span className="font-normal text-ink-muted">({d.unit})</span></span>
                      </button>
                    </th>
                    {showSubject && <td className="px-3 py-2 text-right tabular-nums">{m.subject?.status === 'VALID' ? fmtValue(m.subject.value, d.unit) : <span className="whitespace-nowrap text-ink-muted" title={m.subject?.exclusionReason ?? undefined}>Không có số liệu</span>}</td>}
                    {m.sufficient && m.stats ? (<>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtValue(m.stats.median, d.unit)}</td>
                      <td className="px-3 py-2 text-right tabular-nums">{fmtValue(m.stats.p25, d.unit)} – {fmtValue(m.stats.p75, d.unit)}</td>
                      <td className="px-3 py-2">{m.subject?.position ? <LabelBadge map={positionLabel} status={m.subject.position} /> : <span className="text-ink-muted">—</span>}</td>
                    </>) : (
                      <td colSpan={3} className="px-3 py-2 text-amber-800"><Badge tone="warning">Không đủ mẫu</Badge> <span className="text-xs">{m.message}</span></td>
                    )}
                    <td className="px-3 py-2 text-right tabular-nums" title={`Cần tối thiểu ${m.requiredSample}`}>{m.sampleSize}/{m.requiredSample}{m.restricted && <Lock className="ml-1 inline h-3 w-3" aria-label="Có dự án ngoài phạm vi – chỉ số tổng hợp" />}</td>
                  </tr>
                  {isOpen && <tr id={`bmk-d-${d.code}`}><td colSpan={cols} className="p-0"><MetricDetail m={m} /></td></tr>}
                </Fragment>
              );
            })}
          </tbody>
        ))}
      </table>
    </div>
  );
}

export function CriteriaSummary({ r, catalog }: { r: CompareResult; catalog?: DefinitionCatalog }) {
  const c = r.criteria;
  const name = (list: { code: string; name: string }[] | undefined, code: string | null) => (code ? list?.find(o => o.code === code)?.name ?? code : null);
  const parts = [
    `Loại công trình: ${c.projectTypeName ?? c.projectTypeCode}`,
    c.areaBand && `Diện tích: ${name(catalog?.areaBands, c.areaBand)}`,
    c.valueBand && `Giá trị: ${name(catalog?.valueBands, c.valueBand)}`,
    c.region && `Vùng: ${name(catalog?.regions, c.region)}`,
    (c.startYearFrom || c.startYearTo) && `Năm khởi công: ${c.startYearFrom ?? '…'}–${c.startYearTo ?? '…'}`,
    c.pricingType && `Hình thức HĐ: ${pricingLabel[c.pricingType] ?? c.pricingType}`,
    c.deliveryMethod && `Phương thức: ${name(catalog?.deliveryMethods, c.deliveryMethod)}`,
  ].filter(Boolean) as string[];
  return (
    <div className="space-y-2 text-sm" data-testid="bmk-criteria">
      <div className="flex flex-wrap gap-1.5">{parts.map(p => <Badge key={p} tone="info">{p}</Badge>)}</div>
      <p className="text-ink-muted">Bộ dữ liệu #{r.dataSetId} ngày {fmtDate(r.asOfDate)} · {r.candidateProjects} dự án cùng nhóm (không tính dự án đang xem).</p>
      {r.hiddenGroups.length > 0 && <p className="flex items-center gap-1.5 text-ink-muted"><Lock className="h-4 w-4" aria-hidden />Nhóm chỉ số bạn không có quyền xem: {r.hiddenGroups.map(g => groupLabel[g as keyof typeof groupLabel] ?? g).join(', ')}.</p>}
      {r.notes.map(n => <p key={n} className="flex items-start gap-1.5 text-ink-muted"><Info className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />{n}</p>)}
    </div>
  );
}

/** Benchmark attributes of a project – who may compare it with whom. */
export function ProfileCard({ p, catalog, canEdit, onEdit }: { p: ProfileDto; catalog?: DefinitionCatalog; canEdit: boolean; onEdit: () => void }) {
  const r = p.project;
  const opt = (list: { code: string; name: string }[] | undefined, c: string | null) => (c ? list?.find(o => o.code === c)?.name ?? c : '—');
  const facts: [string, string][] = [
    ['Loại công trình', r.projectTypeName ?? 'Chưa khai báo'], ['Diện tích sàn', r.grossFloorArea ? `${fmtNumber(r.grossFloorArea)} m² (${opt(catalog?.areaBands, p.areaBand)})` : 'Chưa khai báo'],
    ['Số tầng', r.floorsAbove != null || r.floorsBelow != null ? `${r.floorsAbove ?? 0} nổi · ${r.floorsBelow ?? 0} hầm` : '—'],
    ['Giá trị hợp đồng', `${fmtMoney(r.contractValue)}${p.valueBand ? ` (${opt(catalog?.valueBands, p.valueBand)})` : ''}`],
    ['Vùng / tỉnh', `${opt(catalog?.regions, r.region)}${r.province ? ` · ${r.province}` : ''}`], ['Phương thức thực hiện', opt(catalog?.deliveryMethods, r.deliveryMethod)],
    ['Hình thức hợp đồng', r.pricingType ? pricingLabel[r.pricingType] ?? r.pricingType : 'Chưa có hợp đồng doanh thu'],
    ['Khởi công / hoàn thành', `${fmtDate(r.startDate)} → ${fmtDate(r.actualEndDate ?? r.plannedEndDate)}${r.actualEndDate ? '' : ' (kế hoạch)'}`],
  ];
  return (
    <Card>
      <CardHeader title="Hồ sơ so sánh của dự án" subtitle="Chỉ so sánh với dự án cùng loại và cùng nhóm quy mô." actions={canEdit && <Button size="sm" variant="secondary" onClick={onEdit}>Cập nhật hồ sơ</Button>} />
      <div className="space-y-3 px-4 pb-4 sm:px-5">
        {r.benchmarkExcluded && <Alert tone="warning">Dự án được loại khỏi benchmark: {r.benchmarkExcludedReason}</Alert>}
        {p.missing.length > 0 && <Alert tone="info">Còn thiếu: {p.missing.join('; ')}.</Alert>}
        <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-2" data-testid="bmk-profile">
          {facts.map(([k, v]) => <div key={k} className="flex justify-between gap-3 border-b border-line/60 pb-1"><dt className="text-ink-muted">{k}</dt><dd className="text-right">{v}</dd></div>)}
        </dl>
      </div>
    </Card>
  );
}

export function ProfileDialog({ open, onClose, p, catalog, onSaved }: { open: boolean; onClose: () => void; p: ProfileDto; catalog?: DefinitionCatalog; onSaved: () => void }) {
  const r = p.project;
  const [f, setF] = useState({
    gfa: r.grossFloorArea?.toString() ?? '', above: r.floorsAbove?.toString() ?? '', below: r.floorsBelow?.toString() ?? '', region: r.region ?? '', province: r.province ?? '',
    delivery: r.deliveryMethod ?? '', excluded: r.benchmarkExcluded, reason: r.benchmarkExcludedReason ?? '',
  });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const num = (s: string) => (s.trim() === '' ? null : Number(s));
  const save = async () => {
    const e: Record<string, string> = {};
    const gfa = num(f.gfa), above = num(f.above), below = num(f.below);
    if (gfa != null && (!Number.isFinite(gfa) || gfa <= 0 || gfa > 10_000_000)) e.grossFloorArea = 'Diện tích sàn phải lớn hơn 0 và không quá 10 triệu m².';
    if (above != null && (!Number.isInteger(above) || above < 0 || above > 300)) e.floorsAbove = 'Số tầng nổi từ 0 đến 300.';
    if (below != null && (!Number.isInteger(below) || below < 0 || below > 20)) e.floorsBelow = 'Số tầng hầm từ 0 đến 20.';
    if (f.excluded && !f.reason.trim()) e.benchmarkExcludedReason = 'Nhập lý do loại dự án khỏi benchmark.';
    setErrors(e);
    if (Object.keys(e).length) return;
    setBusy(true);
    try {
      await benchmarkApi.updateProfile(r.id, {
        grossFloorArea: gfa, floorsAbove: above, floorsBelow: below, region: f.region || null, province: f.province.trim() || null,
        deliveryMethod: f.delivery || null, benchmarkExcluded: f.excluded, benchmarkExcludedReason: f.excluded ? f.reason.trim() : null,
      });
      toast.success('Đã cập nhật hồ sơ so sánh. Chỉ số sẽ thay đổi ở lần tính bộ dữ liệu tiếp theo.');
      onSaved(); onClose();
    } catch (err) {
      if (err instanceof HttpError) setErrors(err.fieldErrors);
      toast.error(err);
    } finally { setBusy(false); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Hồ sơ so sánh của dự án" description="Loại công trình được khai báo ở thông tin chung của dự án."
      footer={<><Button variant="secondary" onClick={onClose}>Hủy</Button><Button onClick={save} loading={busy}>Lưu</Button></>}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Tổng diện tích sàn (m²)" error={errors.grossFloorArea}><Input inputMode="decimal" value={f.gfa} onChange={e => setF({ ...f, gfa: e.target.value })} /></Field>
        <Field label="Phương thức thực hiện" error={errors.deliveryMethod}>
          <Select value={f.delivery} onChange={e => setF({ ...f, delivery: e.target.value })}><option value="">— Chưa khai báo —</option>{catalog?.deliveryMethods.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
        </Field>
        <Field label="Số tầng nổi" error={errors.floorsAbove}><Input inputMode="numeric" value={f.above} onChange={e => setF({ ...f, above: e.target.value })} /></Field>
        <Field label="Số tầng hầm" error={errors.floorsBelow}><Input inputMode="numeric" value={f.below} onChange={e => setF({ ...f, below: e.target.value })} /></Field>
        <Field label="Vùng" error={errors.region}>
          <Select value={f.region} onChange={e => setF({ ...f, region: e.target.value })}><option value="">— Chưa khai báo —</option>{catalog?.regions.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
        </Field>
        <Field label="Tỉnh / thành phố" error={errors.province}><Input value={f.province} maxLength={100} onChange={e => setF({ ...f, province: e.target.value })} /></Field>
      </div>
      <div className="mt-4 space-y-2">
        <Checkbox label="Loại dự án khỏi benchmark (ví dụ: công trình đặc thù, số liệu không đại diện)" checked={f.excluded} onChange={v => setF({ ...f, excluded: v })} />
        {f.excluded && <Field label="Lý do loại" required error={errors.benchmarkExcludedReason}><Textarea value={f.reason} maxLength={500} onChange={e => setF({ ...f, reason: e.target.value })} /></Field>}
      </div>
    </Modal>
  );
}
