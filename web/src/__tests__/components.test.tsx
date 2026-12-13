import { describe, expect, it, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { DataTable, type Column } from '../components/DataTable';
import { Can } from '../components/Can';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';

type Row = { id: number; name: string };
const cols: Column<Row>[] = [{ key: 'n', header: 'Tên', sortKey: 'name', cell: r => r.name }];

describe('DataTable', () => {
  it('renders server page, sort and paging callbacks', () => {
    const onSort = vi.fn(), onPage = vi.fn();
    render(<DataTable caption="t" columns={cols} rowKey={r => r.id} data={{ items: [{ id: 1, name: 'A' }], page: 1, pageSize: 1, total: 3 }}
      onSort={onSort} onPage={onPage} mobileCard={r => <span>card {r.name}</span>} />);
    expect(screen.getAllByText('A').length).toBeGreaterThan(0);
    expect(screen.getByText('card A')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Tên/ }));
    expect(onSort).toHaveBeenCalledWith('name');
    fireEvent.click(screen.getByRole('button', { name: 'Trang sau' }));
    expect(onPage).toHaveBeenCalledWith(2);
    expect(screen.getByRole('button', { name: 'Trang trước' })).toBeDisabled();
    expect(screen.getByText('1–1 / 3')).toBeInTheDocument();
  });
  it('shows empty state', () => {
    render(<DataTable caption="t" columns={cols} rowKey={r => r.id} data={{ items: [], page: 1, pageSize: 20, total: 0 }} mobileCard={() => null} />);
    expect(screen.getByText('Không có dữ liệu')).toBeInTheDocument();
  });
  it('shows permission error for 403', () => {
    render(<DataTable caption="t" columns={cols} rowKey={r => r.id} error={Object.assign(new Error('Không có quyền'), { status: 403 })} mobileCard={() => null} />);
    expect(screen.getByText('Bạn không có quyền truy cập')).toBeInTheDocument();
  });
});

describe('Can', () => {
  const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
  beforeEach(() => useAuth.setState({ me: null, status: 'anonymous' }));
  it('hides children without permission', () => {
    useAuth.setState({ me: me(['prj.project.view']), status: 'authenticated' });
    render(<><Can perm="prj.project.view"><span>xem</span></Can><Can perm="prj.project.create"><span>tạo</span></Can></>);
    expect(screen.getByText('xem')).toBeInTheDocument();
    expect(screen.queryByText('tạo')).toBeNull();
  });
});
