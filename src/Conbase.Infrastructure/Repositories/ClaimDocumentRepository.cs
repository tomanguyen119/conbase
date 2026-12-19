using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

public sealed class ClaimDocumentRepository(IDbSession db) : RepositoryBase(db), IClaimDocumentRepository
{
    public async Task<IReadOnlyList<ClaimDocumentDto>> ListAsync(long claimId) =>
        (await QueryAsync<ClaimDocumentDto>("""
            SELECT i.Id, i.SortOrder, i.DocType, i.Title, i.IsRequired, i.IsReceived, i.ReceivedAt, u.FullName AS ReceivedByName,
                   i.DocumentId, d.DocumentNo, d.Title AS DocumentTitle, i.Note
            FROM acp.PaymentClaimDocument i
            LEFT JOIN core.AppUser u ON u.Id = i.ReceivedBy
            LEFT JOIN doc.Document d ON d.Id = i.DocumentId AND d.IsDeleted = 0
            WHERE i.ClaimId = @claimId ORDER BY i.SortOrder, i.Id
            """, new { claimId })).ToList();

    public Task<ClaimDocumentRow?> RowAsync(long claimId, long itemId) =>
        FirstAsync<ClaimDocumentRow>("SELECT Id, ClaimId, DocType, Title, IsRequired, IsReceived FROM acp.PaymentClaimDocument WHERE Id = @itemId AND ClaimId = @claimId",
            new { claimId, itemId });

    public Task<int> CountAsync(long claimId) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM acp.PaymentClaimDocument WHERE ClaimId = @claimId", new { claimId });

    public Task InsertAsync(long tenantId, long claimId, int sortOrder, string type, string title, bool required, long userId) =>
        ExecAsync("""
            INSERT acp.PaymentClaimDocument(TenantId, ClaimId, SortOrder, DocType, Title, IsRequired, CreatedBy)
            VALUES (@tenantId, @claimId, @sortOrder, @type, @title, @required, @userId)
            """, new { tenantId, claimId, sortOrder, type, title, required, userId });

    public async Task<bool> TitleExistsAsync(long claimId, string title, long? exceptId = null) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM acp.PaymentClaimDocument WHERE ClaimId = @claimId AND Title = @title AND (@exceptId IS NULL OR Id <> @exceptId)",
            new { claimId, title, exceptId }) > 0;

    public Task UpdateAsync(long itemId, bool required, bool received, long? documentId, string? note, long userId) =>
        ExecAsync("""
            UPDATE acp.PaymentClaimDocument SET IsRequired = @required,
                   ReceivedAt = CASE WHEN @received = 0 THEN NULL WHEN IsReceived = 1 THEN ReceivedAt ELSE sysutcdatetime() END,
                   ReceivedBy = CASE WHEN @received = 0 THEN NULL WHEN IsReceived = 1 THEN ReceivedBy ELSE @userId END,
                   IsReceived = @received, DocumentId = @documentId, Note = @note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @itemId
            """, new { itemId, required, received, documentId, note, userId });

    public Task DeleteAsync(long itemId) => ExecAsync("DELETE acp.PaymentClaimDocument WHERE Id = @itemId", new { itemId });

    public async Task<ClaimEvidence> EvidenceAsync(long claimId, string direction) =>
        (await FirstAsync<ClaimEvidence>(direction == "RECEIVABLE"
            ? """
              SELECT (SELECT COUNT(*) FROM acp.PaymentClaimAcceptance WHERE ClaimId = @claimId) AS Acceptances,
                     (SELECT COUNT(*) FROM fin.ArInvoice WHERE PaymentClaimId = @claimId AND Status = N'POSTED' AND IsDeleted = 0) AS Invoices,
                     STUFF((SELECT N', ' + InvoiceNo FROM fin.ArInvoice WHERE PaymentClaimId = @claimId AND Status = N'POSTED' AND IsDeleted = 0
                            FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS InvoiceNos
              """
            : """
              SELECT (SELECT COUNT(*) FROM acp.PaymentClaimAcceptance WHERE ClaimId = @claimId) AS Acceptances,
                     (SELECT COUNT(*) FROM fin.ApInvoice WHERE PaymentClaimId = @claimId AND Status = N'POSTED' AND IsDeleted = 0) AS Invoices,
                     STUFF((SELECT N', ' + InvoiceNo FROM fin.ApInvoice WHERE PaymentClaimId = @claimId AND Status = N'POSTED' AND IsDeleted = 0
                            FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS InvoiceNos
              """, new { claimId }))!;
}

public sealed class ReconciliationRepository(IDbSession db) : RepositoryBase(db), IReconciliationRepository
{
    public Task<ContractReconciliation?> HeaderAsync(long tenantId, long contractId) =>
        FirstAsync<ContractReconciliation>("""
            SELECT c.Id AS ContractId, c.ContractNo, c.ContractName, c.Direction, c.ProjectId, p.ProjectCode, pt.PartnerName, c.Status,
                   c.OriginalValue, c.ApprovedVariationValue AS VariationValue, c.VatRate
            FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE c.TenantId = @tenantId AND c.Id = @contractId AND c.IsDeleted = 0
            """, new { tenantId, contractId });

    public async Task<IReadOnlyList<ReconAcceptance>> AcceptancesAsync(long contractId) =>
        (await QueryAsync<ReconAcceptance>("""
            SELECT Id, AcceptanceNo, AcceptanceDate, TotalAmount, Status FROM acp.Acceptance
            WHERE ContractId = @contractId AND IsDeleted = 0 AND Status NOT IN (N'CANCELLED', N'REJECTED') ORDER BY AcceptanceDate, Id
            """, new { contractId })).ToList();

    public async Task<IReadOnlyList<ReconClaim>> ClaimsAsync(long contractId, string direction)
    {
        var inv = direction == "REVENUE" ? "fin.ArInvoice" : "fin.ApInvoice";
        return (await QueryAsync<ReconClaim>($"""
            SELECT pc.Id AS ClaimId, pc.ClaimNo, pc.PeriodNo, pc.ClaimDate, pc.Status, pc.GrossAmount, pc.VatAmount, pc.NetAmount, pc.CertifiedAmount,
                   STUFF((SELECT N', ' + a.AcceptanceNo FROM acp.PaymentClaimAcceptance x JOIN acp.Acceptance a ON a.Id = x.AcceptanceId WHERE x.ClaimId = pc.Id
                          FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS AcceptanceNos,
                   ISNULL(i.Cnt, 0) AS InvoiceCount,
                   STUFF((SELECT N', ' + InvoiceNo FROM {inv} WHERE PaymentClaimId = pc.Id AND Status = N'POSTED' AND IsDeleted = 0
                          FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS InvoiceNos, ISNULL(i.Sub, 0) AS InvoiceSubtotal, ISNULL(i.Vat, 0) AS InvoiceVat,
                   COALESCE(py.Amount, rv.Amount) AS DebtAmount, COALESCE(py.PaidAmount, rv.ReceivedAmount) AS DebtSettled
            FROM acp.PaymentClaim pc
            OUTER APPLY (SELECT COUNT(*) AS Cnt, SUM(SubtotalAmount) AS Sub, SUM(VatAmount) AS Vat
                         FROM {inv} WHERE PaymentClaimId = pc.Id AND Status = N'POSTED' AND IsDeleted = 0) i
            LEFT JOIN fin.Payable py ON py.PaymentClaimId = pc.Id AND py.IsDeleted = 0 AND py.Status <> N'CANCELLED'
            LEFT JOIN fin.Receivable rv ON rv.PaymentClaimId = pc.Id AND rv.IsDeleted = 0 AND rv.Status <> N'CANCELLED'
            WHERE pc.ContractId = @contractId AND pc.IsDeleted = 0 ORDER BY pc.PeriodNo, pc.Id
            """, new { contractId })).ToList();
    }

    public async Task<IReadOnlyList<ReconInvoice>> InvoicesAsync(long contractId, string direction)
    {
        var inv = direction == "REVENUE" ? "fin.ArInvoice" : "fin.ApInvoice";
        // invoices of the contract, and invoices of its claims recorded without the contract
        return (await QueryAsync<ReconInvoice>($"""
            SELECT i.Id, i.InvoiceNo, i.InvoiceDate, i.SubtotalAmount, i.VatAmount, i.PaymentClaimId AS ClaimId, pc.ClaimNo, pc.Status AS ClaimStatus
            FROM {inv} i LEFT JOIN acp.PaymentClaim pc ON pc.Id = i.PaymentClaimId
            WHERE i.IsDeleted = 0 AND i.Status = N'POSTED'
              AND (i.ContractId = @contractId OR pc.ContractId = @contractId)
            ORDER BY i.InvoiceDate, i.Id
            """, new { contractId })).ToList();
    }

    public async Task<IReadOnlyList<long>> UnclaimedAsync(long contractId) =>
        (await QueryAsync<long>("""
            SELECT a.Id FROM acp.Acceptance a
            WHERE a.ContractId = @contractId AND a.IsDeleted = 0 AND a.Status = N'APPROVED'
              AND NOT EXISTS (SELECT 1 FROM acp.PaymentClaimAcceptance x WHERE x.AcceptanceId = a.Id)
            """, new { contractId })).ToList();
}
