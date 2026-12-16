import { useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { Camera, ScanSearch } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Modal, PageLoader, Select, Textarea, toast } from '../../design-system';
import { DataTable } from '../../components/DataTable';
import { LabelBadge } from '../../components/StatusBadge';
import { useCan } from '../../hooks/usePermission';
import { costIntelApi } from '../../services/intelligenceApi';
import { HttpError } from '../../services/http';
import type { CostAnomaly, CostIntelligence } from '../../types/intelligence';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney, fmtPercent } from '../../utils/format';
import { ProfitByWbsCard } from '../estimates/ProfitByWbsCard';
import { anomalyRules, anomalySeverity, anomalyStatus, revenueSource } from './labels';

type Kind = 'actual' | 'plan' | 'forecast';
const kindLabel: Record<Kind, { label: string; hint: string; cls: string }> = {
  actual: { label: 'Thực tế', hint: 'Số đã ghi sổ chi phí dự án', cls: 'border-l-success' },
  plan: { label: 'Kế hoạch', hint: 'Ngân sách được duyệt, hợp đồng', cls: 'border-l-info' },
  forecast: { label: 'Dự báo', hint: 'Ước tính đến khi hoàn thành – không phải số thực tế', cls: 'border-l-warning' },
};

/** A group of figures with an explicit kind, so nobody mistakes a forecast for an actual. */
export function FigureGroup({ kind, rows, currency }: { kind: Kind; rows: { label: string; value: number | null; percent?: boolean; note?: string }[]; currency: string }) {
  const k = kindLabel[kind];
  return (
    <Card className={`border-l-4 ${k.cls}`}>
      <CardHeader title={<span className="flex flex-wrap items-center gap-x-2 gap-y-1"><span className="whitespace-nowrap">{k.label}</span><Badge>{k.hint}</Badge></span>} />
      <dl className="divide-y divide-line text-sm">
        {rows.map(r => (
          <div key={r.label} className="flex items-baseline justify-between gap-4 px-4 py-2 sm:px-5">
            <dt className="text-ink-muted">{r.label}{r.note && <span className="block text-xs">{r.note}</span>}</dt>
            <dd className={`whitespace-nowrap font-medium tabular-nums ${r.value != null && r.value < 0 ? 'text-danger' : ''}`}>{r.percent ? fmtPercent(r.value) : fmtMoney(r.value, currency)}</dd>
          </div>))}
      </dl>
    </Card>
  );
}

function EarnedValueCard({ d }: { d: CostIntelligence }) {
  const ev = d.earnedValue;
  return (
    <Card>
      <CardHeader title="Giá trị thu được (EV)" subtitle="Chỉ tính khi ngân sách gắn WBS, có ngày kế hoạch và khối lượng đã được xác nhận." />
      <CardBody>
        {!ev.available ? (
          <Alert tone="info">
            <p className="font-medium">Chưa đủ dữ liệu tin cậy để tính CPI/SPI:</p>
            <ul className="mt-1 list-disc pl-5">{ev.missing.map(m => <li key={m}>{m}</li>)}</ul>
          </Alert>
        ) : (
          <dl className="grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
            <div><dt className="text-ink-muted">EV</dt><dd className="font-medium tabular-nums">{fmtMoney(ev.earnedValue, d.currencyCode)}</dd></div>
            <div><dt className="text-ink-muted">PV</dt><dd className="font-medium tabular-nums">{fmtMoney(ev.plannedValue, d.currencyCode)}</dd></div>
            <div><dt className="text-ink-muted">CPI</dt><dd className={`font-medium tabular-nums ${ev.cpi != null && ev.cpi < 1 ? 'text-danger' : ''}`}>{ev.cpi ?? '—'}</dd></div>
            <div><dt className="text-ink-muted">SPI</dt><dd className={`font-medium tabular-nums ${ev.spi != null && ev.spi < 1 ? 'text-danger' : ''}`}>{ev.spi ?? '—'}</dd></div>
            <div className="col-span-2"><dt className="text-ink-muted">EAC theo CPI (dự báo)</dt><dd className="font-medium tabular-nums">{fmtMoney(ev.eacByCpi, d.currencyCode)}</dd></div>
            <div className="col-span-2"><dt className="text-ink-muted">Độ phủ WBS của ngân sách</dt><dd className="font-medium tabular-nums">{fmtPercent(ev.wbsCoveragePct)}</dd></div>
            {ev.missing.length > 0 && <p className="col-span-full text-xs text-ink-muted">{ev.missing.join(' ')}</p>}
          </dl>
        )}
      </CardBody>
    </Card>
  );
}

function DecideDialog({ anomaly, onClose }: { anomaly: CostAnomaly | null; onClose: () => void }) {
  const qc = useQueryClient();
  const [status, setStatus] = useState<'ACKNOWLEDGED' | 'RESOLVED' | 'DISMISSED'>('ACKNOWLEDGED');
  const [note, setNote] = useState(''); const [err, setErr] = useState<string>(); const [busy, setBusy] = useState(false);
  const needNote = status !== 'ACKNOWLEDGED';
  const save = async () => {
    if (!anomaly) return;
    if (needNote && !note.trim()) return setErr('Ghi rõ lý do/biện pháp.');
    setBusy(true); setErr(undefined);
    try {
      await costIntelApi.decide(anomaly.id, status, note.trim() || null, anomaly.rowVersion);
      toast.success('Đã cập nhật cảnh báo.');
      qc.invalidateQueries({ queryKey: ['cost-intel'] });
      setNote(''); onClose();
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); } finally { setBusy(false); }
  };
  return (
    <Modal open={!!anomaly} onClose={onClose} title={anomaly?.title ?? ''} description="Hệ thống chỉ phát hiện và giải thích; quyết định xử lý là của người phụ trách."
      footer={<><Button variant="secondary" onClick={onClose}>Đóng</Button><Button loading={busy} onClick={save}>Lưu</Button></>}>
      {anomaly && (
        <div className="space-y-3 text-sm">
          {err && <Alert tone="danger">{err}</Alert>}
          <p>{anomaly.explanation}</p>
          <p className="text-ink-muted"><span className="font-medium text-ink">Gợi ý: </span>{anomaly.suggestion}</p>
          <p className="text-xs text-ink-muted">Độ tin cậy {Math.round(anomaly.confidence * 100)}% · nguồn {anomaly.sourceType}{anomaly.sourceRef ? ` ${anomaly.sourceRef}` : ''} · phát hiện {fmtDateTime(anomaly.firstDetectedAt)}</p>
          <details><summary className="cursor-pointer text-xs text-primary">Bằng chứng</summary><pre className="mt-1 max-h-48 overflow-auto rounded bg-slate-50 p-2 text-xs">{JSON.stringify(anomaly.evidence, null, 2)}</pre></details>
          <Field label="Quyết định"><Select value={status} onChange={e => setStatus(e.target.value as typeof status)}>
            {anomaly.status === 'OPEN' && <option value="ACKNOWLEDGED">Ghi nhận, đang kiểm tra</option>}
            <option value="RESOLVED">Đã xử lý</option><option value="DISMISSED">Bỏ qua (hợp lệ)</option></Select></Field>
          <Field label="Ghi chú" required={needNote}><Textarea value={note} onChange={e => setNote(e.target.value)} /></Field>
        </div>
      )}
    </Modal>
  );
}

/** Project tab "Lợi nhuận": profit picture, earned value (only when reliable), rule-based anomalies and the daily trend. */
export function ProjectProfitTab({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canManage = useCan(P.fin.anomalyManage);
  const [page, setPage] = useState(1); const [status, setStatus] = useState(''); const [open, setOpen] = useState<CostAnomaly | null>(null); const [busy, setBusy] = useState(false);
  const q = useQuery({ queryKey: ['cost-intel', projectId], queryFn: () => costIntelApi.get(projectId) });
  const an = useQuery({ queryKey: ['cost-intel', 'anomalies', projectId, page, status], queryFn: () => costIntelApi.anomalies(projectId, { page, pageSize: 20, status: status || undefined }), placeholderData: keepPreviousData });
  const run = async (fn: () => Promise<unknown>, ok: (r: never) => string) => {
    setBusy(true);
    try { const r = await fn(); toast.success(ok(r as never)); qc.invalidateQueries({ queryKey: ['cost-intel'] }); }
    catch (e) { toast.error(e); } finally { setBusy(false); }
  };
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!q.data) return <PageLoader />;
  const d = q.data, c = d.currencyCode;
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-ink-muted">Cập nhật {fmtDateTime(d.asOf)} · doanh thu: {revenueSource[d.revenueSource]}</p>
        {canManage && <div className="flex flex-wrap gap-2">
          <Button variant="secondary" size="sm" loading={busy} icon={<Camera className="h-4 w-4" />} onClick={() => run(() => costIntelApi.snapshot(projectId), () => 'Đã chụp số liệu lợi nhuận hôm nay.')}>Chụp số liệu</Button>
          <Button size="sm" loading={busy} icon={<ScanSearch className="h-4 w-4" />}
            onClick={() => run(() => costIntelApi.scan(projectId), (r: { found: number; new: number; cleared: number }) => `Quét xong: ${r.found} phát hiện, ${r.new} mới, ${r.cleared} đã hết.`)}>Quét bất thường</Button>
        </div>}
      </div>
      {d.eacWarnings.map(w => <Alert key={w} tone="warning">{w}</Alert>)}
      <div className="grid gap-4 lg:grid-cols-3">
        <FigureGroup kind="actual" currency={c} rows={[
          { label: 'Chi phí cam kết', value: d.committed }, { label: 'Chi phí phát sinh', value: d.incurred }, { label: 'Đã chi', value: d.settled },
          { label: 'Doanh thu đã nghiệm thu', value: d.revenueIncurred }, { label: 'Chi phí chưa gắn mã', value: d.unallocatedCost }]} />
        <FigureGroup kind="plan" currency={c} rows={[
          { label: 'Doanh thu hợp đồng', value: d.revenueAtCompletion }, { label: `Ngân sách gốc${d.originalBudgetVersion ? ` (v${d.originalBudgetVersion})` : ''}`, value: d.originalBudget },
          { label: `Ngân sách hiện hành${d.currentBudgetVersion ? ` (v${d.currentBudgetVersion})` : ''}`, value: d.currentBudget }, { label: 'Biên lợi nhuận theo ngân sách', value: d.budgetedMarginPct, percent: true }]} />
        <FigureGroup kind="forecast" currency={c} rows={[
          { label: 'Chi phí dự kiến hoàn thành (EAC)', value: d.estimateAtCompletion }, { label: 'Chi phí còn lại (ETC)', value: d.estimateToComplete },
          { label: 'Lợi nhuận dự kiến', value: d.projectedProfit, note: d.projectedProfit == null ? 'Chưa có doanh thu để tính' : undefined },
          { label: 'Biên lợi nhuận dự kiến', value: d.marginPct, percent: true }]} />
      </div>
      <EarnedValueCard d={d} />

      <ProfitByWbsCard projectId={projectId} />

      <Card>
        <CardHeader title="Cảnh báo bất thường chi phí" subtitle={`${d.openAnomalies} đang mở · ${d.highAnomalies} mức cao. Phát hiện theo quy tắc có bằng chứng; hệ thống không tự sửa ngân sách hay chứng từ.`}
          actions={<Field label="Trạng thái"><Select value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}>
            <option value="">Cần xử lý</option><option value="ALL">Tất cả</option>{Object.entries(anomalyStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select></Field>} />
        <DataTable caption="Cảnh báo bất thường chi phí" data={an.data} loading={an.isLoading} error={an.error} onRetry={() => an.refetch()} rowKey={a => a.id} onPage={setPage}
          onRowClick={a => canManage && ['OPEN', 'ACKNOWLEDGED'].includes(a.status) ? setOpen(a) : undefined}
          columns={[
            { key: 'sev', header: 'Mức', cell: a => <LabelBadge map={anomalySeverity} status={a.severity} /> },
            { key: 'title', header: 'Phát hiện', cell: a => <div><p>{a.title}</p><p className="text-xs text-ink-muted">{anomalyRules[a.ruleCode] ?? a.ruleCode} · tin cậy {Math.round(a.confidence * 100)}%</p></div> },
            { key: 'risk', header: 'Giá trị rủi ro', cell: a => fmtMoney(a.amountAtRisk, c), align: 'right', hideBelow: 'md' },
            { key: 'status', header: 'Trạng thái', cell: a => <LabelBadge map={anomalyStatus} status={a.status} /> },
            { key: 'at', header: 'Lần cuối', cell: a => fmtDateTime(a.lastDetectedAt), hideBelow: 'md' },
          ]}
          mobileCard={a => <div className="space-y-1"><div className="flex gap-1"><LabelBadge map={anomalySeverity} status={a.severity} /><LabelBadge map={anomalyStatus} status={a.status} /></div>
            <p className="text-sm">{a.title}</p><p className="text-xs text-ink-muted">{fmtMoney(a.amountAtRisk, c)}</p></div>}
          empty={<EmptyState title="Không có cảnh báo cần xử lý" description="Quét tự động mỗi 6 giờ; có thể quét ngay bằng nút Quét bất thường." />} />
      </Card>

      <Card>
        <CardHeader title="Diễn biến lợi nhuận dự kiến" subtitle="Số liệu chụp hằng ngày (dự báo tại thời điểm chụp)." />
        {d.trend.length === 0 ? <CardBody><EmptyState title="Chưa có số liệu chụp" /></CardBody> : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <caption className="sr-only">Diễn biến lợi nhuận dự kiến theo ngày</caption>
              <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted"><tr>
                <th scope="col" className="px-3 py-2">Ngày</th><th scope="col" className="px-3 py-2 text-right">Phát sinh (thực tế)</th>
                <th scope="col" className="px-3 py-2 text-right">EAC (dự báo)</th><th scope="col" className="px-3 py-2 text-right">Lợi nhuận dự kiến</th>
                <th scope="col" className="px-3 py-2 text-right">Biên</th><th scope="col" className="px-3 py-2 text-right">Tiến độ</th></tr></thead>
              <tbody className="divide-y divide-line">{d.trend.map(t => (
                <tr key={t.id}><td className="px-3 py-2">{fmtDate(t.snapshotDate)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(t.incurred, c)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(t.estimateAtCompletion, c)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(t.projectedProfit, c)}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{fmtPercent(t.marginPct)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtPercent(t.progressPercent)}</td></tr>))}
              </tbody>
            </table>
          </div>)}
      </Card>

      <Card>
        <CardHeader title="Theo mã chi phí" subtitle="Lệch = ngân sách − EAC. Phương pháp EAC ghi rõ trên từng dòng." />
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <caption className="sr-only">Chi phí theo mã chi phí</caption>
            <thead className="bg-slate-50 text-left text-xs uppercase text-ink-muted"><tr>
              <th scope="col" className="px-3 py-2">Mã</th><th scope="col" className="px-3 py-2 text-right">Ngân sách</th><th scope="col" className="px-3 py-2 text-right">Cam kết</th>
              <th scope="col" className="px-3 py-2 text-right">Phát sinh</th><th scope="col" className="px-3 py-2 text-right">EAC</th><th scope="col" className="px-3 py-2 text-right">Lệch</th></tr></thead>
            <tbody className="divide-y divide-line">{d.lines.map(l => (
              <tr key={l.costCodeId ?? 'none'}><td className="px-3 py-2"><span className="font-medium">{l.costCode}</span> <span className="text-ink-muted">{l.costName}</span>
                <span className="block text-xs text-ink-muted">{l.eacMethod === 'INCURRED_PLUS_ETC' ? 'EAC = phát sinh + ETC dự báo' : 'EAC = max(cam kết, phát sinh) – chưa có dự báo'}</span></td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(l.budget, c)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(l.committed, c)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(l.incurred, c)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(l.estimateAtCompletion, c)}</td>
                <td className={`px-3 py-2 text-right tabular-nums ${l.variance < 0 ? 'text-danger' : ''}`}>{fmtMoney(l.variance, c)}</td></tr>))}
            </tbody>
          </table>
        </div>
      </Card>
      <DecideDialog anomaly={open} onClose={() => setOpen(null)} />
    </div>
  );
}
