import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApprovalDetail, DecisionDialog, ProgressGantt } from '../modules/clientportal/ClientViews';
import { ganttRange } from '../modules/clientportal/util';
import { ProjectClientPortalTab } from '../modules/clientportal/ProjectClientPortalTab';
import { AssistantSection, ClientProjectPage } from '../pages/client/ClientPages';
import { clientApi, portalAdminApi } from '../services/clientPortalApi';
import { HttpError } from '../services/http';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { ApprovalDto, ClientOverview, PortalAdminDto, ProgressDto, WbsProgressDto } from '../types/clientportal';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode, path = '/') => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter></QueryClientProvider>);
};
afterEach(() => { vi.restoreAllMocks(); });

const wbs = (o: Partial<WbsProgressDto>): WbsProgressDto => ({
  id: 1, parentId: null, wbsCode: '1', wbsName: 'Móng', level: 1, plannedStart: '2026-11-01', plannedEnd: '2026-11-30', actualStart: '2026-11-02', actualEnd: null,
  actualPercent: 40, plannedPercent: 60, state: 'DELAYED', isMilestone: false, ...o,
});
const progress: ProgressDto = {
  summary: { actualPercent: 40, plannedPercent: 60, variance: -20, delayedItems: 1, asOf: '2026-11-19' },
  items: [wbs({}), wbs({ id: 2, wbsCode: '2', wbsName: 'Thân', plannedStart: '2026-12-01', plannedEnd: '2026-12-31', actualStart: null, actualPercent: 0, plannedPercent: 0, state: 'NOT_STARTED' })],
  delayed: [wbs({})], note: 'Ghi chú tiến độ',
};

describe('Progress Gantt', () => {
  it('covers every planned and actual date plus the data date', () => {
    const r = ganttRange(progress.items, '2026-11-19')!;
    expect(r.end - r.start).toBe(61); // 1 Nov → 31 Dec inclusive
    expect(ganttRange([wbs({ plannedStart: null, plannedEnd: null, actualStart: null })])).toBeNull();
  });

  it('writes the state as text for each row and offers a table with the same numbers', () => {
    mount(<ProgressGantt progress={progress} />);
    const g = screen.getByTestId('cpt-gantt');
    expect(within(g).getByRole('img', { name: /1 Móng: kế hoạch 01\/11\/2026 – 30\/11\/2026, kế hoạch đến nay 60%, thực tế 40%, Chậm/ })).toBeInTheDocument();
    expect(within(g).getByText('Chưa bắt đầu')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Xem dạng bảng' }));
    const t = screen.getByTestId('cpt-progress-table');
    const row = within(t).getByText('Móng').closest('tr')!;
    expect(within(row).getByText('60%')).toBeInTheDocument();
    expect(within(row).getByText('40%')).toBeInTheDocument();
  });
});

describe('Investor decision', () => {
  it('needs a reason to reject and the password for every decision', async () => {
    const onSubmit = vi.fn().mockResolvedValue(undefined);
    mount(<DecisionDialog open title="PDCDT-2026-00001" onClose={() => {}} onSubmit={onSubmit} />);
    fireEvent.click(screen.getByLabelText('Từ chối'));
    fireEvent.click(screen.getByRole('button', { name: 'Từ chối' }));
    expect(await screen.findByText('Vui lòng nêu lý do / nội dung cần bổ sung.')).toBeInTheDocument();
    expect(screen.getByText('Nhập mật khẩu để xác nhận quyết định.')).toBeInTheDocument();
    expect(onSubmit).not.toHaveBeenCalled();

    fireEvent.click(screen.getByLabelText('Phê duyệt'));
    fireEvent.change(screen.getByLabelText(/Mật khẩu của bạn/), { target: { value: 'Secret#1' } });
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt' }));
    await waitFor(() => expect(onSubmit).toHaveBeenCalledWith({ action: 'APPROVE', comment: '', password: 'Secret#1' }));
  });

  it('shows a failed re-authentication and clears the password', async () => {
    const onSubmit = vi.fn().mockRejectedValue(new HttpError(422, { code: 'REAUTH_FAILED', message: 'x' }));
    mount(<DecisionDialog open title="t" onClose={() => {}} onSubmit={onSubmit} />);
    const pw = screen.getByLabelText(/Mật khẩu của bạn/) as HTMLInputElement;
    fireEvent.change(pw, { target: { value: 'wrong' } });
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Mật khẩu không đúng. Quyết định chưa được ghi nhận.');
    expect(pw.value).toBe('');
  });

  it('marks re-authenticated decisions in the history', () => {
    const a: ApprovalDto = {
      header: { id: 5, projectId: 3, approvalNo: 'PDCDT-2026-00001', requestType: 'DESIGN', title: 'Bản vẽ kiến trúc', status: 'APPROVED', round: 1, dueDate: null,
        submittedAt: '2026-11-10T08:00:00', submittedByName: 'PM', decidedAt: '2026-11-11T08:00:00', decidedByName: 'CĐT A', milestoneName: null, documents: 1 },
      description: null, decisionComment: null, milestoneId: null,
      items: [{ publicationId: 9, title: 'KT-01', documentNo: 'TL-1', versionNo: 2, fileName: 'kt.pdf', round: 1 }],
      history: [
        { id: 1, action: 'SUBMIT', round: 1, actorSide: 'CONTRACTOR', actorName: 'PM', comment: null, reauthenticated: false, createdAt: '2026-11-10T08:00:00' },
        { id: 2, action: 'APPROVE', round: 1, actorSide: 'CLIENT', actorName: 'CĐT A', comment: 'Đồng ý', reauthenticated: true, createdAt: '2026-11-11T08:00:00' },
      ],
    };
    mount(<ApprovalDetail a={a} />);
    const h = screen.getByTestId('cpt-approval-history');
    const items = within(h).getAllByRole('listitem');
    expect(within(items[1]).getByText('Đã xác thực lại')).toBeInTheDocument();
    expect(within(items[0]).queryByText('Đã xác thực lại')).toBeNull();
    expect(screen.getByText(/Phiên bản 2 · kt.pdf/)).toBeInTheDocument();
  });
});

const overview = (o: Partial<ClientOverview> = {}): ClientOverview => ({
  project: { projectId: 3, projectCode: 'P1', projectName: 'Nhà xưởng A', location: 'Bình Dương', status: 'ACTIVE', startDate: '2026-01-01', plannedEndDate: '2026-12-31',
    actualEndDate: null, accessRole: 'VIEWER', canViewFinance: false, actualPercent: 40, pendingApprovals: 0, openThreads: 0 },
  investorName: 'CĐT A', welcomeNote: null,
  sections: { progress: true, milestones: false, acceptances: false, finance: false, canComment: false, canApprove: false, canUpload: false },
  progress: progress.summary, upcomingMilestones: [], acceptancesApproved: 0, acceptancesPending: 0, latestPhotos: [], openIssues: [], pendingApprovals: [],
  finance: null, latestReport: null, openThreads: 0, disclaimer: 'Thông tin do nhà thầu công bố.', ...o,
});

describe('Client workspace', () => {
  it('shows only the sections the contractor published', async () => {
    vi.spyOn(clientApi, 'overview').mockResolvedValue(overview());
    mount(<Routes><Route path="/client/projects/:pid/:section?" element={<ClientProjectPage />} /></Routes>, '/client/projects/3');
    expect(await screen.findByTestId('cpt-kpi-actual')).toHaveTextContent('40%');
    expect(screen.getByTestId('cpt-kpi-planned')).toHaveTextContent('Chậm 20%');
    expect(screen.getByRole('tab', { name: /Tiến độ/ })).toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: /Tài chính/ })).toBeNull();
    expect(screen.queryByText('Hợp đồng & thanh toán')).toBeNull();
    expect(screen.getByText('Thông tin do nhà thầu công bố.')).toBeInTheDocument();
  });

  it('shows the finance tab when the setting and the account both allow it', async () => {
    vi.spyOn(clientApi, 'overview').mockResolvedValue(overview({
      sections: { progress: false, milestones: false, acceptances: false, finance: true, canComment: true, canApprove: true, canUpload: true },
      finance: { contractValue: 1_000_000_000, certifiedTotal: 400_000_000, receivedTotal: 300_000_000, outstandingTotal: 100_000_000, contractStatus: 'ACTIVE' }, progress: null,
    }));
    mount(<Routes><Route path="/client/projects/:pid/:section?" element={<ClientProjectPage />} /></Routes>, '/client/projects/3');
    expect(await screen.findByRole('tab', { name: /Tài chính/ })).toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: /^Tiến độ/ })).toBeNull();
    expect(screen.getByText('Hợp đồng & thanh toán')).toBeInTheDocument();
  });

  it('assistant answers with its facts and sources', async () => {
    const ask = vi.spyOn(clientApi, 'ask').mockResolvedValue({
      question: 'Hạng mục nào đang chậm?', intent: 'DELAYED', answer: 'Có 1 hạng mục chậm.', facts: ['Móng: thực tế 40% / kế hoạch 60%'], sources: ['Tiến độ đã xác nhận'], asOf: '2026-11-19',
    });
    mount(<AssistantSection pid={3} />);
    fireEvent.click(screen.getByRole('button', { name: /Hạng mục nào đang chậm\?/ }));
    const a = await screen.findByTestId('cpt-answer');
    expect(ask).toHaveBeenCalledWith(3, 'Hạng mục nào đang chậm?');
    expect(within(a).getByText('Có 1 hạng mục chậm.')).toBeInTheDocument();
    expect(within(a).getByText('Móng: thực tế 40% / kế hoạch 60%')).toBeInTheDocument();
    expect(within(a).getByText(/Nguồn: Tiến độ đã xác nhận/)).toBeInTheDocument();
  });

  it('assistant rejects an empty question without calling the server', async () => {
    const ask = vi.spyOn(clientApi, 'ask');
    mount(<AssistantSection pid={3} />);
    fireEvent.click(screen.getByRole('button', { name: 'Hỏi' }));
    expect(await screen.findByText('Nhập câu hỏi.')).toBeInTheDocument();
    expect(ask).not.toHaveBeenCalled();
  });
});

const admin = (o: Partial<PortalAdminDto> = {}): PortalAdminDto => ({
  projectId: 3, projectCode: 'P1', projectName: 'Nhà xưởng A', investorPartnerId: 7, investorName: 'CĐT A',
  setting: { isEnabled: false, showProgress: true, showMilestones: true, showAcceptances: false, showFinance: false, welcomeNote: null, updatedAt: null, updatedByName: null },
  accesses: [], organizationUsers: [], publications: 0, pendingApprovals: 0, openThreads: 0, ...o,
});

describe('Contractor tab', () => {
  it('read-only users see the setting but cannot change it or create accounts', async () => {
    useAuth.setState({ me: me([P.cpt.view]) });
    vi.spyOn(portalAdminApi, 'get').mockResolvedValue(admin());
    mount(<ProjectClientPortalTab projectId={3} />);
    expect(await screen.findByText(/Cổng chủ đầu tư của dự án đang tắt/)).toBeInTheDocument();
    expect(screen.getByLabelText('Mở cổng thông tin cho chủ đầu tư')).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Lưu cấu hình' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Tạo tài khoản' })).toBeNull();
  });

  it('creates an investor account and shows the temporary password once', async () => {
    useAuth.setState({ me: me([P.cpt.view, P.cpt.manage]) });
    vi.spyOn(portalAdminApi, 'get').mockResolvedValue(admin());
    const create = vi.spyOn(portalAdminApi, 'createUser').mockResolvedValue({
      userId: 50, userName: 'cdt.a', temporaryPassword: 'Tmp#Pass1234', access: admin().accesses[0]!,
    });
    mount(<ProjectClientPortalTab projectId={3} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo tài khoản' }));
    const dlg = await screen.findByRole('dialog');
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lưu' }));
    expect(await within(dlg).findByText('Nhập họ tên.')).toBeInTheDocument();
    expect(create).not.toHaveBeenCalled();
    fireEvent.change(within(dlg).getByLabelText(/Tên đăng nhập/), { target: { value: 'cdt.a' } });
    fireEvent.change(within(dlg).getByLabelText(/Họ tên/), { target: { value: 'Nguyễn A' } });
    fireEvent.change(within(dlg).getByLabelText(/Email/), { target: { value: 'a@cdt.vn' } });
    fireEvent.change(within(dlg).getByLabelText('Vai trò'), { target: { value: 'APPROVER' } });
    fireEvent.click(within(dlg).getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(create).toHaveBeenCalledWith(3, expect.objectContaining({ userName: 'cdt.a', fullName: 'Nguyễn A', email: 'a@cdt.vn', accessRole: 'APPROVER' })));
    expect(await screen.findByTestId('cpt-temp-password')).toHaveTextContent('Tmp#Pass1234');
  });

  it('warns when the project has no investor and offers no account creation', async () => {
    useAuth.setState({ me: me([P.cpt.view, P.cpt.manage]) });
    vi.spyOn(portalAdminApi, 'get').mockResolvedValue(admin({ investorPartnerId: null, investorName: null }));
    mount(<ProjectClientPortalTab projectId={3} />);
    expect(await screen.findByText(/Dự án chưa có chủ đầu tư/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Tạo tài khoản' })).toBeNull();
  });
});
