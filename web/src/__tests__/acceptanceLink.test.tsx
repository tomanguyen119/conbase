import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AcceptanceFormDialog } from '../pages/finance/AcceptancePages';
import { AcceptancePolicyCard, ProgressReconciliationCard, QualityWarnings, applySiteSuggestions, reconGap } from '../modules/finance/AcceptanceLinkCards';
import { acceptanceApi } from '../services/financeApi';
import { boqApi } from '../services/commercialApi';
import { contractApi } from '../services/procurementApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { AcceptanceDetail, AcceptanceSiteSuggestion, ProgressReconciliationRow } from '../types/finance';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
const show = (el: React.ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{el}</MemoryRouter></QueryClientProvider>);
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

const sug = (boqItemId: number, suggested: number): AcceptanceSiteSuggestion => ({
  boqItemId, itemNo: `A.${boqItemId}`, description: 'x', uomCode: 'm3', contractLineId: null, unitPrice: 0, limit: 100, verified: 40, accepted: 15, pending: 5, suggested,
});
const row = (p: Partial<ProgressReconciliationRow>): ProgressReconciliationRow => ({
  wbsItemId: 1, parentId: null, wbsCode: 'A', wbsName: 'Phần móng', level: 1, progressPercent: 50, boqValue: 224_000_000, siteValue: 80_000_000, sitePercent: 35.71,
  internalAcceptedValue: 30_000_000, internalAcceptedPercent: 13.39, revenueAcceptedValue: 0, revenueAcceptedPercent: 0, costAcceptedValue: 0, costAcceptedPercent: 0, ...p,
});

describe('site / quality → acceptance (W2-05)', () => {
  it('site suggestions fill only the items shown, keep the other typed quantities and stay editable', () => {
    const r = applySiteSuggestions({ 9: '3' }, [sug(1, 20), sug(2, 0), sug(7, 5)], [1, 2, 9]);
    expect(r.qty).toEqual({ 1: '20', 9: '3' });
    expect(r.filled).toBe(1);
  });

  it('progress minus investor-accepted share', () => {
    expect(reconGap(row({ progressPercent: 50, revenueAcceptedPercent: 13.394 }))).toBe(36.61);
  });

  it('quality warnings: listed under WARN, nothing under OFF', () => {
    const issues = [{ kind: 'NCR_OPEN' as const, id: 1, refNo: 'NCR-0001', wbsCode: 'A1', detail: 'Sửa rỗ mặt' }];
    const { rerender } = render(<QualityWarnings rule="WARN" issues={issues} />);
    expect(screen.getByText(/Cảnh báo chất lượng/)).toBeInTheDocument();
    expect(screen.getByText(/NCR-0001 – NCR chưa đóng \(WBS A1\)/)).toBeInTheDocument();
    rerender(<QualityWarnings rule="OFF" issues={issues} />);
    expect(screen.queryByText(/NCR-0001/)).not.toBeInTheDocument();
  });

  it('"Lấy KL hiện trường" fills the quantity from the site; the over-site reason is sent with the draft', async () => {
    useAuth.setState({ me: me([P.acp.manage]) });
    vi.spyOn(contractApi, 'list').mockResolvedValue({ items: [], page: 1, pageSize: 100, totalCount: 0, totalPages: 0 } as never);
    vi.spyOn(boqApi, 'list').mockResolvedValue({ items: [{ id: 3, status: 'APPROVED' }], page: 1, pageSize: 100, totalCount: 1, totalPages: 1 } as never);
    vi.spyOn(boqApi, 'get').mockResolvedValue({ id: 3, boqNo: 'BOQ-1', items: [{ id: 1, itemNo: 'A.1', itemType: 'WORK', description: 'Bê tông móng', uomCode: 'm3', quantity: 100 }] } as never);
    const suggestion = vi.spyOn(acceptanceApi, 'siteSuggestion').mockResolvedValue([sug(1, 20)]);
    const update = vi.spyOn(acceptanceApi, 'update').mockResolvedValue({} as never);
    const initial = {
      id: 5, acceptanceNo: 'NT-1', acceptanceType: 'WORK', projectId: 7, projectCode: 'P7', projectName: 'Dự án 7', contractId: null, status: 'DRAFT', rowVersion: 'rv',
      acceptanceDate: '2026-12-01', periodFrom: null, periodTo: null, wbsItemId: 11, overSiteReason: 'Đo lại', lines: [],
    } as unknown as AcceptanceDetail;
    show(<AcceptanceFormDialog open onClose={() => undefined} initial={initial} />);
    expect(screen.getByLabelText('Lý do vượt khối lượng hiện trường')).toHaveValue('Đo lại');
    await screen.findByLabelText('Khối lượng đợt này A.1');
    fireEvent.click(screen.getByRole('button', { name: /Lấy KL hiện trường/ }));
    await waitFor(() => expect(screen.getByLabelText('Khối lượng đợt này A.1')).toHaveValue('20'));
    expect(suggestion).toHaveBeenCalledWith(7, null);
    fireEvent.change(screen.getByLabelText('Khối lượng đợt này A.1'), { target: { value: '18' } }); // the user may change it
    fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(update).toHaveBeenCalled());
    expect(update.mock.calls[0][1]).toMatchObject({ overSiteReason: 'Đo lại', wbsItemId: 11, lines: [{ boqItemId: 1, quantity: 18 }] });
  });

  it('policy card: both project rules, saved one at a time', async () => {
    useAuth.setState({ me: me([P.acp.view, P.fin.budgetManage]) });
    vi.spyOn(acceptanceApi, 'sitePolicy').mockResolvedValue({ projectId: 7, acceptanceOverSiteRule: 'BLOCK', acceptanceQualityRule: 'WARN' });
    const save = vi.spyOn(acceptanceApi, 'saveSitePolicy').mockResolvedValue({ projectId: 7, acceptanceOverSiteRule: 'BLOCK', acceptanceQualityRule: 'BLOCK' });
    show(<AcceptancePolicyCard projectId={7} />);
    const quality = await screen.findByRole('combobox', { name: 'Chất lượng chưa đạt trên hạng mục WBS' });
    expect(quality).toHaveValue('WARN');
    fireEvent.change(quality, { target: { value: 'BLOCK' } });
    await waitFor(() => expect(save).toHaveBeenCalledWith(7, { acceptanceQualityRule: 'BLOCK' }));
  });

  it('policy card is read only without fin.budget.manage', async () => {
    useAuth.setState({ me: me([P.acp.view]) });
    vi.spyOn(acceptanceApi, 'sitePolicy').mockResolvedValue({ projectId: 7, acceptanceOverSiteRule: 'SECOND_APPROVER', acceptanceQualityRule: 'OFF' });
    show(<AcceptancePolicyCard projectId={7} />);
    expect(await screen.findByRole('combobox', { name: 'Nghiệm thu vượt khối lượng hiện trường' })).toBeDisabled();
  });

  it('reconciliation card lists WBS rows with progress and accepted shares', async () => {
    useAuth.setState({ me: me([P.acp.view]) });
    vi.spyOn(acceptanceApi, 'progressReconciliation').mockResolvedValue({ projectId: 7, rows: [row({}), row({ wbsItemId: null, wbsCode: null, wbsName: 'Chưa gắn WBS' })] });
    show(<ProgressReconciliationCard projectId={7} />);
    expect(await screen.findByText('Phần móng')).toBeInTheDocument();
    expect(screen.getByText('Chưa gắn WBS')).toBeInTheDocument();
    expect(screen.getByRole('columnheader', { name: 'Tiến độ − NT CĐT' })).toBeInTheDocument();
  });
});
