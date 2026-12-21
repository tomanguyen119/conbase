import { Link } from 'react-router-dom';
import { AlertTriangle } from 'lucide-react';
import { Alert, Card } from '../../design-system';
import type { PrDetail, PrNormWarning } from '../../types/procurement';
import { fmtNumber } from '../../utils/format';
import { toIssue } from './stockIssue';

/** W2-04: BOQ norm exceeded – shown to the requester and the approver; never blocks. */
export function NormWarnings({ warnings }: { warnings: PrNormWarning[] | undefined }) {
  if (!warnings?.length) return null;
  return (
    <Alert tone="warning" className="mb-4">
      <p className="flex items-center gap-1.5 font-medium"><AlertTriangle className="h-4 w-4" aria-hidden />Vượt định mức vật tư của hạng mục BOQ (chỉ cảnh báo)</p>
      <ul className="mt-1 list-disc pl-5 text-sm">{warnings.map(w => (
        <li key={`${w.lineNo}-${w.boqItemNo}`}>
          Dòng {w.lineNo} – {w.materialCode} {w.materialName}, BOQ {w.boqItemNo}: định mức {fmtNumber(w.normQuantity)} {w.uomCode}; đã xuất {fmtNumber(w.issuedQuantity)} + đề nghị {fmtNumber(w.requestedQuantity)} = {fmtNumber(w.totalQuantity)} (vượt {fmtNumber(w.excessQuantity)})
        </li>))}</ul>
    </Alert>
  );
}

/** W2-04: lines of a stock-issue request – requested, reserved at the supply warehouse, issued, still to issue. */
export function StockIssueLines({ pr }: { pr: PrDetail }) {
  return (
    <Card><div className="overflow-x-auto"><table className="w-full text-left text-sm">
      <caption className="sr-only">Vật tư đề nghị cấp</caption>
      <thead className="bg-slate-50 text-xs uppercase text-ink-muted"><tr><th className="px-4 py-2">#</th><th className="px-4 py-2">Vật tư</th><th className="px-4 py-2">BOQ / mã CP</th>
        <th className="px-4 py-2 text-right">Đề nghị</th><th className="px-4 py-2 text-right">Giữ chỗ tại kho</th><th className="px-4 py-2 text-right">Đã xuất</th><th className="px-4 py-2 text-right">Còn phải cấp</th></tr></thead>
      <tbody className="divide-y divide-line">{pr.lines.map(l => (
        <tr key={l.id}><td className="px-4 py-2">{l.lineNo}</td>
          <td className="px-4 py-2"><Link to={`/materials/${l.materialId}`} className="hover:text-primary"><span className="font-mono text-xs">{l.materialCode}</span> {l.materialName}</Link>{l.description && <p className="text-xs text-ink-muted">{l.description}</p>}</td>
          <td className="px-4 py-2 text-xs">{[l.boqItemNo, l.costCode].filter(Boolean).join(' · ') || '—'}</td>
          <td className="whitespace-nowrap px-4 py-2 text-right tabular-nums">{fmtNumber(l.quantity)} {l.uomCode}</td>
          <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.stockReservedQuantity ?? 0)}</td>
          <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(l.issuedQuantity ?? 0)}</td>
          <td className="px-4 py-2 text-right tabular-nums">{fmtNumber(toIssue(l))}</td></tr>))}</tbody>
    </table></div></Card>
  );
}
