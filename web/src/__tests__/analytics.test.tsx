import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { chartColumns, formatCell, opArity, opsFor, specProblems, SERIES } from '../modules/analytics/spec';
import { pack } from '../modules/analytics/hooks';
import { ResultView } from '../modules/analytics/ResultView';
import { ProposalCard } from '../pages/ai/AssistantPage';
import type { DataSourceDto, Proposal, QueryResult, ResultColumn } from '../types/analytics';

const source: DataSourceDto = {
  sourceCode: 'PROJECTS', displayName: 'Dự án', moduleCode: 'PRJ', accessible: true, viewName: null, requiredPermission: null, maxRows: 5000,
  fields: [
    { fieldCode: 'status', displayName: 'Trạng thái', dataType: 'STRING', filterable: true, groupable: true, aggregates: ['COUNT'] },
    { fieldCode: 'note', displayName: 'Ghi chú', dataType: 'STRING', filterable: true, groupable: false, aggregates: [] },
    { fieldCode: 'contractValue', displayName: 'Giá trị HĐ', dataType: 'MONEY', filterable: true, groupable: false, aggregates: ['SUM'] },
  ],
};
const col = (over: Partial<ResultColumn>): ResultColumn => ({ key: 'c', field: 'f', label: 'L', dataType: 'STRING', aggregate: null, bucket: null, ...over });

describe('report spec helpers', () => {
  it('requires a source and at least one column', () => {
    expect(specProblems(undefined, { columns: [] })).toEqual(['Chọn nguồn dữ liệu.']);
    expect(specProblems(source, { columns: [] })).toContain('Thêm ít nhất một cột.');
  });

  it('explains non-groupable columns, unknown fields and bad "*" usage before the server does', () => {
    const p = specProblems(source, { columns: [{ field: 'note' }, { field: 'contractValue', aggregate: 'SUM' }, { field: 'nope' }, { field: '*', aggregate: 'SUM' }] });
    expect(p.some(x => x.includes('Ghi chú') && x.includes('không nhóm được'))).toBe(true);
    expect(p.some(x => x.includes('nope'))).toBe(true);
    expect(p.some(x => x.includes('Số dòng'))).toBe(true);
    expect(specProblems(source, { columns: [{ field: 'status' }, { field: '*', aggregate: 'COUNT' }] })).toEqual([]);
  });

  it('checks filter values by operator arity', () => {
    expect(opArity('IS_NULL')).toBe(0);
    expect(opArity('BETWEEN')).toBe(2);
    expect(opArity('IN')).toBe('list');
    expect(opArity('EQ')).toBe(1);
    const p = specProblems(source, { columns: [{ field: 'status' }], filters: [{ field: 'status', op: 'EQ' }, { field: 'contractValue', op: 'BETWEEN', value: '1' }, { field: 'status', op: 'IN', values: [] }] });
    expect(p).toHaveLength(3);
    expect(opsFor('BOOL')).toEqual(['EQ', 'NE']);
    expect(opsFor('UNKNOWN')).toEqual([]);
  });

  it('picks the first text column as label and the numeric ones as values', () => {
    const r: QueryResult = { columns: [col({ key: 'a' }), col({ key: 'b', aggregate: 'COUNT' }), col({ key: 'c', dataType: 'MONEY' })], rows: [], truncated: false, limit: 100 };
    expect(chartColumns(r, null)).toEqual({ label: 0, values: [1, 2] });
    expect(chartColumns(r, { type: 'BAR', labelColumn: 0, valueColumns: [2] })).toEqual({ label: 0, values: [2] });
  });

  it('formats buckets, booleans and empty cells', () => {
    expect(formatCell(null, col({}))).toBe('—');
    expect(formatCell(true, col({}))).toBe('Có');
    expect(formatCell('2026-05-01', col({ bucket: 'MONTH' }))).toBe('05/2026');
    expect(formatCell('2026-05-01', col({ bucket: 'QUARTER' }))).toBe('Q2/2026');
    expect(formatCell('2026-05-01', col({ bucket: 'YEAR' }))).toBe('2026');
    expect(formatCell('2026-05-01', col({ dataType: 'DATE' }))).toBe('01/05/2026');
  });

  it('uses a fixed palette of 8 distinct series colours', () => {
    expect(new Set(SERIES).size).toBe(8);
  });
});

describe('dashboard layout packing', () => {
  it('wraps widgets onto a new row when 12 columns are used up', () => {
    const p = pack([{ id: 1, width: 6, height: 2 }, { id: 2, width: 6, height: 3 }, { id: 3, width: 4, height: 2 }, { id: 4, width: 12, height: 2 }]);
    expect(p).toEqual([
      { widgetId: 1, posX: 0, posY: 0, width: 6, height: 2 },
      { widgetId: 2, posX: 6, posY: 0, width: 6, height: 3 },
      { widgetId: 3, posX: 0, posY: 3, width: 4, height: 2 },
      { widgetId: 4, posX: 0, posY: 5, width: 12, height: 2 },
    ]);
  });
});

describe('ResultView', () => {
  const result: QueryResult = {
    columns: [col({ key: 'status', label: 'Trạng thái' }), col({ key: 'n', label: 'Số dòng', aggregate: 'COUNT', dataType: 'NUMBER' })],
    rows: [['ACTIVE', 3], ['CLOSED', 1]], truncated: true, limit: 2,
  };

  it('shows an empty state when there are no rows', () => {
    render(<ResultView result={{ ...result, rows: [] }} visual={{ type: 'BAR' }} />);
    expect(screen.getByText('Không có dữ liệu')).toBeInTheDocument();
  });

  it('renders KPI as a hero number', () => {
    render(<ResultView result={{ ...result, columns: [result.columns[1]], rows: [[1234]], truncated: false }} visual={{ type: 'KPI' }} />);
    expect(screen.getByText('1.234')).toBeInTheDocument();
  });

  it('offers an accessible table view for charts and warns when truncated', () => {
    vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
    render(<ResultView result={result} visual={{ type: 'BAR' }} />);
    expect(screen.getByText(/Chỉ hiển thị 2 dòng đầu/)).toBeInTheDocument();
    expect(screen.getByRole('img')).toHaveAttribute('aria-label');
    fireEvent.click(screen.getByRole('button', { name: /Xem dạng bảng/ }));
    expect(screen.getAllByText('ACTIVE').length).toBeGreaterThan(0);
    vi.unstubAllGlobals();
  });
});

describe('AI proposal card', () => {
  afterEach(() => vi.restoreAllMocks());
  const base: Proposal = {
    id: 9, conversationId: 1, actionType: 'CREATE_PURCHASE_REQUEST_DRAFT', title: 'Đề nghị mua thép', rationale: 'Thiếu thép tầng 3',
    payload: { projectId: 1, lines: [] }, requiredPermission: 'pur.pr.create', status: 'PROPOSED', createdAt: '2026-12-01T00:00:00Z',
    expiresAt: '2026-12-08T00:00:00Z', requestedByName: 'U', confirmedByName: null, confirmedAt: null, executedAt: null,
    targetEntity: null, targetId: null, result: null, canConfirm: false,
  };
  const wrap = (ui: ReactNode) => render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>);

  it('hides confirm/reject from users without the target permission and states nothing has run', () => {
    wrap(<ProposalCard p={base} />);
    expect(screen.queryByRole('button', { name: 'Xác nhận' })).not.toBeInTheDocument();
    expect(screen.getByText(/Chưa có gì được thực hiện/)).toBeInTheDocument();
  });

  it('only executes after the user confirms in a dialog', async () => {
    const executed = { ...base, status: 'EXECUTED', canConfirm: false, confirmedByName: 'U', executedAt: '2026-12-01T01:00:00Z', targetEntity: 'PurchaseRequest', targetId: 5, result: { no: 'PR-0005' } };
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockImplementation(async () =>
      new Response(JSON.stringify({ success: true, data: executed }), { status: 200, headers: { 'Content-Type': 'application/json' } }));
    const changed = vi.fn();
    wrap(<ProposalCard p={{ ...base, canConfirm: true }} onChanged={changed} />);
    fireEvent.click(screen.getByRole('button', { name: 'Xác nhận' }));
    expect(fetchSpy).not.toHaveBeenCalled();
    fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận và tạo nháp' }));
    await waitFor(() => expect(changed).toHaveBeenCalledWith(executed));
    const [url, init] = fetchSpy.mock.calls[0];
    expect(String(url)).toContain('/ai/proposals/9/confirm');
    expect((init?.method ?? '').toUpperCase()).toBe('POST');
  });
});
