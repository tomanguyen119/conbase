using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ------------------------------------------------------------------ contract liquidation minutes (biên bản thanh lý hợp đồng, V046)

public sealed record LiquidationInput(string? Place, string? OwnerRepName, string? OwnerRepTitle, string? PartnerRepName, string? PartnerRepTitle, string? Note);

/// <summary>Everything the printed minutes show. Figures come from the final settlement; parties from the company and the contract's partner.</summary>
public sealed record LiquidationDto(long SettlementId, string SettlementStatus, DateOnly SettlementDate, long LiquidationId, string? LiquidationNo,
    string LiquidationStatus, string? Place, string? OwnerRepName, string? OwnerRepTitle, string? PartnerRepName, string? PartnerRepTitle, string? Note,
    long ContractId, string ContractNo, string ContractName, string ContractType, string Direction, DateOnly? SignedDate, int WarrantyMonths,
    long ProjectId, string ProjectCode, string ProjectName,
    decimal ContractValue, decimal VariationValue, decimal AcceptedValue, decimal PaidValue, decimal RetentionValue, decimal VatRate,
    string CompanyName, string? CompanyAddress, string? CompanyTaxCode, string? CompanyPhone,
    string PartnerName, string? PartnerAddress, string? PartnerTaxCode, string? PartnerLegalRepresentative,
    string? RetentionDebtNo, DateOnly? RetentionDueDate)
{
    /// <summary>Accepted (final) value − paid − retention held: what is still owed when the minutes are signed (0 when everything is settled).</summary>
    public decimal Remaining => AcceptedValue - PaidValue - RetentionValue;
    /// <summary>Bên A = the party ordering the work: the investor for a revenue contract, the company for a cost contract.</summary>
    public bool CompanyIsPartyA => Direction == "COST";
}

public sealed record LiquidationRow(long Id, long ContractId, string? LiquidationNo, string? Note);

public interface ILiquidationRepository
{
    Task<LiquidationDto?> GetAsync(long tenantId, long settlementId);
    Task<LiquidationRow?> RowAsync(long contractId, bool forUpdate = false);
    Task UpdateAsync(long id, LiquidationInput input, long userId);
    /// <summary>Gives the minutes their number when they have none yet.</summary>
    Task SetNumberIfMissingAsync(long id, string no, long userId);
}

public sealed class LiquidationService(ILiquidationRepository repo, IClaimRepository claims, IAcceptanceRepository contracts, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering)
{
    public async Task<LiquidationDto> GetAsync(long settlementId)
    {
        await SettlementAsync(settlementId, Permissions.Contract.View);
        return await repo.GetAsync(me.TenantId, settlementId) ?? throw new NotFoundException("Biên bản thanh lý", settlementId);
    }

    /// <summary>
    /// Place and representatives can be completed at any time (they are needed to print and sign); the note (other agreed terms) only while the
    /// settlement is a draft – what was approved is not rewritten. The minutes get their number on the first save.
    /// </summary>
    public async Task<LiquidationDto> UpdateAsync(long settlementId, LiquidationInput input)
    {
        var s = await SettlementAsync(settlementId, Permissions.Contract.Manage);
        var clean = new LiquidationInput(AdminService.Optional(input.Place, "place", 255), AdminService.Optional(input.OwnerRepName, "ownerRepName", 150),
            AdminService.Optional(input.OwnerRepTitle, "ownerRepTitle", 150), AdminService.Optional(input.PartnerRepName, "partnerRepName", 150),
            AdminService.Optional(input.PartnerRepTitle, "partnerRepTitle", 150), AdminService.Optional(input.Note, "note", 4000));
        await db.InTransactionAsync(async () =>
        {
            var row = await repo.RowAsync(s.ContractId, forUpdate: true) ?? throw new NotFoundException("Biên bản thanh lý", settlementId);
            var locked = (await claims.SettlementAsync(me.TenantId, settlementId, forUpdate: true))!;
            if (locked.Status != "DRAFT" && (clean.Note ?? "") != (row.Note ?? ""))
                throw new BusinessRuleException("INVALID_STATUS", "Quyết toán đã trình / đã duyệt – không sửa nội dung thỏa thuận; chỉ bổ sung địa điểm, người đại diện.");
            await repo.UpdateAsync(row.Id, clean, me.UserId);
            if (row.LiquidationNo is null) await repo.SetNumberIfMissingAsync(row.Id, await numbering.NextAsync("LIQUIDATION", "BBTL"), me.UserId);
            await audit.WriteAsync("UPDATE", "ctr.Liquidation", row.Id, new { row.Note }, clean);
        });
        return (await repo.GetAsync(me.TenantId, settlementId))!;
    }

    private async Task<SettlementRow> SettlementAsync(long settlementId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var s = await claims.SettlementAsync(me.TenantId, settlementId);
        if (s is null || s.CompanyId != me.CompanyId) throw new NotFoundException("Quyết toán hợp đồng", settlementId);
        var c = await contracts.ContractAsync(me.TenantId, s.ContractId) ?? throw new NotFoundException("Hợp đồng", s.ContractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, permission);
        return s;
    }
}
