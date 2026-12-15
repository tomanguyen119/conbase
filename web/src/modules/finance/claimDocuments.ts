import type { ClaimDocumentDto, ReconIssue } from '../../types/finance';

/** Checklist progress: satisfied items / all, required items still missing. */
export function checklistProgress(items: ClaimDocumentDto[]) {
  const satisfied = items.filter(i => i.satisfied).length;
  const missing = items.filter(i => i.isRequired && !i.satisfied);
  return { total: items.length, satisfied, missing: missing.map(i => i.title), percent: items.length ? Math.round((satisfied * 100) / items.length) : 0 };
}

/** The checklist can still be ticked while the claim is alive; its list (add / remove / required) only in DRAFT. */
export const checklistTickable = (status: string) => ['DRAFT', 'PENDING_APPROVAL', 'SUBMITTED', 'CERTIFIED'].includes(status);

const severityOrder: Record<ReconIssue['severity'], number> = { danger: 0, warning: 1, info: 2 };

/** Issues sorted by severity (danger first), stable inside a severity; counts per severity. */
export function sortIssues(issues: ReconIssue[]) {
  const sorted = issues.map((x, i) => ({ x, i })).sort((a, b) => severityOrder[a.x.severity] - severityOrder[b.x.severity] || a.i - b.i).map(e => e.x);
  const counts = { danger: 0, warning: 0, info: 0 };
  for (const i of issues) counts[i.severity]++;
  return { sorted, counts };
}

/** Difference invoice − claim (subtotal), null when the claim has no invoice yet. */
export const invoiceGap = (c: { grossAmount: number; invoiceSubtotal: number; invoiceCount: number }) => c.invoiceCount === 0 ? null : c.invoiceSubtotal - c.grossAmount;
