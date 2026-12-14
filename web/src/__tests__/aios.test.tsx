import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { KillSwitchCard } from '../pages/aios/CommandCenterPage';
import { EvalRunSummary, LevelDialog } from '../pages/aios/AiOsDetailPages';
import { levelChangeProblem, levelInfo, levels, rate, runStatus, usd } from '../modules/aios/labels';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { Me } from '../types/api';
import type { AgentDetail, CommandCenterOverview, EvalRun } from '../types/aios';

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};
const overview = (over: Partial<CommandCenterOverview> = {}): CommandCenterOverview => ({
  killSwitch: false, killSwitchReason: null, killSwitchAt: null, killSwitchByName: null, globalKillSwitch: false, activeAgents: 2, pausedAgents: 0,
  runningRuns: 0, queuedRuns: 0, waitingApproval: 1, failed24h: 0, succeeded24h: 3, pendingEvents: 0, automationRate30d: 0.75, costMonth: 0.12,
  tokensMonth: 12000, tenantCostLimit: 100, agents: [], recentRuns: [], ...over,
});
const agent = (over: Partial<AgentDetail> = {}): AgentDetail => ({
  id: 7, agentCode: 'PROCUREMENT_AGENT', agentName: 'Agent mua hàng', description: null, businessDomain: 'PROCUREMENT', status: 'ACTIVE', statusReason: null,
  executionLevel: 'PROPOSE', ownerDepartmentId: null, ownerDepartmentName: null, currentVersion: null, versions: [],
  identity: { userId: 9, userName: 'agent.procurement_agent', isLocked: false, roles: [] }, latestEval: null, autonomyGateOpen: false, rowVersion: 'AA==', createdAt: '2026-12-01T00:00:00Z', ...over,
});

describe('AI OS helpers', () => {
  it('formats rates and small USD costs', () => {
    expect(rate(null)).toBe('—');
    expect(rate(0.875)).toBe('87,5%');
    expect(rate(1)).toBe('100%');
    expect(usd(0.00084)).toBe('$0.0008');
    expect(usd(undefined)).toBe('—');
  });
  it('labels every execution level and run status', () => {
    for (const l of levels) expect(levelInfo[l].label).toBeTruthy();
    for (const s of ['QUEUED', 'RUNNING', 'WAITING_APPROVAL', 'SUCCEEDED', 'FAILED', 'CANCELLED', 'TIMED_OUT', 'ESCALATED']) expect(runStatus[s]).toBeDefined();
  });
  it('requires a reason to raise autonomy and a passing evaluation for EXECUTE', () => {
    expect(levelChangeProblem('OBSERVE', 'OBSERVE', '', true)).toMatch(/khác/);
    expect(levelChangeProblem('OBSERVE', 'PROPOSE', ' ', true)).toMatch(/lý do/);
    expect(levelChangeProblem('OBSERVE', 'PROPOSE', 'pilot', false)).toBeNull();
    expect(levelChangeProblem('PROPOSE', 'EXECUTE', 'đạt', false)).toMatch(/đánh giá/);
    expect(levelChangeProblem('PROPOSE', 'EXECUTE', 'đạt', true)).toBeNull();
    expect(levelChangeProblem('EXECUTE', 'OBSERVE', '', false)).toBeNull(); // lowering is always allowed, no reason needed
  });
});

describe('KillSwitchCard', () => {
  beforeEach(() => useAuth.setState({ me: me([P.ai.agentView, P.ai.killSwitch]) }));
  afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });

  it('stops AI only after a reason is given', async () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify({ success: true, data: overview({ killSwitch: true }) }), { status: 200 }));
    mount(<KillSwitchCard o={overview()} />);
    expect(screen.getByText('AI đang hoạt động')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Dừng khẩn cấp/ }));
    fireEvent.click(await screen.findByRole('button', { name: 'Dừng ngay' }));
    expect(await screen.findByText('Vui lòng nhập lý do.')).toBeInTheDocument();
    expect(fetchSpy).not.toHaveBeenCalled();
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Nghi lộ dữ liệu' } });
    fireEvent.click(screen.getByRole('button', { name: 'Dừng ngay' }));
    await waitFor(() => expect(fetchSpy).toHaveBeenCalled());
    const [url, init] = fetchSpy.mock.calls[0]!;
    expect(String(url)).toContain('/api/ai/os/kill-switch');
    expect(init?.method).toBe('PUT');
    expect(JSON.parse(String(init?.body))).toEqual({ enabled: true, reason: 'Nghi lộ dữ liệu' });
  });

  it('shows who stopped it and hides the switch without permission', () => {
    useAuth.setState({ me: me([P.ai.agentView]) });
    mount(<KillSwitchCard o={overview({ killSwitch: true, killSwitchReason: 'Sự cố', killSwitchByName: 'Quản trị' })} />);
    expect(screen.getByText('AI đang bị DỪNG KHẨN CẤP')).toBeInTheDocument();
    expect(screen.getByText(/Sự cố · Quản trị/)).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
  });
});

describe('LevelDialog', () => {
  afterEach(() => vi.restoreAllMocks());
  it('cannot select EXECUTE while the evaluation gate is closed', () => {
    mount(<LevelDialog agent={agent()} open onClose={() => {}} />);
    expect(screen.getByRole('radio', { name: /Tự thực hiện/ })).toBeDisabled();
    expect(screen.getByRole('radio', { name: /Đề xuất/ })).toBeChecked();
    expect(screen.getByText('Chưa đạt đánh giá của phiên bản hiện tại.')).toBeInTheDocument();
  });
  it('allows EXECUTE once the current version passed its evaluation', async () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify({ success: true, data: agent({ executionLevel: 'EXECUTE' }) }), { status: 200 }));
    mount(<LevelDialog agent={agent({ autonomyGateOpen: true })} open onClose={() => {}} />);
    fireEvent.click(screen.getByRole('radio', { name: /Tự thực hiện/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText('Nhập lý do nâng mức thực thi.')).toBeInTheDocument();
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Đạt 20/20 ca' } });
    fireEvent.click(screen.getByRole('button', { name: 'Lưu' }));
    await waitFor(() => expect(fetchSpy).toHaveBeenCalled());
    expect(JSON.parse(String(fetchSpy.mock.calls[0]![1]?.body))).toEqual({ level: 'EXECUTE', reason: 'Đạt 20/20 ca' });
  });
});

describe('EvalRunSummary', () => {
  it('shows the measured metrics and failing cases', () => {
    const run: EvalRun = {
      id: 1, suiteId: 1, agentVersionId: 3, agentVersionNo: 2, status: 'COMPLETED', cases: 2, passed: 1, accuracy: 0.5, taskCompletionRate: 1, toolSuccessRate: 0.9,
      hallucinationRate: 0.5, exceptionRate: 0, tokensIn: 800, tokensOut: 200, totalCost: 0.002, avgDurationMs: 1200, meetsThresholds: false, error: null,
      startedAt: '2026-12-10T01:00:00Z', finishedAt: '2026-12-10T01:01:00Z',
      results: [
        { id: 1, caseId: 1, caseName: 'Đúng vật tư', agentRunId: 11, passed: true, completed: true, hallucination: false, isException: false, toolCalls: 2, toolFailures: 0, cost: 0.001, durationMs: 1000, details: null },
        { id: 2, caseId: 2, caseName: 'Vật tư bịa', agentRunId: 12, passed: false, completed: true, hallucination: true, isException: false, toolCalls: 2, toolFailures: 0, cost: 0.001, durationMs: 1400, details: null },
      ],
    };
    mount(<EvalRunSummary run={run} />);
    expect(screen.getByText('Chưa đạt')).toBeInTheDocument();
    expect(screen.getByText(/1\/2 ca đạt/)).toBeInTheDocument();
    expect(screen.getAllByText('50%')).toHaveLength(2); // accuracy and hallucination rate
    expect(screen.getByText('Bịa đặt')).toBeInTheDocument();
    expect(screen.getByLabelText('Không đạt')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Xem lượt chạy' })[1]).toHaveAttribute('href', '/ai/os/runs/12');
  });
});
