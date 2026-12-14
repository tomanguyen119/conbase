import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Banknote, Bot, FolderKanban, TrendingDown, Wallet } from 'lucide-react';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Input, PageLoader, Select, Tabs, toast } from '../../design-system';
import { useCan } from '../../hooks/usePermission';
import { useDebounce } from '../../hooks/useDebounce';
import { unifiedApi } from '../../services/unifiedApi';
import { P } from '../../types/permissions';
import type { Ceo360Dto, CeoProfitProject, CeoSection, PortfolioRiskItem } from '../../types/unified';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtNumber, fmtPercent } from '../../utils/format';
import { kindInfo, levelInfo } from '../../modules/unified/labels';
import { KindBadge, LevelBadge, RecommendationList } from '../../modules/unified/UnifiedViews';

function SectionNote({ s }: { s: CeoSection | undefined }) {
  if (!s) return null;
  if (!s.visible) return <p className="text-sm text-ink-muted">{s.hiddenReason ?? 'Bạn không có quyền xem mảng này.'}</p>;
  return <p className="flex flex-wrap items-center gap-2 text-xs text-ink-muted">{s.dataKind && <KindBadge kind={s.dataKind} />}{s.asOf && <span>lúc {fmtDateTime(s.asOf)}</span>}</p>;
}

const sec = (d: Ceo360Dto, key: string) => d.sections.find(s => s.key === key);

function RiskTable({ items, empty }: { items: PortfolioRiskItem[]; empty: string }) {
  if (!items.length) return <p className="px-4 py-3 text-sm text-ink-muted sm:px-5">{empty}</p>;
  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <caption className="sr-only">Danh sách dự án và mức rủi ro</caption>
        <thead><tr className="border-b border-line text-left text-ink-muted">
          <th className="px-4 py-2 font-medium sm:px-5">Dự án</th><th className="px-2 py-2 font-medium">Mức</th>
          <th className="hidden px-2 py-2 font-medium md:table-cell">Vấn đề chính</th><th className="hidden px-2 py-2 text-right font-medium lg:table-cell">Tiến độ</th>
          <th className="hidden px-2 py-2 font-medium lg:table-cell">Đánh giá</th><th className="px-4 py-2 text-right font-medium sm:px-5">Khuyến nghị</th>
        </tr></thead>
        <tbody>
          {items.map(i => (
            <tr key={i.projectId} className="border-b border-line last:border-0" data-testid={`risk-row-${i.projectCode}`}>
              <td className="px-4 py-2 sm:px-5"><Link to={`/projects/${i.projectId}?tab=intel`} className="font-medium text-primary hover:underline">{i.projectCode}</Link>
                <span className="block text-xs text-ink-muted">{i.projectName}{i.managerName ? ` · ${i.managerName}` : ''}</span></td>
              <td className="px-2 py-2"><LevelBadge level={i.overallLevel} /></td>
              <td className="hidden px-2 py-2 md:table-cell">{i.topIssues.length ? i.topIssues.join('; ') : <span className="text-ink-muted">{i.insufficient ? `${i.insufficient} yếu tố thiếu dữ liệu` : '—'}</span>}</td>
              <td className="hidden px-2 py-2 text-right tabular-nums lg:table-cell">{fmtPercent(i.progressPercent)}</td>
              <td className="hidden px-2 py-2 lg:table-cell">{i.snapshotDate ? fmtDate(i.snapshotDate) : 'Chưa có'}</td>
              <td className="px-4 py-2 text-right tabular-nums sm:px-5">{i.openRecommendations}</td>
            </tr>))}
        </tbody>
      </table>
    </div>
  );
}

function ProfitRows({ rows, cur }: { rows: CeoProfitProject[]; cur: string }) {
  if (!rows.length) return <p className="text-sm text-ink-muted">Không có dự án nào.</p>;
  return (
    <ul className="divide-y divide-line">
      {rows.map(r => (
        <li key={r.projectId} className="flex flex-wrap items-baseline justify-between gap-2 py-2 text-sm">
          <Link to={`/projects/${r.projectId}?tab=profit`} className="text-primary hover:underline">{r.projectCode} <span className="text-ink-muted">· {r.projectName}</span></Link>
          <span className="tabular-nums">Biên dự kiến {fmtPercent(r.marginPct)}{r.budgetedMarginPct != null && ` (ngân sách ${fmtPercent(r.budgetedMarginPct)})`}
            {r.marginChange30d != null && <span className={r.marginChange30d < 0 ? ' text-danger' : ''}> · 30 ngày {r.marginChange30d > 0 ? '+' : ''}{fmtNumber(r.marginChange30d)} điểm</span>}
            {r.projectedProfit != null && ` · LN ${fmtCompactMoney(r.projectedProfit)} ${cur === 'VND' ? '' : cur}`}</span>
        </li>))}
    </ul>
  );
}

function PortfolioCard({ d }: { d: Ceo360Dto }) {
  const s = sec(d, 'portfolio'), p = d.portfolio;
  return (
    <Card><CardHeader title="Danh mục dự án" /><CardBody>
      <SectionNote s={s} />
      {p && <div className="mt-2 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <StatCard label="Dự án" value={fmtNumber(p.projects)} hint={`${p.active} đang thi công · ${p.planning} chuẩn bị`} icon={<FolderKanban className="h-5 w-5" />} to="/projects" />
        <StatCard label="Giá trị hợp đồng" value={fmtCompactMoney(p.contractValue)} icon={<Banknote className="h-5 w-5" />} tone="info" />
        <StatCard label="Tiến độ TB (đã xác nhận)" value={fmtPercent(p.avgProgress)} icon={<FolderKanban className="h-5 w-5" />} tone="success" />
        <StatCard label="Quá hạn hoàn thành" value={fmtNumber(p.delayed)} icon={<AlertTriangle className="h-5 w-5" />} tone={p.delayed ? 'danger' : 'success'} />
      </div>}
    </CardBody></Card>
  );
}

function ProfitCard({ d }: { d: Ceo360Dto }) {
  const s = sec(d, 'profit'), p = d.profit;
  return (
    <Card><CardHeader title="Lợi nhuận & bảo vệ lợi nhuận" subtitle="Số dự báo khi hoàn thành (EAC) – không phải lợi nhuận đã thực hiện." /><CardBody className="space-y-3">
      <SectionNote s={s} />
      {p && <>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
          <StatCard label="Lợi nhuận dự kiến" value={fmtCompactMoney(p.projectedProfit)} hint={`${kindInfo.FORECAST.label} · biên ${fmtPercent(p.marginPct)}`} icon={<Wallet className="h-5 w-5" />} />
          <StatCard label="Dự án có dự báo" value={`${p.projectsWithForecast}`} hint={p.projectsWithoutForecast ? `${p.projectsWithoutForecast} dự án chưa có dữ liệu dự báo` : undefined} icon={<FolderKanban className="h-5 w-5" />} tone="info" />
          <StatCard label="Dự báo lỗ" value={fmtNumber(p.negativeMargin)} icon={<TrendingDown className="h-5 w-5" />} tone={p.negativeMargin ? 'danger' : 'success'} />
        </div>
        <div><h3 className="text-sm font-semibold">Biên lợi nhuận giảm trong 30 ngày</h3><ProfitRows rows={p.erosion} cur={d.currencyCode} /></div>
        <div><h3 className="text-sm font-semibold">Biên dự kiến thấp nhất</h3><ProfitRows rows={p.weakest} cur={d.currencyCode} /></div>
      </>}
    </CardBody></Card>
  );
}

function CashCard({ d }: { d: Ceo360Dto }) {
  const s = sec(d, 'cash'), c = d.cash;
  return (
    <Card><CardHeader title="Dòng tiền" actions={c ? <Link to="/cashflow" className="text-sm text-primary hover:underline">Mở dòng tiền</Link> : undefined} /><CardBody className="space-y-3">
      <SectionNote s={s} />
      {c && <>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
          <StatCard label="Tiền hiện có" value={fmtCompactMoney(c.cashOnHand)} hint={kindInfo.ACTUAL.label} icon={<Wallet className="h-5 w-5" />} />
          <StatCard label="Thiếu hụt 30 ngày" value={fmtCompactMoney(c.fundingGap30)} hint={kindInfo.FORECAST.label} icon={<Banknote className="h-5 w-5" />} tone={c.fundingGap30 ? 'danger' : 'success'} />
          <StatCard label="Thiếu hụt 90 ngày" value={fmtCompactMoney(c.fundingGap90)} hint={kindInfo.FORECAST.label} icon={<Banknote className="h-5 w-5" />} tone={c.fundingGap90 ? 'warning' : 'success'} />
          <StatCard label="Phải thu quá hạn" value={fmtCompactMoney(c.receivablesOverdue)} hint={`${c.negativeProjects} dự án đang ứng vốn`} icon={<AlertTriangle className="h-5 w-5" />} tone={c.receivablesOverdue ? 'warning' : 'success'} />
        </div>
        {c.firstShortfallDate && <Alert tone="danger">Dự báo thiếu tiền đầu tiên vào {fmtDate(c.firstShortfallDate)} (dự báo – cần kiểm tra kế hoạch thu chi).</Alert>}
        {c.alerts.length > 0 && <ul className="list-disc pl-5 text-sm">{c.alerts.map((a, i) => <li key={i}>{a}</li>)}</ul>}
        {c.dataGaps.length > 0 && <details><summary className="cursor-pointer text-sm text-primary">Thiếu dữ liệu ảnh hưởng dự báo ({c.dataGaps.length})</summary>
          <ul className="mt-1 list-disc pl-5 text-sm text-ink-muted">{c.dataGaps.map((g, i) => <li key={i}>{g}</li>)}</ul></details>}
      </>}
    </CardBody></Card>
  );
}

function RiskCard({ d, title = 'Rủi ro dự án' }: { d: Ceo360Dto; title?: string }) {
  const r = d.risk;
  return (
    <Card><CardHeader title={title} subtitle={r ? `${r.projects} dự án · ${r.notAssessed} chưa đánh giá` : undefined} />
      <div className="px-4 pb-2 sm:px-5"><SectionNote s={sec(d, 'risk')} />
        {r && <div className="mt-2 flex flex-wrap gap-2">{r.byLevel.map(l => <Badge key={l.level} tone={levelInfo[l.level].tone}>{levelInfo[l.level].label}: {l.count}</Badge>)}</div>}</div>
      {r && <RiskTable items={r.items.filter(i => i.overallLevel === 'CRITICAL' || i.overallLevel === 'HIGH').slice(0, 10)} empty="Không có dự án ở mức rủi ro cao." />}
    </Card>
  );
}

function PerformanceCard({ d }: { d: Ceo360Dto }) {
  const p = d.performance;
  return (
    <Card><CardHeader title="Hiệu suất tiến độ" subtitle={p ? `${p.behind}/${p.assessed} dự án chậm so với kế hoạch${p.avgScheduleGapPts != null ? ` · chậm TB ${fmtNumber(p.avgScheduleGapPts)} điểm %` : ''}` : undefined} />
      <div className="px-4 pb-2 sm:px-5"><SectionNote s={sec(d, 'performance')} /></div>
      {p && <RiskTable items={p.behindmost} empty="Không có dự án chậm tiến độ." />}
    </Card>
  );
}

function RecsCard({ d, domains, title = 'Khuyến nghị ưu tiên' }: { d: Ceo360Dto; domains?: string[]; title?: string }) {
  const qc = useQueryClient();
  const canDecide = useCan(P.intel.recommendationManage);
  const items = domains ? d.recommendations.filter(r => r.domains.some(x => domains.includes(x))) : d.recommendations;
  return <Card><CardHeader title={title} /><RecommendationList items={items} canDecide={canDecide} showProject onChanged={() => qc.invalidateQueries({ queryKey: ['intel-ceo'] })} /></Card>;
}

function MyProjects() {
  const [level, setLevel] = useState('');
  const [text, setText] = useState('');
  const search = useDebounce(text.trim(), 300);
  const q = useQuery({ queryKey: ['intel-portfolio', true, level, search], queryFn: () => unifiedApi.portfolio({ mine: true, level: level || undefined, search: search || undefined }) });
  return (
    <Card><CardHeader title="Dự án tôi phụ trách" subtitle="Tiến độ, hiện trường và các mảng khác bạn được xem." />
      <div className="flex flex-wrap items-end gap-3 px-4 pb-3 sm:px-5">
        <label className="text-sm"><span className="mb-1 block text-ink-muted">Mức rủi ro</span>
          <Select aria-label="Lọc theo mức rủi ro" value={level} onChange={e => setLevel(e.target.value)}>
            <option value="">Tất cả</option>{Object.entries(levelInfo).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}
          </Select></label>
        <label className="text-sm"><span className="mb-1 block text-ink-muted">Tìm dự án</span><Input value={text} onChange={e => setText(e.target.value)} aria-label="Tìm dự án" /></label>
      </div>
      {q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : <RiskTable items={q.data.items} empty="Không có dự án nào trong phạm vi của bạn." />}
    </Card>
  );
}

function QueueCard() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: ['intel-queue'], queryFn: unifiedApi.queue });
  const requeue = async (id: number) => { try { await unifiedApi.requeue(id); toast.success('Đã đưa lại vào hàng đợi.'); qc.invalidateQueries({ queryKey: ['intel-queue'] }); } catch (e) { toast.error(e); } };
  if (q.isLoading) return <PageLoader />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  return (
    <Card><CardHeader title="Hàng đợi đánh giá theo sự kiện" subtitle={`Đã đọc đến sự kiện #${d.checkpoint ?? '—'} · ${d.pending} chờ xử lý · ${d.deadLetter} lỗi cần xử lý`} />
      {d.items.length === 0 ? <p className="px-4 pb-4 text-sm text-ink-muted sm:px-5">Hàng đợi trống.</p> : (
        <ul className="divide-y divide-line">
          {d.items.map(i => (
            <li key={i.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2 text-sm sm:px-5">
              <span><Link to={`/projects/${i.projectId}?tab=intel`} className="text-primary hover:underline">{i.projectCode}</Link> · {i.reason} · {i.eventCount} sự kiện
                {i.correlationId && <span className="text-xs text-ink-muted"> · mã truy vết {i.correlationId}</span>}
                {i.lastError && <span className="block text-xs text-danger">Lần {i.attempts}: {i.lastError}</span>}</span>
              {i.status === 'DEAD_LETTER' ? <Button size="sm" variant="secondary" onClick={() => requeue(i.id)}>Chạy lại</Button>
                : <Badge tone="info">Chờ{i.nextAttemptAt ? ` đến ${fmtDateTime(i.nextAttemptAt)}` : ''}</Badge>}
            </li>))}
        </ul>)}
    </Card>
  );
}

/** S9 – CEO 360 and role dashboards over the same orchestrated data; each section is visible only with its module's permission. */
export default function IntelligencePage() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') ?? 'ceo';
  const qc = useQueryClient();
  const canQueue = useCan(P.ai.automationManage);
  const canAgent = useCan(P.ai.agentManage);
  const [installing, setInstalling] = useState(false);
  const q = useQuery({ queryKey: ['intel-ceo'], queryFn: unifiedApi.ceo });
  const install = async () => {
    setInstalling(true);
    try { const r = await unifiedApi.installAgent(); toast.success(`Đã tạo agent ${r.agent} ở trạng thái NHÁP, mức Quan sát.`); qc.invalidateQueries({ queryKey: ['aios-overview'] }); }
    catch (e) { toast.error(e); } finally { setInstalling(false); }
  };
  const tabs = [
    { key: 'ceo', label: 'CEO 360' }, { key: 'cfo', label: 'Giám đốc tài chính' }, { key: 'pd', label: 'Giám đốc dự án' },
    { key: 'site', label: 'Chỉ huy trưởng' }, { key: 'acct', label: 'Kế toán' }, ...(canQueue ? [{ key: 'queue', label: 'Hàng đợi sự kiện' }] : []),
  ];
  return (
    <>
      <PageHeader title="Trung tâm điều hành tổng hợp" subtitle="Dữ liệu lấy trực tiếp từ các phân hệ, mỗi số liệu ghi rõ loại (thực tế / dự báo / suy luận) và thời điểm."
        actions={canAgent ? <Button variant="secondary" icon={<Bot className="h-4 w-4" />} loading={installing} onClick={install}>Tạo agent tổng hợp (mẫu)</Button> : undefined} />
      <div className="mb-4"><Tabs idPrefix="intel" value={tab} onChange={k => setSp({ tab: k }, { replace: true })} items={tabs} /></div>
      <div role="tabpanel" id={`intel-panel-${tab}`} aria-labelledby={`intel-${tab}`}>
        {tab === 'queue' ? <div data-testid="intel-queue"><QueueCard /></div> : tab === 'site' ? <div data-testid="intel-site"><MyProjects /></div> : q.isLoading ? <PageLoader /> : q.error || !q.data ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
          <div className="space-y-4" data-testid={`intel-${tab}`}>
            <p className="text-xs text-ink-muted">Tổng hợp lúc {fmtDateTime(q.data.asOf)}.</p>
            {tab === 'ceo' && <><PortfolioCard d={q.data} /><ProfitCard d={q.data} /><CashCard d={q.data} />
              <RiskCard d={q.data} /><RecsCard d={q.data} /></>}
            {tab === 'cfo' && <><CashCard d={q.data} /><ProfitCard d={q.data} /><RecsCard d={q.data} domains={['CASH', 'COST']} title="Khuyến nghị về tiền & lợi nhuận" /></>}
            {tab === 'pd' && <><RiskCard d={q.data} title="Dự án rủi ro cao" /><PerformanceCard d={q.data} /><RecsCard d={q.data} domains={['SCHEDULE', 'CONTRACT', 'FIELD', 'CLIENT']} title="Khuyến nghị về tiến độ & hợp đồng" /></>}
            {tab === 'acct' && <><CashCard d={q.data} /><RecsCard d={q.data} domains={['CASH', 'CLIENT']} title="Khuyến nghị về thu hồi công nợ" /></>}
            {q.data.sections.every(s => !s.visible) && <EmptyState title="Bạn chưa được cấp quyền xem mảng nào" description="Liên hệ quản trị để được cấp quyền phù hợp với vai trò." />}
          </div>)}
      </div>
    </>
  );
}
