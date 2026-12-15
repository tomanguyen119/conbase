import { AlertTriangle, Info as InfoIcon, Warehouse } from 'lucide-react';
import { Card, CardHeader } from '../../design-system';
import type { PrStockCheck, PrStockCheckItem } from '../../types/procurement';
import { fmtNumber } from '../../utils/format';
import { stockVerdict } from './stockCoverage';

const whType: Record<string, string> = { CENTRAL: 'Kho tổng', SITE: 'Kho công trình', BRANCH: 'Kho chi nhánh' };

/** One line under a request line in the form: what the project already has or is getting for this material. */
export function StockHint({ item, quantity }: { item: PrStockCheckItem | undefined; quantity: number }) {
  if (!item) return null;
  const v = stockVerdict(item, quantity);
  const parts = [
    `Tồn kho công trình ${fmtNumber(item.siteStock)}`, `kho khác ${fmtNumber(item.otherStock)}`,
    `đang về ${fmtNumber(item.onOrder)}`, `đề nghị khác ${fmtNumber(item.requested)}`,
  ];
  return (
    <p className={`flex items-start gap-1.5 text-xs ${v === 'covered' ? 'text-amber-800' : 'text-ink-muted'}`} role="status">
      {v === 'covered' ? <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden /> : <Warehouse className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />}
      <span>{parts.join(' · ')} {item.uomCode}{v === 'covered' && ' – đã đủ cho số lượng này, kiểm tra trước khi mua thêm.'}</span>
    </p>
  );
}

/** The request's materials against stock and open orders, for the requester and the approver. */
export function StockCheckCard({ check, quantities }: { check: PrStockCheck; quantities: Map<number, number> }) {
  const flagged = check.items.filter(i => stockVerdict(i, quantities.get(i.materialId) ?? 0) === 'covered').length;
  return (
    <Card className="mt-4">
      <CardHeader title="Tồn kho & hàng đang về" subtitle="Chỉ để tham khảo, không chặn trình duyệt. Số lượng theo đơn vị tồn kho của vật tư." />
      {flagged > 0 && (
        <p className="mx-4 mb-3 flex items-center gap-2 rounded-md bg-warning-soft px-3 py-2 text-sm text-amber-900" role="status">
          <AlertTriangle className="h-4 w-4 shrink-0" aria-hidden />{flagged} vật tư đã đủ từ tồn kho công trình, hàng đang về hoặc đề nghị khác.
        </p>)}
      <div className="overflow-x-auto"><table className="w-full text-left text-sm">
        <caption className="sr-only">Tồn kho và hàng đang về của vật tư đề nghị</caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
          <th className="px-4 py-2">Vật tư</th><th className="px-4 py-2 text-right">Đề nghị</th><th className="px-4 py-2 text-right">Tồn kho CT</th><th className="px-4 py-2 text-right">Kho khác</th>
          <th className="px-4 py-2 text-right">Đang về</th><th className="px-4 py-2 text-right">Đề nghị khác</th></tr></thead>
        <tbody className="divide-y divide-line">{check.items.map(i => {
          const qty = quantities.get(i.materialId) ?? 0;
          const v = stockVerdict(i, qty);
          return (
            <tr key={i.materialId} className={v === 'covered' ? 'bg-warning-soft' : undefined}>
              <td className="px-4 py-2"><span className="font-mono text-xs">{i.materialCode}</span> {i.materialName}
                {v === 'covered' && <span className="ml-2 inline-flex items-center gap-1 text-xs text-amber-800"><AlertTriangle className="h-3 w-3" aria-hidden />Đã đủ</span>}
                {check.canViewWarehouses && i.warehouses && i.warehouses.length > 0 && (
                  <details className="mt-1 text-xs"><summary className="cursor-pointer text-ink-muted">Theo kho ({i.warehouses.length})</summary>
                    <ul className="mt-1 space-y-0.5">{i.warehouses.map(w => (
                      <li key={w.warehouseId} className="flex justify-between gap-4"><span>{w.warehouseCode} – {w.warehouseName} <span className="text-ink-muted">({whType[w.warehouseType] ?? w.warehouseType}{w.projectCode ? ` · ${w.projectCode}` : ''})</span></span>
                        <span className="tabular-nums">{fmtNumber(w.quantity)}</span></li>))}</ul>
                  </details>)}
              </td>
              <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(qty)} {i.uomCode}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(i.siteStock)}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(i.otherStock)}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(i.onOrder)}</td>
              <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(i.requested)}</td>
            </tr>);
        })}</tbody>
      </table></div>
      {!check.canViewWarehouses && <p className="flex items-center gap-1.5 px-4 py-2 text-xs text-ink-muted"><InfoIcon className="h-3.5 w-3.5" aria-hidden />Chi tiết theo kho cần quyền xem tồn kho.</p>}
    </Card>
  );
}
