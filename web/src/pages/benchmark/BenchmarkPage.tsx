import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { RefreshCw, Save, ShieldCheck } from 'lucide-react';
import {
  Alert, Badge, Button, Card, CardHeader, Checkbox, EmptyState, ErrorState, Field, Input, Modal, PageLoader, Select, Tabs, Textarea, toast,
} from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { LabelBadge, ProjectStatusBadge } from '../../components/StatusBadge';
import { ProjectPicker } from '../../components/EntityPicker';
import { useCan } from '../../hooks/usePermission';
import { benchmarkApi } from '../../services/benchmarkApi';
import { HttpError } from '../../services/http';
import type { CompareRequest, CompareResult, ConsentDto, DefinitionCatalog } from '../../types/benchmark';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtNumber } from '../../utils/format';
import { ComparisonTable, CriteriaSummary, DefinitionFacts } from '../../modules/benchmark/BenchmarkViews';
import { consentLabel, fmtValue, groupLabel, groupOrder, positionLabel, pricingLabel, triggerLabel } from '../../modules/benchmark/labels';

const TABS = [
  { key: 'compare', label: 'So sánh' }, { key: 'ranking', label: 'Xếp hạng dự án' }, { key: 'risk', label: 'Rủi ro chi phí' },
  { key: 'suppliers', label: 'Nhà cung cấp' }, { key: 'definitions', label: 'Định nghĩa chỉ số' }, { key: 'saved', label: 'Báo cáo đã lưu' },
  { key: 'data', label: 'Dữ liệu & chia sẻ' },
];

/** S6 – Project Benchmark: normalised metrics compared only between comparable projects, with sample size and data source on every number. */
export default function BenchmarkPage() {
  const [sp, setSp] = useSearchParams();
  const tab = TABS.some(t => t.key === sp.get('tab')) ? sp.get('tab')! : 'compare';
  const cat = useQuery({ queryKey: ['bmk-definitions'], queryFn: benchmarkApi.definitions, staleTime: 5 * 60_000 });
  return (
    <div className="space-y-4">
      <PageHeader title="Benchmark dự án" subtitle="So sánh chỉ số chuẩn hóa giữa các công trình tương đồng – có số mẫu, nguồn dữ liệu và bảo vệ quyền riêng tư." />
      <Tabs idPrefix="bmk" items={TABS} value={tab} onChange={k => setSp({ tab: k }, { replace: true })} />
      <div role="tabpanel" id={`bmk-panel-${tab}`} aria-labelledby={`bmk-${tab}`}>
        {cat.isLoading ? <PageLoader /> : cat.error || !cat.data ? <ErrorState error={cat.error} onRetry={() => cat.refetch()} /> : (<>
          {tab === 'compare' && <CompareTab catalog={cat.data} />}
          {tab === 'ranking' && <RankingTab catalog={cat.data} />}
          {tab === 'risk' && <CostRiskTab />}
          {tab === 'suppliers' && <SuppliersTab />}
          {tab === 'definitions' && <DefinitionsTab catalog={cat.data} />}
          {tab === 'saved' && <SavedTab catalog={cat.data} />}
          {tab === 'data' && <DataTab />}
        </>)}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ compare
function CompareTab({ catalog }: { catalog: DefinitionCatalog }) {
  const canManage = useCan(P.bmk.manage);
  const qc = useQueryClient();
  const [mode, setMode] = useState<'project' | 'criteria'>('project');
  const [projectId, setProjectId] = useState<number | null>(null);
  const [projectLabel, setProjectLabel] = useState<string | null>(null);
  const [c, setC] = useState({ type: '', area: '', value: '', region: '', from: '', to: '', pricing: '', delivery: '', industry: true });
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<{ req: CompareRequest; res: CompareResult } | null>(null);
  const [refused, setRefused] = useState<string | null>(null);
  const [saveOpen, setSaveOpen] = useState(false);
  const [title, setTitle] = useState('');
  const year = (s: string) => (s.trim() ? Number(s) : null);
  const run = async () => {
    const e: Record<string, string> = {};
    if (mode === 'project' && !projectId) e.projectId = 'Chọn dự án cần so sánh.';
    if (mode === 'criteria') {
      if (!c.type) e.projectTypeCode = 'Chọn loại công trình.';
      if (!c.area && !c.value) e.areaBand = 'Chọn nhóm diện tích hoặc nhóm giá trị để chỉ so sánh công trình tương đồng.';
    }
    const from = year(c.from), to = year(c.to);
    if ((from != null && (!Number.isInteger(from) || from < 1990 || from > 2100)) || (to != null && (!Number.isInteger(to) || to < 1990 || to > 2100))) e.startYearFrom = 'Năm khởi công không hợp lệ.';
    else if (from != null && to != null && from > to) e.startYearFrom = 'Năm bắt đầu phải nhỏ hơn hoặc bằng năm kết thúc.';
    setErrors(e);
    if (Object.keys(e).length) return;
    const req: CompareRequest = mode === 'project'
      ? { projectId, region: c.region || null, startYearFrom: from, startYearTo: to, pricingType: c.pricing || null, deliveryMethod: c.delivery || null, includeIndustry: c.industry }
      : { projectTypeCode: c.type, areaBand: c.area || null, valueBand: c.value || null, region: c.region || null, startYearFrom: from, startYearTo: to,
          pricingType: c.pricing || null, deliveryMethod: c.delivery || null, includeIndustry: c.industry };
    setBusy(true); setRefused(null);
    try {
      setResult({ req, res: await benchmarkApi.compare(req) });
    } catch (err) {
      setResult(null);
      if (err instanceof HttpError && err.status === 422) setRefused(err.message);
      else { if (err instanceof HttpError) setErrors(err.fieldErrors); toast.error(err); }
    } finally { setBusy(false); }
  };
  const save = async () => {
    if (!result || !title.trim()) { toast.error('Nhập tên báo cáo so sánh.'); return; }
    try {
      const r = await benchmarkApi.saveComparison(title.trim(), { ...result.req, dataSetId: result.res.dataSetId });
      toast.success(`Đã lưu báo cáo ${r.header.comparisonNo}.`);
      qc.invalidateQueries({ queryKey: ['bmk-comparisons'] });
      setSaveOpen(false); setTitle('');
    } catch (err) { toast.error(err); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Tiêu chí so sánh" subtitle="Hệ thống không so sánh trực tiếp công trình không tương đồng: luôn cùng loại công trình và cùng nhóm quy mô." />
        <div className="space-y-4 px-4 pb-4 sm:px-5">
          <fieldset className="flex flex-wrap gap-4 text-sm">
            <legend className="sr-only">Cách chọn nhóm so sánh</legend>
            {([['project', 'Theo một dự án'], ['criteria', 'Theo tiêu chí']] as const).map(([k, l]) => (
              <label key={k} className="inline-flex items-center gap-2"><input type="radio" name="bmk-mode" checked={mode === k} onChange={() => setMode(k)} />{l}</label>))}
          </fieldset>
          <div className="grid gap-3 md:grid-cols-3">
            {mode === 'project' ? (
              <Field label="Dự án" required error={errors.projectId} className="md:col-span-3" hint="Loại công trình và nhóm quy mô lấy từ hồ sơ của dự án.">
                <ProjectPicker value={projectId} valueLabel={projectLabel} onChange={(id, label) => { setProjectId(id); setProjectLabel(label); }} />
              </Field>
            ) : (<>
              <Field label="Loại công trình" required error={errors.projectTypeCode}>
                <Select value={c.type} onChange={e => setC({ ...c, type: e.target.value })}><option value="">— Chọn —</option>{catalog.projectTypes.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
              </Field>
              <Field label="Nhóm diện tích sàn" error={errors.areaBand}>
                <Select value={c.area} onChange={e => setC({ ...c, area: e.target.value })}><option value="">— Không lọc —</option>{catalog.areaBands.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
              </Field>
              <Field label="Nhóm giá trị hợp đồng" error={errors.valueBand}>
                <Select value={c.value} onChange={e => setC({ ...c, value: e.target.value })}><option value="">— Không lọc —</option>{catalog.valueBands.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
              </Field>
            </>)}
            <Field label="Vùng" error={errors.region}>
              <Select value={c.region} onChange={e => setC({ ...c, region: e.target.value })}><option value="">— Tất cả —</option>{catalog.regions.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
            </Field>
            <Field label="Năm khởi công từ" error={errors.startYearFrom}><Input inputMode="numeric" value={c.from} onChange={e => setC({ ...c, from: e.target.value })} placeholder="VD: 2020" /></Field>
            <Field label="Đến năm"><Input inputMode="numeric" value={c.to} onChange={e => setC({ ...c, to: e.target.value })} /></Field>
            <Field label="Hình thức hợp đồng" error={errors.pricingType}>
              <Select value={c.pricing} onChange={e => setC({ ...c, pricing: e.target.value })}><option value="">— Tất cả —</option>{catalog.pricingTypes.map(p => <option key={p} value={p}>{pricingLabel[p] ?? p}</option>)}</Select>
            </Field>
            <Field label="Phương thức thực hiện" error={errors.deliveryMethod}>
              <Select value={c.delivery} onChange={e => setC({ ...c, delivery: e.target.value })}><option value="">— Tất cả —</option>{catalog.deliveryMethods.map(o => <option key={o.code} value={o.code}>{o.name}</option>)}</Select>
            </Field>
            <div className="flex items-end pb-2"><Checkbox label="Kèm benchmark ngành (ẩn danh)" checked={c.industry} onChange={v => setC({ ...c, industry: v })} /></div>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button onClick={run} loading={busy}>So sánh</Button>
            {canManage && result && <Button variant="secondary" icon={<Save className="h-4 w-4" />} onClick={() => setSaveOpen(true)}>Lưu báo cáo</Button>}
          </div>
        </div>
      </Card>
      {refused && <Alert tone="warning"><span data-testid="bmk-refused">{refused}</span></Alert>}
      {result && (
        <Card>
          <CardHeader title={result.res.projectCode ? `${result.res.projectCode} – ${result.res.projectName}` : 'Nhóm công trình tương đồng'} />
          <div className="space-y-3 px-4 pb-4 sm:px-5">
            <CriteriaSummary r={result.res} catalog={catalog} />
            <ComparisonTable r={result.res} showSubject={result.res.projectId != null} />
          </div>
        </Card>)}
      <Modal open={saveOpen} onClose={() => setSaveOpen(false)} title="Lưu báo cáo so sánh" description="Lưu tiêu chí và bộ dữ liệu đang dùng; người mở lại chỉ thấy phần họ có quyền."
        footer={<><Button variant="secondary" onClick={() => setSaveOpen(false)}>Hủy</Button><Button onClick={save}>Lưu</Button></>}>
        <Field label="Tên báo cáo" required><Input value={title} maxLength={300} onChange={e => setTitle(e.target.value)} /></Field>
      </Modal>
    </div>
  );
}

// ------------------------------------------------------------------ ranking
function RankingTab({ catalog }: { catalog: DefinitionCatalog }) {
  const defs = catalog.definitions.filter(d => d.subject === 'PROJECT' && !catalog.hiddenGroups.includes(d.metricGroup));
  const [metric, setMetric] = useState(defs.find(d => d.code === 'COST_PER_M2')?.code ?? defs[0]?.code ?? '');
  const q = useQuery({ queryKey: ['bmk-ranking', metric], queryFn: () => benchmarkApi.ranking(metric), enabled: !!metric });
  return (
    <Card>
      <CardHeader title="Xếp hạng dự án trong nhóm tương đồng" subtitle="Mỗi dự án chỉ được xếp hạng trong nhóm cùng loại và cùng quy mô của chính nó." />
      <div className="space-y-3 px-4 pb-4 sm:px-5">
        <Field label="Chỉ số" className="max-w-md">
          <Select value={metric} onChange={e => setMetric(e.target.value)}>
            {groupOrder.filter(g => g !== 'SUPPLIER').map(g => (
              <optgroup key={g} label={groupLabel[g]}>{defs.filter(d => d.metricGroup === g).map(d => <option key={d.code} value={d.code}>{d.name}</option>)}</optgroup>))}
          </Select>
        </Field>
        {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (<>
          <p className="text-sm text-ink-muted">{q.data.message}</p>
          {q.data.items.length === 0 ? <EmptyState title="Chưa có dự án nào xếp hạng được" description="Cần đủ số dự án tương đồng có số liệu hợp lệ trong cùng nhóm." /> : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm" data-testid="bmk-ranking">
                <caption className="sr-only">Xếp hạng theo {q.data.definition.name}</caption>
                <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                  {['Dự án', 'Nhóm so sánh', 'Giá trị', 'Trung vị nhóm', 'Thứ hạng %', 'Đánh giá'].map((h, i) => <th key={h} scope="col" className={i === 2 || i === 3 || i === 4 ? 'px-3 py-2 text-right' : 'px-3 py-2 text-left'}>{h}</th>)}
                </tr></thead>
                <tbody className="divide-y divide-line">{q.data.items.map(r => (
                  <tr key={r.projectId}>
                    <th scope="row" className="px-3 py-2 text-left font-normal"><Link className="text-primary hover:underline" to={`/projects/${r.projectId}?tab=benchmark`}>{r.projectCode} – {r.projectName}</Link> <ProjectStatusBadge status={r.status} /></th>
                    <td className="px-3 py-2 text-ink-muted">{r.peerGroup} · {r.peerCount} dự án</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtValue(r.value, q.data!.definition.unit)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{fmtValue(r.peerMedian, q.data!.definition.unit)}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{r.percentRank == null ? '—' : `${Math.round(r.percentRank)}`}</td>
                    <td className="px-3 py-2">{r.position ? <LabelBadge map={positionLabel} status={r.position} /> : '—'}</td>
                  </tr>))}</tbody>
              </table>
            </div>)}
          {q.data.excludedReasons.length > 0 && (
            <details className="text-sm"><summary className="cursor-pointer">Không xếp hạng được {q.data.excludedCount} dự án – lý do</summary>
              <ul className="mt-1 list-disc pl-5 text-ink-muted">{q.data.excludedReasons.map(r => <li key={r.reason}>{r.reason}: {r.count}</li>)}</ul></details>)}
        </>)}
      </div>
    </Card>
  );
}

// ------------------------------------------------------------------ cost risk
function CostRiskTab() {
  const q = useQuery({ queryKey: ['bmk-costrisk'], queryFn: benchmarkApi.costRisk });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  return (
    <Card>
      <CardHeader title="Dự án đang có nguy cơ vượt chi phí" subtitle="Chi phí đã phát sinh + đã cam kết trên m² so với P75 chi phí/m² của các dự án tương đồng đã hoàn thành." />
      <div className="space-y-3 px-4 pb-4 sm:px-5">
        <p className="text-sm text-ink-muted">{d.message} Đã kiểm tra {d.checked} dự án{d.asOfDate ? ` · dữ liệu ngày ${fmtDate(d.asOfDate)}` : ''}.</p>
        {d.atRisk.length === 0 ? <EmptyState title="Không có dự án vượt ngưỡng" description="Không dự án đang thi công nào có chi phí/m² cao hơn P75 của nhóm tương đồng." /> : (
          <ul className="space-y-3" data-testid="bmk-risk">{d.atRisk.map(r => (
            <li key={r.projectId} className="rounded-lg border border-line p-3">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <Link className="font-medium text-primary hover:underline" to={`/projects/${r.projectId}?tab=benchmark`}>{r.projectCode} – {r.projectName}</Link>
                <Badge tone="danger">{fmtValue(r.exposurePerM2, 'VND/m²')} &gt; P75 {fmtValue(r.peerP75, 'VND/m²')}</Badge>
              </div>
              <p className="mt-1 text-sm text-ink-muted">{r.peerGroup} · {r.peerCount} dự án đã hoàn thành · trung vị {fmtValue(r.peerMedian, 'VND/m²')}{r.budgetPerM2 != null ? ` · ngân sách ${fmtValue(r.budgetPerM2, 'VND/m²')}` : ''} · {fmtNumber(r.grossFloorArea)} m²</p>
              <ul className="mt-2 list-disc pl-5 text-sm">{r.evidence.map(e => <li key={e}>{e}</li>)}</ul>
            </li>))}</ul>)}
        {d.notChecked.length > 0 && (
          <details className="text-sm"><summary className="cursor-pointer">Dự án chưa kiểm tra được – lý do</summary>
            <ul className="mt-1 list-disc pl-5 text-ink-muted">{d.notChecked.map(r => <li key={r.reason}>{r.reason}: {r.count}</li>)}</ul></details>)}
      </div>
    </Card>
  );
}

// ------------------------------------------------------------------ suppliers
function SuppliersTab() {
  const q = useQuery({ queryKey: ['bmk-suppliers'], queryFn: benchmarkApi.suppliers });
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  return (
    <Card>
      <CardHeader title="Benchmark nhà cung cấp và thầu phụ" subtitle={`Chỉ tính chỉ số khi có ít nhất ${d.minSourceCount} chứng từ nguồn. Nhà cung cấp không bao giờ xem được số liệu này.`} />
      <div className="space-y-3 px-4 pb-4 sm:px-5">
        <p className="text-sm text-ink-muted">{d.message}</p>
        {d.partners.length === 0 ? <EmptyState title="Chưa có dữ liệu nhà cung cấp" description="Cần giao hàng, kiểm tra đầu vào hoặc báo giá đã ghi nhận trong kỳ." /> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="bmk-suppliers">
              <caption className="sr-only">Chỉ số nhà cung cấp</caption>
              <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2 text-left">Đối tác</th>
                {d.definitions.map(x => <th key={x.code} scope="col" className="px-3 py-2 text-right" title={`${x.definition} – ${x.formula}`}>{x.name}</th>)}
                <th scope="col" className="px-3 py-2 text-right">Điểm đánh giá</th>
              </tr></thead>
              <tbody className="divide-y divide-line">{d.partners.map(p => (
                <tr key={p.partnerId}>
                  <th scope="row" className="px-3 py-2 text-left font-normal">{p.partnerCode} – {p.partnerName}</th>
                  {d.definitions.map(x => {
                    const m = p.metrics[x.code];
                    return <td key={x.code} className="px-3 py-2 text-right tabular-nums" title={m?.exclusionReason ?? `${m?.sourceCount ?? 0} chứng từ`}>
                      {m?.status === 'VALID' ? <>{fmtValue(m.value, x.unit)}<span className="block text-xs text-ink-muted">n = {m.sourceCount}</span></> : <span className="text-xs text-ink-muted">{m?.exclusionReason ?? 'Không có dữ liệu'}</span>}
                    </td>;
                  })}
                  <td className="px-3 py-2 text-right tabular-nums">{p.evaluationScore == null ? '—' : `${fmtNumber(p.evaluationScore)} (${p.evaluations})`}</td>
                </tr>))}</tbody>
            </table>
          </div>)}
      </div>
    </Card>
  );
}

// ------------------------------------------------------------------ definitions
function DefinitionsTab({ catalog }: { catalog: DefinitionCatalog }) {
  return (
    <div className="space-y-4">
      {catalog.hiddenGroups.length > 0 && <Alert tone="info">Bạn không có quyền xem số liệu nhóm: {catalog.hiddenGroups.map(g => groupLabel[g as keyof typeof groupLabel] ?? g).join(', ')}. Định nghĩa vẫn hiển thị để minh bạch.</Alert>}
      {groupOrder.map(g => (
        <Card key={g}>
          <CardHeader title={groupLabel[g]} />
          <ul className="divide-y divide-line" data-testid={`bmk-defs-${g}`}>{catalog.definitions.filter(d => d.metricGroup === g).map(d => (
            <li key={d.code} className="px-4 py-3 sm:px-5">
              <p className="mb-2 font-medium">{d.name} <span className="font-mono text-xs text-ink-muted">{d.code}</span></p>
              <DefinitionFacts d={d} />
            </li>))}</ul>
        </Card>))}
      <Card>
        <CardHeader title="Giới hạn hiện tại" subtitle="Những chỉ số chưa tính vì hệ thống chưa có dữ liệu nguồn đáng tin cậy – không ước lượng thay." />
        <ul className="list-disc space-y-1 px-9 pb-4 text-sm">{catalog.limitations.map(l => <li key={l}>{l}</li>)}</ul>
      </Card>
    </div>
  );
}

// ------------------------------------------------------------------ saved
function SavedTab({ catalog }: { catalog: DefinitionCatalog }) {
  const qc = useQueryClient();
  const canManage = useCan(P.bmk.manage);
  const [archived, setArchived] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const q = useQuery({ queryKey: ['bmk-comparisons', archived], queryFn: () => benchmarkApi.comparisons({ includeArchived: archived }) });
  const detail = useQuery({ queryKey: ['bmk-comparison', openId], queryFn: () => benchmarkApi.comparison(openId!), enabled: openId != null });
  const archive = async (id: number) => {
    try { await benchmarkApi.archiveComparison(id); toast.success('Đã lưu trữ báo cáo.'); qc.invalidateQueries({ queryKey: ['bmk-comparisons'] }); }
    catch (err) { toast.error(err); }
  };
  return (
    <Card>
      <CardHeader title="Báo cáo so sánh đã lưu" actions={<Checkbox label="Hiện cả báo cáo đã lưu trữ" checked={archived} onChange={setArchived} />} />
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState title="Chưa có báo cáo nào" description="Chạy một phép so sánh rồi bấm “Lưu báo cáo”." />
      ) : (
        <ul className="divide-y divide-line text-sm" data-testid="bmk-saved">{q.data.map(c => (
          <li key={c.id} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
            <button type="button" className="font-medium text-primary hover:underline" onClick={() => setOpenId(c.id)}>{c.comparisonNo} – {c.title}</button>
            {c.projectCode && <Badge tone="info">{c.projectCode}</Badge>}
            {c.status === 'ARCHIVED' && <Badge>Đã lưu trữ</Badge>}
            <span className="text-ink-muted">Dữ liệu {fmtDate(c.asOfDate)} · {c.createdByName ?? '—'} · {fmtDateTime(c.createdAt)}</span>
            {canManage && c.status === 'ACTIVE' && <Button size="sm" variant="ghost" className="ml-auto" onClick={() => archive(c.id)}>Lưu trữ</Button>}
          </li>))}</ul>)}
      <Modal open={openId != null} onClose={() => setOpenId(null)} size="xl" title={detail.data ? `${detail.data.header.comparisonNo} – ${detail.data.header.title}` : 'Báo cáo so sánh'}
        description="Kết quả được tính lại theo quyền của bạn trên bộ dữ liệu đã chốt khi lưu.">
        {detail.isLoading ? <PageLoader /> : detail.error || !detail.data ? <ErrorState error={detail.error} /> : (
          <div className="space-y-3"><CriteriaSummary r={detail.data.result} catalog={catalog} /><ComparisonTable r={detail.data.result} showSubject={detail.data.result.projectId != null} /></div>)}
      </Modal>
    </Card>
  );
}

// ------------------------------------------------------------------ data sets + consent
function DataTab() {
  const qc = useQueryClient();
  const canManage = useCan(P.bmk.manage);
  const canConsent = useCan(P.bmk.consentManage);
  const ds = useQuery({ queryKey: ['bmk-datasets'], queryFn: benchmarkApi.dataSets });
  const consent = useQuery({ queryKey: ['bmk-consent'], queryFn: benchmarkApi.consent });
  const [busy, setBusy] = useState(false);
  const compute = async () => {
    setBusy(true);
    try {
      const d = await benchmarkApi.compute();
      toast.success(`Đã tính bộ dữ liệu #${d.id}: ${d.validCount} chỉ số hợp lệ, ${d.excludedCount} bị loại có lý do.`);
      qc.invalidateQueries({ predicate: x => String(x.queryKey[0]).startsWith('bmk-') });
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Bộ dữ liệu benchmark" subtitle="Ảnh chụp chỉ số tại một ngày, tính từ chứng từ đã ghi sổ. Không nhập tay, không dùng số liệu mẫu."
          actions={canManage && <Button size="sm" icon={<RefreshCw className="h-4 w-4" />} loading={busy} onClick={compute}>Tính lại</Button>} />
        {ds.isLoading ? <PageLoader /> : ds.error || !ds.data ? <ErrorState error={ds.error} onRetry={() => ds.refetch()} /> : ds.data.length === 0 ? (
          <EmptyState title="Chưa có bộ dữ liệu" description="Bộ dữ liệu được tính theo lịch (6 giờ/lần) hoặc khi bấm “Tính lại”." />
        ) : (
          <ul className="divide-y divide-line text-sm" data-testid="bmk-datasets">{ds.data.map(d => (
            <li key={d.id} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
              <span className="font-medium">#{d.id} · {fmtDate(d.asOfDate)}</span>{d.isCurrent && <Badge tone="success">Đang dùng</Badge>}
              <span className="text-ink-muted">{triggerLabel[d.triggerType] ?? d.triggerType} · {d.projectCount} dự án · {d.partnerCount} đối tác · {d.validCount} hợp lệ · {d.excludedCount} bị loại · {d.sharedCount} giá trị chia sẻ ngành · {d.createdByName ?? 'Hệ thống'}</span>
            </li>))}</ul>)}
      </Card>
      {consent.isLoading ? <PageLoader /> : consent.error || !consent.data ? <ErrorState error={consent.error} onRetry={() => consent.refetch()} /> : <ConsentCard c={consent.data} canEdit={canConsent} />}
    </div>
  );
}

function ConsentCard({ c, canEdit }: { c: ConsentDto; canEdit: boolean }) {
  const qc = useQueryClient();
  const [draft, setDraft] = useState<Record<string, boolean>>(() => Object.fromEntries(c.categories.map(x => [x.category, x.decision === 'GRANTED'])));
  const [accepted, setAccepted] = useState(false);
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const changed = c.categories.filter(x => draft[x.category] !== (x.decision === 'GRANTED'));
  const save = async () => {
    if (changed.some(x => draft[x.category]) && !accepted) { toast.error('Cần xác nhận đã đọc chính sách chia sẻ dữ liệu.'); return; }
    setBusy(true);
    try {
      await benchmarkApi.setConsent({ decisions: changed.map(x => ({ category: x.category, granted: draft[x.category] })), policyVersion: c.policyVersion, note: note.trim() || null });
      toast.success('Đã ghi nhận quyết định chia sẻ dữ liệu.');
      setNote(''); setAccepted(false);
      qc.invalidateQueries({ queryKey: ['bmk-consent'] });
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  return (
    <Card>
      <CardHeader title="Benchmark ngành và đồng ý chia sẻ" subtitle={`Chính sách phiên bản ${c.policyVersion}`} />
      <div className="space-y-4 px-4 pb-4 sm:px-5" data-testid="bmk-consent">
        {!c.poolEnabled && <Alert tone="info">Kho benchmark ngành chưa được cấu hình trên máy chủ này (thiếu khóa ẩn danh). Doanh nghiệp vẫn dùng benchmark nội bộ bình thường.</Alert>}
        <div className="flex items-start gap-2 rounded-lg border border-line bg-slate-50 p-3 text-sm">
          <ShieldCheck className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden />
          <div className="space-y-1"><p className="whitespace-pre-line">{c.policyText}</p>
            <p className="text-ink-muted">Kết quả ngành chỉ hiển thị khi một nhóm có ít nhất {c.minEnterprises} doanh nghiệp và {c.minProjects} dự án.</p></div>
        </div>
        <div className="overflow-x-auto"><table className="w-full text-sm">
          <caption className="sr-only">Trạng thái đồng ý theo loại dữ liệu</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            {['Loại dữ liệu', 'Trạng thái', 'Đang chia sẻ', 'Quyết định gần nhất', canEdit ? 'Chia sẻ' : ''].map((h, i) => <th key={i} scope="col" className="px-3 py-2 text-left">{h}</th>)}
          </tr></thead>
          <tbody className="divide-y divide-line">{c.categories.map(x => (
            <tr key={x.category} data-testid={`bmk-consent-${x.category}`}>
              <th scope="row" className="px-3 py-2 text-left font-normal">{x.name}</th>
              <td className="px-3 py-2"><LabelBadge map={consentLabel} status={x.decision} /></td>
              <td className="px-3 py-2 tabular-nums">{x.contributedValues} giá trị</td>
              <td className="px-3 py-2 text-ink-muted">{x.decidedAt ? `${x.decidedByName ?? '—'} · ${fmtDateTime(x.decidedAt)} · v${x.policyVersion}` : '—'}</td>
              <td className="px-3 py-2">{canEdit && <Checkbox label={`Chia sẻ ${x.name}`} checked={!!draft[x.category]} onChange={v => setDraft({ ...draft, [x.category]: v })} disabled={!c.poolEnabled} />}</td>
            </tr>))}</tbody>
        </table></div>
        {canEdit && changed.length > 0 && (
          <div className="space-y-3 rounded-lg border border-line p-3">
            {changed.some(x => draft[x.category]) && <Checkbox label="Tôi đã đọc và đồng ý chính sách chia sẻ dữ liệu ẩn danh ở trên" checked={accepted} onChange={setAccepted} />}
            {changed.some(x => !draft[x.category]) && <p className="text-sm text-ink-muted">Thu hồi sẽ xóa ngay toàn bộ giá trị đã đóng góp của loại dữ liệu đó khỏi kho ngành.</p>}
            <Field label="Ghi chú"><Textarea value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>
            <Button onClick={save} loading={busy}>Ghi nhận quyết định</Button>
          </div>)}
        {c.history.length > 0 && (
          <details className="text-sm"><summary className="cursor-pointer">Lịch sử quyết định ({c.history.length})</summary>
            <ul className="mt-2 space-y-1">{c.history.map(h => (
              <li key={h.id}><LabelBadge map={consentLabel} status={h.decision} /> {groupLabel[h.category as keyof typeof groupLabel] ?? h.category} · v{h.policyVersion} · {h.decidedByName ?? '—'} · {fmtDateTime(h.decidedAt)}{h.note ? ` – ${h.note}` : ''}</li>))}</ul></details>)}
      </div>
    </Card>
  );
}
