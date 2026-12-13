import { lazy, Suspense, useEffect } from 'react';
import { createBrowserRouter, Navigate, Outlet, RouterProvider, useLocation } from 'react-router-dom';
import { QueryClientProvider } from '@tanstack/react-query';
import { queryClient } from './services/queryClient';
import { PageLoader, Toaster } from './design-system';
import { AppLayout } from './layouts/AppLayout';
import { useAuth } from './stores/authStore';
import { setSessionExpiredHandler } from './services/http';
import LoginPage from './pages/auth/LoginPage';
import ForcePasswordChange from './pages/account/ForcePasswordChange';
import { useCan } from './hooks/usePermission';
import { P } from './types/permissions';
import { EmptyState } from './design-system';
import { Lock } from 'lucide-react';

const DashboardPage = lazy(() => import('./pages/DashboardPage'));
const ProjectListPage = lazy(() => import('./pages/projects/ProjectListPage'));
const ProjectDetailPage = lazy(() => import('./pages/projects/ProjectDetailPage'));
const ProjectFormPage = lazy(() => import('./pages/projects/ProjectFormPage'));
const PartnerListPage = lazy(() => import('./pages/partners/PartnerListPage'));
const PartnerDetailPage = lazy(() => import('./pages/partners/PartnerDetailPage'));
const PartnerFormPage = lazy(() => import('./pages/partners/PartnerFormPage'));
const ApprovalsPage = lazy(() => import('./pages/approvals/ApprovalsPage'));
const DocumentsPage = lazy(() => import('./pages/documents/DocumentsPage'));
const NotificationsPage = lazy(() => import('./pages/NotificationsPage'));
const MePage = lazy(() => import('./pages/account/MePage'));
const UsersPage = lazy(() => import('./pages/admin/UsersPage'));
const RolesPage = lazy(() => import('./pages/admin/RolesPage'));
const AuditPage = lazy(() => import('./pages/admin/AuditPage'));
const NotFoundPage = lazy(() => import('./pages/NotFoundPage'));


function RequireAuth() {
  const { status, me } = useAuth();
  const loc = useLocation();
  if (status === 'loading') return <div className="min-h-screen"><PageLoader label="Đang khởi tạo phiên làm việc…" /></div>;
  if (status !== 'authenticated') return <Navigate to="/login" replace state={{ from: loc.pathname + loc.search }} />;
  if (me?.mustChangePassword) return <ForcePasswordChange />;
  return <Outlet />;
}

/** Route-level permission gate (UX only — the API is the enforcement point). */
function Gate({ perm, children }: { perm: string; children: React.ReactNode }) {
  const ok = useCan(perm);
  return ok ? <>{children}</> : <EmptyState icon={<Lock className="h-6 w-6" />} title="Bạn không có quyền truy cập chức năng này" description="Liên hệ quản trị viên để được cấp quyền." />;
}

const S = (el: React.ReactNode) => <Suspense fallback={<PageLoader />}>{el}</Suspense>;

const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  {
    element: <RequireAuth />,
    children: [{
      element: <AppLayout />,
      children: [
        { index: true, element: S(<DashboardPage />) },
        { path: 'projects', element: S(<Gate perm={P.prj.view}><ProjectListPage /></Gate>) },
        { path: 'projects/new', element: S(<Gate perm={P.prj.create}><ProjectFormPage /></Gate>) },
        { path: 'projects/:id', element: S(<Gate perm={P.prj.view}><ProjectDetailPage /></Gate>) },
        { path: 'projects/:id/edit', element: S(<Gate perm={P.prj.update}><ProjectFormPage /></Gate>) },
        { path: 'partners', element: S(<Gate perm={P.core.partnerView}><PartnerListPage /></Gate>) },
        { path: 'partners/new', element: S(<Gate perm={P.core.partnerManage}><PartnerFormPage /></Gate>) },
        { path: 'partners/:id', element: S(<Gate perm={P.core.partnerView}><PartnerDetailPage /></Gate>) },
        { path: 'partners/:id/edit', element: S(<Gate perm={P.core.partnerManage}><PartnerFormPage /></Gate>) },
        { path: 'approvals', element: S(<ApprovalsPage />) },
        { path: 'documents', element: S(<Gate perm={P.doc.view}><DocumentsPage /></Gate>) },
        { path: 'notifications', element: S(<NotificationsPage />) },
        { path: 'me', element: S(<MePage />) },
        { path: 'admin/users', element: S(<Gate perm={P.core.userView}><UsersPage /></Gate>) },
        { path: 'admin/roles', element: S(<Gate perm={P.core.roleView}><RolesPage /></Gate>) },
        { path: 'admin/audit', element: S(<Gate perm={P.core.auditView}><AuditPage /></Gate>) },
        { path: '*', element: S(<NotFoundPage />) },
      ],
    }],
  },
]);

export default function App() {
  const bootstrap = useAuth(s => s.bootstrap);
  useEffect(() => {
    setSessionExpiredHandler(() => { useAuth.getState().reset(); queryClient.clear(); });
    bootstrap();
  }, [bootstrap]);
  return (
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
      <Toaster />
    </QueryClientProvider>
  );
}
