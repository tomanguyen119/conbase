-- READ-ONLY check for audit finding A1 (docs/18-project-cost-management.md), to run after V060 and before deciding anything about old data.
-- Lists posted purchase invoices WITHOUT order and WITHOUT payment claim from a partner that holds a signed cost contract (not framework) with an
-- approved acceptance on the same project. Before V060 such an invoice created a second payable, a second project cost (INCURRED) and a second GL entry
-- (Dr 154 / Cr 331) on top of the acceptance + payment claim. Each row needs a human review: it may be a genuine extra purchase outside the contract.
-- The script changes nothing. If an invoice is a duplicate, the accountant cancels it in Conbase (the cancellation reverses payable, ledger and GL
-- through the normal flow) and, where needed, enters it again attached to the certified claim. Do not edit rows with SQL.
-- Run with a read-only or the migration login: sqlcmd -S <server> -d Conbase -E -i database/checks/V060_a1_subcontract_invoice_review.sql
SET NOCOUNT ON;
SELECT i.Id AS InvoiceId, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, pa.PartnerName, pr.ProjectCode, i.SubtotalAmount, i.VatAmount,
       STRING_AGG(c.ContractNo, N', ') AS CostContracts
FROM fin.ApInvoice i
JOIN core.Partner pa ON pa.Id = i.PartnerId
JOIN prj.Project pr ON pr.Id = i.ProjectId
JOIN ctr.Contract c ON c.ProjectId = i.ProjectId AND c.PartnerId = i.PartnerId AND c.Direction = N'COST' AND c.IsFramework = 0 AND c.IsDeleted = 0
     AND c.Status NOT IN (N'DRAFT', N'PENDING_APPROVAL', N'CANCELLED')
     AND EXISTS (SELECT 1 FROM acp.Acceptance a WHERE a.ContractId = c.Id AND a.Status = N'APPROVED')
WHERE i.Status = N'POSTED' AND i.PoId IS NULL AND i.PaymentClaimId IS NULL
GROUP BY i.Id, i.InvoiceSeries, i.InvoiceNo, i.InvoiceDate, pa.PartnerName, pr.ProjectCode, i.SubtotalAmount, i.VatAmount
ORDER BY i.InvoiceDate;
