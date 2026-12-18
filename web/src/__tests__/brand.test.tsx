import { describe, expect, it } from 'vitest';
import { render } from '@testing-library/react';
import { ConbaseLogo, ConbaseMark } from '../components/brand/ConbaseLogo';
import { ModuleConstruction, ModuleProject, ModuleReport, moduleIcons } from '../components/brand/moduleIcons';
import { navGroups } from '../layouts/navigation';
import * as BI from '../components/brand/brandIcons';
import { launcherApps } from '../modules/unified/apps';

describe('ConBase brand', () => {
  it('logo: wordmark is "ConBase", mark is decorative unless titled', () => {
    const { container } = render(<ConbaseLogo tagline />);
    expect(container.textContent).toContain('ConBase');
    expect(container.textContent).toContain('Construction ERP');
    expect(container.querySelector('svg')?.getAttribute('aria-hidden')).toBe('true');
    const titled = render(<ConbaseMark title="ConBase" />).container.querySelector('svg')!;
    expect(titled.getAttribute('role')).toBe('img');
    expect(titled.getAttribute('aria-label')).toBe('ConBase');
  });

  it('compact logo keeps an accessible name', () => {
    const { container } = render(<ConbaseLogo compact />);
    expect(container.querySelector('.sr-only')?.textContent).toBe('ConBase');
  });

  it('ten module icons in brand-sheet order, each with a currentColor stroke and an orange accent', () => {
    expect(moduleIcons.map(m => m.label)).toEqual([
      'Dự án & WBS', 'Dự toán & Đấu thầu', 'Mua hàng & Nhà cung cấp', 'Thi công & Sản lượng', 'Chi phí & Giá thành',
      'Kiểm soát ngân sách', 'Hợp đồng & Cam kết', 'Vật tư & Kho', 'Thầu phụ & Nhà thầu', 'Báo cáo & Dashboard',
    ]);
    for (const { icon: Icon } of moduleIcons) {
      const svg = render(<Icon aria-hidden />).container.querySelector('svg')!;
      expect(svg.getAttribute('stroke')).toBe('currentColor');
      expect(svg.getAttribute('viewBox')).toBe('0 0 24 24');
      expect(svg.innerHTML).toContain('var(--icon-accent, #FF8A00)');
    }
  });

  it('menu uses the module icons for the matching groups and screens', () => {
    const group = (k: string) => navGroups.find(g => g.key === k)!;
    const item = (to: string) => navGroups.flatMap(g => g.items).find(i => i.to === to)!;
    expect(group('projects').icon).toBe(ModuleConstruction);
    expect(group('insight').icon).toBe(ModuleReport);
    expect(item('/projects').icon).toBe(ModuleProject);
    const used = new Set(navGroups.flatMap(g => [g.icon, ...g.items.map(i => i.icon)]));
    for (const m of moduleIcons) expect(used.has(m.icon)).toBe(true);
  });

  it('every menu and app-launcher icon comes from the ConBase set (module icons or brand-coloured icons), each with an orange accent', () => {
    const brand = new Set<unknown>([...moduleIcons.map(m => m.icon), ...BI.brandIconNames.map(n => BI[n])]);
    const used = [...navGroups.flatMap(g => [g.icon, ...g.items.map(i => i.icon)]), ...launcherApps.map(a => a.icon)];
    const foreign = used.filter(i => !brand.has(i)).map(i => (i as { displayName?: string }).displayName);
    expect(foreign).toEqual([]);
    for (const n of BI.brandIconNames) {
      const Icon = BI[n];
      const svg = render(<Icon aria-hidden />).container.querySelector('svg')!;
      expect(svg.innerHTML, n).toContain('var(--icon-accent, #FF8A00)');
    }
  });
});
