import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { RecordTasksPanel } from '../modules/work/RecordTasksPanel';
import { TaskLinksTab } from '../modules/work/TaskLinksTab';
import { workLinkApi } from '../services/workLinkApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { RecordTasksView, TaskDetail, TaskLinksView } from '../types/work';

// Work Management phase 6 (V089): task ↔ construction record links.
const me = (permissions: string[]): Me => ({ userId: 7, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const detail = { task: { id: 1, projectId: 3 } } as unknown as TaskDetail;
const links = (o: Partial<TaskLinksView> = {}): TaskLinksView => ({
  taskId: 1, projectId: 3, canEdit: true, proposal: null,
  links: [
    { id: 11, entityName: 'ops.FieldIssue', entityLabel: 'Sự cố hiện trường', entityId: 5, linkKind: 'SOURCE', visible: true, exists: true, code: 'SC-0001', title: 'Nứt dầm',
      status: 'OPEN', statusLabel: 'Mới', dueDate: null, createdByName: 'U', createdAt: '2026-12-01T00:00:00Z' },
    { id: 12, entityName: 'pur.PurchaseRequest', entityLabel: 'Đề nghị mua hàng', entityId: 6, linkKind: 'RELATED', visible: false, exists: true, code: null, title: null,
      status: null, statusLabel: null, dueDate: null, createdByName: 'U', createdAt: '2026-12-01T00:00:00Z' },
    { id: 13, entityName: 'ops.ProgressEntry', entityLabel: 'Báo cáo tiến độ', entityId: 7, linkKind: 'PROGRESS', visible: true, exists: true, code: 'TD-7', title: 'Móng',
      status: 'SUBMITTED', statusLabel: 'Chờ xác nhận', dueDate: null, createdByName: 'U', createdAt: '2026-12-01T00:00:00Z' },
  ],
  ...o,
});
const record = (o: Partial<RecordTasksView> = {}): RecordTasksView => ({
  entityName: 'ops.FieldIssue', entityLabel: 'Sự cố hiện trường', entityId: 5, projectId: 3, code: 'SC-0001', title: 'Nứt dầm', status: 'OPEN', statusLabel: 'Mới',
  canCreate: true, createBlockedReason: null, tasks: [],
  draft: { projectId: 3, title: 'Khắc phục sự cố SC-0001: Nứt dầm', description: null, priority: 'HIGH', assigneeUserId: null, wbsItemId: 4, dueDate: '2026-12-30' },
  ...o,
});

afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

describe('task links tab', () => {
  it('hides records the user may not see and protects progress links', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workLinkApi, 'links').mockResolvedValue(links());
    vi.spyOn(workLinkApi, 'types').mockResolvedValue([]);
    mount(<TaskLinksTab d={detail} />);
    expect(await screen.findByText('Nứt dầm')).toBeInTheDocument();
    expect(screen.getByText('Bạn không có quyền xem bản ghi này.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Bỏ liên kết SC-0001' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Bỏ liên kết TD-7' })).not.toBeInTheDocument();
    expect(await screen.findByText('Bạn chưa có quyền xem loại bản ghi nào để liên kết.')).toBeInTheDocument();
  });

  it('searches the chosen record type and links a candidate', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workLinkApi, 'links').mockResolvedValue(links({ links: [] }));
    vi.spyOn(workLinkApi, 'types').mockResolvedValue([
      { entityName: 'ops.FieldIssue', label: 'Sự cố hiện trường', canView: true, canCreateFrom: true, followUpStatuses: ['OPEN'], statusLabels: {} },
      { entityName: 'pur.PurchaseRequest', label: 'Đề nghị mua hàng', canView: false, canCreateFrom: true, followUpStatuses: [], statusLabels: {} },
    ]);
    const cand = vi.spyOn(workLinkApi, 'candidates').mockResolvedValue([
      { entityId: 5, code: 'SC-0001', title: 'Nứt dầm', status: 'OPEN', statusLabel: 'Mới', dueDate: null, linked: false },
    ]);
    const add = vi.spyOn(workLinkApi, 'addLink').mockResolvedValue(links());
    mount(<TaskLinksTab d={detail} />);
    expect(await screen.findByText('Chưa liên kết bản ghi nào.')).toBeInTheDocument();
    const type = await screen.findByLabelText('Loại bản ghi');
    expect(Array.from((type as HTMLSelectElement).options).map(o => o.value)).toEqual(['ops.FieldIssue']);
    fireEvent.change(screen.getByLabelText('Tìm theo số / nội dung (trong dự án của công việc)'), { target: { value: 'nứt' } });
    fireEvent.click(screen.getByRole('button', { name: 'Tìm' }));
    await waitFor(() => expect(cand).toHaveBeenCalledWith(1, 'ops.FieldIssue', 'nứt'));
    fireEvent.click(await screen.findByRole('button', { name: 'Liên kết SC-0001' }));
    await waitFor(() => expect(add).toHaveBeenCalledWith(1, 'ops.FieldIssue', 5));
  });

  it('proposes progress only through a report and rejects an invalid percent', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workLinkApi, 'links').mockResolvedValue(links({
      links: [], canEdit: false,
      proposal: { wbsItemId: 4, wbsCode: '1.1', wbsName: 'Móng', isLeaf: true, taskCount: 2, doneCount: 2, verifiedPercent: 0, hasPendingEntry: false, ready: true, reason: null, canPropose: true, rule: 'ALL_LINKED_TASKS_DONE' },
    }));
    const propose = vi.spyOn(workLinkApi, 'propose').mockResolvedValue({ entry: { status: 'SUBMITTED' } as never, linkedTaskIds: [1] });
    mount(<TaskLinksTab d={detail} />);
    const pct = await screen.findByLabelText('Tiến độ lũy kế đề xuất (%)');
    fireEvent.change(pct, { target: { value: '120' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đề xuất cập nhật khối lượng/tiến độ' }));
    expect(await screen.findByText('Tiến độ đề xuất phải lớn hơn 0 và không quá 100%.')).toBeInTheDocument();
    expect(propose).not.toHaveBeenCalled();
    fireEvent.change(pct, { target: { value: '100' } });
    fireEvent.click(screen.getByRole('button', { name: 'Đề xuất cập nhật khối lượng/tiến độ' }));
    await waitFor(() => expect(propose).toHaveBeenCalledWith({ projectId: 3, wbsItemId: 4, entryDate: null, progressPercent: 100, note: null, submit: true }));
  });
});

describe('record tasks panel', () => {
  it('renders nothing without task permission', () => {
    useAuth.setState({ me: me([]) });
    const spy = vi.spyOn(workLinkApi, 'recordTasks');
    mount(<RecordTasksPanel entityName="ops.FieldIssue" entityId={5} />);
    expect(screen.queryByText('Công việc liên quan')).not.toBeInTheDocument();
    expect(spy).not.toHaveBeenCalled();
  });

  it('creates a prefilled follow-up task and reuses one request id per dialog', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workLinkApi, 'recordTasks').mockResolvedValue(record());
    const create = vi.spyOn(workLinkApi, 'createFromRecord').mockRejectedValueOnce(new Error('mạng lỗi'))
      .mockResolvedValue({ task: { taskNo: 'CV-2026-00009' } } as unknown as TaskDetail);
    mount(<RecordTasksPanel entityName="ops.FieldIssue" entityId={5} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo công việc' }));
    expect(screen.getByLabelText(/Tên công việc/)).toHaveValue('Khắc phục sự cố SC-0001: Nứt dầm');
    expect(screen.getByLabelText('Hạn hoàn thành')).toHaveValue('2026-12-30');
    const submit = () => fireEvent.click(screen.getAllByRole('button', { name: 'Tạo công việc' }).at(-1)!);
    submit();
    await waitFor(() => expect(create).toHaveBeenCalledTimes(1));
    submit();
    await waitFor(() => expect(create).toHaveBeenCalledTimes(2));
    const [a, b] = create.mock.calls.map(c => c[2]);
    expect(a.clientRequestId).toBe(b.clientRequestId);
    expect(a).toMatchObject({ title: 'Khắc phục sự cố SC-0001: Nứt dầm', priority: 'HIGH', wbsItemId: 4, dueDate: '2026-12-30' });
  });

  it('explains why a follow-up cannot be created', async () => {
    useAuth.setState({ me: me([P.work.view]) });
    vi.spyOn(workLinkApi, 'recordTasks').mockResolvedValue(record({ canCreate: false, draft: null, createBlockedReason: 'Sự cố đã đóng.',
      tasks: [{ taskId: 9, taskNo: 'CV-2026-00009', title: 'Khắc phục', statusCode: 'TODO', statusName: 'Cần làm', category: 'TODO', assigneeName: null, dueDate: null, progressPercent: 0, overdue: true, linkKind: 'SOURCE' }] }));
    mount(<RecordTasksPanel entityName="ops.FieldIssue" entityId={5} />);
    expect(await screen.findByRole('link', { name: 'CV-2026-00009' })).toHaveAttribute('href', '/work-management?task=9');
    expect(screen.getByText('Sự cố đã đóng.')).toBeInTheDocument();
    expect(screen.getByText('Quá hạn')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Tạo công việc' })).not.toBeInTheDocument();
  });
});
