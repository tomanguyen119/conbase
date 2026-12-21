import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { projectOpenItems } from '../modules/projects/openItems';
import { assignBody, assignmentWbsOptions } from '../modules/equipment/assets';
import { ncrDefaultWbs, ncrWbsLabel, ncrWbsOptions } from '../modules/construction/ncrWbs';
import { NO_CONTRACT_BOQ, ProgressReconciliationCard } from '../modules/finance/AcceptanceLinkCards';
import { acceptanceApi } from '../services/financeApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ProgressReconciliationRow } from '../types/finance';
import type { WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({
  userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false,
  mustChangePassword: false, companies: [], permissions,
});
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

const wbs = (id: number, o: Partial<WbsItemDto> = {}) => ({ id, wbsCode: `W${id}`, wbsName: `Hạng mục ${id}`, status: 'ACTIVE', isCostBearing: true, ...o }) as WbsItemDto;

describe('BAD-018 – equipment on site blocks completing the project', () => {
  it('lists the machines of the refusal with a link to each and the condition label', () => {
    const e = new HttpError(422, {
      code: 'PROJECT_HAS_OPEN_ITEMS', message: 'Không thể chuyển dự án sang Hoàn thành: còn 1 thiết bị đang điều động (thu hồi trước).',
      details: { equipment: ['31|TB-0007|IN_USE'] },
    });
    const g = projectOpenItems(e, 5)!;
    expect(g.map(x => x.kind)).toEqual(['equipment']);
    expect(g[0].title).toContain('Thiết bị đang điều động');
    expect(g[0].items[0]).toEqual({ id: 31, docNo: 'TB-0007', status: 'IN_USE', statusLabel: 'Đang điều động', href: '/equipment/31' });
  });
});

describe('BAD-020 – WBS of an equipment assignment', () => {
  it('offers active cost-bearing items only and sends the WBS (or null)', () => {
    const items = [wbs(1), wbs(2, { isCostBearing: false }), wbs(3, { status: 'INACTIVE' })];
    expect(assignmentWbsOptions(items).map(w => w.id)).toEqual([1]);
    expect(assignBody({ projectId: 7, from: '2026-12-01', rate: 500000, wbsItemId: '1' }))
      .toEqual({ projectId: 7, fromDate: '2026-12-01', dailyRate: 500000, responsibleUserId: null, wbsItemId: 1 });
    expect(assignBody({ projectId: 7, from: '', rate: null, wbsItemId: '' })).toMatchObject({ fromDate: null, wbsItemId: null });
  });
});

describe('BAD-019 – WBS of an NCR', () => {
  it('defaults to the inspection WBS, offers items in use, labels the list', () => {
    expect(ncrDefaultWbs({ wbsItemId: 11 })).toBe('11');
    expect(ncrDefaultWbs({ wbsItemId: null })).toBe('');
    expect(ncrDefaultWbs()).toBe('');
    expect(ncrWbsOptions([wbs(1), wbs(2, { status: 'INACTIVE' }), wbs(3, { isCostBearing: false })]).map(w => w.id)).toEqual([1, 3]);
    expect(ncrWbsLabel({ wbsCode: 'A1' })).toBe('WBS A1');
    expect(ncrWbsLabel({ wbsCode: null })).toBeNull();
  });
});

describe('BAD-025 – reconciliation at the revenue contract BOQ', () => {
  const row = (p: Partial<ProgressReconciliationRow>): ProgressReconciliationRow => ({
    wbsItemId: 1, parentId: null, wbsCode: 'A', wbsName: 'Phần móng', level: 1, progressPercent: 50, boqValue: 224_000_000, siteValue: 80_000_000, sitePercent: 35.71,
    internalAcceptedValue: 0, internalAcceptedPercent: 0, revenueAcceptedValue: 0, revenueAcceptedPercent: 0, costAcceptedValue: 0, costAcceptedPercent: 0, ...p,
  });
  it('shows "chưa có BOQ hợp đồng" for a WBS mapped only to a construction BOQ', async () => {
    useAuth.setState({ me: me([P.acp.view]) });
    vi.spyOn(acceptanceApi, 'progressReconciliation').mockResolvedValue({ projectId: 7, rows: [
      row({}), row({ wbsItemId: 2, wbsCode: 'B', wbsName: 'Phần thân', boqValue: 0, siteValue: 0, sitePercent: 0, noContractBoq: true }),
    ] });
    render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter><ProgressReconciliationCard projectId={7} /></MemoryRouter></QueryClientProvider>);
    expect(await screen.findByText('Phần thân')).toBeInTheDocument();
    expect(screen.getAllByText(NO_CONTRACT_BOQ)).toHaveLength(1);
    expect(screen.getByText(/BOQ của hợp đồng doanh thu/)).toBeInTheDocument();
  });
});
