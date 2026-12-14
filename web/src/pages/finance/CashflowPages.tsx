import { useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { AlertTriangle, Archive, Banknote, Plus, RotateCcw, TrendingDown, Wallet } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, PageLoader, Tabs, cx, toast } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { useCan } from '../../hooks/usePermission';
import { cashflowApi } from '../../services/cashflowApi';
import { HttpError } from '../../services/http';
import type { CashflowScenario, CfoDashboard, Grain } from '../../types/cashflow';
import { P } from '../../types/permissions';
import { fmtDate, fmtDateTime, fmtMoney } from '../../utils/format';
import {
  DataGaps, ForecastChart, ForecastControls, ForecastDetails, ForecastSummary, ItemsCard, ScenarioCompare, ScenarioDialog, WorkingCapitalView,
} from '../../modules/cashflow/CashflowViews';
import { describeAdjustment, priorityLabel } from '../../modules/cashflow/labels';

const sevTone = (s: 'CRITICAL' | 'WARNING' | 'INFO') => (s === 'CRITICAL' ? 'danger' : s === 'WARNING' ? 'warning' : 'info');

/** CEO/CFO one-screen view: cash now, need for 30/60/90 days, projects in deficit, overdue items, alerts. */
export function CfoDashboardView({ d }: { d: CfoDashboard }) {
  const c = d.currencyCode;
  return (
    <div className="space-y-4" data-testid="cfo-dashboard">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <StatCard label="Tiền hiện có" value={d.cashOnHand == null ? 'Chưa xác định' : fmtMoney(d.cashOnHand, c)} hint={d.cashAvailable == null ? 'Chưa khai báo tài khoản' : `Khả dụng ${fmtMoney(d.cashAvailable, c)}`} icon={<Wallet className="h-5 w-5" />} tone={d.cashOnHand == null ? 'warning' : 'primary'} />
        <StatCard label="Phải thu còn mở" value={fmtMoney(d.receivablesOpen, c)} hint={`Quá hạn ${fmtMoney(d.receivablesOverdue, c)}`} icon={<Banknote className="h-5 w-5" />} tone={d.receivablesOverdue > 0 ? 'warning' : 'success'} />
        <StatCard label="Phải trả còn mở" value={fmtMoney(d.payablesOpen, c)} hint={`Quá hạn ${fmtMoney(d.payablesOverdue, c)}`} icon={<TrendingDown className="h-5 w-5" />} tone={d.payablesOverdue > 0 ? 'danger' : 'info'} />
        <StatCard label="Bắt đầu thiếu tiền" value={d.firstShortfallDate ? fmtDate(d.firstShortfallDate) : d.cashOnHand == null ? 'Chưa tính' : 'Không thiếu'} hint={`${d.cashOnHand == null ? 'Thiếu số dư đầu kỳ' : 'Trong 90 ngày tới'} · dữ liệu có ngày ${d.scheduledSharePct}%`} icon={<AlertTriangle className="h-5 w-5" />} tone={d.firstShortfallDate ? 'danger' : 'success'} />
      </div>

      {d.alerts.length > 0 && (
        <Card><CardHeader title="Cảnh báo dòng tiền" />
          <ul className="divide-y divide-line text-sm" data-testid="cf-alerts">{d.alerts.map(a => (
            <li key={a.code + a.message} className="flex items-start gap-2 px-4 py-2.5 sm:px-5"><Badge tone={sevTone(a.severity)}>{a.severity === 'CRITICAL' ? 'Nghiêm trọng' : a.severity === 'WARNING' ? 'Cảnh báo' : 'Lưu ý'}</Badge><span>{a.message}</span></li>))}</ul>
        </Card>)}

      <Card>
        <CardHeader title="Nhu cầu tiền sắp tới" subtitle="Tính từ hôm nay, gồm số đã có chứng từ, đã xác nhận và dự báo." />
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="cf-needs">
            <caption className="sr-only">Nhu cầu tiền 30/60/90 ngày</caption>
            <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>{['Trong', 'Thu', 'Chi', 'Thuần', 'Số dư thấp nhất', 'Thiếu hụt'].map((h, i) => <th key={h} scope="col" className={cx('px-3 py-2', i ? 'text-right' : 'text-left')}>{h}</th>)}</tr></thead>
            <tbody className="divide-y divide-line">{d.needs.map(n => (
              <tr key={n.days}><th scope="row" className="px-3 py-2 text-left font-medium">{n.days} ngày</th>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(n.cashIn, c)}</td><td className="px-3 py-2 text-right tabular-nums">{fmtMoney(n.cashOut, c)}</td>
                <td className={cx('px-3 py-2 text-right tabular-nums', n.net < 0 && 'text-danger')}>{fmtMoney(n.net, c)}</td>
                <td className="px-3 py-2 text-right tabular-nums">{fmtMoney(n.lowestBalance, c)}</td>
                <td className={cx('px-3 py-2 text-right tabular-nums', (n.fundingGap ?? 0) > 0 && 'font-semibold text-danger')}>{n.fundingGap == null ? 'Không tính được' : fmtMoney(n.fundingGap, c)}</td></tr>))}</tbody>
          </table>
        </div>
      </Card>

      <div className="grid gap-4 xl:grid-cols-2">
        <Card>
          <CardHeader title="Tiền theo dự án" subtitle={`Đã thu − đã chi. Đang nằm tại dự án: ${fmtMoney(d.cashAtProjects, c)}`} />
          {d.projects.length === 0 ? <EmptyState title="Chưa có dòng tiền dự án" description="Chưa có khoản thu/chi nào gắn với dự án." /> : (
            <ul className="divide-y divide-line text-sm" data-testid="cf-projects">{d.projects.map(p => (
              <li key={p.projectId} className="flex flex-wrap items-center gap-2 px-4 py-2 sm:px-5">
                <Link to={`/projects/${p.projectId}`} className="min-w-0 flex-1 font-medium text-primary hover:underline">{p.projectCode} – {p.projectName}</Link>
                {p.negativeMonths >= 2 && <Badge tone="danger">Âm {p.negativeMonths} tháng</Badge>}
                <span className={cx('whitespace-nowrap tabular-nums', p.position < 0 && 'font-semibold text-danger')}>{fmtMoney(p.position, c)}</span>
                <span className="w-full text-xs text-ink-muted">Thu {fmtMoney(p.received, c)} · chi {fmtMoney(p.paid, c)}{p.forecast90Position != null ? ` · sau 90 ngày ${fmtMoney(p.forecast90Position, c)}` : ''}</span>
              </li>))}</ul>)}
        </Card>
        <Card>
          <CardHeader title="Khoản quá hạn lớn nhất" />
          {d.overdue.length === 0 ? <EmptyState title="Không có khoản quá hạn" /> : (
            <ul className="divide-y divide-line text-sm">{d.overdue.map(o => (
              <li key={o.side + o.id} className="flex flex-wrap items-center gap-2 px-4 py-2 sm:px-5">
                <Badge tone={o.side === 'AR' ? 'info' : 'warning'}>{o.side === 'AR' ? 'Phải thu' : 'Phải trả'}</Badge>
                <Link to={`/${o.side === 'AR' ? 'receivables' : 'payables'}/${o.id}`} className="min-w-0 flex-1 text-primary hover:underline">{o.documentNo}{o.partnerName ? ` · ${o.partnerName}` : ''}</Link>
                <span className="whitespace-nowrap tabular-nums">{fmtMoney(o.openAmount, c)}</span>
                <span className="w-full text-xs text-danger">Quá hạn {o.daysOverdue} ngày (hạn {fmtDate(o.dueDate)}){o.projectCode ? ` · ${o.projectCode}` : ''}</span>
              </li>))}</ul>)}
        </Card>
      </div>
      <DataGaps gaps={d.dataGaps} />
      <p className="text-xs text-ink-muted">Cập nhật {fmtDateTime(d.asOf)}. Hệ thống chỉ cảnh báo và đề xuất – không tự vay vốn, cam kết tín dụng hay chuyển tiền.</p>
    </div>
  );
}

function DashboardTab() {
  const q = useQuery({ queryKey: ['cashflow', 'dashboard'], queryFn: cashflowApi.dashboard });
  return q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : <CfoDashboardView d={q.data} />;
}

function ForecastTab({ scenarios }: { scenarios: CashflowScenario[] }) {
  const [grain, setGrain] = useState<Grain>('MONTH'); const [horizon, setHorizon] = useState(180); const [scenarioId, setScenarioId] = useState<number | null>(null);
  const q = useQuery({ queryKey: ['cashflow', 'forecast', grain, horizon, scenarioId], queryFn: () => cashflowApi.forecast({ grain, horizonDays: horizon, scenarioId }), placeholderData: keepPreviousData });
  return (
    <div className="space-y-4">
      <ForecastControls grain={grain} horizon={horizon} onGrain={setGrain} onHorizon={setHorizon} scenarios={scenarios} scenarioId={scenarioId} onScenario={setScenarioId} />
      {q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : (
        <>
          {q.data.scenarioName && <Alert tone="info">Đang xem theo kịch bản “{q.data.scenarioName}” – số liệu là giả định, không phải kế hoạch đã duyệt.</Alert>}
          <ForecastSummary f={q.data} />
          <ForecastChart f={q.data} />
          <DataGaps gaps={q.data.dataGaps} />
          <ForecastDetails f={q.data} />
        </>)}
    </div>
  );
}

function ScenariosTab({ scenarios, loading }: { scenarios: CashflowScenario[]; loading: boolean }) {
  const qc = useQueryClient();
  const canManage = useCan(P.fin.cashflowManage);
  const [open, setOpen] = useState(false); const [edit, setEdit] = useState<CashflowScenario | null>(null);
  const [selected, setSelected] = useState<number | null>(null);
  const toggle = async (s: CashflowScenario) => {
    try {
      if (s.status === 'ACTIVE') await cashflowApi.archiveScenario(s.id, s.rowVersion); else await cashflowApi.restoreScenario(s.id, s.rowVersion);
      qc.invalidateQueries({ queryKey: ['cashflow'] });
      if (selected === s.id) setSelected(null);
    } catch (e) { toast.error(e instanceof HttpError ? e.message : String(e)); }
  };
  return (
    <div className="space-y-4">
      <Card>
        <CardHeader title="Kịch bản dòng tiền" subtitle="Chủ đầu tư thanh toán chậm, giá vật tư tăng, khối lượng chậm, NTP đòi thanh toán sớm, phát sinh ngoài dự toán."
          actions={canManage && <Button size="sm" icon={<Plus className="h-4 w-4" />} onClick={() => { setEdit(null); setOpen(true); }}>Kịch bản mới</Button>} />
        {loading ? <PageLoader /> : scenarios.length === 0
          ? <EmptyState title="Chưa có kịch bản" description="Tạo kịch bản để xem dòng tiền thay đổi thế nào nếu điều kiện xấu đi." />
          : (
            <ul className="divide-y divide-line text-sm" data-testid="cf-scenarios">
              {scenarios.map(s => (
                <li key={s.id} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
                  <span className="min-w-0 flex-1"><span className="font-medium">{s.scenarioName}</span>{s.status !== 'ACTIVE' && <> <Badge>Đã lưu trữ</Badge></>}
                    <span className="block text-xs text-ink-muted">{s.adjustments.map(a => describeAdjustment(a, v => fmtMoney(v))).join(' · ')}</span></span>
                  {s.status === 'ACTIVE' && <Button size="sm" variant={selected === s.id ? 'primary' : 'secondary'} onClick={() => setSelected(selected === s.id ? null : s.id)}>So sánh</Button>}
                  {canManage && s.status === 'ACTIVE' && <Button size="sm" variant="secondary" onClick={() => { setEdit(s); setOpen(true); }}>Sửa</Button>}
                  {canManage && <Button size="sm" variant="secondary" icon={s.status === 'ACTIVE' ? <Archive className="h-4 w-4" /> : <RotateCcw className="h-4 w-4" />} onClick={() => toggle(s)}>{s.status === 'ACTIVE' ? 'Lưu trữ' : 'Khôi phục'}</Button>}
                </li>))}
            </ul>)}
      </Card>
      {selected != null && <ScenarioCompare scenarioId={selected} grain="MONTH" horizon={180} />}
      {open && <ScenarioDialog open onClose={() => setOpen(false)} scenario={edit} />}
    </div>
  );
}

function WorkingCapitalTab() {
  const q = useQuery({ queryKey: ['cashflow', 'wc'], queryFn: () => cashflowApi.workingCapital() });
  return q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data ? <PageLoader /> : <Card><CardBody><WorkingCapitalView w={q.data} /></CardBody></Card>;
}

function PriorityTab() {
  const q = useQuery({ queryKey: ['cashflow', 'priority'], queryFn: () => cashflowApi.paymentPriority() });
  if (q.error) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  if (!q.data) return <PageLoader />;
  const d = q.data; const c = d.currencyCode;
  const tone = { CRITICAL: 'danger', HIGH: 'warning', NORMAL: 'info', LOW: 'neutral' } as const;
  return (
    <Card>
      <CardHeader title="Gợi ý thứ tự thanh toán" subtitle={`Tiền khả dụng ${fmtMoney(d.availableCash, c)} · đã lên kế hoạch ${fmtMoney(d.alreadyPlanned, c)} · còn cho khoản mới ${fmtMoney(d.availableForNew, c)}`} />
      <Alert tone="info" className="mx-4 mb-2 sm:mx-5">{d.note}</Alert>
      {d.items.length === 0 ? <EmptyState title="Không có công nợ chưa lên kế hoạch" /> : (
        <ol className="divide-y divide-line text-sm" data-testid="cf-priority">{d.items.map((i, n) => (
          <li key={i.payableId} className="flex flex-wrap items-center gap-2 px-4 py-2.5 sm:px-5">
            <span className="w-6 text-ink-muted">{n + 1}.</span>
            <Badge tone={tone[i.priority]}>{priorityLabel[i.priority]}</Badge>
            <Link to={`/payables/${i.payableId}`} className="min-w-0 flex-1 text-primary hover:underline">{i.payableNo}{i.partnerName ? ` · ${i.partnerName}` : ''}</Link>
            <span className="whitespace-nowrap tabular-nums">{fmtMoney(i.unplanned, c)}</span>
            {!i.fitsAvailableCash && <Badge tone="danger">Vượt tiền khả dụng</Badge>}
            <span className="w-full pl-8 text-xs text-ink-muted">{i.reason} · hạn {fmtDate(i.dueDate)}{i.projectCode ? ` · ${i.projectCode}` : ''}{i.contractNo ? ` · HĐ ${i.contractNo}` : ''}</span>
          </li>))}</ol>)}
    </Card>
  );
}

export function CashflowPage() {
  const [tab, setTab] = useState('dashboard');
  const sc = useQuery({ queryKey: ['cashflow', 'scenarios'], queryFn: () => cashflowApi.scenarios(true) });
  const scenarios = sc.data ?? [];
  const items = [
    { key: 'dashboard', label: 'Tổng quan' }, { key: 'forecast', label: 'Dự báo' }, { key: 'scenarios', label: 'Kịch bản', count: scenarios.filter(s => s.status === 'ACTIVE').length },
    { key: 'wc', label: 'Vốn lưu động' }, { key: 'priority', label: 'Ưu tiên thanh toán' }, { key: 'items', label: 'Khoản dự kiến' },
  ];
  return (
    <div className="space-y-4">
      <PageHeader title="Dòng tiền" subtitle="Dự báo thu – chi, thiếu hụt vốn và kịch bản. Mỗi số đều ghi rõ là thực tế, đã xác nhận, dự báo hay giả định." />
      <Tabs items={items} value={tab} onChange={setTab} idPrefix="cf" />
      <div role="tabpanel" id={`cf-panel-${tab}`} aria-labelledby={`cf-${tab}`}>
        {tab === 'dashboard' && <DashboardTab />}
        {tab === 'forecast' && <ForecastTab scenarios={scenarios} />}
        {tab === 'scenarios' && <ScenariosTab scenarios={scenarios} loading={sc.isLoading} />}
        {tab === 'wc' && <WorkingCapitalTab />}
        {tab === 'priority' && <PriorityTab />}
        {tab === 'items' && <ItemsCard />}
      </div>
    </div>
  );
}
