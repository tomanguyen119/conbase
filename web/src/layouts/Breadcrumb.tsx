import { Link, useLocation } from 'react-router-dom';
import { ChevronRight, Home } from 'lucide-react';
import { useBreadcrumbLabel } from '../stores/breadcrumbStore';
import { pathTitles, routeTitles } from './navigation';

/** Path segments that have no page of their own (shown as text, not as a link). */
const noPage = new Set(['/admin', '/bim', '/bim/models', '/estimates']);

export function Breadcrumb() {
  const { pathname } = useLocation();
  const labels = useBreadcrumbLabel(s => s.labels);
  const parts = pathname.split('/').filter(Boolean);
  if (!parts.length) return <span className="truncate text-sm font-medium text-ink">Bảng điều khiển</span>;
  return (
    <nav aria-label="Breadcrumb" className="min-w-0">
      <ol className="flex min-w-0 items-center gap-1 text-sm">
        <li><Link to="/" className="flex items-center text-ink-muted hover:text-ink" aria-label="Trang chủ"><Home className="h-4 w-4" /></Link></li>
        {parts.map((p, i) => {
          const href = '/' + parts.slice(0, i + 1).join('/');
          const label = labels[href] ?? pathTitles[href] ?? routeTitles[p] ?? (/^\d+$/.test(p) ? `#${p}` : p);
          const last = i === parts.length - 1;
          return (
            <li key={href} className={`flex items-center gap-1 ${!last && noPage.has(href) ? 'shrink-0' : 'min-w-0'}`}>
              <ChevronRight className="h-4 w-4 shrink-0 text-slate-400" aria-hidden />
              {last || noPage.has(href)
                ? <span aria-current={last ? 'page' : undefined} className={last ? 'truncate font-medium text-ink' : 'whitespace-nowrap text-ink-muted'}>{label}</span>
                : <Link to={href} className="truncate text-ink-muted hover:text-ink">{label}</Link>}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}
