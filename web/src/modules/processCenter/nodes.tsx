import { memo } from 'react';
import { Handle, Position, type NodeProps } from '@xyflow/react';
import { Lock } from 'lucide-react';
import { fmtDate, fmtMoney, fmtNumber } from '../../utils/format';
import type { StepNode, TraceFlowNode } from './layout';

const handle = '!h-2 !w-2 !border-0 !bg-slate-400';

/** A process step (level 2): name, documents by status, pending count; an unsupported step is greyed with "chưa hỗ trợ". */
export const StepCard = memo(function StepCard({ data }: NodeProps<StepNode>) {
  const s = data.step;
  const ring = data.selected ? 'ring-2 ring-primary ring-offset-2' : '';
  if (!s.supported)
    return (
      <div className={`w-52 rounded-lg border border-dashed border-slate-300 bg-slate-50 px-3 py-2 text-slate-500 ${ring}`} data-testid={`step-${s.key}`}>
        <Handle type="target" position={Position.Left} className={handle} />
        <p className="text-sm font-medium">{s.name}</p>
        <p className="mt-1 text-xs italic">chưa hỗ trợ</p>
        <Handle type="source" position={Position.Right} className={handle} />
      </div>
    );
  const shown = s.counts.filter(c => c.count > 0);
  return (
    <div className={`w-52 cursor-pointer overflow-hidden rounded-lg border bg-surface shadow-sm ${s.external ? 'border-slate-300 opacity-80' : 'border-line'} ${ring}`}
      data-testid={`step-${s.key}`}>
      <Handle type="target" position={Position.Left} className={handle} />
      <div className="flex items-center justify-between gap-2 bg-primary px-3 py-1.5 text-white">
        <span className="truncate text-sm font-semibold">{s.name}</span>
        {(s.pendingTotal ?? 0) > 0 && <span className="rounded-full bg-brand-orange px-1.5 text-xs font-semibold text-brand-navy" title="Đang chờ xử lý">{fmtNumber(s.pendingTotal)}</span>}
      </div>
      <div className="px-3 py-2 text-xs text-ink-muted">
        <p className="mb-1 text-ink">Tổng: <b className="tabular-nums">{fmtNumber(s.total ?? 0)}</b>{!s.projectFiltered && <span className="ml-1">(toàn công ty)</span>}</p>
        {shown.length === 0 ? <p>Chưa có chứng từ</p> : (
          <ul className="space-y-0.5">
            {shown.slice(0, 4).map(c => <li key={c.status} className="flex justify-between gap-2"><span className={c.pending ? 'text-amber-700' : ''}>{c.label}</span><span className="tabular-nums">{fmtNumber(c.count)}</span></li>)}
            {shown.length > 4 && <li>… {shown.length - 4} trạng thái khác</li>}
          </ul>
        )}
        {s.external && <p className="mt-1 italic">thuộc phân hệ khác</p>}
      </div>
      <Handle type="source" position={Position.Right} className={handle} />
    </div>
  );
});

/** A document of the chain (level 4); a document the user may not see shows only "Không có quyền xem". */
export const DocCard = memo(function DocCard({ data }: NodeProps<TraceFlowNode>) {
  const n = data.node;
  return (
    <div className={`w-56 rounded-lg border px-3 py-2 text-xs shadow-sm ${n.isStart ? 'border-primary bg-primary-soft' : n.visible ? 'border-line bg-surface' : 'border-dashed border-slate-300 bg-slate-50 text-slate-500'}`}
      data-testid={`doc-${n.key}`}>
      <Handle type="target" position={Position.Left} className={handle} />
      {n.visible ? (
        <>
          <p className="text-ink-muted">{n.typeLabel}</p>
          <p className="truncate text-sm font-semibold text-ink">{n.docNo}</p>
          <p className="mt-0.5 flex justify-between gap-2"><span>{n.status}</span>{n.docDate && <span>{fmtDate(n.docDate)}</span>}</p>
          {n.amount != null && <p className="tabular-nums text-ink">{fmtMoney(n.amount, n.currencyCode ?? 'VND')}</p>}
          {n.projectCode && <p className="truncate">Dự án {n.projectCode}</p>}
        </>
      ) : (
        <p className="flex items-center gap-1.5 py-2"><Lock className="h-3.5 w-3.5" aria-hidden /> {n.title}</p>
      )}
      <Handle type="source" position={Position.Right} className={handle} />
    </div>
  );
});

export const stepNodeTypes = { step: StepCard };
export const traceNodeTypes = { doc: DocCard };
