import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { StudioDashboardListPage } from '../pages/studio/StudioDashboardPages';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { DashboardTemplateDto } from '../types/studio';

// D6-05 (06_PROJECT_RESOURCES.md §4): a role template can be created and assigned to its audience role in one step.

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const tpl: DashboardTemplateDto = {
  code: 'QS', name: 'Dự toán – khối lượng (QS)', description: 'Giá trị hợp đồng…', audienceRoleCode: 'QS', audience: 'Dự toán – QS',
  widgets: [{ title: 'Hợp đồng và ngân sách', type: 'KPI', available: true, reason: null }],
};

describe('role dashboard templates', () => {
  afterEach(() => vi.restoreAllMocks());
  it('sends the audience-role assignment when the box is ticked', async () => {
    useAuth.setState({ me: me(['rpt.dashboard.manage', 'rpt.report.view']) });
    const bodies: unknown[] = [];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
      const url = String(input instanceof Request ? input.url : input);
      let data: unknown = { items: [], page: 1, pageSize: 20, total: 0 };
      if (url.includes('/api/studio/dashboards/templates')) data = [tpl];
      if (url.includes('/from-template')) {
        bodies.push(JSON.parse(String(init?.body)));
        data = { dashboard: { id: 42 }, omitted: [], assignedRoleCode: 'QS', roleNotes: ['Vai trò QS chưa có quyền xem báo cáo (rpt.report.view)'] };
      }
      return new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });
    });
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(<QueryClientProvider client={qc}><MemoryRouter><StudioDashboardListPage /></MemoryRouter></QueryClientProvider>);
    fireEvent.click(await screen.findByRole('button', { name: 'Tạo từ mẫu' }));
    fireEvent.click(await screen.findByLabelText('Gán cho vai trò QS'));
    fireEvent.click(screen.getByRole('button', { name: 'Tạo từ mẫu này' }));
    await waitFor(() => expect(bodies).toEqual([{ templateCode: 'QS', assignToAudienceRole: true }]));
  });
});
