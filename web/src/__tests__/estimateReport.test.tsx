import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Breadcrumb } from '../layouts/Breadcrumb';
import EstimateReportPage from '../pages/estimation/EstimateReportPage';
import { estimateApi } from '../services/commercialApi';
import type { EstimateReport } from '../types/estimation';

const mount = (path: string) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}><Breadcrumb />
    <Routes><Route path="/estimates/:id" element={<EstimateReportPage />} /></Routes></MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); });

const head = {
  id: 7, estimateNo: 'DUTOAN-2026-00007', estimateType: 'BUDGET', versionNo: 1, status: 'DRAFT', boqId: 3, boqNo: 'BOQ-1', boqName: 'Thử', projectId: null,
  projectCode: null, projectName: null, packageCode: null, currencyCode: 'VND', directCost: 100, totalAmount: 120, createdAt: '2026-12-18T05:00:00Z',
  createdByName: 'QS', approvedAt: null, snapshotHash: 'a'.repeat(64), templateName: null, templateVersion: null, isStale: false,
};
const report = (o: Partial<EstimateReport>): EstimateReport => ({
  head, hasSnapshot: true, snapshotVerified: true, costLines: [], costTotal: 120, directTotal: 100,
  elements: [{ costElement: 'MATERIAL', amount: 100 }],
  sections: [{ sectionItemId: null, sectionNo: null, sectionName: null, amount: 100, rows: [{ boqItemId: 1, itemNo: '1', description: 'Bê tông', uomText: 'm3',
    quantity: 1, material: 100, labor: 0, equipment: 0, other: 0, unitPrice: 100, amount: 100, priceSource: 'ANALYSIS' }] }],
  ...o,
});

describe('Báo cáo dự toán (V078)', () => {
  it('shows the verified snapshot, the export buttons and the breadcrumb without a link to a missing /estimates page', async () => {
    vi.spyOn(estimateApi, 'report').mockResolvedValue(report({}));
    mount('/estimates/7');
    await screen.findByRole('heading', { name: 'Dự toán DUTOAN-2026-00007' });
    expect(screen.getByText('Số liệu khớp mã kiểm tra')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Xuất Excel' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Xuất PDF' })).toBeInTheDocument();
    const crumbs = screen.getByRole('navigation', { name: 'Breadcrumb' });
    expect(crumbs).toHaveTextContent('Dự toán');
    expect(crumbs.querySelector('a[href="/estimates"]')).toBeNull();
    fireEvent.click(screen.getByRole('tab', { name: 'Dự toán chi tiết' }));
    expect(screen.getByRole('table', { name: 'Bảng dự toán chi tiết theo hạng mục' })).toHaveTextContent('Bê tông');
  });

  it('refuses export when the snapshot no longer matches its hash', async () => {
    vi.spyOn(estimateApi, 'report').mockResolvedValue(report({ snapshotVerified: false }));
    mount('/estimates/7');
    await screen.findByText('Số liệu không khớp mã kiểm tra');
    expect(screen.queryByRole('button', { name: 'Xuất Excel' })).toBeNull();
  });

  it('legacy estimate without snapshot: only the cost summary, no detail / resources tab, no export', async () => {
    vi.spyOn(estimateApi, 'report').mockResolvedValue(report({ hasSnapshot: false, snapshotVerified: false, sections: [], elements: [] }));
    mount('/estimates/7');
    await screen.findByText(/lập trước khi hệ thống lưu ảnh chụp/);
    expect(screen.queryByRole('tab', { name: 'Dự toán chi tiết' })).toBeNull();
    expect(screen.queryByRole('tab', { name: 'Tổng hợp tài nguyên' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Xuất PDF' })).toBeNull();
  });
});
