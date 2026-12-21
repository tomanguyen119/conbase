import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, renderHook } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { amountError, cashVoucherErrors, decimalsOf, type CashVoucherForm } from '../modules/finance/cashVouchers';
import { needsLaborChoice, useFinAction, useIdempotencyKey } from '../modules/finance/hooks';
import { cashVoucherApi, expenseApi, planApi } from '../services/financeApi';
import { HttpError } from '../services/http';
import { IDEMPOTENCY_HEADER, newIdempotencyKey } from '../utils/idempotency';
import { allocatableCategories, cashVoucherCategoryOut } from '../utils/labels';

const form = (p: Partial<CashVoucherForm> = {}): CashVoucherForm => ({
  direction: 'OUT', category: 'BANK_FEE', bankAccountId: '1', targetAccountId: '', date: '2026-12-15', amount: '40,25', partnerId: null, person: '',
  reference: '', desc: 'Phí chuyển tiền quốc tế', docs: '', ...p,
});
const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={new QueryClient()}>{children}</QueryClientProvider>;
const ok = (data: unknown) => new Response(JSON.stringify({ success: true, data }), { status: 200, headers: { 'Content-Type': 'application/json' } });

afterEach(() => vi.restoreAllMocks());

describe('M-17: amounts of a foreign-currency account keep their minor units', () => {
  it('accepts 40,25 USD and 1.250,50 USD, still refuses 1.000,5 đồng', () => {
    expect(cashVoucherErrors(form(), '2026-12-15', 5_000, undefined, 'USD')).toEqual({});
    expect(cashVoucherErrors(form({ amount: '1.250,50' }), '2026-12-15', 5_000, undefined, 'USD')).toEqual({});
    expect(cashVoucherErrors(form({ amount: '1.000,5' }), '2026-12-15', 5_000_000, undefined, 'VND').amount).toMatch(/đồng/);
    expect(cashVoucherErrors(form({ amount: '1.000,5' }), '2026-12-15').amount).toMatch(/đồng/); // currency not known yet: base currency rule
  });

  it('balance message shows the account currency', () => {
    expect(cashVoucherErrors(form({ amount: '6000' }), '2026-12-15', 5_000, undefined, 'USD').amount).toMatch(/USD/);
  });

  it('counts decimals and caps them at the column scale', () => {
    expect([decimalsOf(40), decimalsOf(40.25), decimalsOf(0.0001), decimalsOf(1e-7)]).toEqual([0, 2, 4, 7]);
    expect(amountError(0.00001, 'USD')).toMatch(/4 chữ số/);
    expect(amountError(0, 'USD')).toBeTruthy();
    expect(amountError(40.25, 'USD')).toBeUndefined();
  });
});

describe('M-18: create requests carry one Idempotency-Key per form and a second click is ignored', () => {
  it('generates distinct UUID keys', () => {
    const a = newIdempotencyKey(), b = newIdempotencyKey();
    expect(a).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(a).not.toBe(b);
  });

  it('sends the key on cash voucher, expense request and payment order creation', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async () => ok({ id: 1 }));
    await cashVoucherApi.create({} as never, 'k-cash');
    await expenseApi.create({} as never, 'k-exp');
    await planApi.order(1, 2, 3, 'k-order');
    const sent = fetchMock.mock.calls.map(([, init]) => new Headers((init as RequestInit).headers).get(IDEMPOTENCY_HEADER));
    expect(sent).toEqual(['k-cash', 'k-exp', 'k-order']);
    expect(String(fetchMock.mock.calls[2][0])).toContain('/api/payment-plans/1/lines/2/order');
  });

  it('keeps the key while the form is open and renews it on demand', () => {
    const { result } = renderHook(() => useIdempotencyKey());
    const first = result.current.key;
    expect(result.current.key).toBe(first);
    act(() => result.current.renew());
    expect(result.current.key).not.toBe(first);
  });

  it('runs one action at a time: a double click sends one request', async () => {
    const { result } = renderHook(() => useFinAction(), { wrapper });
    let release!: () => void;
    const fn = vi.fn(() => new Promise<number>(r => { release = () => r(1); }));
    let p1!: Promise<number | undefined>, p2!: Promise<number | undefined>;
    act(() => { p1 = result.current.run(fn, 'ok'); p2 = result.current.run(fn, 'ok'); });
    expect(fn).toHaveBeenCalledTimes(1);
    await act(async () => { release(); await p1; await p2; });
    expect(await p2).toBeUndefined();
    await act(async () => { await result.current.run(() => Promise.resolve(2), 'ok'); });
    expect(fn).toHaveBeenCalledTimes(1);
  });
});

describe('M-05 / Q4 and M-04 on the forms', () => {
  it('never offers loan principal or tax for project allocation; loan interest has its own category', () => {
    expect(allocatableCategories).not.toContain('LOAN_REPAY');
    expect(allocatableCategories).not.toContain('TAX');
    expect(allocatableCategories).toContain('LOAN_INTEREST');
    expect(cashVoucherCategoryOut.LOAN_REPAY).toBe('Trả nợ gốc vay');
    expect(cashVoucherCategoryOut.LOAN_INTEREST).toBe('Trả lãi vay');
  });

  it('keeps the server refusal code so the form can ask for the explicit labour choice', async () => {
    const { result } = renderHook(() => useFinAction(), { wrapper });
    await act(async () => {
      await result.current.run(() => Promise.reject(new HttpError(422, { code: 'LABOR_COST_OVERLAP', message: 'Trùng chi phí nhân công' })), 'ok');
    });
    expect(result.current.err).toBe('Trùng chi phí nhân công');
    expect(needsLaborChoice(result.current.errCode)).toBe(true);
    expect(needsLaborChoice('NOT_ALLOCATABLE')).toBe(false);
  });
});
