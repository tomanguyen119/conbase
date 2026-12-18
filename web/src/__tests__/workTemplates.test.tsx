import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { between, depths, describe as describeRule, itemProblems, subtreeEnd, upcoming, vnToday, type RuleShape } from '../modules/work/recurrence';
import { TemplatesView } from '../modules/work/TemplatesView';
import { RecurrenceView, ruleProblems } from '../modules/work/RecurrenceView';
import { workTemplatesApi } from '../services/workTemplatesApi';
import type { TaskRecurrenceDto, TaskTemplateDetail, TaskTemplateItemInput } from '../types/workTemplates';

const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const rule = (o: Partial<RuleShape>): RuleShape => ({ frequency: 'DAILY', intervalCount: 1, weekDays: null, monthDay: null, startDate: '2026-01-01', endDate: null, ...o });
const row = (key: string, parentKey: string | null, o: Partial<TaskTemplateItemInput> = {}): TaskTemplateItemInput => ({
  key, parentKey, title: key, description: null, priority: 'MEDIUM', estimatedHours: null, startOffsetDays: 0, dueOffsetDays: 1, requiresApproval: false, checklist: [], ...o,
});
afterEach(() => vi.restoreAllMocks());

describe('recurrence dates (same rules as the server)', () => {
  it('daily every N days from the start, inside the window and before the end', () => {
    expect(between(rule({ intervalCount: 3 }), '2026-01-05', '2026-01-15')).toEqual(['2026-01-07', '2026-01-10', '2026-01-13']);
    expect(between(rule({ endDate: '2026-01-03' }), '2026-01-01', '2026-01-10')).toEqual(['2026-01-01', '2026-01-02', '2026-01-03']);
  });
  it('weekly on chosen weekdays every other week, counted from the start week', () => {
    // 2026-01-05 is a Monday; Monday (1) + Thursday (8), every 2 weeks
    expect(between(rule({ frequency: 'WEEKLY', intervalCount: 2, weekDays: 1 | 8, startDate: '2026-01-05' }), '2026-01-01', '2026-01-31'))
      .toEqual(['2026-01-05', '2026-01-08', '2026-01-19', '2026-01-22']);
  });
  it('monthly on day 31 falls back to the last day of shorter months (leap year too)', () => {
    expect(between(rule({ frequency: 'MONTHLY', monthDay: 31, startDate: '2028-01-01' }), '2028-01-01', '2028-04-30'))
      .toEqual(['2028-01-31', '2028-02-29', '2028-03-31', '2028-04-30']);
    expect(upcoming(rule({ frequency: 'MONTHLY', monthDay: 15, intervalCount: 3, startDate: '2026-01-20' }), '2026-01-20', 2)).toEqual(['2026-04-15', '2026-07-15']);
  });
  it('describes the schedule in words and uses the Vietnam date', () => {
    expect(describeRule({ frequency: 'WEEKLY', intervalCount: 1, weekDays: 1 | 4, monthDay: null })).toBe('Hằng tuần vào T2, T4');
    expect(describeRule({ frequency: 'MONTHLY', intervalCount: 2, weekDays: null, monthDay: 31 })).toContain('ngày cuối tháng');
    expect(vnToday(new Date('2026-12-17T17:30:00Z'))).toBe('2026-12-18');
    expect(vnToday(new Date('2026-12-17T16:59:00Z'))).toBe('2026-12-17');
  });
});

describe('template editor helpers', () => {
  it('keeps the tree parent-first and finds subtrees', () => {
    const items = [row('a', null), row('a1', 'a'), row('a1x', 'a1'), row('b', null)];
    expect(depths(items)).toEqual([0, 1, 2, 0]);
    expect(subtreeEnd(items, 0)).toBe(3);
    expect(subtreeEnd(items, 1)).toBe(3);
  });
  it('refuses what the server refuses', () => {
    expect(itemProblems([])).toMatch(/ít nhất/);
    expect(itemProblems([row('a', null, { title: ' ' })])).toMatch(/chưa có tên/);
    expect(itemProblems([row('a', null, { startOffsetDays: 5, dueOffsetDays: 2 })])).toMatch(/sau ngày bắt đầu/);
    expect(itemProblems([row('a', null, { dueOffsetDays: 4000 })])).toMatch(/3650/);
    expect(itemProblems([row('a', null), row('b', 'a')])).toBeNull();
  });
  it('validates the recurring rule form', () => {
    const f = {
      project: { id: 1, label: 'P' }, templateId: '2', ruleName: 'Họp tuần', assignee: { id: null, label: null }, frequency: 'WEEKLY' as const,
      intervalCount: '1', weekDays: 0, monthDay: '1', startDate: '2026-12-01', endDate: '2026-11-01', maxOccurrences: '0', leadDays: '7', holidayPolicy: 'KEEP' as const,
    };
    const e = ruleProblems(f, true, '2026-12-18');
    expect(Object.keys(e).sort()).toEqual(['endDate', 'maxOccurrences', 'startDate', 'weekDays']);
    expect(ruleProblems({ ...f, weekDays: 2, startDate: '2026-12-18', endDate: '', maxOccurrences: '' }, true, '2026-12-18')).toEqual({});
  });
});

const detail: TaskTemplateDetail = {
  template: { id: 4, templateName: 'Nghiệm thu', description: null, isActive: true, sourceTaskId: null, createdByName: 'A', createdAt: '2026-12-01T00:00:00Z', rowVersion: 'rv' },
  items: [
    { id: 10, parentItemId: null, title: 'Chuẩn bị hồ sơ', description: null, priority: 'HIGH', estimatedHours: 4, startOffsetDays: 0, dueOffsetDays: 2, requiresApproval: false, sortOrder: 1, depth: 0, checklist: ['Biên bản'] },
    { id: 11, parentItemId: 10, title: 'Kiểm tra hiện trường', description: null, priority: 'MEDIUM', estimatedHours: null, startOffsetDays: 3, dueOffsetDays: 3, requiresApproval: true, sortOrder: 2, depth: 1, checklist: [] },
  ],
  activeRuleCount: 0,
};

describe('template screens', () => {
  it('lists templates and previews the dates of an application', async () => {
    vi.spyOn(workTemplatesApi, 'list').mockResolvedValue([{ id: 4, templateName: 'Nghiệm thu', description: 'Quy trình nghiệm thu', isActive: true, itemCount: 2, activeRuleCount: 1, createdByName: 'A', createdAt: '', rowVersion: 'rv' }]);
    vi.spyOn(workTemplatesApi, 'get').mockResolvedValue(detail);
    mount(<TemplatesView canConfig={false} onOpen={() => {}} />);
    expect(await screen.findByText('Nghiệm thu')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Thêm mẫu/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Sửa mẫu/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Áp dụng mẫu Nghiệm thu' }));
    const dialog = await screen.findByRole('dialog');
    await within(dialog).findByText('Kiểm tra hiện trường');
    fireEvent.change(within(dialog).getByLabelText(/Ngày bắt đầu/), { target: { value: '2026-12-28' } });
    expect(within(dialog).getAllByText('31/12/2026').length).toBe(2);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Tạo công việc' }));
    expect(await within(dialog).findByText('Chọn dự án và ngày bắt đầu.')).toBeTruthy();
  });
  it('edits a template as a tree and refuses an untitled task before sending', async () => {
    vi.spyOn(workTemplatesApi, 'list').mockResolvedValue([]);
    const create = vi.spyOn(workTemplatesApi, 'create').mockResolvedValue(detail);
    mount(<TemplatesView canConfig onOpen={() => {}} />);
    fireEvent.click(await screen.findByRole('button', { name: /Thêm mẫu/ }));
    const dialog = await screen.findByRole('dialog');
    fireEvent.change(within(dialog).getByLabelText(/Tên mẫu/), { target: { value: 'Bàn giao' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Thêm việc con' }));
    expect(within(dialog).getAllByLabelText(/Tên công việc/).length).toBe(2);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu mẫu' }));
    expect(await within(dialog).findByText(/chưa có tên/)).toBeTruthy();
    expect(create).not.toHaveBeenCalled();
    const names = within(dialog).getAllByLabelText(/Tên công việc/);
    fireEvent.change(names[0], { target: { value: 'Kiểm tra' } });
    fireEvent.change(names[1], { target: { value: 'Chụp ảnh' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Lưu mẫu' }));
    await waitFor(() => expect(create).toHaveBeenCalled());
    const input = create.mock.calls[0][0];
    expect(input.items.map(i => i.title)).toEqual(['Kiểm tra', 'Chụp ảnh']);
    expect(input.items[1].parentKey).toBe(input.items[0].key);
  });
  it('shows recurring rules with their schedule in words and hides actions without permission', async () => {
    const r: TaskRecurrenceDto = {
      id: 1, projectId: 3, projectCode: 'DA-01', projectName: 'Nhà xưởng', templateId: 4, templateName: 'Nghiệm thu', templateActive: true, ruleName: 'Kiểm tra an toàn',
      assigneeUserId: null, assigneeName: null, frequency: 'WEEKLY', intervalCount: 1, weekDays: 1, monthDay: null, startDate: '2026-12-21', endDate: null,
      maxOccurrences: null, leadDays: 7, status: 'PAUSED', generatedCount: 2, lastOccurrenceDate: null, lastRunAt: null, lastRunNote: 'Dự án đang tạm dừng',
      createdByName: 'A', createdAt: '', rowVersion: 'rv', nextOccurrence: null, holidayPolicy: 'KEEP',
    };
    vi.spyOn(workTemplatesApi, 'rules').mockResolvedValue([r]);
    mount(<RecurrenceView canManage={false} onOpen={() => {}} />);
    expect(await screen.findByText('Kiểm tra an toàn')).toBeTruthy();
    expect(screen.getByText('Tạm dừng')).toBeTruthy();
    expect(screen.getByText(/Hằng tuần vào T2/)).toBeTruthy();
    expect(screen.getByText(/Dự án đang tạm dừng/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Tiếp tục/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Thêm lịch lặp/ })).toBeNull();
  });
});
