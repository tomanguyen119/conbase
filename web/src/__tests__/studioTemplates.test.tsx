import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import StudioTemplatePage from '../pages/studio/StudioTemplatePage';
import { mappingValue, parseMappingValue } from '../modules/studio/templateMapping';
import { studioApi } from '../services/studioApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { SemanticModelDto, TemplateAnalysis, TemplateDraftState } from '../types/studio';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });

const model = {
  sources: [], relationships: [], functions: [], capabilities: { manageModel: false, manageFields: false, viewSensitive: false, technical: false },
  dimensions: [
    { id: 1, dimensionCode: 'PROJECT', displayName: 'Công trình / dự án', description: null, dimensionType: 'ATTRIBUTE', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
    { id: 2, dimensionCode: 'TIME', displayName: 'Thời gian', description: null, dimensionType: 'TIME', homeSource: null, hierarchy: null, isSystem: true, isActive: true, bindings: [] },
  ],
  measures: [
    { measureCode: 'COST_COMMITTED', displayName: 'Chi phí cam kết', status: 'ACTIVE', accessible: true },
    { measureCode: 'BUDGET_APPROVED', displayName: 'Ngân sách được duyệt', status: 'ACTIVE', accessible: true },
    { measureCode: 'PAYABLE_OPEN', displayName: 'Công nợ phải trả còn lại', status: 'ACTIVE', accessible: false },
  ],
} as unknown as SemanticModelDto;

const definition = { sections: [{ id: 'b1', type: 'TABLE' as const, title: 'Chi tiết', measures: ['COST_COMMITTED'], dimensions: [{ dimension: 'PROJECT', bucket: null }], columnDimension: null, filters: [], sort: [], limit: null, chart: null, text: null, width: 'FULL' as const, showTotals: true }], parameters: [], filters: [], calculations: [] };
const analysis = (over: Partial<TemplateAnalysis> = {}): TemplateAnalysis => ({
  id: 7, fileName: 'Mẫu chi phí.xlsx', sourceKind: 'EXCEL', status: 'ANALYZED', message: null, model: null, tokensIn: 0, tokensOut: 0, createdAt: '2026-12-01T00:00:00Z',
  layout: {
    notes: [], blocks: [{
      id: 'b1', sheet: 'Báo cáo', kind: 'TABLE', title: 'Chi tiết', headerRow: 3, rowLabels: ['Dự án mẫu 1'], hasTotalRow: true, chartType: null, categoryColumn: null,
      columns: [
        { index: 1, letter: 'B', header: 'Dự án', kind: 'TEXT', formula: null, formulaRow: null },
        { index: 2, letter: 'C', header: 'Chi phí – Chi phí cam kết', kind: 'NUMBER', formula: null, formulaRow: null },
        { index: 3, letter: 'D', header: 'Còn lại', kind: 'FORMULA', formula: 'X9-C9', formulaRow: 9 },
      ],
    }],
  },
  mappings: [
    { blockId: 'b1', column: 1, header: 'Dự án', target: 'DIMENSION', code: 'PROJECT', bucket: null, name: 'Công trình / dự án', confidence: 'HIGH', alternatives: [], note: null },
    { blockId: 'b1', column: 2, header: 'Chi phí – Chi phí cam kết', target: 'MEASURE', code: 'COST_COMMITTED', bucket: null, name: 'Chi phí cam kết', confidence: 'MEDIUM', alternatives: [], note: null },
    { blockId: 'b1', column: 3, header: 'Còn lại', target: 'CALCULATION', code: null, bucket: null, name: null, confidence: 'LOW', alternatives: [], note: 'Không có chỉ tiêu cùng tên – sẽ thử chuyển công thức của cột.' },
  ],
  draft: {
    definition, warnings: ['Chi tiết: công thức cột “Còn lại” (D: =X9-C9) không chuyển được – cột X chưa ánh xạ chỉ tiêu.'],
    blocks: [{ blockId: 'b1', sectionId: 'b1', status: 'OK', message: 'Chi tiết → bảng (1 chỉ tiêu, 1 chiều).' }], lineage: [], preview: null, previewError: null,
  },
  ...over,
});

function Builder() {
  const s = useLocation().state as TemplateDraftState | null;
  return <p data-testid="builder">{s?.templateDraft.name}|{s?.templateDraft.definition.sections.length}</p>;
}

function mount() {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={['/studio/templates']}><Routes>
    <Route path="/studio/templates" element={<StudioTemplatePage />} />
    <Route path="/studio/reports/new" element={<Builder />} />
  </Routes></MemoryRouter></QueryClientProvider>);
}

afterEach(() => vi.restoreAllMocks());

describe('template mapping values', () => {
  it('round-trips measures, dimensions with time buckets and the plain targets', () => {
    expect(mappingValue({ target: 'MEASURE', code: 'COST_COMMITTED', bucket: null })).toBe('M:COST_COMMITTED');
    expect(mappingValue({ target: 'DIMENSION', code: 'TIME', bucket: 'MONTH' })).toBe('D:TIME:MONTH');
    expect(parseMappingValue('b1', 2, 'D:TIME:QUARTER')).toEqual({ blockId: 'b1', column: 2, target: 'DIMENSION', code: 'TIME', bucket: 'QUARTER' });
    expect(parseMappingValue('b1', 2, 'IGNORE')).toEqual({ blockId: 'b1', column: 2, target: 'IGNORE' });
  });
});

describe('template page', () => {
  it('refuses macro workbooks and, without AI rights, pictures before uploading', () => {
    useAuth.setState({ me: me([P.rpt.manage]) });
    vi.spyOn(studioApi, 'templates').mockResolvedValue([]);
    vi.spyOn(studioApi, 'model').mockResolvedValue(model);
    const upload = vi.spyOn(studioApi, 'uploadTemplate');
    mount();
    const input = screen.getByLabelText(/File mẫu/) as HTMLInputElement;
    expect(input.accept).toBe('.xlsx');
    fireEvent.change(input, { target: { files: [new File(['x'], 'mau.xlsm')] } });
    expect(screen.getByText(/có macro không được nhận/)).toBeTruthy();
    fireEvent.change(input, { target: { files: [new File(['x'], 'anh.png', { type: 'image/png' })] } });
    expect(screen.getByText(/cần quyền dùng trợ lý AI/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Phân tích mẫu' }) as HTMLButtonElement).disabled).toBe(true);
    expect(upload).not.toHaveBeenCalled();
  });

  it('shows how each column was read, sends only changed mappings and hands the draft to the builder', async () => {
    useAuth.setState({ me: me([P.rpt.manage, P.ai.use]) });
    vi.spyOn(studioApi, 'templates').mockResolvedValue([]);
    vi.spyOn(studioApi, 'model').mockResolvedValue(model);
    vi.spyOn(studioApi, 'uploadTemplate').mockResolvedValue(analysis());
    const redraft = vi.spyOn(studioApi, 'templateDraft').mockResolvedValue(analysis({ mappings: analysis().mappings.map(m => (m.column === 3 ? { ...m, target: 'IGNORE', confidence: 'USER' } : m)) }));
    mount();
    fireEvent.change(screen.getByLabelText(/File mẫu/), { target: { files: [new File(['x'], 'Mẫu chi phí.xlsx')] } });
    fireEvent.click(screen.getByRole('button', { name: 'Phân tích mẫu' }));
    const box = await screen.findByTestId('template-analysis');
    expect(within(box).getByText('Trung bình')).toBeTruthy();
    expect(within(box).getByText('=X9-C9')).toBeTruthy();
    expect(within(screen.getByTestId('template-warnings')).getByText(/không chuyển được/)).toBeTruthy();
    // a measure the user may not read is not offered
    const select = within(box).getByLabelText('Dữ liệu cho cột “Còn lại”') as HTMLSelectElement;
    expect(Array.from(select.options).map(o => o.textContent)).not.toContain('Công nợ phải trả còn lại');
    expect(Array.from(select.options).map(o => o.value)).toContain('D:TIME:QUARTER');
    fireEvent.change(select, { target: { value: 'IGNORE' } });
    fireEvent.click(screen.getByRole('button', { name: /Tạo lại bản nháp \(1 thay đổi\)/ }));
    await waitFor(() => expect(redraft).toHaveBeenCalledWith(7, [{ blockId: 'b1', column: 3, target: 'IGNORE' }]));
    await waitFor(() => expect(within(screen.getByTestId('template-analysis')).getByText('Bạn chọn')).toBeTruthy());
    fireEvent.click(screen.getByRole('button', { name: 'Mở trong trình dựng' }));
    expect((await screen.findByTestId('builder')).textContent).toBe('Mẫu chi phí|1');
  });
});
