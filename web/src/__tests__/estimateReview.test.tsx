import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { EstimateReviewCard, QsReviewDialog } from '../modules/estimation/EstimateReview';
import BoqComparePage from '../pages/estimation/BoqComparePage';
import { boqSheetApi } from '../services/estimationApi';
import { workflowApi } from '../services/api';
import type { BoqCompareResult, EstimateReviewDto, QsReview } from '../types/estimation';

const wrap = (ui: ReactNode, path = '/', route = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={ui} /></Routes></MemoryRouter></QueryClientProvider>);
};
afterEach(() => vi.restoreAllMocks());

const review = (o: Partial<EstimateReviewDto> = {}): EstimateReviewDto => ({
  boqId: 5, status: 'DRAFT', isLocked: false, inDossier: true, createdBy: 2, reviewInstanceId: null, submittedBy: null, submittedByName: null, submittedAt: null,
  approvedBy: null, approvedByName: null, approvedAt: null, approvedTotal: null, currentTotal: 25_000_000, integrity: 'NONE', approvedFingerprint: null,
  currentFingerprint: null, canSubmit: true, ...o,
});

describe('Phê duyệt phiên bản dự toán (V080)', () => {
  it('submits a draft dossier version to the workflow with a note', async () => {
    vi.spyOn(boqSheetApi, 'review').mockResolvedValue(review());
    vi.spyOn(workflowApi, 'forDocument').mockResolvedValue(null);
    const submit = vi.spyOn(boqSheetApi, 'submitReview').mockResolvedValue(review({ status: 'PENDING_APPROVAL', canSubmit: false, reviewInstanceId: 9, submittedByName: 'QS A', submittedAt: '2026-12-18T02:00:00Z' }));
    wrap(<EstimateReviewCard boqId={5} />);
    const card = await screen.findByTestId('estimate-review');
    expect(within(card).getByText('Nháp')).toBeInTheDocument();
    fireEvent.click(within(card).getByRole('button', { name: 'Trình duyệt' }));
    const dlg = await screen.findByRole('dialog');
    fireEvent.change(within(dlg).getByLabelText(/Ghi chú cho người duyệt/), { target: { value: 'Trình lần 1' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Trình duyệt' }));
    await waitFor(() => expect(submit).toHaveBeenCalledWith(5, 'Trình lần 1'));
    expect(await screen.findByText('Chờ duyệt')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Trình duyệt' })).toBeNull();
  });

  it('shows the approval and warns when the content no longer matches its fingerprint', async () => {
    vi.spyOn(boqSheetApi, 'review').mockResolvedValue(review({ status: 'APPROVED', isLocked: true, canSubmit: false, approvedByName: 'Giám đốc', approvedAt: '2026-12-18T03:00:00Z',
      approvedTotal: 25_000_000, integrity: 'MISMATCH', approvedFingerprint: 'AA11', currentFingerprint: 'BB22', reviewInstanceId: 9 }));
    vi.spyOn(workflowApi, 'forDocument').mockResolvedValue(null);
    wrap(<EstimateReviewCard boqId={5} />);
    expect(await screen.findByText(/khác với lúc duyệt/)).toBeInTheDocument();
    expect(screen.getByText(/Giám đốc/)).toBeInTheDocument();
    expect(screen.getByText(/AA11/)).toBeInTheDocument();
  });

  it('renders nothing for a BOQ outside any dossier', async () => {
    const r = vi.spyOn(boqSheetApi, 'review').mockResolvedValue(review({ inDossier: false, canSubmit: false }));
    wrap(<EstimateReviewCard boqId={5} />);
    await waitFor(() => expect(r).toHaveBeenCalled());
    expect(screen.queryByTestId('estimate-review')).toBeNull();
  });
});

const qs: QsReview = {
  boqId: 5, boqNo: 'BOQ-1', versionNo: 2, status: 'DRAFT', lines: 3, analysedLines: 1, findings: 2, warnings: 1, notes: ['Kiểm tra chỉ đọc: không duyệt.'],
  items: [
    { code: 'NORM_OUT_OF_FORCE', severity: 'WARNING', itemId: 1, itemNo: '1.1', message: 'Định mức AF.111 hết hiệu lực.', basis: 'Bộ DM-01: trạng thái RETIRED.', confidence: 1 },
    { code: 'NORM_SUGGESTION', severity: 'INFO', itemId: 2, itemNo: '1.2', message: 'Có thể phân tích theo AB.111.', basis: 'Tra cứu thư viện.', confidence: 0.82,
      suggestions: [{ normId: 7, normCode: 'AB.111', workName: 'Đào đất', uomText: 'm3', setCode: 'DM-01', setName: 'Bộ 01', setStatus: 'PUBLISHED', score: 0.82, match: 'NAME' }] },
  ],
};

describe('Kiểm tra QS (V080)', () => {
  it('lists findings with basis and confidence, filters to warnings', async () => {
    vi.spyOn(boqSheetApi, 'qsReview').mockResolvedValue(qs);
    wrap(<QsReviewDialog boqId={5} open onClose={() => undefined} />);
    const box = await screen.findByTestId('qs-review');
    expect(await within(box).findByText('Định mức AF.111 hết hiệu lực.')).toBeInTheDocument();
    expect(within(box).getByText('Độ tin cậy 82%')).toBeInTheDocument();
    expect(within(box).getByText(/Đào đất/)).toBeInTheDocument();
    fireEvent.click(within(box).getByLabelText('Chỉ mục cần xem'));
    expect(within(box).queryByText('Có thể phân tích theo AB.111.')).toBeNull();
  });
});

const cmp: BoqCompareResult = {
  a: { id: 5, boqNo: 'B', boqName: 'B', variantCode: 'A', versionNo: 1, status: 'APPROVED', totalAmount: 25_000_000, currencyCode: 'VND' },
  b: { id: 6, boqNo: 'B', boqName: 'B', variantCode: 'A', versionNo: 2, status: 'DRAFT', totalAmount: 16_600_000, currencyCode: 'VND' },
  added: 1, removed: 1, changed: 2, same: 0, deltaTotal: -8_400_000, changeCounts: { PRICE: 1, TAKEOFF: 1 },
  rows: [
    { status: 'CHANGED', itemType: 'WORK', itemNo: '1.1', workCode: null, description: 'Bê tông móng', uomCode: 'm3', quantityA: 12, quantityB: 12, unitPriceA: 1e6, unitPriceB: 1e6,
      amountA: 12e6, amountB: 12e6, deltaQuantity: 0, deltaAmount: 0, itemIdA: 1, itemIdB: 11, changes: ['TAKEOFF'], takeoffA: 0, takeoffB: 1 },
    { status: 'CHANGED', itemType: 'WORK', itemNo: '1.2', workCode: null, description: 'Đào đất', uomCode: 'm3', quantityA: 30, quantityB: 30, unitPriceA: 1e5, unitPriceB: 1.2e5,
      amountA: 3e6, amountB: 3.6e6, deltaQuantity: 0, deltaAmount: 6e5, itemIdA: 2, itemIdB: 12, changes: ['PRICE', 'ANALYSIS'],
      resources: [{ status: 'CHANGED', componentType: 'MATERIAL', resourceCode: 'VL01', resourceName: 'Xi măng', uomText: 'kg', consumptionA: 1, consumptionB: 1.1, unitPriceA: 10, unitPriceB: 10 }] },
  ],
  sections: [{ itemNo: '1', description: 'Phần móng', amountA: 15e6, amountB: 15.6e6, delta: 6e5 }],
  elements: { materialA: 0, materialB: 0, laborA: 0, laborB: 0, equipmentA: 0, equipmentB: 0, notAnalysedA: 25e6, notAnalysedB: 16.6e6 },
};

describe('So sánh phiên bản đầy đủ (V080)', () => {
  it('shows totals by section and element, what changed, and filters by change kind', async () => {
    vi.spyOn(boqSheetApi, 'compare').mockResolvedValue(cmp);
    wrap(<BoqComparePage />, '/boqs/5/compare/6', '/boqs/:id/compare/:otherId');
    expect(await screen.findByTestId('compare-sections')).toHaveTextContent('Phần móng');
    expect(screen.getByTestId('compare-elements')).toHaveTextContent('Không phân tích');
    expect(screen.getByText('Diễn giải 0 → 1 dòng')).toBeInTheDocument();
    expect(screen.getByText('Hao phí (1)')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Lọc theo nội dung thay đổi'), { target: { value: 'PRICE' } });
    expect(screen.queryByText('Bê tông móng')).toBeNull();
    expect(screen.getByText('Đào đất')).toBeInTheDocument();
  });
});
