using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Contract liquidation minutes (V046): print data and the editable parts (number, place, representatives, note).</summary>
public sealed class LiquidationRepository(IDbSession db) : RepositoryBase(db), ILiquidationRepository
{
    public Task<LiquidationDto?> GetAsync(long tenantId, long settlementId) =>
        FirstAsync<LiquidationDto?>("""
            SELECT s.Id AS SettlementId, s.Status AS SettlementStatus, s.SettlementDate, l.Id AS LiquidationId, l.LiquidationNo, l.Status AS LiquidationStatus,
                   l.Place, l.OwnerRepName, l.OwnerRepTitle, l.PartnerRepName, l.PartnerRepTitle, l.Note,
                   c.Id AS ContractId, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.SignedDate, c.WarrantyMonths,
                   p.Id AS ProjectId, p.ProjectCode, p.ProjectName,
                   s.ContractValue, s.VariationValue, s.AcceptedValue, s.PaidValue, s.RetentionValue, c.VatRate,
                   co.CompanyName, co.Address AS CompanyAddress, co.TaxCode AS CompanyTaxCode, co.Phone AS CompanyPhone,
                   pt.PartnerName, pt.Address AS PartnerAddress, pt.TaxCode AS PartnerTaxCode, pt.LegalRepresentative AS PartnerLegalRepresentative,
                   COALESCE(py.PayableNo, rv.ReceivableNo) AS RetentionDebtNo, COALESCE(py.DueDate, rv.DueDate) AS RetentionDueDate
            FROM acp.FinalSettlement s
            JOIN ctr.Contract c ON c.Id = s.ContractId
            JOIN ctr.Liquidation l ON l.ContractId = s.ContractId
            JOIN prj.Project p ON p.Id = c.ProjectId
            JOIN core.Company co ON co.Id = s.CompanyId
            JOIN core.Partner pt ON pt.Id = c.PartnerId
            LEFT JOIN fin.Payable py ON py.ContractId = s.ContractId AND py.SourceType = N'RETENTION_RELEASE' AND py.IsDeleted = 0 AND py.Status <> N'CANCELLED'
            LEFT JOIN fin.Receivable rv ON rv.ContractId = s.ContractId AND rv.SourceType = N'RETENTION_RELEASE' AND rv.IsDeleted = 0 AND rv.Status <> N'CANCELLED'
            WHERE s.TenantId = @tenantId AND s.Id = @settlementId AND s.IsDeleted = 0
            """, new { tenantId, settlementId });

    public Task<LiquidationRow?> RowAsync(long contractId, bool forUpdate = false) =>
        FirstAsync<LiquidationRow?>($"""
            SELECT Id, ContractId, LiquidationNo, Note FROM ctr.Liquidation {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE ContractId = @contractId
            """, new { contractId });

    public Task UpdateAsync(long id, LiquidationInput i, long userId) =>
        ExecAsync("""
            UPDATE ctr.Liquidation SET Place = @Place, OwnerRepName = @OwnerRepName, OwnerRepTitle = @OwnerRepTitle, PartnerRepName = @PartnerRepName,
                   PartnerRepTitle = @PartnerRepTitle, Note = @Note, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, i.Place, i.OwnerRepName, i.OwnerRepTitle, i.PartnerRepName, i.PartnerRepTitle, i.Note, userId });

    public Task SetNumberIfMissingAsync(long id, string no, long userId) =>
        ExecAsync("UPDATE ctr.Liquidation SET LiquidationNo = @no, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId WHERE Id = @id AND LiquidationNo IS NULL",
            new { id, no, userId });
}
