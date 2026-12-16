import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Alert, Badge, Card, CardBody, CardHeader, ErrorState, PageLoader, Tabs } from '../../design-system';
import { boqMappingApi } from '../../services/commercialApi';
import type { Profitability } from '../../types/commercial';
import { fmtMoney, fmtNumber, fmtPercent } from '../../utils/format';

const neg = (v: number) => (v < 0 ? 'text-danger' : '');
const th = 'px-3 py-2 text-right';
const td = 'px-3 py-2 text-right tabular-nums';

function WbsTable({ d }: { d: Profitability }) {
  return (
    <div className="overflow-x-auto"><table className="w-full min-w-[1000px] text-left text-sm">
      <caption className="sr-only">Lợi nhuận theo công việc (WBS)</caption>
      <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
        <th scope="col" className="px-3 py-2">WBS</th><th scope="col" className={th}>Doanh thu HĐ</th><th scope="col" className={th}>Phát sinh</th>
        <th scope="col" className={th}>Ngân sách</th><th scope="col" className={th}>Cam kết</th><th scope="col" className={th}>Thực tế</th>
        <th scope="col" className={th}>EAC (dự báo)</th><th scope="col" className={th}>Lợi nhuận dự kiến</th><th scope="col" className={th}>Biên</th></tr></thead>
      <tbody className="divide-y divide-line">{d.wbs.map(r => (
        <tr key={r.wbsItemId ?? 'none'}>
          <td className="px-3 py-2" style={{ paddingLeft: `${0.75 + Math.max(0, r.level - 1) * 1}rem` }}>
            {r.wbsItemId ? <><span className="font-mono text-xs">{r.wbsCode}</span> {r.wbsName}</> : <span className="italic text-ink-muted">Chưa có WBS</span>}
            {r.noRevenue && <Badge tone="warning" className="ml-1">Chưa có doanh thu</Badge>}</td>
          <td className={td}>{fmtNumber(r.contractRevenue)}</td><td className={td}>{fmtNumber(r.variationRevenue)}</td><td className={td}>{fmtNumber(r.budget)}</td>
          <td className={td}>{fmtNumber(r.committed)}</td><td className={td}>{fmtNumber(r.actual)}</td><td className={td}>{fmtNumber(r.estimateAtCompletion)}</td>
          <td className={`${td} ${neg(r.forecastProfit)}`}>{fmtNumber(r.forecastProfit)}</td><td className={td}>{fmtPercent(r.margin)}</td></tr>))}</tbody>
    </table></div>
  );
}

function CommercialTable({ d }: { d: Profitability }) {
  return (
    <div className="overflow-x-auto"><table className="w-full min-w-[900px] text-left text-sm">
      <caption className="sr-only">Lợi nhuận theo dòng BOQ thương mại</caption>
      <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
        <th scope="col" className="px-3 py-2">Dòng thương mại</th><th scope="col" className={th}>Doanh thu</th><th scope="col" className={th}>Đã liên kết</th>
        <th scope="col" className={th}>Chi phí (EAC phân theo doanh thu)</th><th scope="col" className={th}>Lợi nhuận dự kiến</th><th scope="col" className={th}>Biên</th></tr></thead>
      <tbody className="divide-y divide-line">{d.commercial.map(r => (
        <tr key={r.itemId}><td className="px-3 py-2"><span className="font-mono text-xs">{r.boqNo} · {r.itemNo}</span> {r.description}
          {r.contractNo && <span className="block text-xs text-ink-muted">{r.contractNo}</span>}</td>
          <td className={td}>{fmtNumber(r.revenue)}{r.variationRevenue !== 0 && <span className="block text-xs text-ink-muted">PS {fmtNumber(r.variationRevenue)}</span>}</td>
          <td className={td}>{fmtNumber(r.mapped)}</td><td className={td}>{fmtNumber(r.estimateAtCompletion)}</td>
          <td className={`${td} ${neg(r.forecastProfit)}`}>{fmtNumber(r.forecastProfit)}</td><td className={td}>{fmtPercent(r.margin)}</td></tr>))}</tbody>
    </table></div>
  );
}

function ContractTable({ d }: { d: Profitability }) {
  return (
    <div className="overflow-x-auto"><table className="w-full text-left text-sm">
      <caption className="sr-only">Lợi nhuận theo hợp đồng doanh thu</caption>
      <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th scope="col" className="px-3 py-2">Hợp đồng</th><th scope="col" className={th}>Doanh thu</th>
        <th scope="col" className={th}>Chi phí (EAC)</th><th scope="col" className={th}>Lợi nhuận dự kiến</th><th scope="col" className={th}>Biên</th></tr></thead>
      <tbody className="divide-y divide-line">{d.contracts.map(r => (
        <tr key={r.contractId ?? 'none'}><td className="px-3 py-2">{r.contractNo ?? <span className="italic text-ink-muted">Không gắn hợp đồng</span>}</td>
          <td className={td}>{fmtNumber(r.revenue)}</td><td className={td}>{fmtNumber(r.estimateAtCompletion)}</td>
          <td className={`${td} ${neg(r.forecastProfit)}`}>{fmtNumber(r.forecastProfit)}</td><td className={td}>{fmtPercent(r.margin)}</td></tr>))}</tbody>
    </table></div>
  );
}

/**
 * Profit of the two structures (V066): revenue of the commercial BOQ given to WBS items by the mapping in force, cost (budget / committed / actual / EAC)
 * from cost control; by WBS, by commercial line, by revenue contract. Forecast figures are labelled as such.
 */
export function ProfitByWbsCard({ projectId }: { projectId: number }) {
  const q = useQuery({ queryKey: ['profitability', projectId], queryFn: () => boqMappingApi.profitability(projectId) });
  const [view, setView] = useState('wbs');
  if (q.isLoading) return <Card><CardBody><PageLoader /></CardBody></Card>;
  if (q.error || !q.data) return <Card><ErrorState error={q.error} onRetry={() => q.refetch()} /></Card>;
  const d = q.data, c = d.currencyCode;
  return (
    <Card>
      <CardHeader title="Lợi nhuận theo công việc, dòng thương mại và hợp đồng"
        subtitle={d.mappingVersion ? `Doanh thu phân theo liên kết BOQ phiên bản ${d.mappingVersion}; chi phí từ kiểm soát chi phí. EAC và lợi nhuận là số dự báo.` : 'Chưa có liên kết BOQ được duyệt.'} />
      <CardBody className="space-y-3">
        {d.warnings.map(w => <Alert key={w} tone="warning">{w}</Alert>)}
        <dl className="grid gap-3 text-sm sm:grid-cols-3 lg:grid-cols-6">
          <div><dt className="text-ink-muted">Doanh thu HĐ + phát sinh</dt><dd className="font-medium tabular-nums">{fmtMoney(d.ledgerRevenue || d.boqRevenue, c)}</dd></div>
          <div><dt className="text-ink-muted">Đã phân về công việc</dt><dd className="font-medium tabular-nums">{fmtMoney(d.allocatedRevenue, c)}</dd></div>
          <div><dt className="text-ink-muted">Ngân sách</dt><dd className="font-medium tabular-nums">{fmtMoney(d.budget, c)}</dd></div>
          <div><dt className="text-ink-muted">Thực tế</dt><dd className="font-medium tabular-nums">{fmtMoney(d.actual, c)}</dd></div>
          <div><dt className="text-ink-muted">EAC (dự báo)</dt><dd className="font-medium tabular-nums">{fmtMoney(d.estimateAtCompletion, c)}</dd></div>
          <div><dt className="text-ink-muted">Lợi nhuận dự kiến</dt><dd className={`font-medium tabular-nums ${neg(d.forecastProfit)}`}>{fmtMoney(d.forecastProfit, c)} · {fmtPercent(d.margin)}</dd></div>
        </dl>
        <Tabs idPrefix="pwbs" label="Xem lợi nhuận theo" value={view} onChange={setView}
          items={[{ key: 'wbs', label: 'Theo WBS' }, { key: 'commercial', label: 'Theo dòng thương mại' }, { key: 'contract', label: 'Theo hợp đồng' }]} />
      </CardBody>
      <div role="tabpanel" id={`pwbs-panel-${view}`} aria-labelledby={`pwbs-${view}`}>
        {view === 'wbs' && <WbsTable d={d} />}
        {view === 'commercial' && <CommercialTable d={d} />}
        {view === 'contract' && <ContractTable d={d} />}
      </div>
    </Card>
  );
}
