import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { bankApi } from '../../services/financeApi';

/** Keys refreshed after any money movement: debts, plans, bank balances and the project ledger summary must stay in step. */
export const FINANCE_KEYS = ['acceptances', 'acceptance', 'claims', 'claim', 'payables', 'payable', 'receivables', 'receivable', 'plans', 'plan', 'orders',
  'banks', 'bank', 'bank-txns', 'cost-summary', 'cost-report', 'budgets', 'budget', 'contract', 'settlement', 'ledger', 'wf-doc', 'ap-invoices', 'ap-invoice', 'ap-invoice-po-lines', 'po-matching',
  'ar-invoices', 'ar-invoice', 'receipt-vouchers', 'receipt-voucher', 'bank-statements', 'bank-statement', 'statement-lines', 'statement-candidates',
  'cash-vouchers', 'cash-voucher', 'cash-counts', 'cash-count', 'cash-count-schedules', 'cost-sources', 'cost-source', 'cost-breakdown', 'cost-policy',
  'cost-control', 'cost-control-entries', 'cost-forecasts', 'budget-estimates', 'cost-settlements', 'cost-settlement'];

/** Runs a server action, shows the server's message inline on failure (409/422 carry business reasons), refreshes finance data on success. */
export function useFinAction(onDone?: () => void) {
  const qc = useQueryClient();
  const [err, setErr] = useState<string>();
  const [busy, setBusy] = useState(false);
  const run = async <T,>(fn: () => Promise<T>, ok: string): Promise<T | undefined> => {
    setBusy(true); setErr(undefined);
    try {
      const r = await fn();
      toast.success(ok);
      for (const k of FINANCE_KEYS) qc.invalidateQueries({ queryKey: [k] });
      onDone?.();
      return r;
    } catch (e) { setErr(e instanceof HttpError ? e.message : String(e)); return undefined; } finally { setBusy(false); }
  };
  return { err, setErr, busy, run };
}

export function useActiveBanks(enabled = true) {
  return useQuery({ queryKey: ['banks', 'active'], queryFn: () => bankApi.list(true), enabled, staleTime: 30_000 });
}
