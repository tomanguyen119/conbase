import { Link, useSearchParams } from 'react-router-dom';
import { GitBranch, Workflow } from 'lucide-react';
import type { TraceType } from '../../types/processCenter';
import { processCenterUrl, traceUrl } from './layout';

const cls = 'inline-flex h-8 items-center gap-1.5 rounded-md bg-surface px-3 text-sm font-medium text-ink ring-1 ring-inset ring-line hover:bg-slate-50 focus:outline-none focus-visible:ring-2 focus-visible:ring-primary';

/** "Sơ đồ nghiệp vụ" on a list page: opens the module's process (level 2), filtered by the project selected in the list (?projectId=). */
export function ProcessMapButton({ module, projectId }: { module: string; projectId?: number | null }) {
  const [sp] = useSearchParams();
  const pid = projectId ?? (Number(sp.get('projectId')) || null);
  return (
    <Link to={processCenterUrl(module, pid)} className={cls} title="Xem sơ đồ quy trình nghiệp vụ của phân hệ">
      <Workflow className="h-4 w-4" aria-hidden /> Sơ đồ nghiệp vụ
    </Link>
  );
}

/** "Chuỗi chứng từ" on a document page: the documents before and after this one (level 4). */
export function DocumentTraceButton({ type, id }: { type: TraceType; id: number }) {
  return (
    <Link to={traceUrl(type, id)} className={cls} title="Xem chứng từ trước và sau chứng từ này">
      <GitBranch className="h-4 w-4" aria-hidden /> Chuỗi chứng từ
    </Link>
  );
}
