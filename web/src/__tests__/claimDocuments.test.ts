import { describe, expect, it } from 'vitest';
import { checklistProgress, checklistTickable, invoiceGap, sortIssues } from '../modules/finance/claimDocuments';
import type { ClaimDocumentDto, ReconIssue } from '../types/finance';

const item = (p: Partial<ClaimDocumentDto>): ClaimDocumentDto => ({
  id: 1, sortOrder: 10, docType: 'CUSTOM', title: 'X', isRequired: false, isReceived: false, receivedAt: null, receivedByName: null, documentId: null, documentNo: null,
  documentTitle: null, note: null, autoSource: null, satisfied: false, ...p,
});

describe('payment claim checklist (V045)', () => {
  it('counts satisfied items and lists the required ones still missing', () => {
    const p = checklistProgress([
      item({ title: 'Biên bản nghiệm thu', isRequired: true, autoSource: 'NT-001', satisfied: true }),
      item({ title: 'Văn bản đề nghị', isRequired: true }),
      item({ title: 'Hóa đơn', satisfied: true, isReceived: true }),
      item({ title: 'Bảo lãnh tạm ứng' }),
    ]);
    expect(p).toEqual({ total: 4, satisfied: 2, missing: ['Văn bản đề nghị'], percent: 50 });
    expect(checklistProgress([])).toEqual({ total: 0, satisfied: 0, missing: [], percent: 0 });
  });

  it('can be ticked while the claim is alive, not once cancelled or rejected', () => {
    expect(['DRAFT', 'PENDING_APPROVAL', 'SUBMITTED', 'CERTIFIED'].every(checklistTickable)).toBe(true);
    expect(checklistTickable('CANCELLED') || checklistTickable('REJECTED')).toBe(false);
  });
});

describe('contract reconciliation (V045)', () => {
  it('puts differences first, keeps the server order inside a severity and counts them', () => {
    const issues: ReconIssue[] = [
      { code: 'UNCLAIMED', severity: 'warning', message: 'a', claimId: null },
      { code: 'INVOICE_NOT_LINKED', severity: 'info', message: 'b', claimId: null },
      { code: 'OVER_INVOICED', severity: 'danger', message: 'c', claimId: null },
      { code: 'NO_INVOICE', severity: 'warning', message: 'd', claimId: 5 },
    ];
    const { sorted, counts } = sortIssues(issues);
    expect(sorted.map(i => i.message)).toEqual(['c', 'a', 'd', 'b']);
    expect(counts).toEqual({ danger: 1, warning: 2, info: 1 });
  });

  it('shows the invoice gap only when the claim has an invoice', () => {
    expect(invoiceGap({ grossAmount: 10_000_000, invoiceSubtotal: 0, invoiceCount: 0 })).toBeNull();
    expect(invoiceGap({ grossAmount: 10_000_000, invoiceSubtotal: 9_000_000, invoiceCount: 1 })).toBe(-1_000_000);
    expect(invoiceGap({ grossAmount: 10_000_000, invoiceSubtotal: 10_000_000, invoiceCount: 2 })).toBe(0);
  });
});
