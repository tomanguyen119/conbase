import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { groupOfPath, navGroups } from '../layouts/navigation';
import { glSourcePath } from '../modules/accounting/labels';
import { EntryDialog } from '../pages/accounting/GlJournalPages';
import GlReportsPage from '../pages/accounting/GlReportPages';
import GlSetupPage, { ReconTable } from '../pages/accounting/GlSetupPage';
import { glApi } from '../services/accountingApi';
import { bankApi } from '../services/financeApi';
import type { GlAccountDto, GlPreview, GlSettingDto, GlTrialRow } from '../types/accounting';
import { P } from '../types/permissions';

const mount = (ui: ReactNode, path = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); });

const setting = (o: Partial<GlSettingDto> = {}): GlSettingDto => ({
  companyId: 1, regime: 'TT99', enabled: false, startDate: null, enabledAt: null, enabledByName: null, lastRunAt: null, accountCount: 95, mappedRoles: 37,
  totalRoles: 37, entryCount: 0, issueCount: 0, rowVersion: null, canView: true, canManage: true, canSetup: true, inventoryMethod: 'PERPETUAL', fiscalYearStartMonth: 1, ...o,
});
const acc = (id: number, code: string, name: string, o: Partial<GlAccountDto> = {}): GlAccountDto => ({
  id, code, name, parentCode: null, nature: 'DEBIT', isPostable: true, isActive: true, isSystem: true, trackPartner: false, trackProject: false, note: null,
  used: false, rowVersion: 'AA==', ...o,
});
const preview = (o: Partial<GlPreview> = {}): GlPreview => ({
  startDate: '2026-01-01', entryCount: 12, reversalCount: 1, totalDebit: 5_000_000, sources: [{ sourceType: 'CASH_VOUCHER', label: 'Phiếu thu / chi khác', entries: 12, amount: 5_000_000 }],
  accounts: [{ accountCode: '1121', accountName: 'Tiền gửi VND', debit: 5_000_000, credit: 0 }], issueCount: 0, issues: [], closedPeriodEntries: 0,
  reconciliation: [{ code: 'AP', label: 'Phải trả người bán (331)', subledger: 100, ledger: 154, difference: 54, note: 'n', unexplained: 0,
    explained: [{ label: 'Tiền giữ lại bảo hành của thầu phụ, chưa đến hạn trả', amount: 54 }] }],
  ...o,
});

describe('accounting wiring', () => {
  it('has its own menu group (finance is full) with the journal, reports, closing, statements and setup, all behind fin.gl.view', () => {
    const g = navGroups.find(x => x.key === 'accounting')!;
    expect(g.items.map(i => i.to)).toEqual(['/gl/journal', '/gl/reports', '/gl/closing', '/gl/statements', '/gl/tax-returns', '/gl/fx', '/gl/setup']);
    expect(g.items.every(i => i.perms?.includes(P.fin.glView))).toBe(true);
    expect(groupOfPath('/gl/journal/7')).toBe('accounting');
    expect(groupOfPath('/gl/statements')).toBe('accounting');
    expect(groupOfPath('/gl/tax-returns/5')).toBe('accounting');
    for (const x of navGroups) expect(x.items.length).toBeLessThanOrEqual(10);
  });
  it('links an automatic entry to its source document where that document has a page', () => {
    expect(glSourcePath('RECEIPT_VOUCHER', 5)).toBe('/receipt-vouchers/5');
    expect(glSourcePath('DEPRECIATION_RUN', 2)).toBe('/equipment-depreciation/2');
    expect(glSourcePath('PROJECT_LEDGER', 2)).toBeNull();
    expect(glSourcePath(null, null)).toBeNull();
  });
});

describe('reconciliation', () => {
  it('shows the explained parts and says whether anything is left unexplained', () => {
    mount(<ReconTable caption="Đối chiếu" items={[
      ...preview().reconciliation,
      { code: 'AR', label: 'Phải thu khách hàng (131)', subledger: 10, ledger: 7, difference: -3, note: 'n', unexplained: -3, explained: [] },
      { code: 'BANK:1', label: 'Tài khoản TK1', subledger: 5, ledger: 5, difference: 0, note: 'n', unexplained: 0, explained: [] },
    ]} />);
    expect(screen.getByText(/Tiền giữ lại bảo hành của thầu phụ/)).toBeInTheDocument();
    expect(screen.getByText('Khớp sau giải thích')).toBeInTheDocument();
    expect(screen.getByText(/Chưa giải thích/)).toBeInTheDocument();
    expect(screen.queryByText('Tài khoản TK1')).toBeNull();
    fireEvent.click(screen.getByLabelText('Ẩn tài khoản tiền đã khớp'));
    expect(screen.getByText('Tài khoản TK1')).toBeInTheDocument();
  });
});

describe('setup page', () => {
  it('previews first, then enables only after confirming; issues block enabling', async () => {
    vi.spyOn(glApi, 'setting').mockResolvedValue(setting());
    const pv = vi.spyOn(glApi, 'preview').mockResolvedValue(preview({ issueCount: 1, issues: [
      { sourceType: 'AR_INVOICE', sourceId: 4, sourceKey: 'POST', sourceNo: 'HD4', entryDate: '2026-02-01', code: 'ROLE_MISSING', message: 'Thiếu tài khoản' }] }));
    const en = vi.spyOn(glApi, 'enable').mockResolvedValue({ id: 1, mode: 'HISTORY', startedAt: '', finishedAt: null, status: 'DONE', entryCount: 12, issueCount: 0, totalDebit: 0, message: null, createdByName: null });
    mount(<GlSetupPage />, '/gl/setup');
    const enable = await screen.findByRole('button', { name: 'Bật và định khoản' });
    expect(enable).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
    await screen.findByText(/1 chứng từ không định khoản được/);
    expect(pv).toHaveBeenCalledWith('2026-01-01'.replace('2026', String(new Date(Date.now() + 7 * 3600_000).getUTCFullYear())));
    expect(screen.getByRole('link', { name: 'HD4' })).toHaveAttribute('href', '/ar-invoices/4');
    expect(screen.getByRole('button', { name: 'Bật và định khoản' })).toBeDisabled();

    pv.mockResolvedValue(preview());
    fireEvent.click(screen.getByRole('button', { name: 'Xem trước' }));
    await waitFor(() => expect(screen.getByRole('button', { name: 'Bật và định khoản' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Bật và định khoản' }));
    expect(await screen.findByText(/ghi 12 bút toán và 1 bút toán đảo/)).toBeInTheDocument();
    expect(en).not.toHaveBeenCalled();
    const dialogButtons = screen.getAllByRole('button', { name: 'Bật và định khoản' });
    fireEvent.click(dialogButtons[dialogButtons.length - 1]);
    await waitFor(() => expect(en).toHaveBeenCalledTimes(1));
  });

  it('saves the inventory method and fiscal year start month (E18 / E20)', async () => {
    vi.spyOn(glApi, 'setting').mockResolvedValue(setting({ rowVersion: 'AAAAAAAAB9E=' }));
    const so = vi.spyOn(glApi, 'setOptions').mockResolvedValue(setting({ inventoryMethod: 'PERIODIC', fiscalYearStartMonth: 4 }));
    mount(<GlSetupPage />, '/gl/setup');
    const save = await screen.findByRole('button', { name: 'Lưu' });
    expect(save).toBeDisabled();
    fireEvent.change(screen.getByLabelText('Hàng tồn kho, chi phí sản xuất'), { target: { value: 'PERIODIC' } });
    fireEvent.change(screen.getByLabelText('Năm tài chính bắt đầu từ'), { target: { value: '4' } });
    expect(screen.getByText(/dở dang đầu kỳ và 621–627 → 631/)).toBeInTheDocument();
    fireEvent.click(save);
    await waitFor(() => expect(so).toHaveBeenCalledWith({ inventoryMethod: 'PERIODIC', fiscalYearStartMonth: 4, rowVersion: 'AAAAAAAAB9E=' }));
  });

  it('asks to load the TT99 chart before anything else', async () => {
    vi.spyOn(glApi, 'setting').mockResolvedValue(setting({ accountCount: 0, mappedRoles: 0 }));
    mount(<GlSetupPage />, '/gl/setup');
    expect(await screen.findByText(/Bước 1: nạp hệ thống tài khoản TT99/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Xem trước' })).toBeDisabled();
  });

  it('hides setup actions from a read-only user', async () => {
    vi.spyOn(glApi, 'setting').mockResolvedValue(setting({ canSetup: false, canManage: false }));
    vi.spyOn(glApi, 'accounts').mockResolvedValue([acc(1, '111', 'Tiền mặt', { isPostable: false })]);
    mount(<GlSetupPage />, '/gl/setup?tab=chart');
    expect((await screen.findAllByText('Tiền mặt')).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /Nạp hệ thống tài khoản/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Sửa tài khoản/ })).toBeNull();
  });
});

describe('manual entry dialog', () => {
  it('shows the running difference and refuses an unbalanced entry without calling the server', async () => {
    vi.spyOn(glApi, 'accounts').mockResolvedValue([acc(1, '1121', 'Tiền gửi VND'), acc(2, '6428', 'Chi phí khác', { nature: 'DEBIT' }), acc(3, '112', 'Tiền gửi', { isPostable: false })]);
    vi.spyOn(bankApi, 'list').mockResolvedValue([]);
    const create = vi.spyOn(glApi, 'createEntry');
    mount(<EntryDialog open kind="MANUAL" onClose={() => {}} onSaved={() => {}} />);
    await screen.findAllByRole('option', { name: '6428 – Chi phí khác' });
    expect(screen.queryAllByRole('option', { name: '112 – Tiền gửi' })).toHaveLength(0);
    const selects = screen.getAllByLabelText(/^Tài khoản\*?$/);
    fireEvent.change(selects[0], { target: { value: '2' } });
    fireEvent.change(selects[1], { target: { value: '1' } });
    fireEvent.change(screen.getAllByLabelText('Nợ')[0], { target: { value: '100000' } });
    fireEvent.change(screen.getAllByLabelText('Có')[1], { target: { value: '90000' } });
    expect(screen.getByText(/Lệch/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Diễn giải\*?$/), { target: { value: 'Điều chỉnh' } });
    fireEvent.click(screen.getByRole('button', { name: 'Ghi sổ' }));
    expect(await screen.findByText('Tổng Nợ phải bằng tổng Có và lớn hơn 0.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(screen.getAllByLabelText('Có')[1], { target: { value: '100000' } });
    expect(screen.getByText('Cân')).toBeInTheDocument();
  });
});

describe('trial balance', () => {
  const row = (code: string, level: number, o: Partial<GlTrialRow> = {}): GlTrialRow => ({
    code, name: `TK ${code}`, level, isPostable: level > 1, openingDebit: 0, openingCredit: 0, periodDebit: 0, periodCredit: 0, closingDebit: 0, closingCredit: 0, ...o,
  });
  it('lists accounts by level with totals and flags an unbalanced ledger', async () => {
    vi.spyOn(glApi, 'trialBalance').mockResolvedValue({ from: '2026-01-01', to: '2026-12-15', balanced: false,
      rows: [row('112', 1, { periodDebit: 500 }), row('1121', 2, { periodDebit: 500 }), row('511', 1, { periodCredit: 400 })],
      total: row('', 0, { periodDebit: 500, periodCredit: 400 }) });
    mount(<GlReportsPage />, '/gl/reports?from=2026-01-01&to=2026-12-15');
    expect(await screen.findByText('Không cân – kiểm tra bút toán')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '1121' })).toBeInTheDocument();
    expect(screen.getByRole('rowheader', { name: 'Tổng cộng' })).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Cấp tài khoản hiển thị'), { target: { value: '1' } });
    expect(screen.queryByRole('button', { name: '1121' })).toBeNull();
  });
});
