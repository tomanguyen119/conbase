import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { RefreshCw } from 'lucide-react';
import { Alert, Button, Card, CardBody, CardHeader, ErrorState, PageLoader, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { unifiedApi } from '../../services/unifiedApi';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime } from '../../utils/format';
import { levelInfo, safeRoute, sourceLabel } from './labels';
import { FactorList, HiddenDomainsNote, KindBadge, LevelBadge, RecommendationList } from './UnifiedViews';

/**
 * Project tab "Tổng hợp 360": the orchestrated view of one project. Every section is read live from the module that owns the data with the
 * reader's own permissions; the risk is the latest saved assessment (with its time), recomputed on demand.
 */
export function ProjectIntelTab({ projectId }: { projectId: number }) {
  const qc = useQueryClient();
  const canDecide = useCan(P.intel.recommendationManage);
  const [busy, setBusy] = useState(false);
  const q = useQuery({ queryKey: ['intel-overview', projectId], queryFn: () => unifiedApi.overview(projectId) });
  const saved = useQuery({ queryKey: ['intel-risk', projectId], queryFn: () => unifiedApi.risk(projectId) });
  const refreshViews = () => { qc.invalidateQueries({ queryKey: ['intel-overview', projectId] }); qc.invalidateQueries({ queryKey: ['intel-risk', projectId] }); };
  const recompute = async () => {
    setBusy(true);
    try {
      const r = await unifiedApi.refresh(projectId);
      toast.success(`Đã tính lại: mức ${levelInfo[r.overallLevel]?.label ?? r.overallLevel}.`);
      refreshViews();
    } catch (err) { toast.error(err); } finally { setBusy(false); }
  };
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  // the hidden-domains line of the text summary (kept for the command and agents) is already shown as the notice above it
  const summary = d.risk.hiddenDomains.length ? d.summary.filter(x => !x.startsWith('Không gồm các mảng')) : d.summary;
  const s = saved.data;
  return (
    <div className="space-y-4" data-testid="project-intel">
      <Card>
        <CardHeader title="Đánh giá rủi ro tổng hợp"
          subtitle={s?.computedAt ? `Lần đánh giá đã lưu: ${fmtDateTime(s.computedAt)} (${sourceLabel[s.source ?? ''] ?? s.source})` : 'Chưa có đánh giá đã lưu – bấm "Tính lại" để đánh giá.'}
          actions={<Button size="sm" variant="secondary" icon={<RefreshCw className="h-4 w-4" />} loading={busy} onClick={recompute}>Tính lại</Button>} />
        <CardBody className="space-y-3">
          <div className="flex flex-wrap items-center gap-3">
            <span className="text-sm text-ink-muted">Mức hiện tại (tính trực tiếp lúc {fmtDateTime(d.asOf)}):</span>
            <LevelBadge level={d.risk.overallLevel} />
            <span className="text-sm tabular-nums">{d.risk.overallScore}/100</span>
            <span className="text-sm text-ink-muted">{d.risk.assessed} yếu tố đã đánh giá · {d.risk.insufficient} thiếu dữ liệu</span>
          </div>
          {s && s.stale && s.computedAt && <Alert tone="warning">Đánh giá đã lưu không phải của hôm nay – bấm "Tính lại" để cập nhật.</Alert>}
          <HiddenDomainsNote hidden={d.risk.hiddenDomains} />
          {summary.length > 0 && (
            <ul className="list-disc space-y-1 pl-5 text-sm" aria-label="Tóm tắt">
              {summary.map((x, i) => <li key={i}>{x}</li>)}
            </ul>)}
        </CardBody>
        <FactorList factors={d.risk.factors} />
      </Card>

      <div className="grid gap-4 lg:grid-cols-2">
        {d.sections.map(sec => {
          const to = safeRoute(sec.route);
          return (
            <Card key={sec.domain} data-testid={`section-${sec.domain}`}>
              <CardHeader title={sec.title} actions={to && sec.visible ? <Link to={to} className="text-sm text-primary hover:underline">Mở chi tiết</Link> : undefined} />
              <CardBody>
                {!sec.visible ? <p className="text-sm text-ink-muted">{sec.hiddenReason ?? 'Bạn không có quyền xem mảng này.'}</p>
                  : sec.facts.length === 0 ? <p className="text-sm text-ink-muted">Chưa có dữ liệu.</p> : (
                    <dl className="space-y-2">
                      {sec.facts.map((f, i) => (
                        <div key={i} className="flex flex-wrap items-baseline justify-between gap-2 border-b border-line pb-2 last:border-0">
                          <dt className="text-sm text-ink-muted">{f.label}</dt>
                          <dd className="text-right">
                            <span className="font-medium tabular-nums text-ink">{f.value ?? '—'}</span>{' '}<KindBadge kind={f.dataKind} />
                            <span className="block text-xs text-ink-muted">{f.sourceLabel}{f.asOf ? ` · ${fmtDateTime(f.asOf)}` : ''}{f.note ? ` · ${f.note}` : ''}</span>
                          </dd>
                        </div>))}
                    </dl>)}
              </CardBody>
            </Card>);
        })}
      </div>

      <Card>
        <CardHeader title="Khuyến nghị liên phân hệ" subtitle="Gợi ý dựa trên dữ liệu của nhiều phân hệ; người phụ trách quyết định. Khi dữ liệu thay đổi, khuyến nghị tự hết hiệu lực." />
        <RecommendationList items={d.recommendations} canDecide={canDecide} onChanged={refreshViews} />
      </Card>

      {d.trend.length > 0 && (
        <Card>
          <CardHeader title="Diễn biến mức rủi ro" subtitle="Mỗi ngày một lần đánh giá đã lưu." />
          <div className="overflow-x-auto px-4 pb-4 sm:px-5">
            <table className="w-full text-sm">
              <caption className="sr-only">Diễn biến mức rủi ro theo ngày</caption>
              <thead><tr className="text-left text-ink-muted"><th className="py-1 font-medium">Ngày</th><th className="py-1 font-medium">Điểm</th><th className="py-1 font-medium">Mức</th></tr></thead>
              <tbody>
                {d.trend.map(t => (
                  <tr key={t.date} className="border-t border-line"><td className="py-1">{fmtDate(t.date)}</td><td className="py-1 tabular-nums">{t.score}</td><td className="py-1"><LevelBadge level={t.level} /></td></tr>))}
              </tbody>
            </table>
          </div>
        </Card>)}
    </div>
  );
}
