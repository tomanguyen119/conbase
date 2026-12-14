import { describe, expect, it, vi, afterEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import type { ReactNode } from 'react';
import { flushQueue, isTransient, memoryStore, newRequestId, type QueuedReport } from '../modules/intelligence/offlineQueue';
import { issueProblems, resolveProblem } from '../modules/intelligence/labels';
import { FigureGroup } from '../modules/intelligence/ProfitTab';
import { EventRetry } from '../pages/aios/CommandCenterPage';
import { HttpError } from '../services/http';
import { aiosApi } from '../services/aiosApi';
import { useAuth } from '../stores/authStore';
import { P } from '../types/permissions';
import type { BusinessEvent } from '../types/aios';
import type { Me } from '../types/api';

const report = (id: string, photos = 0): QueuedReport => ({
  clientRequestId: id, projectId: 5, createdAt: new Date().toISOString(), attempts: 0, lastError: null, rejected: false, issueId: null,
  input: { issueType: 'QUALITY', title: 'Rỗ bê tông', description: 'mô tả', severity: 'HIGH', location: null, wbsItemId: null, observedAt: null, assigneeUserId: null,
    responsiblePartnerId: null, dueDate: null, latitude: null, longitude: null, siteDiaryId: null, ncrId: null, incidentId: null, clientRequestId: null },
  photos: Array.from({ length: photos }, (_, i) => ({ clientRequestId: `${id}-p${i}`, blob: new Blob(['x']), fileName: 'a.jpg', stage: 'BEFORE' as const, takenAt: null, latitude: null, longitude: null })),
});

describe('offline field queue', () => {
  it('sends every report with its own clientRequestId and removes it only after the server confirmed issue and photos', async () => {
    const store = memoryStore();
    await store.put(report('a1', 2));
    const createIssue = vi.fn(async (_p: number, i: { clientRequestId: string | null }) => ({ id: i.clientRequestId === 'a1' ? 11 : 0 }));
    const addPhoto = vi.fn(async () => ({}));
    const r = await flushQueue(store, { createIssue, addPhoto });
    expect(r).toEqual({ sent: 1, failed: 0, rejected: 0 });
    expect(createIssue).toHaveBeenCalledWith(5, expect.objectContaining({ clientRequestId: 'a1' }));
    expect(addPhoto.mock.calls.map(c => (c as unknown as [number, { clientRequestId: string }])[1].clientRequestId)).toEqual(['a1-p0', 'a1-p1']);
    expect(await store.all()).toEqual([]);
  });

  it('keeps the report when offline and resumes with the photos only (no second issue)', async () => {
    const store = memoryStore();
    await store.put(report('b1', 1));
    const createIssue = vi.fn(async () => ({ id: 21 }));
    let online = false;
    const addPhoto = vi.fn(async () => { if (!online) throw new TypeError('Failed to fetch'); return {}; });
    expect(await flushQueue(store, { createIssue, addPhoto })).toEqual({ sent: 0, failed: 1, rejected: 0 });
    const kept = (await store.all())[0];
    expect([kept.issueId, kept.attempts, kept.photos.length]).toEqual([21, 1, 1]);
    online = true;
    expect((await flushQueue(store, { createIssue, addPhoto })).sent).toBe(1);
    expect(createIssue).toHaveBeenCalledTimes(1);
  });

  it('marks a report the server refuses as rejected instead of retrying forever', async () => {
    const store = memoryStore();
    await store.put(report('c1'));
    const refuse = new HttpError(403, { code: 'FORBIDDEN', message: 'Không có quyền' });
    const r = await flushQueue(store, { createIssue: async () => { throw refuse; }, addPhoto: async () => ({}) });
    expect(r.rejected).toBe(1);
    expect((await store.all())[0]).toMatchObject({ rejected: true, lastError: 'Không có quyền' });
    expect(isTransient(refuse)).toBe(false);
    expect(isTransient(new HttpError(503, { code: 'X', message: 'busy' }))).toBe(true);
    expect(newRequestId()).toMatch(/^[A-Za-z0-9_-]{8,64}$/);
  });
});

describe('field rules mirrored from the API', () => {
  it('validates a report and the resolve preconditions of severe issues', () => {
    expect(issueProblems({ title: ' ', description: '' })).toEqual({ title: 'Nhập tiêu đề.', description: 'Mô tả hiện trạng.' });
    const future = new Date(Date.now() + 3_600_000).toISOString();
    expect(issueProblems({ title: 'a', description: 'b', observedAt: future }).observedAt).toBeDefined();
    expect(resolveProblem('LOW', '', 0)).toBeNull();
    expect(resolveProblem('HIGH', '', 1)).toMatch(/nguyên nhân/);
    expect(resolveProblem('CRITICAL', 'Đầm không kỹ', 0)).toMatch(/ảnh SAU/);
    expect(resolveProblem('HIGH', 'Đầm không kỹ', 1)).toBeNull();
  });
});

describe('profit figures', () => {
  it('labels each group as actual, plan or forecast', () => {
    render(<FigureGroup kind="forecast" currency="VND" rows={[{ label: 'Lợi nhuận dự kiến', value: -5_000_000 }, { label: 'Biên', value: 12.5, percent: true }]} />);
    expect(screen.getByText('Dự báo')).toBeInTheDocument();
    expect(screen.getByText(/không phải số thực tế/)).toBeInTheDocument();
    expect(screen.getByText(/5\.000\.000/).className).toContain('text-danger');
  });
});

const me = (permissions: string[]): Me => ({ userId: 1, tenantId: 1, tenantCode: 'T', userName: 'u', fullName: 'U', email: 'u@x.vn', userType: 'INTERNAL', isTenantAdmin: false, mustChangePassword: false, companies: [], permissions });
const evt = (status: string): BusinessEvent => ({ id: 9, eventType: 'FieldIssue.Created', entityType: 'ops.FieldIssue', entityId: 1, projectId: 1, payload: {}, occurredAt: '2026-06-01T00:00:00Z',
  source: 'SERVICE', status, runsCreated: 0, producedByName: null, lastError: 'boom', attempts: 5, nextAttemptAt: null, correlationId: 'c', schemaVersion: 1 });
const mount = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

describe('dead-letter requeue', () => {
  afterEach(() => { vi.restoreAllMocks(); useAuth.setState({ me: null }); });
  it('is offered only for parked events and only with ai.automation.manage', async () => {
    useAuth.setState({ me: me([P.ai.agentView]) });
    const { unmount } = mount(<EventRetry event={evt('DEAD_LETTER')} onDone={() => undefined} />);
    expect(screen.queryByRole('button')).toBeNull();
    unmount();
    useAuth.setState({ me: me([P.ai.automationManage]) });
    const u2 = mount(<EventRetry event={evt('DISPATCHED')} onDone={() => undefined} />);
    expect(screen.queryByRole('button')).toBeNull();
    u2.unmount();
    const spy = vi.spyOn(aiosApi, 'requeueEvent').mockResolvedValue(evt('PENDING'));
    const done = vi.fn();
    mount(<EventRetry event={evt('DEAD_LETTER')} onDone={done} />);
    fireEvent.click(screen.getByRole('button', { name: 'Đưa lại hàng đợi' }));
    await waitFor(() => expect(done).toHaveBeenCalled());
    expect(spy).toHaveBeenCalledWith(9);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Đưa lại hàng đợi' })).toBeEnabled());
  });
});
