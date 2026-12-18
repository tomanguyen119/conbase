import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ProjectAiView, TaskAiDialog, WorkAiSettingCard } from '../modules/work/WorkAiPanels';
import { workAiApi } from '../services/workAiApi';
import type { TaskDetail } from '../types/work';
import type { WorkAiDraft, WorkAiStatus } from '../types/workAi';

const status = (o: Partial<WorkAiStatus> = {}): WorkAiStatus => ({ available: true, reason: null, canUse: true, canManageSetting: false, tenantSetting: null,
  configured: true, killSwitch: false, ...o });
const task = { task: { id: 7, taskNo: 'CV-7', title: 'Đổ bê tông sàn', projectId: 3, category: 'IN_PROGRESS' }, can: { canEdit: true, canWork: true, canComment: true, canApprove: false } } as unknown as TaskDetail;
const draft = (o: Partial<WorkAiDraft>): WorkAiDraft => ({
  id: 11, draftType: 'TASK_BREAKDOWN', projectId: 3, taskId: 7, sourceLabel: 'CV-7 – Đổ bê tông sàn', promptVersion: 'breakdown/1', status: 'DRAFT', facts: {},
  sources: [{ kind: 'TASK', id: 7, code: 'CV-7', label: 'Đổ bê tông sàn' }], output: {}, warnings: [], model: 'm', createdAt: '2026-12-18T01:00:00Z',
  createdByName: 'U', appliedByName: null, appliedAt: null, applied: null, discardedAt: null, expired: false, rowVersion: 'rv1', ...o,
});
const mount = (ui: React.ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); });

describe('work AI drafts', () => {
  it('generates a breakdown draft, applies only the kept and edited items after an explicit confirmation', async () => {
    vi.spyOn(workAiApi, 'breakdown').mockResolvedValue(draft({
      output: { subtasks: [{ title: 'Lắp cốp pha', description: null, estimatedHours: 8 }, { title: 'Đổ bê tông', description: 'Mác 300', estimatedHours: 6 }],
        checklist: ['Nghiệm thu cốt thép'], notes: 'Một tổ đội', subtasksAllowed: true },
      warnings: ['Đã bỏ 1 mục AI đề xuất không hợp lệ hoặc ngoài phạm vi (giao người, đổi trạng thái, thiếu tên, giờ không hợp lệ…).'],
    }));
    const apply = vi.spyOn(workAiApi, 'apply').mockResolvedValue(draft({ status: 'APPLIED', appliedByName: 'U', appliedAt: '2026-12-18T02:00:00Z',
      output: { subtasks: [], checklist: [], notes: null, subtasksAllowed: true } }));
    const onApplied = vi.fn();
    mount(<TaskAiDialog task={task} kind="breakdown" onClose={() => {}} onApplied={onApplied} />);
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bản nháp' }));
    expect(await screen.findByText(/chưa có gì thay đổi/)).toBeInTheDocument();
    expect(screen.getByText(/Đã bỏ 1 mục AI đề xuất/)).toBeInTheDocument();
    expect(screen.getByText(/AI không bao giờ giao việc/)).toBeInTheDocument();

    const applyBtn = screen.getByRole('button', { name: /Áp dụng 2 công việc con, 1 mục kiểm tra/ });
    expect(applyBtn).toBeDisabled();                                    // nothing without the confirmation
    fireEvent.click(screen.getByLabelText('Tạo công việc con 2'));       // drop the second subtask
    fireEvent.change(screen.getAllByLabelText(/Tên công việc con/)[0], { target: { value: 'Lắp cốp pha sàn' } });
    fireEvent.click(screen.getByLabelText(/Tôi đã kiểm tra nội dung/));
    fireEvent.click(screen.getByRole('button', { name: /Áp dụng 1 công việc con, 1 mục kiểm tra/ }));
    await waitFor(() => expect(apply).toHaveBeenCalledWith(11, {
      confirm: true, rowVersion: 'rv1', checklist: ['Nghiệm thu cốt thép'],
      subtasks: [{ title: 'Lắp cốp pha sàn', description: null, estimatedHours: 8, priority: 'MEDIUM' }],
    }));
    expect(onApplied).toHaveBeenCalled();
    expect(await screen.findByText(/Đã áp dụng bởi U/)).toBeInTheDocument();
  });

  it('posts an edited status update as a comment and shows server errors', async () => {
    vi.spyOn(workAiApi, 'statusUpdate').mockRejectedValueOnce(new Error('AI chưa tạo được bản nháp hợp lệ'))
      .mockResolvedValueOnce(draft({ draftType: 'STATUS_UPDATE', output: { text: 'Đạt 40%, chờ vật tư.' } }));
    const apply = vi.spyOn(workAiApi, 'apply').mockResolvedValue(draft({ draftType: 'STATUS_UPDATE', status: 'APPLIED', output: { text: 'x' }, applied: { text: 'Đạt 40%.' } }));
    mount(<TaskAiDialog task={task} kind="status" onClose={() => {}} onApplied={() => {}} />);
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bản nháp' }));
    expect(await screen.findByText(/AI chưa tạo được bản nháp hợp lệ/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Tạo bản nháp' }));
    const box = await screen.findByLabelText('Nội dung cập nhật');
    expect(box).toHaveValue('Đạt 40%, chờ vật tư.');
    fireEvent.change(box, { target: { value: 'Đạt 40%.' } });
    fireEvent.click(screen.getByLabelText(/Tôi đã kiểm tra nội dung/));
    fireEvent.click(screen.getByRole('button', { name: 'Đăng thành bình luận' }));
    await waitFor(() => expect(apply).toHaveBeenCalledWith(11, { confirm: true, rowVersion: 'rv1', text: 'Đạt 40%.' }));
  });

  it('shows the weekly report facts from the server next to the editable prose, with sources', async () => {
    vi.spyOn(workAiApi, 'status').mockResolvedValue(status());
    vi.spyOn(workAiApi, 'drafts').mockResolvedValue([]);
    const facts = {
      project: 'DA-01', today: '2026-12-18', weekFrom: '2026-12-12', weekTo: '2026-12-18', plannedFinish: '2027-02-01', forecastFinish: '2027-02-10', listTruncated: false,
      counts: { tasks: 9, open: 6, completedThisWeek: 2, overdue: 1, criticalOpen: 3, forecastLate: 1 },
      overdueTasks: [{ code: 'CV-1', title: 'Đào móng', status: 'Đang làm', dueDate: '2026-12-16', daysOverdue: 2, progressPercent: 60 }],
      criticalTasks: [], forecastLateTasks: [], completedThisWeek: [], upcomingMilestones: [{ code: null, title: 'Bàn giao móng', status: 'PLANNED', kind: 'PROJECT_MILESTONE', date: '2027-01-05' }],
    };
    const d = draft({ id: 21, draftType: 'WEEKLY_REPORT', taskId: null, facts, output: { summary: 'Một việc quá hạn.', risks: ['CV-1 trễ.'], nextSteps: [] },
      sources: [{ kind: 'TASK', id: 1, code: 'CV-1', label: 'Đào móng' }] });
    vi.spyOn(workAiApi, 'weeklyReport').mockResolvedValue(d);
    vi.spyOn(workAiApi, 'draft').mockResolvedValue(d);
    mount(<ProjectAiView projectId={3} canManage={false} />);
    expect(screen.queryByRole('button', { name: 'Rà soát kế hoạch' })).toBeNull();   // only task managers may ask for a review
    fireEvent.click(await screen.findByRole('button', { name: 'Soạn báo cáo tuần' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByText('Quá hạn', { selector: 'p' })).toBeInTheDocument();
    expect(within(dialog).getByText(/CV-1 – Đào móng: hạn 16\/12\/2026, trễ 2 ngày/)).toBeInTheDocument();
    expect(within(dialog).getByText(/Bàn giao móng/)).toBeInTheDocument();
    expect(within(dialog).getByLabelText(/Lời văn báo cáo/)).toHaveValue('Một việc quá hạn.\n\nRủi ro:\n- CV-1 trễ.');
    expect(within(dialog).getByText('Nguồn dữ liệu (1)')).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Lưu báo cáo đã duyệt' })).toBeDisabled();
  });

  it('explains why the assistant is unavailable and lets AI administrators switch it', async () => {
    vi.spyOn(workAiApi, 'status').mockResolvedValue(status({ available: false, reason: 'Doanh nghiệp đã tắt trợ lý AI cho Quản lý công việc.', canManageSetting: true, tenantSetting: false }));
    vi.spyOn(workAiApi, 'drafts').mockResolvedValue([]);
    const set = vi.spyOn(workAiApi, 'setSetting').mockResolvedValue(status({ canManageSetting: true, tenantSetting: null }));
    mount(<><ProjectAiView projectId={3} canManage /><WorkAiSettingCard /></>);
    expect(await screen.findByText(/Trợ lý AI chưa dùng được: Doanh nghiệp đã tắt/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Soạn báo cáo tuần' })).toBeDisabled();
    const select = screen.getByLabelText('Trạng thái');
    expect(select).toHaveValue('off');
    fireEvent.change(select, { target: { value: 'default' } });
    await waitFor(() => expect(set).toHaveBeenCalledWith(null));
  });
});
