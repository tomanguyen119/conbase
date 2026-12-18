import { createContext, memo, useContext, type ReactNode } from 'react';
import { Handle, Position, type Node, type NodeProps } from '@xyflow/react';
import { Bell, CheckCircle2, GitBranch, GitFork, GitMerge, Mail, Play, Smartphone, UserCheck, XCircle } from 'lucide-react';
import { approverSummary, ELSE, type NodeData } from '../graph';
import { approverType } from '../../../utils/labels';

export type DesignerNode = Node<NodeData>;

/** What node cards need besides their own data – kept outside the node objects so React Flow keeps its measurements. */
export interface DesignerView {
  stepNo: Map<string, number>;
  problems: Set<string>;
  /** Nodes on the simulated path (null = no highlight). */
  route: Set<string> | null;
  roleName: (id: string) => string | undefined;
}
export const DesignerViewContext = createContext<DesignerView>({ stepNo: new Map(), problems: new Set(), route: null, roleName: () => undefined });

const handleCls = '!h-3 !w-3 !border-2 !border-white !bg-slate-400';

function Shell({ id, selected, children, className }: { id: string; selected: boolean; children: ReactNode; className: string }) {
  const v = useContext(DesignerViewContext);
  const dim = v.route != null && !v.route.has(id);
  const onRoute = v.route?.has(id) ?? false;
  const ring = selected ? 'ring-2 ring-primary ring-offset-2' : onRoute ? 'ring-2 ring-brand-orange ring-offset-2' : v.problems.has(id) ? 'ring-2 ring-danger ring-offset-1' : '';
  return <div className={`${className} ${ring} ${dim ? 'opacity-35' : ''} transition-opacity`}>{children}</div>;
}

// the diagram flows top → bottom: lines come in at the top and leave at the bottom
const In = () => <Handle type="target" position={Position.Top} className={handleCls} />;
const Out = () => <Handle type="source" position={Position.Bottom} className={handleCls} />;

export const StartNode = memo(function StartNode({ id, selected }: NodeProps<DesignerNode>) {
  return (
    <Shell id={id} selected={selected} className="flex items-center gap-2 rounded-full bg-brand-orange px-5 py-2.5 text-sm font-semibold text-brand-navy shadow-sm">
      <Play className="h-4 w-4" aria-hidden /> Bắt đầu
      <Out />
    </Shell>
  );
});

export const ApprovalNode = memo(function ApprovalNode({ id, data, selected }: NodeProps<DesignerNode>) {
  const v = useContext(DesignerViewContext);
  const no = v.stepNo.get(id);
  return (
    <Shell id={id} selected={selected} className="w-60 overflow-hidden rounded-lg border border-line bg-surface shadow-sm">
      <In />
      <div className="flex items-center gap-2 bg-primary px-3 py-2 text-white">
        <UserCheck className="h-4 w-4 shrink-0" aria-hidden />
        <span className="truncate text-sm font-semibold">{no != null && <span className="mr-1 opacity-80">#{no}</span>}{data.name || 'Bước duyệt'}</span>
      </div>
      <p className="px-3 py-2 text-xs leading-snug text-ink-muted">{data.step ? approverSummary(data.step, v.roleName, approverType) : ''}</p>
      <Out />
    </Shell>
  );
});

export const ConditionNode = memo(function ConditionNode({ id, data, selected }: NodeProps<DesignerNode>) {
  const rows = [...(data.branches ?? []).map(b => ({ id: b.id, label: b.label || 'Nhánh' })), { id: ELSE, label: 'Trường hợp khác' }];
  return (
    <Shell id={id} selected={selected} className={`${rows.length > 3 ? 'w-[26rem]' : 'w-64'} rounded-lg border border-amber-300 bg-surface shadow-sm`}>
      <In />
      <div className="flex items-center gap-2 rounded-t-lg bg-warning-soft px-3 py-2 text-ink">
        <GitBranch className="h-4 w-4 shrink-0 text-brand-orange-ink" aria-hidden />
        <span className="truncate text-sm font-semibold">{data.name || 'Điều kiện'}</span>
      </div>
      {/* one exit per branch along the bottom edge, in the order they are tried */}
      <ul className="flex gap-1 p-2 text-xs">
        {rows.map(r => (
          <li key={r.id} className={`relative min-w-0 flex-1 rounded border px-1.5 py-1 text-center ${r.id === ELSE ? 'border-dashed border-line italic text-ink-muted' : 'border-amber-300 bg-warning-soft text-ink'}`}>
            <span className="block truncate" title={r.label}>{r.label}</span>
            <Handle type="source" id={r.id} position={Position.Bottom} className={`${handleCls} !-bottom-[15px] ${r.id === ELSE ? '' : '!bg-brand-orange'}`} />
          </li>
        ))}
      </ul>
    </Shell>
  );
});

export const NotifyNode = memo(function NotifyNode({ id, data, selected }: NodeProps<DesignerNode>) {
  const t = data.notify;
  const who = [t?.toRequester && 'người trình', t?.roleId && 'theo vai trò', t?.userName].filter(Boolean).join(', ');
  return (
    <Shell id={id} selected={selected} className="w-52 rounded-lg border border-sky-200 bg-sky-50 px-3 py-2 shadow-sm">
      <In />
      <div className="flex items-center gap-2 text-sm font-semibold text-ink"><Bell className="h-4 w-4 shrink-0 text-primary" aria-hidden /><span className="truncate">{data.name || 'Gửi thông báo'}</span></div>
      <p className="mt-0.5 truncate text-xs text-ink-muted">{who ? `Tới: ${who}` : 'Chưa chọn người nhận'}</p>
      {(t?.email || t?.push) && (
        <p className="mt-0.5 flex items-center gap-2 text-xs text-ink-muted">
          {t.email && <span className="inline-flex items-center gap-1"><Mail className="h-3 w-3" aria-hidden />Email</span>}
          {t.push && <span className="inline-flex items-center gap-1"><Smartphone className="h-3 w-3" aria-hidden />Đẩy</span>}
        </p>
      )}
      <Out />
    </Shell>
  );
});

/** Parallel split (V095): every branch starts at once; one exit per branch along the bottom edge. */
export const ParallelNode = memo(function ParallelNode({ id, data, selected }: NodeProps<DesignerNode>) {
  const rows = (data.branches ?? []).map(b => ({ id: b.id, label: b.label || 'Nhánh' }));
  return (
    <Shell id={id} selected={selected} className={`${rows.length > 3 ? 'w-[26rem]' : 'w-64'} rounded-lg border border-violet-300 bg-surface shadow-sm`}>
      <In />
      <div className="flex items-center gap-2 rounded-t-lg bg-violet-50 px-3 py-2 text-ink">
        <GitFork className="h-4 w-4 shrink-0 text-violet-700" aria-hidden />
        <span className="truncate text-sm font-semibold">{data.name || 'Song song'}</span>
      </div>
      <ul className="flex gap-1 p-2 text-xs">
        {rows.map(r => (
          <li key={r.id} className="relative min-w-0 flex-1 rounded border border-violet-300 bg-violet-50 px-1.5 py-1 text-center text-ink">
            <span className="block truncate" title={r.label}>{r.label}</span>
            <Handle type="source" id={r.id} position={Position.Bottom} className={`${handleCls} !-bottom-[15px] !bg-violet-600`} />
          </li>
        ))}
      </ul>
    </Shell>
  );
});

/** Join (V095): waits until every branch of its parallel node that was taken is finished. */
export const JoinNode = memo(function JoinNode({ id, data, selected }: NodeProps<DesignerNode>) {
  return (
    <Shell id={id} selected={selected} className="flex w-44 items-center justify-center gap-2 rounded-full border border-violet-300 bg-violet-50 px-3 py-2 text-sm font-semibold text-ink shadow-sm">
      <In />
      <GitMerge className="h-4 w-4 shrink-0 text-violet-700" aria-hidden /><span className="truncate">{data.name || 'Gộp nhánh'}</span>
      <Out />
    </Shell>
  );
});

export const ApprovedNode = memo(function ApprovedNode({ id, data, selected }: NodeProps<DesignerNode>) {
  return (
    <Shell id={id} selected={selected} className="flex w-24 flex-col items-center gap-1 rounded-full">
      <In />
      <span className="flex h-12 w-12 items-center justify-center rounded-full bg-success text-white shadow-sm"><CheckCircle2 className="h-6 w-6" aria-hidden /></span>
      <span className="text-center text-xs font-medium text-ink">{data.name || 'Đã duyệt'}</span>
    </Shell>
  );
});

export const RejectedNode = memo(function RejectedNode({ id, data, selected }: NodeProps<DesignerNode>) {
  return (
    <Shell id={id} selected={selected} className="flex w-24 flex-col items-center gap-1 rounded-full">
      <In />
      <span className="flex h-12 w-12 items-center justify-center rounded-full bg-danger text-white shadow-sm"><XCircle className="h-6 w-6" aria-hidden /></span>
      <span className="text-center text-xs font-medium text-ink">{data.name || 'Không duyệt'}</span>
    </Shell>
  );
});

export const nodeTypes = { start: StartNode, approval: ApprovalNode, condition: ConditionNode, notify: NotifyNode, approved: ApprovedNode, rejected: RejectedNode,
  parallel: ParallelNode, join: JoinNode };
