import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ProjectProgressCard } from '../modules/construction/ProjectConstructionCards';
import { WbsBaselinesDialog, WbsImportDialog, WbsSettingsDialog, dropBatch, moveTargets, patternExample, reorderBatch, subtreeDepth } from '../modules/construction/WbsBuilder';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { ProjectProgress, WbsCompareResult, WbsItemDto } from '../types/operations';

const me = (permissions: string[]): Me => ({ userId: 9, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const paged = <T,>(items: T[]) => ({ items, page: 1, pageSize: 20, total: items.length });
const item = (o: Partial<WbsItemDto>): WbsItemDto => ({
  id: 1, parentId: null, wbsCode: '01', wbsName: 'Phần móng', level: 1, sortOrder: 10, plannedStart: null, plannedEnd: null, actualStart: null, actualEnd: null, weight: 1,
  progressPercent: 0, responsibleUserId: null, responsibleName: null, isMilestone: false, isLeaf: true, pendingEntries: 0, verifiedEntries: 0, nodeType: null, status: 'ACTIVE',
  description: null, ...o,
});
// 01 (Giai đoạn) > 01.01, 01.02 (has progress) ; 02 stopped > 02.01 stopped
const items = [
  item({ id: 1, isLeaf: false, nodeType: 'Giai đoạn' }),
  item({ id: 2, parentId: 1, level: 2, wbsCode: '01.01', wbsName: 'Đào đất', sortOrder: 10 }),
  item({ id: 3, parentId: 1, level: 2, wbsCode: '01.02', wbsName: 'Bê tông móng', sortOrder: 20, verifiedEntries: 1 }),
  item({ id: 4, wbsCode: '02', wbsName: 'Phần thân', sortOrder: 20, isLeaf: false, status: 'INACTIVE' }),
  item({ id: 5, parentId: 4, level: 2, wbsCode: '02.01', wbsName: 'Cột tầng 1', status: 'INACTIVE' }),
];
const progress: ProjectProgress = { projectId: 7, progressPercent: 20, computedPercent: 20, reconciled: true, leafCount: 3, verifiedEntries: 1, items };

function mockApi(routes: Record<string, unknown>) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
    const url = String(input instanceof Request ? input.url : input);
    const key = Object.keys(routes).find(k => url.includes(k));
    const data = key ? routes[key] : paged([]);
    return new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};

describe('WBS Builder helpers', () => {
  it('swaps an item with its sibling and renumbers the siblings', () => {
    expect(reorderBatch(items, items[2], -1)).toEqual([{ id: 3, parentId: 1, sortOrder: 10 }, { id: 2, parentId: 1, sortOrder: 20 }]);
    expect(reorderBatch(items, items[1], -1)).toBeNull(); // already first
  });

  it('offers as new parent only active items outside the branch, without progress reports, within 10 levels', () => {
    expect(moveTargets(items, items[0]).map(x => x.id)).toEqual([]);          // 02 stopped, own branch excluded
    expect(moveTargets(items, items[1]).map(x => x.id)).toEqual([1]);         // 01.02 has progress, 02 stopped
    expect(subtreeDepth(items, 1)).toBe(1);
    const deep = Array.from({ length: 10 }, (_, i) => item({ id: 100 + i, parentId: i === 0 ? null : 99 + i, level: i + 1, wbsCode: `D${i}` }));
    expect(moveTargets([...deep, item({ id: 200, wbsCode: 'X' })], deep[0]).map(x => x.id)).toEqual([]); // 10 levels under X would make 11
  });
});

describe('V069 helpers', () => {
  it('drops an item as the last child of the target, or at the top level, and refuses its own branch, stopped items and items with progress', () => {
    const dig = items[1];
    expect(dropBatch(items, dig, null)).toEqual([{ id: 2, parentId: null, sortOrder: 30 }]);
    expect(dropBatch(items, dig, 1)).toBeNull();                       // already there
    expect(dropBatch(items, items[0], 2)).toBeNull();                  // under its own child
    expect(dropBatch(items, dig, 4)).toBeNull();                       // stopped
    expect(dropBatch(items, dig, 3)).toBeNull();                       // has progress reports
    const extra = [...items, item({ id: 6, wbsCode: '03', wbsName: 'Hoàn thiện', sortOrder: 30 })];
    expect(dropBatch(extra, dig, 6)).toEqual([{ id: 2, parentId: 6, sortOrder: 10 }]);
  });

  it('shows what a code pattern gives for the first items of each level', () => {
    expect(patternExample('{PROJECT}-GD{L1:00}-{L2:00}-{L3:000}')).toEqual(['DA001-GD01', 'DA001-GD01-01', 'DA001-GD01-01-001']);
    expect(patternExample('HM{L1:0}.{L2}')).toEqual(['HM1', 'HM1.01']);
    expect(patternExample('ABC')).toEqual([]);
  });
});

describe('WBS Builder screens', () => {
  beforeEach(() => useAuth.setState({ me: me(['prj.wbs.manage', 'est.boq.view']), status: 'authenticated' }));
  afterEach(() => vi.restoreAllMocks());

  it('hides stopped items until asked and offers stop, resume, move and the builder tools', async () => {
    mockApi({ '/api/projects/7/wbs': progress, '/api/projects/7/progress': paged([]) });
    mount(<ProjectProgressCard projectId={7} editable />);
    expect(await screen.findByText(/Đào đất/)).toBeInTheDocument();
    expect(screen.getByText('Giai đoạn')).toBeInTheDocument();
    expect(screen.queryByText(/Phần thân/)).not.toBeInTheDocument();
    fireEvent.click(screen.getByLabelText('Hiện 2 hạng mục ngừng sử dụng'));
    expect(screen.getByText(/Phần thân/)).toBeInTheDocument();
    expect(screen.getAllByText('Ngừng sử dụng').length).toBe(2);
    expect(screen.getByRole('button', { name: 'Dùng lại 02' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ngừng sử dụng 01' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Chuyển 01.01 sang hạng mục cha khác' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Đưa 01.01 lên trên' })).toBeInTheDocument();
    // no child under an item with progress reports, nor under a stopped one
    expect(screen.queryByRole('button', { name: 'Thêm hạng mục con của 01.02' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm hạng mục con của 02' })).not.toBeInTheDocument();
    const toolbar = screen.getByRole('toolbar', { name: 'Công cụ lập WBS' });
    for (const name of ['Sao chép', 'Từ BOQ', 'Nhập Excel', 'Xuất Excel', 'Lưu thành mẫu', 'Phiên bản']) expect(toolbar).toHaveTextContent(name);
  });

  it('marks a group that receives no cost and toggles it', async () => {
    const withGroup = { ...progress, items: progress.items.map(x => (x.id === 1 ? { ...x, isCostBearing: false } : x)) };
    const spy = mockApi({ '/api/projects/7/wbs/1/cost-bearing': withGroup, '/api/projects/7/wbs': withGroup, '/api/projects/7/progress': paged([]) });
    mount(<ProjectProgressCard projectId={7} editable />);
    expect(await screen.findByText('Không nhận chi phí')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Cho 01 nhận chi phí' }));
    await waitFor(() => expect(spy.mock.calls.some(([i, init]) => String(i).includes('/wbs/1/cost-bearing') && init?.body === JSON.stringify({ isCostBearing: true }))).toBe(true));
    expect(screen.getByRole('button', { name: 'Đặt 01.01 không nhận chi phí (nhóm)' })).toBeInTheDocument();
  });

  it('edits the company code pattern with a live example', async () => {
    const spy = mockApi({ '/api/wbs-templates/settings': { codePattern: null, updatedAt: null, updatedByName: null, rowVersion: null } });
    mount(<WbsSettingsDialog onClose={() => {}} />);
    const input = await screen.findByLabelText('Mẫu mã');
    fireEvent.change(input, { target: { value: '{PROJECT}-{L1}' } });
    expect(screen.getByText('DA001-01')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(spy.mock.calls.some(([i, init]) => String(i).includes('/wbs-templates/settings') && init?.method === 'PUT'
      && init.body === JSON.stringify({ codePattern: '{PROJECT}-{L1}', rowVersion: null }))).toBe(true));
  });

  it('shows only the read-only tools without the WBS permission', async () => {
    useAuth.setState({ me: me([]), status: 'authenticated' });
    mockApi({ '/api/projects/7/wbs': progress, '/api/projects/7/progress': paged([]) });
    mount(<ProjectProgressCard projectId={7} editable />);
    const toolbar = await screen.findByRole('toolbar', { name: 'Công cụ lập WBS' });
    expect(toolbar).toHaveTextContent('Xuất Excel');
    expect(toolbar).not.toHaveTextContent('Sao chép');
    expect(toolbar).not.toHaveTextContent('Nhập Excel');
    expect(screen.queryByRole('button', { name: /Ngừng sử dụng/ })).not.toBeInTheDocument();
  });

  it('previews an Excel import and lists the row errors before anything is written', async () => {
    const fetch = mockApi({ '/wbs/import': { applied: false, created: 2, updated: 1, unchanged: 0, errors: [{ row: 4, message: 'Mã cha X không có trong dự án hoặc trong tệp.' }], progress: null } });
    mount(<WbsImportDialog projectId={7} onClose={() => {}} />);
    const file = new File(['x'], 'wbs.xlsx');
    fireEvent.change(screen.getByLabelText(/Tệp/), { target: { files: [file] } });
    fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra tệp' }));
    expect(await screen.findByText(/Dòng 4: Mã cha X/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ghi vào WBS' })).not.toBeInTheDocument();
    const body = fetch.mock.calls[0][1]?.body as FormData;
    expect(body.get('apply')).toBe('false');
  });

  it('compares a baseline with the current WBS', async () => {
    const node = { id: 3, parentId: 1, wbsCode: '01.02', wbsName: 'Bê tông móng', nodeType: null, description: null, level: 2, sortOrder: 20, plannedStart: null, plannedEnd: null, weight: 1, progressPercent: 0, status: 'ACTIVE', isMilestone: false };
    const baseline = { id: 11, baselineNo: 1, baselineName: 'Kế hoạch ký HĐ', note: null, itemCount: 4, progressPercent: 0, createdAt: '2026-12-01T02:00:00Z', createdByName: 'PM', status: 'APPROVED', isCurrent: true, workflowInstanceId: null, submittedAt: null, approvedAt: null };
    const cmp: WbsCompareResult = { baseline, added: 1, removed: 0, changed: 1, lines: [
      { wbsItemId: 3, wbsCode: '01.02', wbsName: 'Bê tông móng M300', change: 'CHANGED', fields: ['wbsName'], baseline: node, current: { ...node, wbsName: 'Bê tông móng M300' } },
      { wbsItemId: 6, wbsCode: '03', wbsName: 'Hoàn thiện', change: 'ADDED', fields: [], baseline: null, current: { ...node, id: 6, wbsCode: '03', wbsName: 'Hoàn thiện' } },
      { wbsItemId: 2, wbsCode: '01.01', wbsName: 'Đào đất', change: 'SAME', fields: [], baseline: node, current: node },
    ] };
    mockApi({ '/compare': cmp, '/wbs/baselines': [baseline] });
    mount(<WbsBaselinesDialog projectId={7} canManage onClose={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: 'So sánh với hiện tại' }));
    expect(await screen.findByText('tên: “Bê tông móng” → “Bê tông móng M300”')).toBeInTheDocument();
    expect(screen.getByText('Thêm mới')).toBeInTheDocument();
    expect(screen.queryByText('Không đổi')).not.toBeInTheDocument();
    fireEvent.click(screen.getByLabelText('Hiện cả hạng mục không đổi'));
    await waitFor(() => expect(screen.getByText('Không đổi')).toBeInTheDocument());
  });
});
