import { afterEach, describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { attendanceLineErrors, attendanceSummary, contractSiteWarnings, costPreview, manpowerRows, workOrderProgress } from '../modules/construction/siteResources';
import { AcceptanceContractSite, ContractSiteOverviewPanel } from '../modules/construction/SiteResourceCards';
import { acceptanceApi } from '../services/financeApi';
import type { AcceptanceDetail, ContractSiteLine } from '../types/finance';

afterEach(() => vi.restoreAllMocks());

describe('crew attendance (D6-04 §3.3)', () => {
  it('counts man-days and costs only members without an employment contract, times the shift factor', () => {
    const s = attendanceSummary([
      { manDays: 1, hasEmploymentContract: false }, { manDays: 0.5, hasEmploymentContract: false }, { manDays: 1, hasEmploymentContract: true },
      { manDays: Number.NaN, hasEmploymentContract: false },
    ], 1.5);
    expect(s).toEqual({ headCount: 3, total: 2.5, costed: 2.25, hrExcluded: 1 });
    // costing off, no rate or nothing costed: no preview; otherwise costed × rate rounded to the currency
    expect(costPreview(2.25, 500_000, true)).toBe(1_125_000);
    expect(costPreview(2.25, 500_000, false)).toBeNull();
    expect(costPreview(2.25, null, true)).toBeNull();
    expect(costPreview(0, 500_000, true)).toBeNull();
    expect(costPreview(1.333, 333.33, true, 2)).toBe(444.33);
  });

  it('validates the lines as the server does', () => {
    expect(attendanceLineErrors([])).toEqual({ lines: 'Chấm công ít nhất một người.' });
    const e = attendanceLineErrors([{ memberId: 1, manDays: '1' }, { memberId: 1, manDays: '0,5' }, { memberId: null, manDays: '4' }, { memberId: 2, manDays: '1.234' }]);
    expect(e['lines[0].memberId']).toBeUndefined();
    expect(e['lines[1].memberId']).toBe('Một người xuất hiện hai lần.');
    expect(e['lines[1].manDays']).toBeUndefined();
    expect(e['lines[2].memberId']).toBe('Chọn người lao động.');
    expect(e['lines[2].manDays']).toBe('Từ 0,01 đến 3 công.');
    expect(e['lines[3].manDays']).toBe('Từ 0,01 đến 3 công.');
  });

  it('turns the day attendance into editable diary manpower rows', () => {
    let k = 0;
    expect(manpowerRows([{ partnerId: 7, tradeName: 'Tổ nề 1', headCount: 3 }], () => ++k))
      .toEqual([{ key: 1, partnerId: 7, partnerName: null, trade: 'Tổ nề 1', count: '3' }]);
  });
});

describe('work orders (D6-04 §3.2)', () => {
  it('shows the share verified / accepted and what is left, without going negative', () => {
    expect(workOrderProgress({ assignedQuantity: 50, verified: 30, accepted: 30 })).toEqual({ verifiedPct: 60, acceptedPct: 60, remaining: 20 });
    expect(workOrderProgress({ assignedQuantity: 50, verified: 55, accepted: 0 })).toEqual({ verifiedPct: 100, acceptedPct: 0, remaining: 0 });
    // a crew: progress is reported by contract, nothing to compare
    expect(workOrderProgress({ assignedQuantity: 10, verified: null, accepted: null })).toEqual({ verifiedPct: null, acceptedPct: null, remaining: null });
  });
});

const over: ContractSiteLine = { boqItemId: 1, itemNo: 'A.1', description: 'Bê tông móng', verified: 10, accepted: 0, pending: 20, current: 15, exceeds: true };
const within: ContractSiteLine = { boqItemId: 2, itemNo: 'A.2', description: 'Bê tông lót', verified: 10, accepted: 5, pending: 0, current: 5, exceeds: false };

describe('subcontract acceptance against the contract site quantity (D6-04 §3.1)', () => {
  it('words the excess by the rule captured on the acceptance', () => {
    expect(contractSiteWarnings([within], 'BLOCK')).toEqual([]);
    expect(contractSiteWarnings([over, within], 'BLOCK')).toEqual([{ tone: 'danger', text: 'A.1: lũy kế 35 > đã xác nhận theo hợp đồng 10 – sẽ bị chặn khi trình / duyệt.' }]);
    expect(contractSiteWarnings([over], 'WARN')[0]).toEqual({ tone: 'warning', text: 'A.1: lũy kế 35 > đã xác nhận theo hợp đồng 10 – cảnh báo, vẫn được trình.' });
    expect(contractSiteWarnings([over], 'NONE')[0].tone).toBe('info');
    expect(contractSiteWarnings([over], null)[0].text).toMatch(/lập trước chính sách – không kiểm/);
  });

  it('lists the verified quantity per item on the acceptance and the available quantity on a new one', async () => {
    const a = { contractNo: 'HĐ-TP-01', quantityCapRule: 'WARN', contractSite: [over, within] } as unknown as AcceptanceDetail;
    render(<AcceptanceContractSite a={a} />);
    expect(screen.getByText(/Khối lượng hiện trường đã xác nhận theo hợp đồng HĐ-TP-01/)).toBeInTheDocument();
    expect(screen.getByText('Chính sách: Cảnh báo')).toBeInTheDocument();
    expect(screen.getByText(/A\.1: lũy kế 35 > đã xác nhận theo hợp đồng 10/)).toBeInTheDocument();

    vi.spyOn(acceptanceApi, 'contractSite').mockResolvedValue({
      contractId: 9, contractNo: 'HĐ-TP-01', quantityCap: 'BLOCK',
      lines: [{ boqItemId: 1, itemNo: 'A.1', description: 'Bê tông móng', uomCode: 'M3', contractLineId: 4, contractQuantity: 60, verified: 30, submitted: 35, accepted: 20, pending: 5, available: 5 }],
    });
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><ContractSiteOverviewPanel contractId={9} /></QueryClientProvider>);
    expect(await screen.findByText(/chính sách: Chặn/)).toBeInTheDocument();
    expect(screen.getByText('còn được nghiệm thu 5')).toBeInTheDocument();
  });
});
