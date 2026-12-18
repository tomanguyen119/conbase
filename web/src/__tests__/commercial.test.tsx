import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { estimateTotal } from '../utils/estimate';
import VendorRegisterPage from '../pages/public/VendorRegisterPage';
import { authApi } from '../services/api';
import { ExpiryBadge } from '../modules/vendors/VendorPanels';

describe('estimateTotal', () => {
  it('applies overhead on direct cost, profit on direct + overhead, then VAT (same as the API)', () => {
    expect(estimateTotal(1_000_000, 10, 5, 8)).toBe(1_247_400);
    expect(estimateTotal(0, 10, 5, 8)).toBe(0);
    expect(estimateTotal(266_000_000, 0, 0, 0)).toBe(266_000_000);
  });
});

describe('ExpiryBadge', () => {
  it('flags expired and soon-to-expire documents', () => {
    // local calendar date (the badge counts days in local time; toISOString() would be the UTC date – a day off before 07:00 in UTC+7)
    const iso = (days: number) => { const d = new Date(); d.setDate(d.getDate() + days); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
    const { rerender } = render(<ExpiryBadge date={iso(-3)} />);
    expect(screen.getByText(/Hết hạn/)).toBeInTheDocument();
    rerender(<ExpiryBadge date={iso(10)} />);
    expect(screen.getByText('Còn 10 ngày')).toBeInTheDocument();
    rerender(<ExpiryBadge date={null} />);
    expect(screen.getByText('Không thời hạn')).toBeInTheDocument();
  });
});

describe('VendorRegisterPage', () => {
  beforeEach(() => { vi.spyOn(authApi, 'site').mockResolvedValue({ resolved: true, tenantName: 'Công ty Mua B' }); });
  afterEach(() => vi.restoreAllMocks());
  it('validates the tax code before calling the API', async () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch');
    render(<MemoryRouter><VendorRegisterPage /></MemoryRouter>);
    fireEvent.change(screen.getByLabelText(/Tên đơn vị/), { target: { value: 'Công ty A' } });
    fireEvent.change(screen.getByLabelText(/Mã số thuế/), { target: { value: '123' } });
    fireEvent.change(screen.getByLabelText(/^Email/), { target: { value: 'a@b.vn' } });
    fireEvent.click(screen.getByRole('button', { name: 'Gửi hồ sơ' }));
    await waitFor(() => expect(screen.getByText(/Mã số thuế gồm 10 chữ số/)).toBeInTheDocument());
    expect(fetchSpy).not.toHaveBeenCalled();
  });
  it('shows the registration number returned by the server', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify({ success: true, data: { registrationNo: 'DK-20261213-ABC123', message: 'Đã nhận hồ sơ.' } }), { status: 200 }));
    render(<MemoryRouter><VendorRegisterPage /></MemoryRouter>);
    expect(await screen.findByText('Công ty Mua B')).toBeInTheDocument(); // the buyer comes from the link, never typed
    fireEvent.change(screen.getByLabelText(/Tên đơn vị/), { target: { value: 'Công ty A' } });
    fireEvent.change(screen.getByLabelText(/Mã số thuế/), { target: { value: '0312345678' } });
    fireEvent.change(screen.getByLabelText(/^Email/), { target: { value: 'a@b.vn' } });
    fireEvent.click(screen.getByRole('button', { name: 'Gửi hồ sơ' }));
    expect(await screen.findByText('DK-20261213-ABC123')).toBeInTheDocument();
  });
});
