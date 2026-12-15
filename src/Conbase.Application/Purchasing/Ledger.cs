using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

/// <summary>
/// One posting into fin.ProjectLedger. COMMITTED and INCURRED amounts are excluding VAT (VAT is recoverable and not a project cost);
/// SETTLED amounts are the cash actually paid / received (confirmed payment orders, recorded receipts), i.e. including VAT and net of retention.
/// </summary>
public sealed record LedgerPosting(long ProjectId, string Category, string Stage, long? CostCodeId, long? PartnerId, decimal Amount,
    string SourceType, long SourceId, long SourceLineId, string? Description);

public sealed record LedgerEntryDto(long Id, DateOnly EntryDate, string Category, string Stage, string SourceType, long SourceId, string? SourceNo,
    long? CostCodeId, string? CostCode, long? PartnerId, string? PartnerName, decimal Amount, long? ReversalOfId, string? Description, DateTime CreatedAt);

public sealed record LedgerSourceTotal(string Category, string Stage, string SourceType, decimal Amount, int Entries);

/// <summary>
/// Cost position of a project. <see cref="PoReconciled"/> proves that the COMMITTED postings from purchase orders equal the value of
/// purchase orders currently in a committed state (approved and not cancelled) – the phase-3 integrity condition.
/// </summary>
public sealed record ProjectCostSummary(long ProjectId, string CurrencyCode, decimal BudgetAmount, decimal ContractValue,
    decimal CommittedCost, decimal IncurredCost, decimal SettledCost, decimal CommittedRevenue, decimal BudgetRemaining,
    decimal PoCommittedLedger, decimal PoCommittedDocuments, decimal ContractCommittedLedger, decimal ContractCommittedDocuments,
    bool PoReconciled, bool ContractReconciled, decimal StockIncurredLedger, decimal StockIncurredDocuments, decimal EquipmentIncurredLedger,
    decimal EquipmentIncurredDocuments, bool StockReconciled, bool EquipmentReconciled, decimal IncurredRevenue, decimal SettledRevenue,
    decimal AcceptanceIncurredLedger, decimal AcceptanceIncurredDocuments, bool AcceptanceReconciled, decimal PaymentSettledLedger,
    decimal PaymentSettledDocuments, bool PaymentReconciled, IReadOnlyList<LedgerSourceTotal> BySource);

public sealed class LedgerQuery : ListQuery
{
    public string? Stage { get; set; }
    public string? SourceType { get; set; }
}

public interface ILedgerRepository
{
    Task PostAsync(long tenantId, long companyId, DateOnly entryDate, IReadOnlyList<LedgerPosting> postings);
    /// <summary>Appends a reversal for every not-yet-reversed posting of the source. Returns the number of reversal entries.</summary>
    Task<int> ReverseAsync(long tenantId, string sourceType, long sourceId, DateOnly entryDate, string description);
    Task<PagedResult<LedgerEntryDto>> ListAsync(long tenantId, long projectId, LedgerQuery q);
    Task<ProjectCostSummary> SummaryAsync(long tenantId, long projectId);
}

/// <summary>Read side of the project cost ledger (write side is used by the document handlers).</summary>
public sealed class LedgerService(ILedgerRepository repo, ICurrentUser me, IAuthorizationService authz)
{
    public static readonly string[] SourceTypes = [Ledger.SourcePo, Ledger.SourceContract, Ledger.SourceVariation, Ledger.SourceStock, Ledger.SourceEquipment,
        Ledger.SourceAcceptance, Ledger.SourcePayment, Ledger.SourceReceipt, Ledger.SourceLabor, Ledger.SourceSettlement, Ledger.SourceInvoice, Ledger.SourceExpense,
        Ledger.SourceArInvoice, Ledger.SourceReceiptVoucher, Ledger.SourceCashVoucher, Ledger.SourceDepreciation];

    public async Task<ProjectCostSummary> SummaryAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.LedgerView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.LedgerView);
        return await repo.SummaryAsync(me.TenantId, projectId);
    }

    public async Task<PagedResult<LedgerEntryDto>> ListAsync(long projectId, LedgerQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.LedgerView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.LedgerView);
        if (q.Stage is not null && q.Stage is not (Ledger.Committed or Ledger.Incurred or Ledger.Settled)) throw ValidationException.For("stage", "Giai đoạn không hợp lệ.");
        if (q.SourceType is not null && !SourceTypes.Contains(q.SourceType)) throw ValidationException.For("sourceType", "Nguồn không hợp lệ.");
        return await repo.ListAsync(me.TenantId, projectId, q);
    }
}

/// <summary>Posting helper shared by purchase orders, contracts and variations: every posting date must be in an open fiscal period.</summary>
/// The period is checked against the document's own company (not the approver's request context).
public sealed class LedgerPoster(ILedgerRepository repo, IAdminRepository admin, ICurrentUser me, IClock clock)
{
    public async Task PostAsync(long tenantId, long companyId, IReadOnlyList<LedgerPosting> postings)
    {
        if (postings.Count == 0) return;
        await EnsureOpenAsync(tenantId, companyId);
        await repo.PostAsync(tenantId, companyId, clock.Today, postings);
    }

    /// <summary>Posts with the source document's own date (e.g. a stock document); that date must be in an open period.</summary>
    public async Task PostAtAsync(long tenantId, long companyId, DateOnly date, IReadOnlyList<LedgerPosting> postings)
    {
        if (postings.Count == 0) return;
        if (await admin.IsDateInClosedPeriodAsync(tenantId, companyId, date))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – không thể ghi sổ chi phí.");
        await repo.PostAsync(tenantId, companyId, date, postings);
    }

    public async Task<int> ReverseAsync(long companyId, string sourceType, long sourceId, string description)
    {
        await EnsureOpenAsync(me.TenantId, companyId);
        return await repo.ReverseAsync(me.TenantId, sourceType, sourceId, clock.Today, description);
    }

    private async Task EnsureOpenAsync(long tenantId, long companyId)
    {
        if (await admin.IsDateInClosedPeriodAsync(tenantId, companyId, clock.Today))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {clock.Today:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ – không thể ghi sổ chi phí.");
    }
}
