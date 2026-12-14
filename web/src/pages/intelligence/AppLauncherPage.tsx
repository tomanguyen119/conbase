import { Link } from 'react-router-dom';
import { PageHeader } from '../../components/PageHeader';
import { EmptyState } from '../../design-system';
import { useAuth } from '../../stores/authStore';
import { visibleApps } from '../../modules/unified/apps';

export default function AppLauncherPage() {
  const me = useAuth(s => s.me);
  const apps = visibleApps(me?.permissions ?? []);
  return (
    <>
      <PageHeader title="Ứng dụng" subtitle="Các ứng dụng chuyên sâu bạn được sử dụng." />
      {apps.length === 0 ? <EmptyState title="Chưa có ứng dụng nào" description="Bạn chưa được cấp quyền dùng ứng dụng chuyên sâu nào." /> : (
        <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3" aria-label="Danh sách ứng dụng">
          {apps.map(a => (
            <li key={a.name}>
              <Link to={a.to} className="flex h-full gap-3 rounded-xl border border-line bg-surface p-4 hover:border-primary hover:shadow-sm focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary">
                <a.icon className="h-6 w-6 shrink-0 text-primary" aria-hidden />
                <span><span className="block font-semibold text-ink">{a.name}</span><span className="mt-0.5 block text-sm text-ink-muted">{a.description}</span></span>
              </Link>
            </li>))}
        </ul>)}
    </>
  );
}
