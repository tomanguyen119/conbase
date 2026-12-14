import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Area, CartesianGrid, ComposedChart, Legend, Line, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { AlertTriangle, ArrowRight, Bot, Lightbulb, Lock, TrendingUp } from 'lucide-react';
import { Alert, Badge, Button, EmptyState, cx } from '../../design-system';
import { fmtCompactMoney, fmtDateTime } from '../../utils/format';
import { Lineage } from './components';
import { formatMeasure } from './format';
import { insightKindLabel, severityLabel, severityTone } from './insightLabels';
import type { InsightAnomalies, InsightCross, InsightForecast, InsightNarrative, InsightRecommendation, InsightResult, InsightVariance } from '../../types/studio';

// Categorical slot 1 (blue) of the validated analytics palette for the measure; the forecast continues the same series, dashed, with a soft band.
const ACTUAL = '#2563eb', FORECAST = '#2563eb', BAND = '#bfdbfe';
const axis = { fontSize: 12, fill: '#64748B' };

const pointKindLabel = { ACTUAL: 'Thực tế', PARTIAL: 'Tháng hiện tại (chưa đủ tháng)', FORECAST: 'Dự báo' } as const;
const narrativeMessage: Record<string, string> = {
  NO_PERMISSION: 'Bạn chưa có quyền dùng trợ lý AI – kết quả phân tích vẫn đầy đủ.',
  NO_PROVIDER: 'Doanh nghiệp chưa bật nhà cung cấp AI – kết quả phân tích vẫn đầy đủ.',
  BUDGET: 'Đã hết hạn mức AI của kỳ này – kết quả phân tích vẫn đầy đủ.',
  REFUSED: 'AI từ chối diễn giải – kết quả phân tích vẫn đầy đủ.',
  ERROR: 'Không gọi được AI – kết quả phân tích vẫn đầy đủ.',
  EMPTY: 'AI không trả lời được dựa trên các dữ kiện đã tính.',
};

function fmt(r: Pick<InsightResult, 'unit' | 'decimals'>, v: number | null | undefined) { return formatMeasure(v ?? null, r.unit, r.decimals); }
const pct = (v: number | null | undefined) => (v == null ? '—' : `${v > 0 ? '+' : ''}${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`);

export function ForecastView({ r, f, height = 280 }: { r: InsightResult; f: InsightForecast; height?: number }) {
  const [table, setTable] = useState(false);
  const rows = f.points.map(p => ({
    ...p,
    // the current month holds data to date only: it is shown in the table, never drawn as a (falling) actual value
    actualLine: p.kind === 'ACTUAL' ? p.actual : null,
    // The fitted line is drawn only where it is a forecast; on history the actual is what is shown.
    forecastLine: p.kind === 'ACTUAL' ? null : p.forecast,
    band: p.low80 != null && p.high80 != null ? [p.low80, p.high80] : null,
  }));
  // join the dashed line to the last actual so the two read as one series
  const lastActual = [...rows].reverse().find(x => x.kind === 'ACTUAL');
  if (lastActual) lastActual.forecastLine = lastActual.actual;
  const money = r.unit === 'MONEY';
  const tick = (v: number) => (money ? fmtCompactMoney(v) : v.toLocaleString('vi-VN'));
  return (
    <div className="space-y-2" data-testid="forecast-view">
      <p className="flex flex-wrap items-center gap-2 text-xs text-ink-muted">
        <Badge tone="warning">Dự báo – không phải số thực tế</Badge>
        <span>Đường liền: số thực tế · đường nét đứt: dự báo · vùng nhạt: khoảng 80%.</span>
      </p>
      <div style={{ height }} role="img" aria-label={`Biểu đồ ${r.measureName ?? ''}: thực tế và dự báo theo tháng`}>
        <ResponsiveContainer width="100%" height="100%">
          <ComposedChart data={rows} margin={{ top: 8, right: 12, bottom: 0, left: 4 }}>
            <CartesianGrid stroke="#E2E8F0" vertical={false} />
            <XAxis dataKey="period" tick={axis} tickLine={false} axisLine={{ stroke: '#CBD5E1' }} />
            <YAxis tick={axis} tickLine={false} axisLine={false} width={money ? 64 : 48} tickFormatter={tick} />
            <Tooltip formatter={(v: unknown, name: string) => [Array.isArray(v) ? `${fmt(r, v[0] as number)} – ${fmt(r, v[1] as number)}` : fmt(r, v as number), name]}
              labelFormatter={(l: string) => { const p = f.points.find(x => x.period === l); return p ? `${l} · ${pointKindLabel[p.kind]}` : l; }} />
            <Legend wrapperStyle={{ fontSize: 12 }} />
            <Area dataKey="band" name="Khoảng dự báo 80%" stroke="none" fill={BAND} fillOpacity={0.6} isAnimationActive={false} connectNulls={false} />
            <Line dataKey="actualLine" name="Thực tế" stroke={ACTUAL} strokeWidth={2} dot={{ r: 4 }} isAnimationActive={false} connectNulls={false} />
            <Line dataKey="forecastLine" name="Dự báo" stroke={FORECAST} strokeWidth={2} strokeDasharray="6 4" dot={{ r: 4, fill: '#fff' }} isAnimationActive={false} connectNulls={false} />
          </ComposedChart>
        </ResponsiveContainer>
      </div>
      <Button size="sm" variant="ghost" onClick={() => setTable(t => !t)} aria-expanded={table}>{table ? 'Ẩn bảng số liệu' : 'Xem bảng số liệu'}</Button>
      {table && (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[34rem] text-sm" data-testid="forecast-table">
            <caption className="sr-only">Số liệu thực tế và dự báo</caption>
            <thead><tr className="border-b border-line text-left text-xs text-ink-muted"><th className="py-1.5 pr-3">Tháng</th><th className="pr-3">Loại</th><th className="pr-3 text-right">Thực tế</th><th className="pr-3 text-right">Dự báo</th><th className="text-right">Khoảng 80%</th></tr></thead>
            <tbody>
              {f.points.map(p => (
                <tr key={p.period} className="border-b border-line/60">
                  <td className="py-1.5 pr-3">{p.period}</td>
                  <td className="pr-3">{p.kind === 'FORECAST' ? <Badge tone="warning">Dự báo</Badge> : p.kind === 'PARTIAL' ? <Badge tone="info">Chưa đủ tháng</Badge> : 'Thực tế'}</td>
                  <td className="pr-3 text-right tabular-nums">{fmt(r, p.actual)}</td>
                  <td className="pr-3 text-right tabular-nums">{p.kind === 'ACTUAL' ? '' : fmt(r, p.forecast)}</td>
                  <td className="text-right tabular-nums">{p.low80 != null ? `${fmt(r, p.low80)} – ${fmt(r, p.high80)}` : ''}</td>
                </tr>))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

export function AnomalyView({ r, a }: { r: InsightResult; a: InsightAnomalies }) {
  if (a.items.length === 0) return <EmptyState title="Không phát hiện bất thường" description={`Đã xét ${a.evaluated} giá trị bằng ${a.method}.`} />;
  const peers = a.mode === 'PEERS';
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[36rem] text-sm" data-testid="anomaly-table">
        <caption className="sr-only">Các giá trị bất thường</caption>
        <thead><tr className="border-b border-line text-left text-xs text-ink-muted">
          {peers && <th className="py-1.5 pr-3">Nhóm so sánh</th>}
          <th className="py-1.5 pr-3">{a.mode === 'TIME' ? 'Tháng' : 'Đối tượng'}</th><th className="pr-3 text-right">Giá trị</th><th className="pr-3 text-right">Mức thường gặp (trung vị)</th>
          <th className="pr-3 text-right">Chênh lệch</th><th>Mức độ</th>
        </tr></thead>
        <tbody>
          {a.items.map((x, i) => (
            <tr key={i} className="border-b border-line/60">
              {peers && <td className="py-1.5 pr-3">{x.groupLabel ?? x.groupKey ?? '(trống)'}</td>}
              <td className="py-1.5 pr-3 font-medium">{x.label ?? x.key ?? '(trống)'}</td>
              <td className="pr-3 text-right tabular-nums">{fmt(r, x.value)}</td>
              <td className="pr-3 text-right tabular-nums">{fmt(r, x.expected)}</td>
              <td className={cx('pr-3 text-right tabular-nums', x.direction === 'HIGH' ? 'text-red-700' : 'text-sky-800')}>{pct(x.deviationPct)}</td>
              <td><Badge tone={severityTone[x.severity] ?? 'neutral'}>{severityLabel[x.severity] ?? x.severity}</Badge></td>
            </tr>))}
        </tbody>
      </table>
      <p className="mt-1 text-xs text-ink-muted">Đã xét {a.evaluated} giá trị{a.groups > 0 ? ` trong ${a.groups} nhóm` : ''}{a.skippedGroups > 0 ? ` · bỏ qua ${a.skippedGroups} nhóm không đủ dữ liệu` : ''} · {a.method}</p>
    </div>
  );
}

export function VarianceView({ r, v }: { r: InsightResult; v: InsightVariance }) {
  return (
    <div className="space-y-2">
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        {[[v.periodALabel, fmt(r, v.totalA)], [v.periodBLabel, fmt(r, v.totalB)], ['Chênh lệch', fmt(r, v.totalDelta)], ['Tỷ lệ', pct(v.totalDeltaPct)]].map(([k, x]) => (
          <div key={k} className="min-w-0 rounded-lg border border-line p-3"><dt className="text-xs text-ink-muted">{k}</dt><dd className="mt-1 break-words font-semibold tabular-nums">{x}</dd></div>))}
      </dl>
      {v.items.length === 0 ? <EmptyState title="Không có dữ liệu" description="Hai kỳ đều không có số liệu trong phạm vi quyền của bạn." /> : (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[34rem] text-sm" data-testid="variance-table">
            <caption className="sr-only">Đóng góp vào biến động</caption>
            <thead><tr className="border-b border-line text-left text-xs text-ink-muted">
              <th className="py-1.5 pr-3">Đối tượng</th><th className="pr-3 text-right">{v.periodALabel}</th><th className="pr-3 text-right">{v.periodBLabel}</th>
              <th className="pr-3 text-right">Chênh lệch</th>{v.additive && <th className="text-right">Tỷ trọng đóng góp</th>}
            </tr></thead>
            <tbody>
              {v.items.map((x, i) => (
                <tr key={i} className="border-b border-line/60">
                  <td className="py-1.5 pr-3 font-medium">{x.label ?? x.key ?? '(trống)'}</td>
                  <td className="pr-3 text-right tabular-nums">{fmt(r, x.a)}</td>
                  <td className="pr-3 text-right tabular-nums">{fmt(r, x.b)}</td>
                  <td className={cx('pr-3 text-right tabular-nums', (x.delta ?? 0) > 0 ? 'text-red-700' : (x.delta ?? 0) < 0 ? 'text-green-800' : '')}>{fmt(r, x.delta)}</td>
                  {v.additive && <td className="text-right tabular-nums">{pct(x.sharePct).replace('+', '')}</td>}
                </tr>))}
            </tbody>
          </table>
          {v.otherCount > 0 && <p className="mt-1 text-xs text-ink-muted">Còn {v.otherCount} đối tượng khác có biến động nhỏ hơn.</p>}
        </div>
      )}
    </div>
  );
}

export function CrossView({ c }: { c: InsightCross }) {
  if (c.rows.length === 0) return <EmptyState title="Không có dữ liệu" description="Không có đối tượng nào trong phạm vi quyền của bạn." />;
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[40rem] text-sm" data-testid="cross-table">
        <caption className="sr-only">Chỉ số liên phân hệ theo {c.dimensionLabel}</caption>
        <thead><tr className="border-b border-line text-left text-xs text-ink-muted">
          <th className="sticky left-0 bg-white py-1.5 pr-3">{c.dimensionLabel}</th>
          {c.measures.map(m => <th key={m.code} className="pr-3 text-right">{m.name}</th>)}
        </tr></thead>
        <tbody>
          {c.rows.map((row, i) => (
            <tr key={i} className="border-b border-line/60">
              <td className="sticky left-0 bg-white py-1.5 pr-3 font-medium">
                {row.worst && <span className="sr-only">{severityLabel[row.worst]}: </span>}
                {row.worst && <AlertTriangle aria-hidden className={cx('mr-1 inline h-3.5 w-3.5', row.worst === 'CRITICAL' ? 'text-red-600' : 'text-amber-600')} />}
                {row.label ?? row.key ?? '(trống)'}
              </td>
              {row.values.map((v, j) => <td key={j} className="pr-3 text-right tabular-nums">{formatMeasure(v, c.measures[j].unit, c.measures[j].decimals)}</td>)}
            </tr>))}
        </tbody>
      </table>
      {c.truncated && <p className="mt-1 text-xs text-ink-muted">Chỉ hiển thị một phần – hãy lọc hẹp hơn.</p>}
    </div>
  );
}

export function Recommendations({ items, limit }: { items: InsightRecommendation[]; limit?: number }) {
  if (items.length === 0) return <p className="text-sm text-ink-muted">Không có khuyến nghị nào – các chỉ số không vượt ngưỡng cảnh báo.</p>;
  const shown = limit ? items.slice(0, limit) : items;
  return (
    <ul className="space-y-2" data-testid="recommendations">
      {shown.map(x => (
        <li key={x.id} className="rounded-lg border border-line p-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            <Badge tone={severityTone[x.severity] ?? 'neutral'}>{severityLabel[x.severity] ?? x.severity}</Badge>
            <span className="font-medium text-ink">{x.title}</span>
            {x.memberLabel && <span className="text-ink-muted">· {x.memberLabel}</span>}
            <span className="ml-auto text-xs text-ink-muted">[{x.id}]</span>
          </div>
          <p className="mt-1 text-ink">{x.detail}</p>
          <p className="mt-1 flex flex-wrap items-center gap-1 text-ink-muted"><Lightbulb className="h-4 w-4 text-amber-600" aria-hidden />Đề xuất: {x.action}</p>
          {x.evidence.length > 0 && (
            <p className="mt-1 text-xs text-ink-muted">Căn cứ: {x.evidence.map(e => e.text).join(' · ')}</p>
          )}
          {x.link && <Link to={x.link} className="mt-1 inline-flex items-center gap-1 text-xs font-medium text-primary hover:underline">Mở phân hệ để xử lý<ArrowRight className="h-3.5 w-3.5" aria-hidden /></Link>}
        </li>))}
      {limit && items.length > limit && <li className="text-xs text-ink-muted">… và {items.length - limit} khuyến nghị khác.</li>}
    </ul>
  );
}

export function NarrativeView({ n }: { n: InsightNarrative }) {
  if (n.status !== 'OK') return <Alert tone="info">{n.message ?? narrativeMessage[n.status] ?? 'Không có diễn giải AI.'}</Alert>;
  return (
    <section aria-label="Diễn giải bằng AI" className="space-y-2 rounded-lg border border-violet-200 bg-violet-50/50 p-3 text-sm" data-testid="insight-narrative">
      <p className="flex items-center gap-2 text-xs text-violet-900"><Bot className="h-4 w-4" aria-hidden />AI chỉ diễn đạt lại các dữ kiện đã tính – mỗi ý ghi rõ căn cứ.</p>
      {n.summary && <p className="font-medium text-ink">{n.summary}</p>}
      <ul className="list-disc space-y-1 pl-5">
        {n.points.map((p, i) => <li key={i}>{p.text} <span className="text-xs text-ink-muted">[{p.facts.join(', ')}]</span></li>)}
      </ul>
      {n.message && <p className="text-xs text-ink-muted">{n.message}</p>}
    </section>
  );
}

/** Full result of one analysis: what was computed, the facts it rests on, what is a forecast, and where every number comes from. */
export function InsightView({ r, compact }: { r: InsightResult; compact?: boolean }) {
  return (
    <div className="space-y-3" data-testid="insight-result">
      {!compact && (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <TrendingUp className="h-4 w-4 text-primary" aria-hidden />
          <span className="font-medium text-ink">{r.title}</span>
          <Badge>{insightKindLabel[r.kind]}</Badge>
          {r.status === 'INSUFFICIENT' && <Badge tone="warning">Thiếu dữ liệu</Badge>}
          <span className="text-xs text-ink-muted">{fmtDateTime(r.runAt)}</span>
        </div>
      )}
      {r.status === 'INSUFFICIENT' && <Alert tone="warning">{r.summary}</Alert>}
      {r.denied.length > 0 && (
        <Alert tone="warning"><span className="inline-flex items-start gap-2"><Lock className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />Không có quyền với: {r.denied.join(', ')} – phần này không được tính.</span></Alert>
      )}
      {r.forecast && r.status === 'OK' && <ForecastView r={r} f={r.forecast} height={compact ? 220 : 280} />}
      {r.anomalies && <AnomalyView r={r} a={r.anomalies} />}
      {r.variance && <VarianceView r={r} v={r.variance} />}
      {r.cross && !compact && <CrossView c={r.cross} />}
      {r.findings.length > 0 && !(r.status === 'INSUFFICIENT' && r.findings.length === 1 && r.findings[0].text === r.summary) && (
        <ul className="space-y-1 text-sm" aria-label="Phát hiện" data-testid="insight-findings">
          {r.findings.map(x => (
            <li key={x.id} className="flex items-start gap-2">
              <Badge tone={severityTone[x.severity] ?? 'neutral'}>{x.id}</Badge><span className="min-w-0 flex-1">{x.text}</span>
            </li>))}
        </ul>
      )}
      {(r.kind === 'CROSS_MODULE' || r.recommendations.length > 0) && <Recommendations items={r.recommendations} limit={compact ? 5 : undefined} />}
      {r.narrative && <NarrativeView n={r.narrative} />}
      {r.warnings.map(w => <p key={w} className="rounded-md bg-amber-50 px-3 py-2 text-xs text-amber-900">{w}</p>)}
      {!compact && r.lineage.length > 0 && (
        <details className="text-sm">
          <summary className="cursor-pointer font-medium text-ink">Nguồn gốc số liệu ({r.lineage.length})</summary>
          <div className="mt-2"><Lineage r={r} /></div>
        </details>
      )}
    </div>
  );
}
