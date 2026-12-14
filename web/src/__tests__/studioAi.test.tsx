import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AiGeneratorDialog } from '../modules/studio/aiGenerator';
import { lineageText } from '../modules/studio/aiText';
import type { StudioAiResult } from '../types/studio';

const result = (over: Partial<StudioAiResult> = {}): StudioAiResult => ({
  generationId: 1, status: 'OK', message: null, kind: 'REPORT', mode: 'CREATE', title: 'Chi phí dự án A',
  report: { sections: [{ id: 'kpi', type: 'KPI', title: 'Tổng quan', measures: ['COST_COMMITTED'], dimensions: [], columnDimension: null, filters: [], sort: [], limit: null, chart: null, text: null, width: 'FULL', showTotals: true }], parameters: [], filters: [], calculations: [] },
  dashboard: null,
  mappings: [
    { term: 'chi phí cam kết', code: 'COST_COMMITTED', kind: 'MEASURE', name: 'Chi phí cam kết', confidence: 'HIGH', known: true },
    { term: 'hạng mục', code: 'HANG_MUC', kind: 'DIMENSION', name: null, confidence: 'HIGH', known: false },
  ],
  unmapped: ['lợi nhuận gộp'], assumptions: [], warnings: ['Chưa có dữ liệu cho “lợi nhuận gộp” trong mô hình – cấu hình không gồm nội dung này.'],
  explanation: 'Báo cáo gồm một thẻ KPI.', changes: ['Tạo “Tổng quan” (KPI).'],
  lineage: [{ code: 'COST_COMMITTED', name: 'Chi phí cam kết', kind: 'BASE', unit: 'MONEY', source: 'Sổ cái chi phí', field: 'Số tiền', aggregate: 'SUM', expression: null, version: 2, scopeNote: null, description: null }],
  reportPreview: null, dashboardPreview: null, previewError: null, model: 'test-model', attempts: 1, tokensIn: 100, tokensOut: 20, ...over,
});

function mockApi(answer: StudioAiResult) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
    const url = String(input instanceof Request ? input.url : input);
    const data = url.includes('/history') ? [] : answer;
    return new Response(JSON.stringify({ success: true, data }), { status: 200 });
  });
}

function open(onApply = vi.fn(), current = null as StudioAiResult['report']) {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><AiGeneratorDialog open kind="REPORT" current={current} onClose={() => {}} onApply={onApply} /></QueryClientProvider>);
  return onApply;
}

afterEach(() => vi.restoreAllMocks());

describe('AI generator dialog', () => {
  it('shows what the server checked – warnings, unknown codes, terms without data, sources – before the draft can be applied', async () => {
    const fetchSpy = mockApi(result());
    const onApply = open();
    const apply = screen.getByRole('button', { name: 'Áp dụng vào trình dựng' });
    expect((apply as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Yêu cầu cho AI'), { target: { value: 'Báo cáo chi phí cam kết theo hạng mục' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bằng AI' }));
    const box = await screen.findByTestId('ai-result');
    expect(within(screen.getByTestId('ai-warnings')).getByText(/lợi nhuận gộp/)).toBeTruthy();
    expect(within(screen.getByTestId('ai-mappings')).getByText('HANG_MUC (không có trong mô hình)')).toBeTruthy();
    expect(within(screen.getByTestId('ai-lineage')).getByText(/SUM Số tiền – nguồn “Sổ cái chi phí” · phiên bản 2/)).toBeTruthy();
    expect(within(box).getByText(/Không có dữ liệu trong mô hình/)).toBeTruthy();
    const body = JSON.parse(String((fetchSpy.mock.calls.find(c => String(c[0]).includes('/generate'))![1] as RequestInit).body));
    expect(body).toEqual({ kind: 'REPORT', prompt: 'Báo cáo chi phí cam kết theo hạng mục' });   // no current definition when the builder is empty
    await waitFor(() => expect((apply as HTMLButtonElement).disabled).toBe(false));
    fireEvent.click(apply);
    expect(onApply).toHaveBeenCalledWith(expect.objectContaining({ generationId: 1 }));
  });

  it('a refused or invalid answer cannot be applied and says why', async () => {
    mockApi(result({ status: 'INVALID', message: 'AI chưa tạo được cấu hình hợp lệ: Chỉ tiêu không tồn tại.', report: null }));
    open(vi.fn(), result().report);
    expect(screen.getByRole('checkbox', { name: /Sửa trên báo cáo đang dựng/ })).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Yêu cầu cho AI'), { target: { value: 'x' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bằng AI' }));
    expect(await screen.findByText(/Chỉ tiêu không tồn tại/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Áp dụng vào trình dựng' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('describes calculations by their formula', () => {
    expect(lineageText({ code: 'X', name: 'X', kind: 'CALCULATION', unit: 'MONEY', source: null, field: null, aggregate: null, expression: '[A] - [B]', version: null, scopeNote: null, description: null }))
      .toBe('Công thức: [A] - [B]');
  });
});
