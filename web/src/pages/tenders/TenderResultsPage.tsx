import { useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { History, Percent, Trophy, XCircle } from 'lucide-react';
import { Alert, Badge, Button, Card, CardBody, CardHeader, EmptyState, ErrorState, Field, Input, PageLoader } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { StatCard } from '../../components/StatCard';
import { PartnerPicker } from '../../components/PartnerPicker';
import { gapText, historyTitle, lastTwelveMonths } from '../../modules/tenders/tenderResults';
import { today } from '../../modules/purchasing/shared';
import { tenderApi } from '../../services/commercialApi';
import { fmtCompactMoney, fmtDate, fmtDateTime, fmtMoney, fmtPercent } from '../../utils/format';
import { tenderStatus } from '../../utils/labels';

const th = 'px-3 py-2 font-medium';

/** Results history of finished tender packages: win rate, price vs winner, investors, competitors (V046). */
export function TenderResultsPage() {
  const [f, setF] = useState(() => ({ ...lastTwelveMonths(today()), investorId: null as number | null, investorLabel: null as string | null }));
  const [applied, setApplied] = useState(f);
  const invalid = !!f.from && !!f.to && f.from > f.to;
  const q = useQuery({
    queryKey: ['tenders', 'results', applied.from, applied.to, applied.investorId], placeholderData: keepPreviousData,
    queryFn: () => tenderApi.results({ from: applied.from || undefined, to: applied.to || undefined, investorPartnerId: applied.investorId ?? undefined }),
  });
  const r = q.data;
  return (
    <>
      <PageHeader title="Lịch sử kết quả đấu thầu" subtitle="Các gói thầu đã có kết quả: tỷ lệ trúng, giá dự thầu so với đơn vị trúng, theo chủ đầu tư và đối thủ."
        actions={<Link to="/tenders" className="text-sm font-medium text-primary hover:underline">Danh sách gói thầu</Link>} />
      <Card className="mb-4"><CardBody>
        <form className="grid gap-3 md:grid-cols-[repeat(3,minmax(0,1fr))_auto] md:items-end" onSubmit={e => { e.preventDefault(); if (!invalid) setApplied(f); }}>
          <Field label="Từ ngày (ngày có kết quả)"><Input type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} /></Field>
          <Field label="Đến ngày" error={invalid ? 'Đến ngày phải sau từ ngày.' : undefined}><Input type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} /></Field>
          <Field label="Chủ đầu tư / bên mời thầu"><PartnerPicker role="INVESTOR" value={f.investorId} valueLabel={f.investorLabel} onChange={(id, label) => setF({ ...f, investorId: id, investorLabel: label })} /></Field>
          <Button type="submit" disabled={invalid}>Xem</Button>
        </form>
      </CardBody></Card>
      {q.isLoading ? <PageLoader /> : q.error || !r ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (
        <>
          {r.truncated && <Alert tone="warning" className="mb-4">Chỉ hiển thị 2.000 gói gần nhất – thu hẹp khoảng thời gian để xem đủ.</Alert>}
          <div className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <StatCard label="Tỷ lệ trúng thầu" value={fmtPercent(r.summary.winRate)} hint={`${r.summary.won} trúng / ${r.summary.won + r.summary.lost} có kết quả`} icon={<Percent className="h-5 w-5" />} />
            <StatCard label="Giá trị trúng thầu" value={fmtCompactMoney(r.summary.wonValue)} hint={`${r.summary.won} gói`} icon={<Trophy className="h-5 w-5" />} tone="success" />
            <StatCard label="Giá trị trượt thầu" value={fmtCompactMoney(r.summary.lostValue)} hint={r.summary.avgGapLostPct != null ? `Giá bình quân cao hơn đơn vị trúng ${fmtPercent(r.summary.avgGapLostPct)}` : `${r.summary.lost} gói`} icon={<XCircle className="h-5 w-5" />} tone="danger" />
            <StatCard label="Gói đã hủy" value={r.summary.cancelled} hint={`${r.summary.finished} gói kết thúc trong kỳ`} icon={<History className="h-5 w-5" />} tone="info" />
          </div>
          <Card className="mb-4">
            <CardHeader title="Các gói thầu" subtitle={`${r.packages.length} gói`} />
            {r.packages.length === 0 ? <EmptyState title="Không có gói thầu có kết quả trong kỳ" /> : (
              <div className="overflow-x-auto"><table className="w-full text-left text-sm">
                <caption className="sr-only">Kết quả các gói thầu</caption>
                <thead className="bg-slate-50 text-xs text-ink-muted"><tr><th scope="col" className={th}>Gói thầu</th><th scope="col" className={th}>Ngày KQ</th><th scope="col" className={th}>Kết quả</th>
                  <th scope="col" className={`${th} text-right`}>Giá dự thầu</th><th scope="col" className={th}>Đơn vị trúng</th><th scope="col" className={`${th} text-right`}>Giá trúng</th><th scope="col" className={th}>Ghi chú</th></tr></thead>
                <tbody className="divide-y divide-line">{r.packages.map(p => (
                  <tr key={p.id}>
                    <td className="px-3 py-2"><Link to={`/tenders/${p.id}`} className="font-medium text-primary hover:underline">{p.packageCode}</Link><div className="max-w-xs truncate text-xs">{p.packageName}</div><div className="text-xs text-ink-muted">{p.investorName}</div></td>
                    <td className="px-3 py-2 whitespace-nowrap">{fmtDate(p.resultDate)}</td>
                    <td className="px-3 py-2"><Badge tone={tenderStatus[p.status]?.tone}>{tenderStatus[p.status]?.label ?? p.status}</Badge></td>
                    <td className="px-3 py-2 text-right tabular-nums">{p.bidPrice != null ? fmtMoney(p.bidPrice) : '—'}</td>
                    <td className="px-3 py-2">{p.status === 'WON' ? <span className="font-medium text-success">Công ty</span> : p.winnerName ?? '—'}{p.competitorCount > 0 && <div className="text-xs text-ink-muted">{p.competitorCount} đối thủ</div>}</td>
                    <td className="px-3 py-2 text-right tabular-nums">{p.winnerPrice != null ? fmtMoney(p.winnerPrice) : '—'}{p.gapPct != null && <div className="text-xs text-ink-muted">{gapText(p.gapPct)}</div>}</td>
                    <td className="max-w-xs px-3 py-2 text-xs">{p.resultNote ?? ''}</td>
                  </tr>))}</tbody>
              </table></div>)}
          </Card>
          <div className="grid gap-4 lg:grid-cols-2">
            <Card><CardHeader title="Theo chủ đầu tư" />
              {r.investors.length === 0 ? <EmptyState title="Chưa có dữ liệu" /> : (
                <div className="overflow-x-auto"><table className="w-full text-left text-sm"><caption className="sr-only">Kết quả theo chủ đầu tư</caption>
                  <thead className="bg-slate-50 text-xs text-ink-muted"><tr><th scope="col" className={th}>Chủ đầu tư</th><th scope="col" className={`${th} text-right`}>Trúng</th><th scope="col" className={`${th} text-right`}>Trượt</th><th scope="col" className={`${th} text-right`}>Tỷ lệ</th><th scope="col" className={`${th} text-right`}>Giá trị trúng</th></tr></thead>
                  <tbody className="divide-y divide-line">{r.investors.map(i => (
                    <tr key={i.investorPartnerId}><td className="px-3 py-2">{i.investorName}</td><td className="px-3 py-2 text-right">{i.won}</td><td className="px-3 py-2 text-right">{i.lost}</td>
                      <td className="px-3 py-2 text-right">{fmtPercent(i.winRate)}</td><td className="px-3 py-2 text-right">{fmtCompactMoney(i.wonValue)}</td></tr>))}</tbody></table></div>)}
            </Card>
            <Card><CardHeader title="Đối thủ" subtitle="Giá so với giá dự thầu của công ty (bình quân các gói có giá)" />
              {r.competitors.length === 0 ? <EmptyState title="Chưa ghi nhận đối thủ" /> : (
                <div className="overflow-x-auto"><table className="w-full text-left text-sm"><caption className="sr-only">Thống kê đối thủ</caption>
                  <thead className="bg-slate-50 text-xs text-ink-muted"><tr><th scope="col" className={th}>Đơn vị</th><th scope="col" className={`${th} text-right`}>Số lần gặp</th><th scope="col" className={`${th} text-right`}>Trúng</th><th scope="col" className={`${th} text-right`}>Thắng công ty</th><th scope="col" className={`${th} text-right`}>Giá so với ta</th></tr></thead>
                  <tbody className="divide-y divide-line">{r.competitors.map(c => (
                    <tr key={`${c.partnerId ?? ''}-${c.competitorName}`}><td className="px-3 py-2">{c.competitorName}</td><td className="px-3 py-2 text-right">{c.met}</td><td className="px-3 py-2 text-right">{c.wins}</td>
                      <td className="px-3 py-2 text-right">{c.winsAgainstUs}</td><td className="px-3 py-2 text-right">{c.avgPriceVsOursPct == null ? '—' : `${c.avgPriceVsOursPct > 0 ? '+' : ''}${fmtPercent(c.avgPriceVsOursPct)}`}</td></tr>))}</tbody></table></div>)}
            </Card>
          </div>
        </>)}
    </>
  );
}

/** Status changes of one package, oldest first (V046). */
export function TenderHistoryCard({ tenderId }: { tenderId: number }) {
  const q = useQuery({ queryKey: ['tender', tenderId, 'history'], queryFn: () => tenderApi.history(tenderId) });
  return (
    <Card>
      <CardHeader title="Diễn biến gói thầu" />
      {q.isLoading ? <PageLoader /> : q.error ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : (q.data ?? []).length === 0 ? <EmptyState title="Chưa có diễn biến" /> : (
        <ol className="divide-y divide-line" aria-label="Diễn biến gói thầu">{q.data!.map(h => (
          <li key={h.id} className="px-4 py-2.5 text-sm">
            <p className="font-medium">{historyTitle(h)}</p>
            <p className="text-xs text-ink-muted">{fmtDateTime(h.createdAt)}{h.createdByName ? ` · ${h.createdByName}` : ''}{h.resultDate ? ` · ngày kết quả ${fmtDate(h.resultDate)}` : ''}{h.bidPrice != null ? ` · giá ${fmtMoney(h.bidPrice)}` : ''}</p>
            {h.note && <p className="mt-0.5 text-xs">{h.note}</p>}
          </li>))}</ol>)}
    </Card>
  );
}
