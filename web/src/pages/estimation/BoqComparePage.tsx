import { useMemo, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { ArrowLeftRight } from 'lucide-react';
import { Badge, Card, CardHeader, Checkbox, ErrorState, PageLoader, Select, cx } from '../../design-system';
import { PageHeader } from '../../components/PageHeader';
import { boqSheetApi } from '../../services/estimationApi';
import { useCrumb } from '../../stores/breadcrumbStore';
import type { BoqCompareRow, BoqCompareSide } from '../../types/estimation';
import { fmtMoney, fmtNumber } from '../../utils/format';
import { boqStatus, compareStatus } from '../../utils/labels';

const side = (s: BoqCompareSide) => `${s.variantCode ? `PA ${s.variantCode} · ` : ''}${s.boqNo} v${s.versionNo}`;
const delta = (v: number) => (v === 0 ? <span className="text-ink-muted">0</span>
  : <span className={v > 0 ? 'text-amber-700' : 'text-emerald-700'}>{v > 0 ? '+' : '−'}{fmtNumber(Math.abs(v))}</span>);
const PAGE = 500;

/** Two versions or variants line by line (docs/19 §5.4): added, removed, changed quantity/price, and the difference in value. */
export default function BoqComparePage() {
  const p = useParams();
  const a = Number(p.id), b = Number(p.otherId);
  const q = useQuery({ queryKey: ['boq-compare', a, b], queryFn: () => boqSheetApi.compare(a, b) });
  const [filter, setFilter] = useState('CHANGES');
  const [sections, setSections] = useState(false);
  const [limit, setLimit] = useState(PAGE);
  useCrumb(`/boqs/${a}/compare/${b}`, q.data ? `So sánh ${side(q.data.a)} ↔ ${side(q.data.b)}` : undefined);
  const rows = useMemo(() => (q.data?.rows ?? []).filter((r: BoqCompareRow) => (sections || r.itemType !== 'SECTION')
    && (filter === 'ALL' || (filter === 'CHANGES' ? r.status !== 'SAME' : r.status === filter))), [q.data, filter, sections]);
  if (q.isLoading) return <PageLoader label="Đang so sánh…" />;
  if (q.error || !q.data) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data;
  const cur = d.a.currencyCode;
  return (
    <>
      <PageHeader title="So sánh dự toán" subtitle={<span className="inline-flex flex-wrap items-center gap-2">
        <Link className="text-primary hover:underline" to={`/boqs/${d.a.id}/sheet`}>{side(d.a)}</Link><Badge tone={boqStatus[d.a.status]?.tone}>{boqStatus[d.a.status]?.label}</Badge>
        <ArrowLeftRight className="h-4 w-4 text-ink-muted" aria-label="so với" />
        <Link className="text-primary hover:underline" to={`/boqs/${d.b.id}/sheet`}>{side(d.b)}</Link><Badge tone={boqStatus[d.b.status]?.tone}>{boqStatus[d.b.status]?.label}</Badge>
      </span>} />
      <dl className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-6">
        {[['Giá trị A', fmtMoney(d.a.totalAmount, cur)], ['Giá trị B', fmtMoney(d.b.totalAmount, cur)], ['Chênh lệch B − A', fmtMoney(d.deltaTotal, cur)],
          ['Dòng thay đổi', d.changed], ['Dòng thêm mới', d.added], ['Dòng bỏ', d.removed]].map(([k, v]) => (
          <div key={k as string} className="rounded-lg border border-line bg-surface p-3"><dt className="text-xs text-ink-muted">{k}</dt><dd className="mt-1 font-semibold tabular-nums">{v}</dd></div>))}
      </dl>
      <Card>
        <CardHeader title={`Chi tiết (${rows.length.toLocaleString('vi-VN')} dòng)`} actions={<div className="flex flex-wrap items-center gap-3">
          <Checkbox label="Hiện hạng mục" checked={sections} onChange={setSections} />
          <Select aria-label="Lọc theo kết quả so sánh" className="h-9 w-44" value={filter} onChange={e => { setFilter(e.target.value); setLimit(PAGE); }}>
            <option value="CHANGES">Chỉ dòng khác nhau</option><option value="ALL">Tất cả</option>
            {Object.entries(compareStatus).map(([k, v]) => <option key={k} value={k}>{v.label}</option>)}</Select>
        </div>} />
        <div className="overflow-x-auto"><table className="w-full min-w-[1100px] text-left text-sm">
          <caption className="sr-only">So sánh từng dòng giữa hai bản dự toán</caption>
          <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
            <th className="px-3 py-2">STT</th><th className="px-3 py-2">Nội dung</th><th className="px-3 py-2">ĐVT</th><th className="px-3 py-2">Kết quả</th>
            <th className="px-3 py-2 text-right">KL A</th><th className="px-3 py-2 text-right">KL B</th><th className="px-3 py-2 text-right">Đơn giá A</th><th className="px-3 py-2 text-right">Đơn giá B</th>
            <th className="px-3 py-2 text-right">Thành tiền A</th><th className="px-3 py-2 text-right">Thành tiền B</th><th className="px-3 py-2 text-right">Chênh lệch</th></tr></thead>
          <tbody className="divide-y divide-line">{rows.slice(0, limit).map((r, i) => (
            <tr key={`${r.itemIdA}-${r.itemIdB}-${i}`} className={cx(r.itemType === 'SECTION' && 'bg-slate-50 font-semibold')}>
              <td className="whitespace-nowrap px-3 py-2 font-mono text-xs">{r.itemNo}</td>
              <td className="max-w-md px-3 py-2"><p className="truncate" title={r.description}>{r.description}</p>{r.workCode && <p className="text-xs text-ink-muted">{r.workCode}</p>}</td>
              <td className="px-3 py-2">{r.uomCode ?? ''}</td>
              <td className="px-3 py-2"><Badge tone={compareStatus[r.status]?.tone}>{compareStatus[r.status]?.label ?? r.status}</Badge></td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.quantityA)}</td>
              <td className={cx('px-3 py-2 text-right tabular-nums', r.quantityA !== r.quantityB && r.status === 'CHANGED' && 'font-semibold')}>{fmtNumber(r.quantityB)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.unitPriceA)}</td>
              <td className={cx('px-3 py-2 text-right tabular-nums', r.unitPriceA !== r.unitPriceB && r.status === 'CHANGED' && 'font-semibold')}>{fmtNumber(r.unitPriceB)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.amountA)}</td>
              <td className="px-3 py-2 text-right tabular-nums">{fmtNumber(r.amountB)}</td>
              <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{delta(r.deltaAmount)}</td>
            </tr>))}</tbody>
          <tfoot><tr className="border-t-2 border-line font-semibold"><td colSpan={10} className="px-3 py-2 text-right">Tổng chênh lệch B − A</td>
            <td className="px-3 py-2 text-right tabular-nums">{delta(d.deltaTotal)}</td></tr></tfoot>
        </table></div>
        {rows.length > limit && <div className="p-3 text-center"><button type="button" className="text-sm font-medium text-primary hover:underline" onClick={() => setLimit(l => l + PAGE)}>
          Hiện thêm {Math.min(PAGE, rows.length - limit).toLocaleString('vi-VN')} dòng</button></div>}
        {rows.length === 0 && <p className="p-6 text-center text-sm text-ink-muted">Không có dòng nào theo bộ lọc này.</p>}
      </Card>
    </>
  );
}
