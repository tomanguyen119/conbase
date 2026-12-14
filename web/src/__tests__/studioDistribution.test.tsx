import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ExportDialog } from '../modules/studio/ExportDialog';
import { StudioExportsPage, StudioSchedulesPage } from '../pages/studio/StudioDistributionPages';
import { emptySchedule, frequencyText, scheduleErrors } from '../modules/studio/distribution';
import { studioApi } from '../services/studioApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ExportJobDto, ScheduleDto } from '../types/studio';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });

const job = (over: Partial<ExportJobDto> = {}): ExportJobDto => ({
  id: 41, reportId: 5, reportName: 'Chi phí dự án', reportVersion: 2, format: 'PDF', status: 'QUEUED', message: null, fileName: null, fileSize: null, deniedSections: 0,
  scheduleId: null, scheduleName: null, createdAt: '2026-12-01T01:00:00Z', finishedAt: null, expiresAt: null, canDownload: false, ...over,
});

const schedule = (over: Partial<ScheduleDto> = {}): ScheduleDto => ({
  id: 9, reportId: 5, reportName: 'Chi phí dự án', scheduleName: 'Gửi thứ Hai', format: 'XLSX', templateId: null, templateName: null, parameters: null,
  frequency: 'WEEKLY', timeOfDay: '07:30', dayOfWeek: 1, dayOfMonth: null, deliverEmail: true, isActive: true, nextRunAt: '2026-12-14T00:30:00Z', lastRunAt: null,
  lastStatus: 'PARTIAL', recipients: [{ userId: 3, fullName: 'Trần Thị Bình', email: 'b@x.vn' }], ownerUserId: 1, ownerName: 'U', rowVersion: 'AAA=', ...over,
});

function wrap(ui: React.ReactNode, path = '/') {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}><Routes><Route path="*" element={ui} /></Routes></MemoryRouter></QueryClientProvider>);
}

afterEach(() => vi.restoreAllMocks());

describe('schedule helpers', () => {
  it('describes the schedule in Vietnamese and checks what is missing', () => {
    expect(frequencyText({ frequency: 'WEEKLY', timeOfDay: '07:30', dayOfWeek: 7, dayOfMonth: null })).toBe('Chủ nhật hằng tuần lúc 07:30');
    expect(frequencyText({ frequency: 'MONTHLY', timeOfDay: '18:00', dayOfWeek: null, dayOfMonth: 28 })).toBe('Ngày 28 hằng tháng lúc 18:00');
    const e = scheduleErrors({ ...emptySchedule(5), format: 'XLSX_TEMPLATE', timeOfDay: '25:00' });
    expect(Object.keys(e).sort()).toEqual(['recipientUserIds', 'scheduleName', 'templateId', 'timeOfDay']);
    expect(scheduleErrors({ ...emptySchedule(5), scheduleName: 'x', recipientUserIds: [3] })).toEqual({});
  });
});

describe('export dialog', () => {
  it('requests the file with the current parameters, follows it and offers the download only when done', async () => {
    useAuth.setState({ me: me([P.rpt.view]) });
    const request = vi.spyOn(studioApi, 'requestExport').mockResolvedValue(job());
    vi.spyOn(studioApi, 'exportJob').mockResolvedValue(job({ status: 'DONE', fileName: 'Chi_phi.pdf', fileSize: 2048, canDownload: true, message: '1 phần không có quyền xem được để trống.' }));
    const download = vi.spyOn(studioApi, 'downloadExport').mockResolvedValue(undefined);
    wrap(<ExportDialog open onClose={() => {}} reportId={5} parameters={{ KY: { value: '2026-11' } }} canUseTemplates={false} />);
    // a view-only user is not offered the template format
    expect(screen.queryByLabelText(/Excel theo mẫu/)).toBeNull();
    fireEvent.click(screen.getByLabelText(/PDF/));
    fireEvent.click(screen.getByRole('button', { name: 'Lập tệp' }));
    await waitFor(() => expect(request).toHaveBeenCalledWith(5, { format: 'PDF', parameters: { KY: { value: '2026-11' } }, templateId: null }));
    const status = await screen.findByRole('status');
    await waitFor(() => expect(within(status).getByText('Hoàn tất')).toBeTruthy());
    expect(within(status).getByText(/để trống/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Tải tệp' }));
    await waitFor(() => expect(download).toHaveBeenCalled());
  });

  it('needs one of the user’s Excel templates for the template format', async () => {
    useAuth.setState({ me: me([P.rpt.manage]) });
    vi.spyOn(studioApi, 'templates').mockResolvedValue([
      { id: 7, fileName: 'Mẫu chi phí.xlsx', sourceKind: 'EXCEL', status: 'ANALYZED', blockCount: 3, createdAt: '2026-12-01T00:00:00Z' },
      { id: 8, fileName: 'Ảnh.png', sourceKind: 'IMAGE', status: 'ANALYZED', blockCount: 1, createdAt: '2026-12-01T00:00:00Z' },
    ] as never);
    const request = vi.spyOn(studioApi, 'requestExport').mockResolvedValue(job({ format: 'XLSX_TEMPLATE' }));
    vi.spyOn(studioApi, 'exportJob').mockResolvedValue(job({ format: 'XLSX_TEMPLATE', status: 'RUNNING' }));
    wrap(<ExportDialog open onClose={() => {}} reportId={5} parameters={{}} canUseTemplates />);
    fireEvent.click(screen.getByLabelText(/Excel theo mẫu/));
    fireEvent.click(screen.getByRole('button', { name: 'Lập tệp' }));
    expect(screen.getByText('Chọn mẫu Excel để điền số liệu.')).toBeTruthy();
    expect(request).not.toHaveBeenCalled();
    const select = await screen.findByLabelText(/Mẫu Excel/) as HTMLSelectElement;
    await waitFor(() => expect(Array.from(select.options).map(o => o.textContent)).toEqual(['— Chọn mẫu —', 'Mẫu chi phí.xlsx'])); // pictures cannot be filled
    fireEvent.change(select, { target: { value: '7' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lập tệp' }));
    await waitFor(() => expect(request).toHaveBeenCalledWith(5, { format: 'XLSX_TEMPLATE', parameters: {}, templateId: 7 }));
    expect(await screen.findByText('Đang lập tệp…')).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Tải tệp' }) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe('distribution pages', () => {
  it('lists my files with their status; only finished files can be downloaded', async () => {
    useAuth.setState({ me: me([P.rpt.view]) });
    vi.spyOn(studioApi, 'exports').mockResolvedValue([
      job({ id: 1, status: 'DONE', format: 'XLSX', fileName: 'a.xlsx', fileSize: 4096, canDownload: true, scheduleName: 'Gửi thứ Hai', scheduleId: 9, expiresAt: '2027-01-01T00:00:00Z' }),
      job({ id: 2, status: 'DENIED', message: 'Báo cáo không còn được chia sẻ với người nhận (hoặc đã bị xóa).' }),
    ]);
    wrap(<StudioExportsPage />);
    expect((await screen.findAllByText('Không đủ quyền')).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/không còn được chia sẻ/).length).toBeGreaterThan(0);
    expect(screen.getAllByRole('button', { name: /Tải/ }).length).toBeGreaterThan(0);
  });

  it('creates a schedule with recipients picked from the company users and shows the run history', async () => {
    useAuth.setState({ me: me([P.rpt.manage]) });
    vi.spyOn(studioApi, 'schedules').mockResolvedValue([schedule()]);
    vi.spyOn(studioApi, 'reports').mockResolvedValue({ items: [{ id: 5, reportName: 'Chi phí dự án' }] as never, page: 1, pageSize: 200, total: 1 });
    vi.spyOn(studioApi, 'templates').mockResolvedValue([]);
    vi.spyOn(studioApi, 'recipients').mockResolvedValue([{ userId: 3, fullName: 'Trần Thị Bình', email: 'b@x.vn', userName: 'binh' }]);
    const create = vi.spyOn(studioApi, 'createSchedule').mockResolvedValue(schedule({ id: 10 }));
    vi.spyOn(studioApi, 'scheduleRuns').mockResolvedValue([{
      id: 1, triggerKind: 'SCHEDULE', status: 'PARTIAL', delivered: 1, denied: 1, failed: 0, startedAt: '2026-12-08T00:30:00Z', finishedAt: '2026-12-08T00:31:00Z',
      jobs: [
        { jobId: 1, userId: 3, fullName: 'Trần Thị Bình', status: 'DONE', message: null, deniedSections: 0 },
        { jobId: 2, userId: 4, fullName: 'Lê Văn Cường', status: 'DENIED', message: 'Báo cáo không còn được chia sẻ với người nhận (hoặc đã bị xóa).', deniedSections: 0 },
      ],
    }]);
    wrap(<StudioSchedulesPage />, '/studio/schedules?report=5');
    // ?report= opens the dialog for that report
    const dialog = await screen.findByRole('dialog');
    await waitFor(() => expect((within(dialog).getByLabelText(/Báo cáo/) as HTMLSelectElement).value).toBe('5'));
    fireEvent.click(within(dialog).getByRole('button', { name: 'Tạo lịch' }));
    expect(within(dialog).getByText('Nhập tên lịch gửi.')).toBeTruthy();
    expect(within(dialog).getByText('Chọn ít nhất một người nhận.')).toBeTruthy();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(within(dialog).getByLabelText(/Tên lịch gửi/), { target: { value: 'Gửi BGĐ' } });
    fireEvent.click(await within(dialog).findByRole('button', { name: /Trần Thị Bình/ }));
    fireEvent.change(within(dialog).getByLabelText(/Tần suất/), { target: { value: 'MONTHLY' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Tạo lịch' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({
      reportId: 5, scheduleName: 'Gửi BGĐ', frequency: 'MONTHLY', dayOfMonth: 1, dayOfWeek: null, recipientUserIds: [3], templateId: null,
    })));

    expect((await screen.findAllByText('Thứ Hai hằng tuần lúc 07:30')).length).toBeGreaterThan(0);
    fireEvent.click(screen.getAllByRole('button', { name: 'Lịch sử gửi “Gửi thứ Hai”' })[0]);
    const runs = await screen.findByRole('list', { name: 'Các lượt gửi' });
    expect(await within(runs).findByText('Lê Văn Cường')).toBeTruthy();
    expect(within(runs).getByText(/không còn được chia sẻ/)).toBeTruthy();
  });
});
