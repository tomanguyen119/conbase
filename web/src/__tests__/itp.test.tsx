import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import {
  describeStep, draftFromPlan, groupByWbs, holdPointNotice, inspectionStepOptions, inspectionTypeForStep, moveStep, ncrPrefill, newStep, planInput, validatePlanDraft,
} from '../modules/construction/itp';
import { HoldPointWarnings, ProjectItpCard } from '../modules/construction/ItpCard';
import { useAuth } from '../stores/authStore';
import type { Me } from '../types/api';
import type { HoldPointStatus, ItpPlanDto, NcrSuggestion } from '../types/quality';

// D6-05 (V127): ITP / hold points – web helpers and the project ITP card.

const st = (p: Partial<HoldPointStatus>): HoldPointStatus => ({
  itpItemId: 1, planId: 10, planCode: 'ITP-01', planName: 'Móng', seqNo: 1, stepName: 'Cốt thép', pointType: 'HOLD', parties: 'TVGS', progressGate: 100,
  wbsItemId: 5, wbsCode: '1.1', wbsName: 'Móng M1', state: 'NOT_INSPECTED', inspectionId: null, inspectionNo: null, inspectionDate: null, result: null, ...p,
});

describe('hold point notice', () => {
  it('is empty without open steps or under NONE, a warning under WARN and an error when the server blocks', () => {
    expect(holdPointNotice(null)).toBeNull();
    expect(holdPointNotice({ enforcement: 'WARN', blocked: false, open: [] })).toBeNull();
    expect(holdPointNotice({ enforcement: 'NONE', blocked: false, open: [st({})] })).toBeNull();
    const warn = holdPointNotice({ enforcement: 'WARN', blocked: false, open: [st({ seqNo: 2, pointType: 'WITNESS', stepName: 'Lấy mẫu' }), st({})] })!;
    expect(warn.tone).toBe('warning');
    expect(warn.lines[0]).toContain('Cốt thép'); // hold points first
    expect(warn.lines[1]).toContain('Điểm chứng kiến');
    const block = holdPointNotice({ enforcement: 'BLOCK', blocked: true, open: [st({ state: 'FAILED' })] })!;
    expect(block.tone).toBe('danger');
    expect(block.lines[0]).toBe('ITP-01 bước 1 “Cốt thép” – Điểm dừng (H) – WBS 1.1 – không đạt');
  });
  it('tolerates a payload without steps', () => {
    expect(holdPointNotice({ enforcement: 'WARN', blocked: false } as never)).toBeNull();
  });
});

describe('inspection step options', () => {
  it('lists the steps of the chosen item, not passed first, once each', () => {
    const all = [st({ itpItemId: 1, state: 'PASSED' }), st({ itpItemId: 2, seqNo: 2, stepName: 'Đổ bê tông', pointType: 'WITNESS' }), st({ itpItemId: 3, wbsItemId: 6 }), st({ itpItemId: 2, seqNo: 2, stepName: 'Đổ bê tông', pointType: 'WITNESS' })];
    const o = inspectionStepOptions(all, 5);
    expect(o.map(x => x.value)).toEqual([2, 1]);
    expect(o[1].label).toContain('Đạt');
    expect(inspectionStepOptions(all, null)).toEqual([]);
  });
  it('records a hold point as a hold-point inspection, other choices unchanged', () => {
    expect(inspectionTypeForStep('HOLD', 'WORK')).toBe('HOLD_POINT');
    expect(inspectionTypeForStep('HOLD', 'FINAL')).toBe('FINAL');
    expect(inspectionTypeForStep('WITNESS', 'WORK')).toBe('WORK');
  });
  it('groups statuses by WBS item and counts steps not passed', () => {
    const g = groupByWbs([st({}), st({ itpItemId: 2, state: 'PASSED' }), st({ wbsItemId: 6, wbsCode: '1.2' })]);
    expect(g.map(x => [x.wbsCode, x.steps.length, x.open])).toEqual([['1.1', 2, 1], ['1.2', 1, 1]]);
    expect(describeStep(st({ state: 'PENDING' }))).toContain('đang kiểm tra');
  });
});

describe('ITP plan form', () => {
  it('validates the scope, names and gates before sending', () => {
    const d = draftFromPlan();
    expect(validatePlanDraft(d)).toMatchObject({ planCode: expect.any(String), planName: expect.any(String), wbsItemId: expect.any(String), items: expect.any(String) });
    const ok = { ...d, planCode: 'ITP-01', planName: 'Móng', wbsId: '5', steps: [{ ...newStep(), stepName: 'Cốt thép', gate: '50' }] };
    expect(validatePlanDraft(ok)).toEqual({});
    expect(validatePlanDraft({ ...ok, steps: [{ ...ok.steps[0], gate: '0' }] }).items).toBeDefined();
    expect(validatePlanDraft({ ...ok, steps: [{ ...ok.steps[0], gate: '101' }] }).items).toBeDefined();
    expect(validatePlanDraft({ ...ok, scope: 'COMPANY', workType: ' ' }).workType).toBeDefined();
  });
  it('numbers the steps in order and maps the scope to project / WBS / work type', () => {
    const a = { ...newStep('HOLD'), stepName: ' A ', gate: '50' };
    const b = { ...newStep('REVIEW'), stepName: 'B', parties: ' TVGS ' };
    const d = { scope: 'WBS' as const, wbsId: '5', workType: 'MONG', planCode: ' ITP-01 ', planName: 'Móng', description: '', steps: moveStep([a, b], 1, -1) };
    const body = planInput(d, 7, 'rv');
    expect(body).toMatchObject({ projectId: 7, wbsItemId: 5, workType: null, planCode: 'ITP-01', rowVersion: 'rv' });
    expect(body.items.map(i => [i.seqNo, i.stepName, i.pointType, i.parties, i.progressGate])).toEqual([[1, 'B', 'REVIEW', 'TVGS', null], [2, 'A', 'HOLD', null, 50]]);
    expect(planInput({ ...d, scope: 'COMPANY' }, 7)).toMatchObject({ projectId: null, wbsItemId: null, workType: 'MONG' });
    expect(planInput({ ...d, scope: 'TYPE' }, 7)).toMatchObject({ projectId: 7, wbsItemId: null, workType: 'MONG' });
    expect(moveStep([a, b], 0, -1)).toEqual([a, b]);
  });
  it('loads an existing plan back into the form', () => {
    const p: ItpPlanDto = {
      id: 1, projectId: null, projectCode: null, wbsItemId: null, wbsCode: null, wbsName: null, workType: 'MONG', planCode: 'ITP-T', planName: 'T', description: null,
      status: 'DRAFT', activatedAt: null, rowVersion: 'x', canManage: true,
      items: [{ id: 9, seqNo: 2, stepName: 'Hai', acceptanceCriteria: null, pointType: 'WITNESS', parties: null, progressGate: 100 },
        { id: 8, seqNo: 1, stepName: 'Một', acceptanceCriteria: 'TCVN', pointType: 'HOLD', parties: 'TVGS', progressGate: 40 }],
    };
    const d = draftFromPlan(p);
    expect(d.scope).toBe('COMPANY');
    expect(d.steps.map(s => [s.id, s.stepName, s.gate])).toEqual([[8, 'Một', '40'], [9, 'Hai', '']]);
  });
});

describe('NCR suggestion', () => {
  it('prefills the NCR form only when the server suggests one', () => {
    const s: NcrSuggestion = {
      suggested: true, reason: null, inspectionId: 3, inspectionNo: 'QI-3', projectId: 7, wbsItemId: 5, wbsCode: '1.1', itpItemId: 1, stepName: 'Cốt thép',
      pointType: 'HOLD', description: 'Không đạt: nứt', severity: 'MAJOR', openNcrNos: [],
    };
    expect(ncrPrefill(s)).toEqual({ description: 'Không đạt: nứt', severity: 'MAJOR', wbsId: '5' });
    expect(ncrPrefill({ ...s, suggested: false })).toBeNull();
    expect(ncrPrefill(undefined)).toBeNull();
  });
});

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
function mockApi(routes: Record<string, unknown>) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async input => {
    const url = String(input instanceof Request ? input.url : input);
    const key = Object.keys(routes).find(k => url.includes(k));
    return new Response(JSON.stringify({ success: true, data: key ? routes[key] : [] }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
}
const mount = (ui: ReactNode) => {
  const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={qc}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);
};

describe('ProjectItpCard', () => {
  afterEach(() => vi.restoreAllMocks());
  it('lists the plans and the step states per WBS item, and offers to add a plan to a quality manager', async () => {
    useAuth.setState({ me: me(['ops.quality.manage']) });
    mockApi({
      '/api/quality/itp/plans': [{ id: 1, projectId: 7, projectCode: 'P', wbsItemId: 5, wbsCode: '1.1', wbsName: 'Móng', workType: null, planCode: 'ITP-01', planName: 'ITP móng', status: 'ACTIVE', activatedAt: '2026-03-01T08:00:00Z', itemCount: 2, holdCount: 1, updatedAt: '2026-03-01T08:00:00Z' }],
      '/api/quality/itp/projects/7/status': [st({}), st({ itpItemId: 2, seqNo: 2, stepName: 'Lấy mẫu', pointType: 'WITNESS', state: 'PASSED', inspectionNo: 'QI-9' })],
      '/api/quality/itp/settings': { itpEnforcement: 'WARN', source: 'DEFAULT', canManage: false },
    });
    mount(<ProjectItpCard projectId={7} editable wbs={[]} />);
    expect(await screen.findByText('ITP-01 · ITP móng')).toBeInTheDocument();
    expect(screen.getByText('Đang áp dụng')).toBeInTheDocument();
    expect(await screen.findByText('1 bước chưa đạt')).toBeInTheDocument();
    expect(screen.getByText('QI-9')).toBeInTheDocument();
    expect(await screen.findByText('Công ty: Cảnh báo (mặc định)')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ngừng' })).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Thêm ITP' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Lưu nháp' }));
    await waitFor(() => expect(screen.getByText('Nhập mã ITP.')).toBeInTheDocument());
  });
  it('is read-only without the quality right', async () => {
    useAuth.setState({ me: me([]) });
    mockApi({ '/api/quality/itp/plans': [], '/api/quality/itp/settings': { itpEnforcement: 'BLOCK', source: 'COMPANY', canManage: false } });
    mount(<ProjectItpCard projectId={7} editable wbs={[]} />);
    expect(await screen.findByText('Chưa có ITP')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thêm ITP' })).toBeNull();
  });
});

describe('HoldPointWarnings (acceptance)', () => {
  it('shows nothing without warnings and blocks only for an open hold point under BLOCK', () => {
    const { container, rerender } = render(<HoldPointWarnings enforcement="WARN" open={[]} />);
    expect(container).toBeEmptyDOMElement();
    rerender(<HoldPointWarnings enforcement="BLOCK" open={[st({ pointType: 'WITNESS' })]} />);
    expect(screen.getByText(/cảnh báo – vẫn lưu được/)).toBeInTheDocument();
    rerender(<HoldPointWarnings enforcement="BLOCK" open={[st({})]} />);
    expect(screen.getByText(/chế độ chặn/)).toBeInTheDocument();
  });
});
