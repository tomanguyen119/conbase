import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { NavMenu } from '../layouts/NavMenu';
import { useNavSync } from '../layouts/navHooks';
import { applyLayout, newGroupKey, parseLayout, resolveLayout, toLayout, type NavLayout } from '../layouts/navLayout';
import { groupOfPath, navGroups } from '../layouts/navigation';
import MenuSettingsPage from '../pages/account/MenuSettingsPage';
import { preferenceApi } from '../services/api';
import { useAuth } from '../stores/authStore';
import { useNav } from '../stores/navStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';

const me = (permissions: string[], userId = 1): Me => ({
  userId, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const paths = (g?: { items: { to: string }[] }) => g?.items.map(i => i.to);

beforeEach(() => { useNav.setState({ open: ['home'], favorites: [], favUser: null, layout: null, layoutUser: null }); });
afterEach(() => { vi.restoreAllMocks(); localStorage.clear(); useAuth.setState({ me: null }); });

describe('layout engine', () => {
  it('without a layout the default menu is used unchanged', () => {
    expect(applyLayout(navGroups, null)).toBe(navGroups);
  });

  it('applies order, names, own groups and hidden items; anything not mentioned keeps its default place', () => {
    const layout: NavLayout = {
      version: 1,
      groups: [
        { key: 'custom-mine', label: 'Hay dùng', items: ['/boqs', '/purchase-orders', '/does-not-exist'] },
        { key: 'projects', label: 'Công trường', items: ['/work-packages', '/projects'] },
        { key: 'gone', items: [] },
      ],
      hidden: ['/documents'],
    };
    const out = applyLayout(navGroups, layout);
    expect(out[0]).toMatchObject({ key: 'custom-mine', label: 'Hay dùng' });
    expect(paths(out[0])).toEqual(['/boqs', '/purchase-orders']);
    const prj = out[1];
    expect(prj.label).toBe('Công trường');
    // listed first, then the rest of the default group in default order (minus moved and hidden ones)
    expect(paths(prj)).toEqual(['/work-packages', '/projects', '/estimate-files', '/estimate-files/settings', '/contracts/subcontract', '/acceptances/subcontract', '/payment-claims/subcontract', '/work-management']);
    expect(out.some(g => g.key === 'gone')).toBe(false); // empty groups are not shown
    expect(paths(out.find(g => g.key === 'supply'))).not.toContain('/purchase-orders');
    // every function is still reachable exactly once (except the hidden one)
    const all = out.flatMap(g => g.items.map(i => i.to));
    expect(new Set(all).size).toBe(all.length);
    expect(all.length).toBe(navGroups.flatMap(g => g.items).length - 1);
    // the current page opens the group it was moved to
    expect(groupOfPath('/boqs/5', out)).toBe('custom-mine');
  });

  it('a saved group whose default group was removed in a release falls back to the new default places', () => {
    const out = applyLayout(navGroups, { version: 1, groups: [{ key: 'estimate', label: 'Dự toán', items: ['/boqs'] }], hidden: [] });
    expect(out.some(g => g.key === 'estimate')).toBe(false);
    expect(groupOfPath('/boqs', out)).toBe('projects');
  });

  it('the menu editor itself can never be hidden', () => {
    const out = applyLayout(navGroups, { version: 1, groups: [], hidden: ['/settings/menu', '/documents'] });
    const all = out.flatMap(g => g.items.map(i => i.to));
    expect(all).toContain('/settings/menu');
    expect(all).not.toContain('/documents');
  });

  it('parses only well-formed layouts and drops bad entries', () => {
    expect(parseLayout(null)).toBeNull();
    expect(parseLayout({ version: 2, groups: [] })).toBeNull();
    expect(parseLayout('x')).toBeNull();
    const p = parseLayout({ version: 1, groups: [{ key: 'ok', label: ' A ', items: ['/a', 'https://x', 5] }, { key: 'Bad Key', items: [] }, { key: 'ok', items: [] }], hidden: ['/b', '//x'] });
    expect(p).toEqual({ version: 1, groups: [{ key: 'ok', label: 'A', items: ['/a'] }], hidden: ['/b'] });
  });

  it('round-trips through the editor model without storing unchanged names', () => {
    const r = resolveLayout(navGroups, null);
    const back = toLayout(r.groups, r.hidden);
    expect(back.groups.map(g => g.key)).toEqual(navGroups.map(g => g.key));
    expect(back.groups.every(g => g.label === undefined)).toBe(true);
    expect(applyLayout(navGroups, back).map(g => paths(g))).toEqual(navGroups.map(g => paths(g)));
    expect(newGroupKey(['custom-1', 'custom-2'])).toBe('custom-3');
  });
});

function Menu() { useNavSync(); return <NavMenu variant="light" />; }

describe('menu with a saved layout', () => {
  it('shows the cached layout at once, then the one from the server, and still filters by permission', async () => {
    const cached: NavLayout = { version: 1, groups: [{ key: 'custom-1', label: 'Việc của tôi', items: ['/purchase-orders', '/admin/users'] }], hidden: [] };
    localStorage.setItem('conbase.nav.layout.5', JSON.stringify(cached));
    const server: NavLayout = { version: 1, groups: [{ key: 'custom-1', label: 'Mua sắm nhanh', items: ['/purchase-orders'] }], hidden: [] };
    const get = vi.spyOn(preferenceApi, 'get').mockResolvedValue({ key: 'nav.layout', value: server, updatedAt: null });
    useAuth.setState({ me: me([P.pur.orderView], 5) });
    useNav.setState({ open: ['custom-1'] });
    render(<MemoryRouter><Menu /></MemoryRouter>);
    expect(get).toHaveBeenCalledWith('nav.layout');
    expect(await screen.findByRole('button', { name: /Mua sắm nhanh/ })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Đơn hàng nhà cung cấp' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Người dùng' })).not.toBeInTheDocument(); // no permission, even if placed
    expect(JSON.parse(localStorage.getItem('conbase.nav.layout.5')!).groups[0].label).toBe('Mua sắm nhanh');
    // "Tùy chỉnh menu" sits in "Hệ thống", which every user sees
    fireEvent.click(screen.getByRole('button', { name: /^Hệ thống/ }));
    expect(screen.getByRole('link', { name: 'Tùy chỉnh menu' })).toHaveAttribute('href', '/settings/menu');
  });

  it('keeps the cached menu when the server cannot be reached', async () => {
    localStorage.setItem('conbase.nav.layout.6', JSON.stringify({ version: 1, groups: [{ key: 'custom-1', label: 'Offline', items: ['/projects'] }], hidden: [] }));
    vi.spyOn(preferenceApi, 'get').mockRejectedValue(new Error('offline'));
    useAuth.setState({ me: me([P.prj.view], 6) });
    render(<MemoryRouter><Menu /></MemoryRouter>);
    expect(await screen.findByRole('button', { name: /Offline/ })).toBeInTheDocument();
  });
});

describe('Tùy chỉnh menu page', () => {
  const open = () => render(<MemoryRouter><MenuSettingsPage /></MemoryRouter>);

  it('moves a function to a new group, hides one, renames and reorders, then saves the layout', async () => {
    useAuth.setState({ me: me([P.prj.view, P.est.boqView, P.sub.packageView, P.doc.view]) });
    useNav.setState({ layoutUser: 1 });
    const save = vi.spyOn(preferenceApi, 'save').mockImplementation(async (_k, v) => ({ key: 'nav.layout', value: v, updatedAt: null }));
    open();
    // only groups with something this user can open are offered
    expect(screen.queryByRole('region', { name: /Nhóm Quản trị/ })).not.toBeInTheDocument();
    const saveBtn = screen.getByRole('button', { name: 'Lưu menu' });
    expect(saveBtn).toBeDisabled();

    fireEvent.click(screen.getByRole('button', { name: 'Thêm nhóm' }));
    const groupNames = screen.getAllByRole('textbox', { name: /^Tên nhóm/ });
    fireEvent.change(groupNames[groupNames.length - 1], { target: { value: 'Hay dùng' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Nhóm của Dự toán thi công & BOQ' }), { target: { value: 'custom-1' } });
    const mine = screen.getByRole('region', { name: 'Nhóm Hay dùng' });
    expect(within(mine).getByText('Dự toán thi công & BOQ')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('checkbox', { name: /Tài liệu/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Đưa nhóm Hay dùng lên' }));
    // Hồ sơ dự toán sits between Dự án and Gói thầu phụ: two steps up puts it first
    fireEvent.click(screen.getByRole('button', { name: 'Đưa Gói thầu phụ lên' }));
    fireEvent.click(screen.getByRole('button', { name: 'Đưa Gói thầu phụ lên' }));
    expect(screen.getByRole('status')).toHaveTextContent('Có thay đổi chưa lưu');

    fireEvent.click(saveBtn);
    await waitFor(() => expect(save).toHaveBeenCalled());
    const body = save.mock.calls[0][1] as NavLayout;
    const custom = body.groups.find(g => g.key === 'custom-1')!;
    expect(custom).toEqual({ key: 'custom-1', label: 'Hay dùng', items: ['/boqs'] });
    expect(body.groups.findIndex(g => g.key === 'custom-1')).toBeLessThan(body.groups.length - 1);
    expect(body.groups.find(g => g.key === 'projects')!.items.slice(0, 2)).toEqual(['/work-packages', '/projects']);
    expect(body.hidden).toEqual(['/documents']);
    expect(useNav.getState().layout).toEqual(body);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Lưu menu' })).toBeDisabled());
  });

  it('restores the default menu after confirmation', async () => {
    useAuth.setState({ me: me([P.prj.view]) });
    useNav.setState({ layoutUser: 1, layout: { version: 1, groups: [{ key: 'projects', label: 'Công trường', items: [] }], hidden: [] } });
    const reset = vi.spyOn(preferenceApi, 'reset').mockResolvedValue(true);
    open();
    expect(screen.getByRole('textbox', { name: 'Tên nhóm 1' })).toHaveValue('Công trường');
    fireEvent.click(screen.getByRole('button', { name: 'Khôi phục mặc định' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Khôi phục' }));
    await waitFor(() => expect(reset).toHaveBeenCalledWith('nav.layout'));
    expect(useNav.getState().layout).toBeNull();
    await waitFor(() => expect(screen.getAllByRole('textbox', { name: /^Tên nhóm/ }).some(t => (t as HTMLInputElement).value === 'Thi công')).toBe(true));
  });
});
