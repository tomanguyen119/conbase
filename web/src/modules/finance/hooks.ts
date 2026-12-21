import { useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { toast } from '../../design-system';
import { HttpError } from '../../services/http';
import { bankApi } from '../../services/financeApi';
import { newIdempotencyKey } from '../../utils/idempotency';

/** Keys refreshed after any money movement: debts, plans, bank balances and the project ledger summary must stay in step. */
export const FINANCE_KEYS = ['acceptances', 'acceptance', 'claims', 'claim', 'payables', 'payable', 'receivables', 'receivable', 'plans', 'plan', 'orders',
  'banks', 'bank', 'bank-txns', 'cost-summary', 'cost-report', 'budgets', 'budget', 'contract', 'settlement', 'ledger', 'wf-doc', 'ap-invoices', 'ap-invoice', 'ap-invoice-po-lines', 'po-matching',
  'ar-invoices', 'ar-invoice', 'receipt-vouchers', 'receipt-voucher', 'bank-statements', 'bank-statement', 'statement-lines', 'statement-candidates',
  'cash-vouchers', 'cash-voucher', 'cash-counts', 'cash-count', 'cash-count-schedules', 'cost-sources', 'cost-source', 'cost-breakdown', 'cost-policy',
  'cost-control', 'cost-control-entries', 'cost-forecasts', 'budget-estimates', 'cost-settlements', 'cost-settlement',
  'labor', 'labor-reconciliation'];

/** Runs a server action, shows the server's message inline on failure (409/422 carry business reasons), refreshes finance data on success. */
export function useFinAction(onDone?: () => void) {
  const qc = useQueryClient();
  const [err, setErr] = useState<string>();
  /** Code of the last server refusal (e.g. LABOR_COST_OVERLAP) – lets a form offer the explicit choice the server asks for. */
  const [errCode, setErrCode] = useState<string>();
  const [busy, setBusy] = useState(false);
  // M-18: a second click before React re-renders the disabled button must not send the request again
  const pending = useRef(false);
  const run = async <T,>(fn: () => Promise<T>, ok: string): Promise<T | undefined> => {
    if (pending.current) return undefined;
    pending.current = true;
    setBusy(true); setErr(undefined); setErrCode(undefined);
    try {
      const r = await fn();
      toast.success(ok);
      for (const k of FINANCE_KEYS) qc.invalidateQueries({ queryKey: [k] });
      onDone?.();
      return r;
    } catch (e) {
      setErr(e instanceof HttpError ? e.message : String(e));
      setErrCode(e instanceof HttpError ? e.error.code : undefined);
      return undefined;
    } finally { pending.current = false; setBusy(false); }
  };
  return { err, setErr, errCode, busy, run };
}

/**
 * Idempotency-Key of a create form (M-18): one key while the form is open – a double submit or a resend after a lost response returns the document
 * created first; call renew() after a success (and when the form is opened again) so the next document gets its own key.
 */
export function useIdempotencyKey() {
  const [key, setKey] = useState(newIdempotencyKey);
  return { key, renew: () => setKey(newIdempotencyKey()) };
}

export function useActiveBanks(enabled = true) {
  return useQuery({ queryKey: ['banks', 'active'], queryFn: () => bankApi.list(true), enabled, staleTime: 30_000 });
}

/** M-04: the server refused a labour cost already brought by the other channel (salary voucher vs HrOnline) – the form offers the explicit choice. */
export const needsLaborChoice = (code?: string) => code === 'LABOR_COST_OVERLAP';
