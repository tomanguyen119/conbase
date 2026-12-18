import { Outlet } from 'react-router-dom';
import { cx } from '../design-system';
import { useUi } from '../stores/uiStore';
import { BottomNav } from './BottomNav';
import { Header } from './Header';
import { MobileMenu } from './MobileMenu';
import { useNavSync } from './navHooks';
import { Sidebar } from './Sidebar';
// Watermark (V090): server-driven screen watermark
import { UiWatermark } from '../components/UiWatermark';

export function AppLayout() {
  const collapsed = useUi(s => s.sidebarCollapsed);
  useNavSync();
  return (
    <div className="min-h-screen bg-canvas">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[70] focus:rounded-lg focus:bg-primary focus:px-4 focus:py-2 focus:text-white">Bỏ qua tới nội dung</a>
      <Sidebar />
      <div className={cx('transition-[padding] duration-200', collapsed ? 'lg:pl-sidebar-collapsed' : 'lg:pl-sidebar')}>
        <Header />
        <main id="main" tabIndex={-1} className="mx-auto w-full max-w-[1600px] px-4 pb-24 pt-4 outline-none sm:px-6 lg:pb-10 lg:pt-6">
          <Outlet />
        </main>
      </div>
      <BottomNav />
      <MobileMenu />
      <UiWatermark />
    </div>
  );
}
