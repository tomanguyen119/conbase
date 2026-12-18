import type { AdjustmentLineDto } from '../../types/procurement';
import { fmtMoney, fmtNumber } from '../../utils/format';
import { adjustmentType } from '../../utils/labels';

/**
 * V098: discount / shipping / other costs of the awarded quotation, carried onto a contract or purchase order as adjustment lines.
 * The quoted unit prices stay on the item lines; these lines bring the value (excl. VAT) + VAT back to the approved award total.
 * grossAmount = amount as quoted (VAT included); amount = value excl. VAT that counts in the document value.
 */
export function AdjustmentLines({ items, currencyCode, title = 'Điều chỉnh theo báo giá trúng' }: { items: AdjustmentLineDto[] | undefined; currencyCode: string; title?: string }) {
  if (!items?.length) return null;
  const total = items.reduce((s, a) => s + a.amount, 0);
  return (
    <div className="overflow-x-auto border-t border-line">
      <table className="w-full text-left text-sm">
        <caption className="px-4 pt-3 text-left text-sm font-semibold text-ink">{title}
          <span className="block text-xs font-normal text-ink-muted">Chiết khấu, vận chuyển, chi phí khác ghi ở cấp báo giá; đơn giá các dòng giữ nguyên như báo giá. Số theo báo giá đã gồm VAT, quy về chưa VAT theo thuế suất.</span>
        </caption>
        <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr>
          <th scope="col" className="px-4 py-2">Loại</th><th scope="col" className="px-4 py-2">Diễn giải</th><th scope="col" className="px-4 py-2 text-right">Thuế suất</th>
          <th scope="col" className="px-4 py-2 text-right">Theo báo giá (gồm VAT)</th><th scope="col" className="px-4 py-2 text-right">Chưa VAT</th></tr></thead>
        <tbody className="divide-y divide-line">{items.map(a => (
          <tr key={a.id}>
            <td className="px-4 py-2">{adjustmentType[a.adjustmentType] ?? a.adjustmentType}</td>
            <td className="px-4 py-2">{a.description}</td>
            <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(a.vatRate)}%</td>
            <td className={`whitespace-nowrap px-4 py-2 text-right tabular-nums ${a.grossAmount < 0 ? 'text-red-700' : ''}`}>{fmtMoney(a.grossAmount, currencyCode)}</td>
            <td className={`whitespace-nowrap px-4 py-2 text-right tabular-nums ${a.amount < 0 ? 'text-red-700' : ''}`}>{fmtMoney(a.amount, currencyCode)}</td>
          </tr>))}</tbody>
        <tfoot><tr className="font-semibold"><td className="px-4 py-2" colSpan={4}>Cộng điều chỉnh (chưa VAT)</td>
          <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtMoney(total, currencyCode)}</td></tr></tfoot>
      </table>
    </div>
  );
}
