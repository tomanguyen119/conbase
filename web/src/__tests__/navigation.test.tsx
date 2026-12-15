import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { NavMenu } from '../layouts/NavMenu';
import { useNavSync } from '../layouts/navHooks';
import { fold, groupOfPath, navGroups } from '../layouts/navigation';
import { codeFromHash, parseQrLoginLink, qrLoginLink } from '../pages/security/qrLink';
import { useAuth } from '../stores/authStore';
import { useNav } from '../stores/navStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';

const me = (permissions: string[], userId = 1): Me => ({
  userId, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
function Menu() { useNavSync(); return <NavMenu variant="light" />; }
const show = (path = '/') => render(<MemoryRouter initialEntries={[path]}><Menu /></MemoryRouter>);

beforeEach(() => { useNav.setState({ open: ['home'], favorites: [], favUser: null, layout: null, layoutUser: null }); });
afterEach(() => { localStorage.clear(); useAuth.setState({ me: null }); });

describe('menu structure', () => {
  it('lists every route once and keeps groups small', () => {
    const all = navGroups.flatMap(g => g.items.map(i => i.to));
    expect(new Set(all).size).toBe(all.length);
    for (const g of navGroups) expect(g.items.length).toBeLessThanOrEqual(10);
  });
  it('finds the group of nested pages by the longest prefix', () => {
    expect(groupOfPath('/')).toBe('home');
    expect(groupOfPath('/ai/os/runs/3')).toBe('ai');
    expect(groupOfPath('/purchase-orders/12')).toBe('supply');
    expect(groupOfPath('/admin/users/5')).toBe('admin');
    expect(groupOfPath('/qr/scan')).toBeUndefined();
  });
  it('folds Vietnamese accents for search', () => { expect(fold('Kỳ Kế Toán Đơn')).toBe('ky ke toan don'); });
});

describe('NavMenu', () => {
  it('shows only permitted functions, opens the current group and hides closed groups', () => {
    useAuth.setState({ me: me([P.pur.orderView, P.core.userView]) });
    show('/purchase-orders');
    expect(screen.getByRole('link', { name: 'Đơn mua hàng' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Đề nghị mua hàng' })).not.toBeInTheDocument(); // no permission
    expect(screen.queryByRole('button', { name: /Tài chính/ })).not.toBeInTheDocument(); // no visible item → no group
    const admin = screen.getByRole('button', { name: /Quản trị hệ thống/ });
    expect(admin).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('link', { name: 'Người dùng' })).not.toBeInTheDocument();
    fireEvent.click(admin);
    expect(screen.getByRole('link', { name: 'Người dùng' })).toBeInTheDocument();
    expect(JSON.parse(localStorage.getItem('conbase.nav.open')!)).toContain('admin');
  });

  it('searches without accents, across closed groups', () => {
    useAuth.setState({ me: me([P.core.periodManage, P.pay.planView]) });
    show();
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm chức năng' }), { target: { value: 'ke toan' } });
    const r = screen.getByRole('region', { name: 'Kết quả tìm chức năng' });
    expect(within(r).getByRole('link', { name: 'Kỳ kế toán' })).toBeInTheDocument();
    expect(within(r).queryByRole('link', { name: 'Lệnh chi' })).not.toBeInTheDocument();
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm chức năng' }), { target: { value: 'uy nhiem chi' } });
    expect(within(screen.getByRole('region', { name: 'Kết quả tìm chức năng' })).getByRole('link', { name: 'Lệnh chi' })).toBeInTheDocument();
    fireEvent.change(screen.getByRole('searchbox', { name: 'Tìm chức năng' }), { target: { value: 'zzz' } });
    expect(screen.getByText(/Không có chức năng nào khớp/)).toBeInTheDocument();
  });

  it('pins favourites per account', () => {
    useAuth.setState({ me: me([P.prj.view], 7) });
    const { unmount } = show();
    fireEvent.click(screen.getByRole('button', { name: /Dự án & thi công/ }));
    const row = screen.getByRole('link', { name: 'Dự án' }).closest('li')!;
    const pin = within(row).getByRole('button', { name: 'Ghim vào Truy cập nhanh' });
    expect(pin).toHaveAccessibleDescription('Dự án');
    fireEvent.click(pin);
    const quick = screen.getByRole('list', { name: 'Truy cập nhanh' });
    expect(within(quick).getByRole('link', { name: 'Dự án' })).toBeInTheDocument();
    expect(JSON.parse(localStorage.getItem('conbase.nav.fav.7')!)).toEqual(['/projects']);
    expect(within(quick).getByRole('button', { name: 'Bỏ ghim khỏi Truy cập nhanh' })).toHaveAttribute('aria-pressed', 'true');
    // no element is labelled with a bare function name, so form labels such as "Kỳ kế toán" stay unambiguous
    expect(screen.queryAllByLabelText(/Dự án/)).toHaveLength(0);
    unmount();
    // another account on the same browser does not see these pins
    useAuth.setState({ me: me([P.prj.view], 8) });
    show();
    expect(screen.queryByRole('list', { name: 'Truy cập nhanh' })).not.toBeInTheDocument();
  });
});

describe('QR sign-in link', () => {
  const origin = 'https://conbase.example.vn';
  const code = 'A'.repeat(43);
  it('accepts only this site\'s sign-in link', () => {
    expect(parseQrLoginLink(qrLoginLink(origin, code), origin)).toEqual({ code });
    expect(parseQrLoginLink(`https://conbase.example.vn.evil.io/qr#c=${code}`, origin)).toHaveProperty('error');
    expect(parseQrLoginLink(`http://conbase.example.vn/qr#c=${code}`, origin)).toHaveProperty('error');
    expect(parseQrLoginLink(`${origin}/other#c=${code}`, origin)).toHaveProperty('error');
    expect(parseQrLoginLink(`${origin}/qr#c=short`, origin)).toHaveProperty('error');
    expect(parseQrLoginLink('WIFI:S:x;T:WPA;P:y;;', origin)).toHaveProperty('error');
  });
  it('reads the code from the fragment only', () => {
    expect(codeFromHash(`#c=${code}`)).toBe(code);
    expect(codeFromHash(`#x=1&c=${code}`)).toBe(code);
    expect(codeFromHash(`#c=${code}!`)).toBeNull();
    expect(codeFromHash('')).toBeNull();
  });
});
