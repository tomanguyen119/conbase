import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import { BidTab, PricingTab, RequirementCard } from '../modules/tenderintel/TenderIntelTabs';
import { BoqImportDialog } from '../modules/tenderintel/BoqIntelPanel';
import { valueText } from '../modules/tenderintel/labels';
import { documentApi, workflowApi } from '../services/api';
import { tenderIntelApi } from '../services/tenderIntelApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { BoqDetail } from '../types/commercial';
import type { BidEvaluationDto, BidFloorDto, BidFloorOverview, BoqImportPreviewDto, PricingScenarioDto, RequirementDto, TenderPricingDto } from '../types/tenderintel';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

const req = (over: Partial<RequirementDto> = {}): RequirementDto => ({
  id: 5, tenderPackageId: 1, analysisId: 2, pageNo: 3, fileName: 'HSMT.pdf', category: 'BID_SECURITY', title: 'Bảo đảm dự thầu', quote: 'Giá trị bảo đảm dự thầu là 1,5% giá gói thầu',
  summary: null, value: 1.5, unit: 'PERCENT', confidence: 0.9, isMandatory: true, source: 'AI', status: 'AI_EXTRACTED', checkNote: null, reviewNote: null, reviewedByName: null,
  reviewedAt: null, compliance: 'UNASSESSED', complianceNote: null, responsibleUserId: null, responsibleName: null, dueDate: null, createdAt: '2026-12-01T00:00:00Z', rowVersion: 'AA==', ...over,
});

describe('tender requirement card', () => {
  const h = () => ({ onConfirm: vi.fn(), onReject: vi.fn(), onAssess: vi.fn(), onView: vi.fn() });

  it('formats requirement values by unit', () => {
    expect(valueText(1.5, 'PERCENT')).toBe('1,5%');
    expect(valueText(180, 'DAYS')).toBe('180 ngày');
    expect(valueText(null, 'DAYS')).toBe('');
  });

  it('shows the source file, page, quote and confidence, and offers review to a reviewer', () => {
    const x = h();
    render(<ul><RequirementCard r={req()} canConfirm canAssess={false} {...x} /></ul>);
    expect(screen.getByText(/1,5% giá gói thầu/)).toBeInTheDocument();
    expect(screen.getByText('HSMT.pdf')).toBeInTheDocument();
    expect(screen.getByText('Trang 3')).toBeInTheDocument();
    expect(screen.getByText('Độ tin cậy AI 90%')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xem trang gốc' }));
    expect(x.onView).toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(x.onConfirm).toHaveBeenCalled();
    expect(screen.queryByRole('button', { name: 'Đánh giá đáp ứng' })).toBeNull();
  });

  it('hides review actions without permission and offers compliance only on confirmed requirements', () => {
    const { rerender } = render(<ul><RequirementCard r={req()} canConfirm={false} canAssess {...h()} /></ul>);
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Đánh giá đáp ứng' })).toBeNull();
    rerender(<ul><RequirementCard r={req({ status: 'USER_CONFIRMED', compliance: 'NOT_MET' })} canConfirm={false} canAssess {...h()} /></ul>);
    expect(screen.getByRole('button', { name: 'Đánh giá đáp ứng' })).toBeInTheDocument();
    expect(screen.getByText('Chưa đáp ứng')).toBeInTheDocument();
  });
});

const evaluation = (over: Partial<BidEvaluationDto> = {}): BidEvaluationDto => ({
  id: 9, tenderPackageId: 1, evaluationNo: 1, status: 'DRAFT', score: 62, assessedWeightPct: 100, recommendation: 'CONDITIONAL_BID',
  reasons: ['Điểm tổng 62/100 nằm giữa ngưỡng dự thầu có điều kiện và ngưỡng dự thầu.'], conditions: ['Năng lực tài chính: 2/5 – cần phương án.'],
  decision: null, decisionNote: null, decidedByName: null, decidedAt: null, createdAt: '2026-12-01T00:00:00Z', createdByName: 'An', rowVersion: 'AA==', workflowInstanceId: null,
  scores: [{ id: 1, criterionId: 11, code: 'C01', name: 'Năng lực tài chính', weight: 100, isKnockout: true, sortOrder: 10, score: 2, suggestedScore: 2, facts: '3 khoản phải thu quá hạn', note: null }],
  ...over,
});

describe('Bid / No-Bid tab', () => {
  it('explains the recommendation; the evaluator proposes the decision to the approval workflow with a reason', async () => {
    vi.spyOn(tenderIntelApi, 'evaluations').mockResolvedValue([evaluation()]);
    useAuth.setState({ me: me([P.tnd.view]) });
    const { unmount } = mount(<BidTab tenderId={1} />);
    expect(await screen.findByText('Dự thầu có điều kiện')).toBeInTheDocument();
    expect(screen.getByText(/nằm giữa ngưỡng/)).toBeInTheDocument();
    expect(screen.getByText('3 khoản phải thu quá hạn')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Trình duyệt: dự thầu' })).toBeNull();
    expect(screen.getByText(/AI và hệ thống chỉ khuyến nghị/)).toBeInTheDocument();
    unmount();

    useAuth.setState({ me: me([P.tnd.view, P.tnd.bidEvaluate]) });
    const decide = vi.spyOn(tenderIntelApi, 'decide').mockResolvedValue(evaluation({ status: 'PENDING_APPROVAL', decision: 'BID', workflowInstanceId: 5 }));
    mount(<BidTab tenderId={1} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Trình duyệt: dự thầu' }));
    fireEvent.click(screen.getByRole('button', { name: 'Trình duyệt' }));
    expect(await screen.findByText('Vui lòng nhập lý do.')).toBeInTheDocument();
    expect(decide).not.toHaveBeenCalled();
  });

  it('a proposed decision waits for the workflow and shows its approval card', async () => {
    vi.spyOn(tenderIntelApi, 'evaluations').mockResolvedValue([evaluation({ status: 'PENDING_APPROVAL', decision: 'NO_BID', decisionNote: 'Thiếu năng lực', workflowInstanceId: 5 })]);
    const doc = vi.spyOn(workflowApi, 'forDocument').mockResolvedValue(null);
    useAuth.setState({ me: me([P.tnd.view, P.tnd.bidEvaluate]) });
    mount(<BidTab tenderId={1} />);
    expect(await screen.findByText(/đang chờ duyệt theo quy trình/)).toBeInTheDocument();
    expect(screen.getByText('Quy trình phê duyệt quyết định')).toBeInTheDocument();
    await waitFor(() => expect(doc).toHaveBeenCalledWith('BID_DECISION', 9));
    expect(screen.queryByRole('button', { name: 'Trình duyệt: dự thầu' })).toBeNull();
  });
});

const scenario = (over: Partial<PricingScenarioDto> = {}): PricingScenarioDto => ({
  id: 4, scenarioName: 'Mục tiêu', scenarioType: 'TARGET', estimateId: 3, estimateNo: 'DT-01', companyOverheadPct: 5, contingencyPct: 3, insurancePct: 0, profitPct: 6, vatPct: 8,
  figures: { costBase: 1_000_000_000, companyOverhead: 50_000_000, contingency: 30_000_000, insurance: 0, totalCost: 1_080_000_000, profit: 64_800_000, priceExclVat: 1_144_800_000,
    vat: 91_584_000, bidPrice: 1_236_384_000, marginPct: 5.66, breakEvenPriceExclVat: 1_080_000_000, discountPct: 0, discount: 0, listPriceExclVat: 1_144_800_000 },
  lines: [{ component: 'MATERIAL', amount: 600_000_000, basis: 'ESTIMATE', note: null }, { component: 'LABOR', amount: 400_000_000, basis: 'ESTIMATE', note: null }],
  sensitivity: [{ driver: 'MATERIAL', changePct: 10, totalCost: 1_144_800_000, profit: 0, marginPct: 0 }],
  vsPackageValuePct: -4.2, status: 'ACTIVE', note: null, createdAt: '2026-12-01T00:00:00Z', createdByName: 'An', rowVersion: 'AA==', commercialDiscountPct: 0,
  belowFloor: false, floorExceptionCovers: false, ...over,
});
const floorRow = (over: Partial<BidFloorDto> = {}): BidFloorDto => ({
  id: 9, kind: 'FLOOR', floorId: null, amount: 1_200_000_000, basis: 'Giá thành + chi phí chung tối thiểu', scenarioId: null, scenarioName: null, status: 'PENDING',
  requestedBy: 2, requestedByName: 'QS', requestedAt: '2026-12-01T00:00:00Z', decidedBy: null, decidedByName: null, decidedAt: null, decisionNote: null, rowVersion: 'AQ==', workflowInstanceId: null, ...over,
});
const floors = (over: Partial<BidFloorOverview> = {}): BidFloorOverview => ({
  tenderPackageId: 1, current: null, pending: null, exceptions: [], history: [], lowestAllowed: null, canRequest: true, userId: 1, ...over,
});
const pricing = (s: PricingScenarioDto[]): TenderPricingDto => ({
  tenderPackageId: 1, estimatedValue: 1_290_000_000, plannedBudget: 0, approvedBidPrice: null, estimates: [{ id: 3, estimateNo: 'DT-01', status: 'APPROVED', directCost: 1_000_000_000, totalAmount: 0, lines: 2 }],
  scenarios: s, competitors: [], notes: [],
});

describe('pricing tab', () => {
  beforeEach(() => { vi.spyOn(tenderIntelApi, 'bidFloor').mockResolvedValue(floors()); });

  it('shows cost, bid price, margin and break-even, and proposing goes through price approval', async () => {
    vi.spyOn(tenderIntelApi, 'pricing').mockResolvedValue(pricing([scenario()]));
    const propose = vi.spyOn(tenderIntelApi, 'proposePrice').mockResolvedValue({} as never);
    useAuth.setState({ me: me([P.tnd.view, P.tnd.manage, P.tnd.pricingView, P.tnd.pricingManage]) });
    const onProposed = vi.fn();
    mount(<PricingTab tenderId={1} preparing onProposed={onProposed} />);
    expect(await screen.findByText('Giá dự thầu (gồm VAT)')).toBeInTheDocument();
    expect(screen.getByText('Giá hòa vốn (chưa VAT)')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xem độ nhạy' }));
    expect(screen.getByText(/Giá vật tư \+10%/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Trình giá theo kịch bản' }));
    expect(screen.getByText(/không tự nộp hồ sơ/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Trình phê duyệt' }));
    await waitFor(() => expect(propose).toHaveBeenCalledWith(4, 0, null));
    expect(onProposed).toHaveBeenCalled();
  });

  it('is read-only for a viewer of prices and when the package is no longer being prepared', async () => {
    vi.spyOn(tenderIntelApi, 'pricing').mockResolvedValue(pricing([scenario()]));
    useAuth.setState({ me: me([P.tnd.view, P.tnd.pricingView]) });
    mount(<PricingTab tenderId={1} preparing onProposed={vi.fn()} />);
    await screen.findByText('Mục tiêu');
    expect(screen.queryByRole('button', { name: 'Tạo kịch bản' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Trình giá theo kịch bản' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Sửa' })).toBeNull();
  });

  it('shows the commercial discount and blocks a scenario below the approved floor', async () => {
    const f = { ...scenario().figures, discountPct: 3, discount: 34_344_000, priceExclVat: 1_110_456_000, profit: 30_456_000, bidPrice: 1_199_292_480 };
    vi.spyOn(tenderIntelApi, 'pricing').mockResolvedValue(pricing([scenario({ commercialDiscountPct: 3, figures: f, belowFloor: true })]));
    vi.spyOn(tenderIntelApi, 'bidFloor').mockResolvedValue(floors({ current: floorRow({ status: 'APPROVED', decidedBy: 3, decidedByName: 'GĐ' }), lowestAllowed: 1_200_000_000 }));
    useAuth.setState({ me: me([P.tnd.view, P.tnd.pricingView, P.tnd.pricingManage]) });
    mount(<PricingTab tenderId={1} preparing onProposed={vi.fn()} />);
    expect(await screen.findByText('Chiết khấu thương mại 3%')).toBeInTheDocument();
    expect(screen.getByText('Giá trước chiết khấu')).toBeInTheDocument();
    expect(await screen.findByText(/không trình được nếu chưa có ngoại lệ/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Đề nghị ngoại lệ' })).toBeInTheDocument();
  });

  it('a pending floor is decided in the approval workflow: no approve button here, the requester may withdraw it', async () => {
    vi.spyOn(tenderIntelApi, 'pricing').mockResolvedValue(pricing([scenario()]));
    const doc = vi.spyOn(workflowApi, 'forDocument').mockResolvedValue(null);
    vi.spyOn(tenderIntelApi, 'bidFloor').mockResolvedValue(floors({ pending: floorRow({ requestedBy: 1, workflowInstanceId: 4 }) }));
    useAuth.setState({ me: me([P.tnd.view, P.tnd.pricingView, P.tnd.pricingManage, P.tnd.bidFloorApprove]) });
    const { unmount } = mount(<PricingTab tenderId={1} preparing onProposed={vi.fn()} />);
    expect(await screen.findByText(/Đang chờ duyệt theo quy trình phê duyệt/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Duyệt' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Từ chối' })).toBeNull();
    await waitFor(() => expect(doc).toHaveBeenCalledWith('BID_FLOOR', 9));
    const cancel = vi.spyOn(tenderIntelApi, 'cancelFloor').mockResolvedValue(floors());
    fireEvent.click(screen.getByRole('button', { name: 'Hủy đề xuất' }));
    await waitFor(() => expect(cancel).toHaveBeenCalledWith(9, 'AQ=='));
    unmount();

    // someone else's request: no withdraw button
    vi.spyOn(tenderIntelApi, 'bidFloor').mockResolvedValue(floors({ pending: floorRow({ workflowInstanceId: 4 }) }));
    mount(<PricingTab tenderId={1} preparing onProposed={vi.fn()} />);
    expect(await screen.findByText(/Đang chờ duyệt theo quy trình phê duyệt/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Hủy đề xuất' })).toBeNull();
  });
});

const boq = { id: 20, boqNo: 'BOQ-01', boqName: 'BOQ', boqType: 'TENDER', projectId: null, projectCode: null, projectName: null, tenderPackageId: 1, packageCode: 'GT-01', packageName: 'Gói',
  sourceBoqId: null, versionNo: 1, currencyCode: 'VND', totalAmount: 0, isLocked: false, status: 'DRAFT', rowVersion: 'AA==', createdBy: 1, createdAt: '2026-12-01T00:00:00Z', items: [], estimates: [] } as BoqDetail;
const preview: BoqImportPreviewDto = {
  boqId: 20, documentId: 77, fileName: 'boq.xlsx', sheets: ['BOQ'], sheetName: 'BOQ', columns: null, importable: 2, withIssues: 1, notes: [],
  units: [{ id: 1, code: 'M3', name: 'Mét khối' }, { id: 2, code: 'M2', name: 'Mét vuông' }],
  rows: [
    { rowNo: 2, itemNo: 'A', itemType: 'SECTION', description: 'Phần móng', unitText: null, uomId: null, uomCode: null, quantity: null, unitPrice: null, issues: [], suggestedUomCode: null },
    { rowNo: 3, itemNo: '1', itemType: 'WORK', description: 'Bê tông móng', unitText: 'm3', uomId: 1, uomCode: 'M3', quantity: 12, unitPrice: 1_500_000, issues: [], suggestedUomCode: null },
    { rowNo: 4, itemNo: '2', itemType: 'WORK', description: 'Ván khuôn móng (m2)', unitText: null, uomId: null, uomCode: null, quantity: 40, unitPrice: null, issues: ['Thiếu đơn vị tính.'], suggestedUomCode: 'M2' },
  ],
};

describe('BOQ import – BOQ thiếu đơn vị', () => {
  it('never assumes a unit: a row without a unit is imported only after a person chooses one', async () => {
    vi.spyOn(documentApi, 'list').mockResolvedValue({ items: [{ id: 77, documentNo: 'TL-1', title: 'BOQ', category: 'TENDER', projectId: null, projectName: null, partnerId: null,
      currentVersionNo: 1, confidentiality: 'INTERNAL', fileName: 'boq.xlsx', fileSize: 1, contentType: null, updatedAt: '2026-12-01T00:00:00Z', createdByName: null }], page: 1, pageSize: 100, total: 1 });
    vi.spyOn(tenderIntelApi, 'boqPreview').mockResolvedValue(preview);
    const imp = vi.spyOn(tenderIntelApi, 'boqImport').mockResolvedValue({ boqId: 20, imported: 2, sections: 1, skipped: 0, skippedRows: [], notes: [] });
    useAuth.setState({ me: me([P.est.boqManage]) });
    const onImported = vi.fn();
    mount(<BoqImportDialog boq={boq} open onClose={vi.fn()} onImported={onImported} />);
    await screen.findByRole('option', { name: 'TL-1 · boq.xlsx' });
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đọc tệp' })).toBeEnabled());
    fireEvent.click(screen.getByRole('button', { name: 'Đọc tệp' }));
    expect(await screen.findByText('Thiếu đơn vị tính.')).toBeInTheDocument();
    const unit = screen.getByLabelText('Đơn vị dòng 4') as HTMLSelectElement;
    expect(unit.value).toBe('');
    expect(screen.getByRole('option', { name: 'M2 (gợi ý)' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Nhập 2 dòng' })).toBeInTheDocument();
    fireEvent.change(unit, { target: { value: '2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Nhập 3 dòng' }));
    await waitFor(() => expect(imp).toHaveBeenCalledWith(20, 77, 'BOQ', { 4: 2 }, []));
    expect(onImported).toHaveBeenCalled();
  });
});
