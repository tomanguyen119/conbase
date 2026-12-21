using Conbase.Application.Abstractions;
using Conbase.Application.Purchasing;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ---- Cost allocation to WBS / CBS (V063) ---------------------------------------------------------------------------------------------------------
// fin.ProjectLedger stays one entry per source line (its unique index, the general ledger fed from it and the reversal signals depend on that). The split
// over WBS items and cost codes is a versioned allocation of the source document, applied to its ledger entries when read (fin.fn_ProjectCostAllocated):
// share = entry amount × basis / total basis, rounded, the last line taking the remainder – the shares of an entry always add up to the entry.

public static class CostAllocationRules
{
    public const string Allow = "ALLOW";
    public const string Warn = "WARN";
    public const string Block = "BLOCK";
    public static readonly string[] MissingWbsRules = [Allow, Warn, Block];
    public static readonly string[] Methods = ["VALUE", "RATIO", "QUANTITY", "TIME", "FACTOR"];

    /// <summary>Cost sources that can be split (COMMITTED / INCURRED cost postings). Payments (SETTLED) are cash, not cost by work.</summary>
    public static readonly string[] SourceTypes = [Ledger.SourcePo, Ledger.SourceContract, Ledger.SourceVariation, Ledger.SourceStock, Ledger.SourceEquipment,
        Ledger.SourceAcceptance, Ledger.SourceLabor, Ledger.SourceSettlement, Ledger.SourceInvoice, Ledger.SourceExpense, Ledger.SourceCashVoucher,
        Ledger.SourceDepreciation, Ledger.SourceCrewLabor];

    /// <summary>
    /// Documents approved by a person before they post: with the BLOCK rule they need a WBS (on the document or by allocation) first. Equipment costs,
    /// labour batches, cash vouchers and depreciation runs post as they are recorded – they are never blocked and show as "not allocated" instead.
    /// </summary>
    public static readonly string[] Blockable = [Ledger.SourcePo, Ledger.SourceContract, Ledger.SourceVariation, Ledger.SourceStock, Ledger.SourceAcceptance,
        Ledger.SourceSettlement, Ledger.SourceInvoice, Ledger.SourceExpense];

    // BAD-028 (D6-02): the settlement gate (WBS_SETTLED, CostPolicyGate.EnsureSettlementAsync) no longer has a list of sources – every new cost
    // (COST, COMMITTED / INCURRED, amount > 0) posted through LedgerPoster is checked, whatever its SourceType: documents, equipment, labour, cash
    // vouchers, depreciation, purchase-order settlements and drop-ship confirmations, and any source added later
    // (D6-04: piece-rate crew labour, CREW_LABOR, included).

    /// <summary>Sources that take their contract's allocation when they have none of their own (and no WBS on the document).</summary>
    public static readonly string[] InheritFromContract = [Ledger.SourceAcceptance, Ledger.SourceVariation, Ledger.SourceSettlement];

    public const int MaxLines = 200;
    public const decimal MaxBasis = 9_999_999_999_999m;
}

public sealed record ContractLineCostCode(long ContractLineId, long? CostCodeId);

/// <summary>
/// BAD-027 (P12, D6-02): the cost code (CBS) the ledger entries of a contract carry, taken from its BOQ lines (ctr.ContractLine.BoqItemId →
/// est.BoqItem.CostCodeId). An acceptance line carries the code of its contract line's BOQ item; the contract itself, its variations, its final
/// settlement and the adjustment share of an acceptance (source line 0) carry the code shared by all its lines – none when its lines have different
/// codes or a line has none (an allocation then decides, as before). The WBS stays where the allocation rules put it: the WBS on the acceptance, else the
/// contract's split (fin.fn_ProjectCostAllocated, basis CONTRACT); a split line naming a code still overrides the posting's. Entries posted before
/// the fix are not rewritten.
/// </summary>
public sealed class ContractCostCodes(ICostAllocationRepository repo)
{
    public async Task<ContractCostCodeMap> ForContractAsync(long contractId) => new(await repo.ContractLineCostCodesAsync(contractId));
}

public sealed class ContractCostCodeMap(IReadOnlyList<ContractLineCostCode> lines)
{
    private readonly Dictionary<long, long?> byLine = lines.ToDictionary(l => l.ContractLineId, l => l.CostCodeId);

    /// <summary>The code of one contract line (null: a lump-sum line without a contract line, or a BOQ item without a code).</summary>
    public long? ForLine(long? contractLineId) => contractLineId is { } id ? byLine.GetValueOrDefault(id) : null;

    /// <summary>The code every line of the contract shares; null when there are no lines, a line has no code or the codes differ.</summary>
    public long? Shared =>
        lines.Count > 0 && lines.All(l => l.CostCodeId is not null) && lines.Select(l => l.CostCodeId).Distinct().Count() == 1 ? lines[0].CostCodeId : null;
}

/// <summary>A WBS item an allocation in force puts a source's cost on (see <see cref="ICostAllocationRepository.AllocationTargetsAsync"/>).</summary>
public sealed record AllocationTarget(string Kind, long? WbsItemId, long? SourceLineId);

public sealed record CostAllocationLineInput(long? WbsItemId, long? CostCodeId, decimal BasisValue, string? Note);
/// <summary><c>ExpectedVersionNo</c>: the version in force the user started from (null when there was none) – a concurrent change is refused.</summary>
/// <summary>V069 <c>SourceLineId</c>: split one line of the source only (its ledger entries); null = the whole document.</summary>
public sealed record CostAllocationInput(string SourceType, long SourceId, string Method, IReadOnlyList<CostAllocationLineInput> Lines, string? Reason,
    int? ExpectedVersionNo, long? SourceLineId = null);
public sealed record CostAllocationCancelInput(string SourceType, long SourceId, string Reason, int ExpectedVersionNo, long? SourceLineId = null);

public sealed record CostAllocationLineDto(long Id, long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode, string? CostName,
    decimal BasisValue, string? Note, int SortOrder);
public sealed record CostAllocationDto(long Id, int VersionNo, string Method, string Status, string? Reason, DateTime CreatedAt, string? CreatedByName,
    DateTime? ClosedAt, string? ClosedByName)
{
    public IReadOnlyList<CostAllocationLineDto> Lines { get; init; } = [];
    /// <summary>V069: the source line this version splits (null = the whole document).</summary>
    public long? SourceLineId { get; init; }
}

/// <summary>
/// A cost source of the project. <c>Posted</c> false = a document still waiting for approval (allocated in advance). <c>Basis</c>: OWN, DOCUMENT, CONTRACT,
/// NONE or MIXED (entries of the source split differently – e.g. some lines with a WBS on the document). Amounts in the project currency.
/// </summary>
public sealed record CostSourceDto(string SourceType, long SourceId, string? SourceNo, string? Description, string? PartnerName, bool Posted,
    decimal Committed, decimal Incurred, decimal UnallocatedCommitted, decimal UnallocatedIncurred, string Basis, int? ActiveVersionNo, decimal DocumentAmount);

public sealed record CostSplitRow(string Stage, long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode, string? CostName,
    string Basis, decimal Amount);
public sealed record CostSourceDetail(CostSourceDto Source, IReadOnlyList<CostAllocationDto> Versions, IReadOnlyList<CostSplitRow> Split)
{
    /// <summary>V069: the posted lines of the source (what a line split can target), with the version of their own split in force.</summary>
    public IReadOnlyList<CostSourceLineDto> Lines { get; init; } = [];
}

/// <summary>A posted line of a cost source (ledger entries grouped by source line). Amounts in the project currency.</summary>
public sealed record CostSourceLineDto(long SourceLineId, string? Description, string? CostCode, decimal Committed, decimal Incurred, int? ActiveVersionNo);

/// <summary>
/// V069 "spread unallocated cost": every posted source of the project whose cost is entirely not allocated (optionally only of the given types, only of
/// indirect cost codes, only posted in a date range) gets a FACTOR split over the target WBS items weighted by <c>Basis</c>: BUDGET (current budget of
/// each item) or DIRECT_COST (incurred cost already on each item, indirect cost codes excluded). <c>Apply</c> false = preview only.
/// </summary>
public sealed record CostSpreadInput(string Basis, IReadOnlyList<string>? SourceTypes, bool OnlyIndirect, DateOnly? FromDate, DateOnly? ToDate,
    IReadOnlyList<long>? WbsItemIds, string? Reason, bool Apply);
public sealed record CostSpreadTarget(long WbsItemId, string WbsCode, string WbsName, decimal Weight, decimal Percent);
public sealed record CostSpreadSource(string SourceType, long SourceId, string? SourceNo, string? Description, decimal Amount, string Result, string? Message);
public sealed record CostSpreadResult(bool Applied, string Basis, IReadOnlyList<CostSpreadTarget> Targets, IReadOnlyList<CostSpreadSource> Sources,
    int Allocated, int Skipped, IReadOnlyList<string> Notes);
/// <summary>A source whose posted cost is entirely not allocated (candidate for spreading).</summary>
public sealed record UnallocatedSource(string SourceType, long SourceId, string? SourceNo, string? Description, decimal Amount, bool AllIndirect,
    DateOnly LastEntryDate);

public sealed record CostBreakdownRow(long? WbsItemId, string? WbsCode, string? WbsName, long? CostCodeId, string? CostCode, string? CostName,
    decimal Committed, decimal Incurred);
public sealed record CostBreakdown(long ProjectId, string CurrencyCode, string MissingWbsRule, decimal Committed, decimal Incurred,
    decimal UnallocatedCommitted, decimal UnallocatedIncurred, int UnallocatedSources, IReadOnlyList<CostBreakdownRow> Rows);

/// <summary>V064 <c>BudgetOverrunRule</c> NONE / WARN / BLOCK; V065 <c>EacMethod</c> COMMITTED / BUDGET_REMAINING / CPI.</summary>
public sealed record ProjectCostPolicyDto(long ProjectId, string MissingWbsRule, DateTime? UpdatedAt, string? UpdatedByName, string? RowVersion,
    string BudgetOverrunRule = BudgetOverrunRules.None, string EacMethod = EacMethods.Committed);
/// <summary><c>BudgetOverrunRule</c> / <c>EacMethod</c> null = keep the current value.</summary>
public sealed record ProjectCostPolicyInput(string MissingWbsRule, string? RowVersion, string? BudgetOverrunRule = null, string? EacMethod = null);
/// <summary>Current budget and commitment (after allocation) of a project, in total and per cost code – what a new commitment is checked against.</summary>
public sealed record BudgetHeadroom(decimal Budget, decimal Committed, IReadOnlyDictionary<long, (string Code, decimal Budget, decimal Committed)> ByCode);
/// <summary>
/// M-22: a line of an allocation in force of a source – Kind LINE (split of one source line, <c>SourceLineId</c>), OWN (split of the whole document) or
/// CONTRACT (the contract's split, inherited by an acceptance / variation / settlement without WBS) – with the cost code it re-codes to (null = keep).
/// </summary>
public sealed record CommitmentSplitRow(string Kind, long? SourceLineId, long? CostCodeId, decimal BasisValue);

public sealed class CostSourceQuery
{
    /// <summary>true: only sources with an amount not allocated to a WBS item.</summary>
    public bool Unallocated { get; set; }
    public string? SourceType { get; set; }
    public string? Search { get; set; }
}

public sealed record ActiveAllocation(long Id, int VersionNo, string Method);

public static class CostSpreadBases
{
    public const string Budget = "BUDGET", DirectCost = "DIRECT_COST";
    public static readonly string[] All = [Budget, DirectCost];
    public const int MaxSources = 500;
}

public interface ICostAllocationRepository
{
    Task<IReadOnlyList<CostSourceDto>> SourcesAsync(long tenantId, long projectId, CostSourceQuery q);
    Task<CostSourceDto?> SourceAsync(long tenantId, long projectId, string sourceType, long sourceId);
    Task<IReadOnlyList<CostAllocationDto>> VersionsAsync(long projectId, string sourceType, long sourceId);
    Task<IReadOnlyList<CostSplitRow>> SplitAsync(long tenantId, long projectId, string sourceType, long sourceId);
    /// <summary>V069: posted lines of a source (ledger entries grouped by SourceLineId) with the version of their line split in force.</summary>
    Task<IReadOnlyList<CostSourceLineDto>> SourceLinesAsync(long tenantId, long projectId, string sourceType, long sourceId);
    Task<ActiveAllocation?> ActiveAsync(long projectId, string sourceType, long sourceId, long? sourceLineId, bool forUpdate);
    Task<int> MaxVersionAsync(long projectId, string sourceType, long sourceId, long? sourceLineId);
    /// <summary>V069: posted sources whose cost (committed + incurred) is entirely not allocated to a WBS item.</summary>
    Task<IReadOnlyList<UnallocatedSource>> UnallocatedSourcesAsync(long tenantId, long projectId);
    /// <summary>V069: weight of each active, cost-bearing WBS item of the project for spreading – BUDGET or DIRECT_COST.</summary>
    Task<IReadOnlyList<CostSpreadTarget>> SpreadWeightsAsync(long tenantId, long projectId, string basis);
    /// <summary>V069: the ids among <paramref name="ids"/> that are WBS items set not to receive cost.</summary>
    Task<IReadOnlyList<(long Id, string WbsCode)>> NonCostBearingAsync(IReadOnlyCollection<long> ids);
    Task<long> InsertAsync(long tenantId, long companyId, long projectId, CostAllocationInput input, int versionNo, long userId);
    Task InsertLineAsync(long allocationId, CostAllocationLineInput line, int sortOrder);
    Task CloseAsync(long allocationId, string status, long userId);
    Task<IReadOnlyList<long>> ActiveWbsOfProjectAsync(long projectId, IReadOnlyCollection<long> ids);
    Task<IReadOnlyList<long>> ActiveCostCodesAsync(long tenantId, IReadOnlyCollection<long> ids);
    Task<CostBreakdown> BreakdownAsync(long tenantId, long projectId);
    Task<ProjectCostPolicyDto> PolicyAsync(long projectId);
    Task<bool> SavePolicyAsync(long tenantId, long projectId, string rule, string overrunRule, string eacMethod, byte[]? rowVersion, long userId);
    Task<string> MissingWbsRuleAsync(long projectId);
    Task<string> BudgetOverrunRuleAsync(long projectId);
    /// <summary>Null when the project has no current (approved) budget.</summary>
    Task<BudgetHeadroom?> BudgetHeadroomAsync(long projectId);
    Task<string?> CostCodeNameAsync(long costCodeId);
    /// <summary>True when the source has an allocation in force (its own, or its contract's for an acceptance / variation / settlement) that puts every line on a WBS item.</summary>
    Task<bool> HasWbsAllocationAsync(long projectId, string sourceType, long sourceId);
    Task<long> ProjectCompanyAsync(long tenantId, long projectId);
    /// <summary>Settled scopes of the project (V067: settlements APPROVED or REOPEN_PENDING), one row per WBS item covered (scope item and those under it).</summary>
    Task<IReadOnlyList<SettledScope>> SettledScopesAsync(long projectId);
    /// <summary>
    /// WBS items of the allocations in force of a source: its own (Kind OWN, or LINE with the source line it splits), for an acceptance / variation /
    /// settlement its contract's (CONTRACT), for a purchase-order settlement / drop-ship confirmation its order's (PO, with the order line for a line split).
    /// </summary>
    Task<IReadOnlyList<AllocationTarget>> AllocationTargetsAsync(long projectId, string sourceType, long sourceId);
    /// <summary>M-22: the lines of the allocations in force of a source (LINE / OWN) and, for an acceptance / variation / settlement, of its contract (CONTRACT).</summary>
    Task<IReadOnlyList<CommitmentSplitRow>> CommitmentSplitsAsync(long projectId, string sourceType, long sourceId);
    /// <summary>BAD-027: the cost code of the BOQ item of every line of a contract (null where the BOQ item has none).</summary>
    Task<IReadOnlyList<ContractLineCostCode>> ContractLineCostCodesAsync(long contractId);
}

public sealed class CostAllocationService(ICostAllocationRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    private async Task ViewAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.LedgerView);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.LedgerView);
    }

    private async Task ManageAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.BudgetManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.BudgetManage);
    }

    private static void CheckType(string sourceType)
    {
        if (!CostAllocationRules.SourceTypes.Contains(sourceType)) throw ValidationException.For("sourceType", "Loại chứng từ không phân bổ được.");
    }

    public async Task<IReadOnlyList<CostSourceDto>> SourcesAsync(long projectId, CostSourceQuery q)
    {
        await ViewAsync(projectId);
        if (q.SourceType is not null) CheckType(q.SourceType);
        if (q.Search is { Length: > 100 }) throw ValidationException.For("search", "Tối đa 100 ký tự.");
        return await repo.SourcesAsync(me.TenantId, projectId, q);
    }

    public async Task<CostSourceDetail> SourceAsync(long projectId, string sourceType, long sourceId)
    {
        await ViewAsync(projectId);
        CheckType(sourceType);
        var s = await repo.SourceAsync(me.TenantId, projectId, sourceType, sourceId) ?? throw new NotFoundException("Chứng từ chi phí", sourceId);
        return new CostSourceDetail(s, await repo.VersionsAsync(projectId, sourceType, sourceId), await repo.SplitAsync(me.TenantId, projectId, sourceType, sourceId))
        {
            Lines = await repo.SourceLinesAsync(me.TenantId, projectId, sourceType, sourceId),
        };
    }

    public async Task<CostBreakdown> BreakdownAsync(long projectId)
    {
        await ViewAsync(projectId);
        return await repo.BreakdownAsync(me.TenantId, projectId);
    }

    /// <summary>
    /// Saves a new split of a source (the version in force, if any, is superseded – never changed). Checks: the source is a cost document of the project,
    /// 1–200 lines, each line on an active WBS item of the project and / or an active cost code, no line twice, basis &gt; 0; VALUE lines add up to the
    /// source amount, RATIO lines to 100 %. Replacing a split needs a reason.
    /// </summary>
    public async Task<CostSourceDetail> SaveAsync(long projectId, CostAllocationInput input)
    {
        await ManageAsync(projectId);
        CheckType(input.SourceType);
        if (!CostAllocationRules.Methods.Contains(input.Method)) throw ValidationException.For("method", "Phương pháp phân bổ không hợp lệ.");
        if (input.Lines is not { Count: > 0 }) throw ValidationException.For("lines", "Thêm ít nhất một dòng phân bổ.");
        if (input.Lines.Count > CostAllocationRules.MaxLines) throw ValidationException.For("lines", $"Tối đa {CostAllocationRules.MaxLines} dòng.");
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        if (reason is { Length: > 500 }) throw ValidationException.For("reason", "Lý do tối đa 500 ký tự.");
        var source = await repo.SourceAsync(me.TenantId, projectId, input.SourceType, input.SourceId)
            ?? throw ValidationException.For("sourceId", "Chứng từ không phải chi phí của dự án.");
        CostSourceLineDto? sourceLine = null;
        if (input.SourceLineId is { } lineId)
        {
            if (input.SourceType == Ledger.SourceContract)
                throw ValidationException.For("sourceLineId", "Hợp đồng chỉ phân bổ theo cả chứng từ (nghiệm thu, phát sinh, quyết toán kế thừa phân bổ này).");
            sourceLine = (await repo.SourceLinesAsync(me.TenantId, projectId, input.SourceType, input.SourceId)).FirstOrDefault(l => l.SourceLineId == lineId)
                ?? throw ValidationException.For("sourceLineId", "Dòng không thuộc chứng từ hoặc chưa ghi sổ – chỉ phân bổ theo dòng sau khi chứng từ đã ghi sổ.");
        }

        var lines = input.Lines.Select(l => l with { Note = string.IsNullOrWhiteSpace(l.Note) ? null : l.Note.Trim() }).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.WbsItemId is null && l.CostCodeId is null) throw ValidationException.For($"lines[{i}]", $"Dòng {i + 1}: chọn hạng mục WBS hoặc mã chi phí.");
            if (l.BasisValue <= 0 || l.BasisValue > CostAllocationRules.MaxBasis) throw ValidationException.For($"lines[{i}].basisValue", $"Dòng {i + 1}: giá trị phải lớn hơn 0.");
            if (Math.Round(l.BasisValue, 4) != l.BasisValue) throw ValidationException.For($"lines[{i}].basisValue", $"Dòng {i + 1}: tối đa 4 chữ số thập phân.");
            if (l.Note is { Length: > 255 }) throw ValidationException.For($"lines[{i}].note", $"Dòng {i + 1}: ghi chú tối đa 255 ký tự.");
        }
        if (lines.GroupBy(l => (l.WbsItemId, l.CostCodeId)).Any(g => g.Count() > 1))
            throw ValidationException.For("lines", "Một hạng mục WBS / mã chi phí xuất hiện hai lần – gộp lại thành một dòng.");
        var wbsIds = lines.Where(l => l.WbsItemId is not null).Select(l => l.WbsItemId!.Value).Distinct().ToList();
        var okWbs = (await repo.ActiveWbsOfProjectAsync(projectId, wbsIds)).ToHashSet();
        if (wbsIds.FirstOrDefault(id => !okWbs.Contains(id)) is var badWbs and > 0)
            throw ValidationException.For("lines", $"Hạng mục WBS {badWbs} không thuộc dự án, đang ngừng sử dụng hoặc được đặt không nhận chi phí.");
        var codeIds = lines.Where(l => l.CostCodeId is not null).Select(l => l.CostCodeId!.Value).Distinct().ToList();
        var okCodes = (await repo.ActiveCostCodesAsync(me.TenantId, codeIds)).ToHashSet();
        if (codeIds.FirstOrDefault(id => !okCodes.Contains(id)) is var badCode and > 0)
            throw ValidationException.For("lines", $"Mã chi phí {badCode} không tồn tại hoặc đang ngừng dùng.");

        var total = lines.Sum(l => l.BasisValue);
        if (input.Method == "RATIO" && total != 100m) throw ValidationException.For("lines", $"Tổng tỷ lệ phải bằng 100% (đang là {total:0.####}%).");
        if (input.Method == "VALUE")
        {
            var amount = sourceLine is null ? SourceAmount(source) : sourceLine.Incurred != 0 ? sourceLine.Incurred : sourceLine.Committed;
            if (amount <= 0) throw ValidationException.For("method", "Chứng từ chưa có giá trị (hoặc đã hủy) – phân bổ theo tỷ lệ, khối lượng hoặc hệ số.");
            if (total != amount)
                throw ValidationException.For("lines", $"Tổng giá trị phân bổ ({total:N0}) phải bằng giá trị {(sourceLine is null ? "chứng từ" : "dòng")} ({amount:N0}).");
        }

        await EnsureNotSettledAsync(projectId, input.SourceType, input.SourceId, lines.Select(l => l.WbsItemId));
        var companyId = await repo.ProjectCompanyAsync(me.TenantId, projectId);
        await db.InTransactionAsync(async () =>
        {
            var active = await repo.ActiveAsync(projectId, input.SourceType, input.SourceId, input.SourceLineId, forUpdate: true);
            if (active?.VersionNo != input.ExpectedVersionNo)
                throw new ConflictException("Phân bổ của chứng từ vừa được người khác thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (active is not null && reason is null) throw ValidationException.For("reason", "Nhập lý do thay đổi phân bổ.");
            if (active is not null) await repo.CloseAsync(active.Id, "SUPERSEDED", me.UserId);
            var version = await repo.MaxVersionAsync(projectId, input.SourceType, input.SourceId, input.SourceLineId) + 1;
            var id = await repo.InsertAsync(me.TenantId, companyId, projectId, input with { Reason = reason }, version, me.UserId);
            for (var i = 0; i < lines.Count; i++) await repo.InsertLineAsync(id, lines[i], i + 1);
            await audit.WriteAsync(active is null ? "CREATE" : "REALLOCATE", "fin.CostAllocation", id,
                active is null ? null : new { active.Id, active.VersionNo, active.Method },
                new { projectId, input.SourceType, input.SourceId, input.SourceLineId, version, input.Method, reason, lines = lines.Select(l => new { l.WbsItemId, l.CostCodeId, l.BasisValue }) });
        });
        return await SourceAsync(projectId, input.SourceType, input.SourceId);
    }

    /// <summary>Withdraws the split in force (kept as CANCELLED): the source goes back to the WBS on its document, its contract's split, or "not allocated".</summary>
    public async Task<CostSourceDetail> CancelAsync(long projectId, CostAllocationCancelInput input)
    {
        await ManageAsync(projectId);
        CheckType(input.SourceType);
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? throw ValidationException.For("reason", "Nhập lý do hủy phân bổ.") : input.Reason.Trim();
        if (reason.Length > 500) throw ValidationException.For("reason", "Lý do tối đa 500 ký tự.");
        await EnsureNotSettledAsync(projectId, input.SourceType, input.SourceId, []);
        await db.InTransactionAsync(async () =>
        {
            var active = await repo.ActiveAsync(projectId, input.SourceType, input.SourceId, input.SourceLineId, forUpdate: true)
                ?? throw new BusinessRuleException("NO_ALLOCATION", input.SourceLineId is null ? "Chứng từ không có phân bổ đang áp dụng." : "Dòng không có phân bổ riêng đang áp dụng.");
            if (active.VersionNo != input.ExpectedVersionNo)
                throw new ConflictException("Phân bổ của chứng từ vừa được người khác thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.CloseAsync(active.Id, "CANCELLED", me.UserId);
            await audit.WriteAsync("CANCEL", "fin.CostAllocation", active.Id, new { active.VersionNo, active.Method, input.SourceLineId }, new { reason });
        });
        return await SourceAsync(projectId, input.SourceType, input.SourceId);
    }

    /// <summary>
    /// V069: spreads cost that is entirely not allocated (overheads, indirect cost, cost recorded without a WBS) over the project's WBS items in proportion
    /// to their budget or their direct cost – one FACTOR split per source, made by the same rules as a split entered by hand (history, audit, settled
    /// scopes refused). Sources already (partly) allocated are left alone. Preview first (<c>Apply</c> false); applying needs a reason.
    /// </summary>
    public async Task<CostSpreadResult> SpreadAsync(long projectId, CostSpreadInput input)
    {
        await ManageAsync(projectId);
        if (!CostSpreadBases.All.Contains(input.Basis)) throw ValidationException.For("basis", "Cơ sở phân bổ chỉ BUDGET hoặc DIRECT_COST.");
        foreach (var t in input.SourceTypes ?? []) CheckType(t);
        if (input.FromDate is { } f && input.ToDate is { } t2 && t2 < f) throw ValidationException.For("toDate", "Đến ngày phải sau từ ngày.");
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        if (reason is { Length: > 500 }) throw ValidationException.For("reason", "Lý do tối đa 500 ký tự.");
        if (input.Apply && reason is null) throw ValidationException.For("reason", "Nhập lý do phân bổ chi phí chung.");

        var notes = new List<string>();
        var weights = (await repo.SpreadWeightsAsync(me.TenantId, projectId, input.Basis)).ToList();
        if (input.WbsItemIds is { Count: > 0 } only)
        {
            var unknown = only.Where(id => weights.All(w => w.WbsItemId != id)).ToList();
            if (unknown.Count > 0) notes.Add($"{unknown.Count} hạng mục được chọn không có {(input.Basis == CostSpreadBases.Budget ? "ngân sách" : "chi phí trực tiếp")} hoặc không nhận chi phí – bỏ qua.");
            weights = weights.Where(w => only.Contains(w.WbsItemId)).ToList();
        }
        var scopes = await repo.SettledScopesAsync(projectId);
        if (scopes.Any(s => s.ScopeWbsItemId is null)) throw new BusinessRuleException("WBS_SETTLED", "Chi phí dự án đã quyết toán – không phân bổ thêm.");
        var covered = scopes.Where(s => s.CoveredWbsItemId is not null).Select(s => s.CoveredWbsItemId!.Value).ToHashSet();
        if (weights.RemoveAll(w => covered.Contains(w.WbsItemId)) > 0) notes.Add("Hạng mục đã quyết toán chi phí không nhận phân bổ.");
        weights = weights.Where(w => w.Weight > 0).ToList();
        if (weights.Count == 0)
            throw new BusinessRuleException("NO_SPREAD_TARGET", input.Basis == CostSpreadBases.Budget
                ? "Không có hạng mục WBS nào có ngân sách hiện hành để làm cơ sở phân bổ."
                : "Không có hạng mục WBS nào có chi phí trực tiếp để làm cơ sở phân bổ.");
        if (weights.Count > CostAllocationRules.MaxLines) throw ValidationException.For("wbsItemIds", $"Tối đa {CostAllocationRules.MaxLines} hạng mục nhận phân bổ.");
        var sum = weights.Sum(w => w.Weight);
        var targets = weights.OrderBy(w => w.WbsCode, StringComparer.Ordinal)
            .Select(w => w with { Weight = Math.Round(w.Weight, 4), Percent = Math.Round(w.Weight * 100m / sum, 2) }).ToList();

        var types = input.SourceTypes is { Count: > 0 } ts ? ts.ToHashSet() : null;
        var sources = (await repo.UnallocatedSourcesAsync(me.TenantId, projectId))
            .Where(x => types is null || types.Contains(x.SourceType))
            .Where(x => !input.OnlyIndirect || x.AllIndirect)
            .Where(x => (input.FromDate is null || x.LastEntryDate >= input.FromDate) && (input.ToDate is null || x.LastEntryDate <= input.ToDate))
            .ToList();
        if (sources.Count > CostSpreadBases.MaxSources)
            throw ValidationException.For("sourceTypes", $"Có {sources.Count} chứng từ – tối đa {CostSpreadBases.MaxSources} mỗi lần. Thu hẹp theo loại chứng từ hoặc khoảng ngày.");

        var results = new List<CostSpreadSource>();
        var allocated = 0;
        foreach (var src in sources)
        {
            if (!input.Apply) { results.Add(new CostSpreadSource(src.SourceType, src.SourceId, src.SourceNo, src.Description, src.Amount, "PREVIEW", null)); continue; }
            try
            {
                await SaveAsync(projectId, new CostAllocationInput(src.SourceType, src.SourceId, "FACTOR",
                    targets.Select(t => new CostAllocationLineInput(t.WbsItemId, null, t.Weight, null)).ToList(),
                    $"Phân bổ chi phí chung theo {(input.Basis == CostSpreadBases.Budget ? "ngân sách" : "chi phí trực tiếp")}: {reason}", null));
                allocated++;
                results.Add(new CostSpreadSource(src.SourceType, src.SourceId, src.SourceNo, src.Description, src.Amount, "ALLOCATED", null));
            }
            catch (Exception ex) when (ex is BusinessRuleException or ConflictException or ValidationException)
            {
                results.Add(new CostSpreadSource(src.SourceType, src.SourceId, src.SourceNo, src.Description, src.Amount, "SKIPPED", ex.Message));
            }
        }
        if (input.Apply)
            await audit.WriteAsync("SPREAD", "fin.CostAllocation", projectId, null,
                new { projectId, input.Basis, input.SourceTypes, input.OnlyIndirect, input.FromDate, input.ToDate, reason, allocated, targets = targets.Count });
        return new CostSpreadResult(input.Apply, input.Basis, targets, results, allocated, results.Count(r => r.Result == "SKIPPED"), notes);
    }

    /// <summary>
    /// V067: a split may not move cost into or out of a settled scope: refused when the project is settled, or when the WBS items the source's cost lands on
    /// now, or the new lines, are covered by an approved settlement.
    /// </summary>
    private async Task EnsureNotSettledAsync(long projectId, string sourceType, long sourceId, IEnumerable<long?> newWbs)
    {
        var scopes = await repo.SettledScopesAsync(projectId);
        if (scopes.Count == 0) return;
        if (scopes.FirstOrDefault(s => s.ScopeWbsItemId is null) is { } whole)
            throw new BusinessRuleException("WBS_SETTLED", $"Chi phí dự án đã quyết toán ({whole.SettlementNo}) – không thay đổi phân bổ.");
        var covered = scopes.Where(s => s.CoveredWbsItemId is not null).GroupBy(s => s.CoveredWbsItemId!.Value).ToDictionary(g => g.Key, g => g.First());
        var current = (await repo.SplitAsync(me.TenantId, projectId, sourceType, sourceId)).Where(r => r.Amount != 0).Select(r => r.WbsItemId);
        foreach (var w in current.Concat(newWbs))
            if (w is { } id && covered.TryGetValue(id, out var s))
                throw new BusinessRuleException("WBS_SETTLED",
                    $"Hạng mục WBS {s.ScopeWbsCode} đã quyết toán chi phí ({s.SettlementNo}) – không chuyển chi phí vào / ra khỏi hạng mục này. Mở lại quyết toán (có duyệt) nếu cần.");
    }

    /// <summary>The amount a VALUE split must add up to: the incurred cost when the source has any, else its committed cost, else the document amount.</summary>
    internal static decimal SourceAmount(CostSourceDto s) => s.Incurred != 0 ? s.Incurred : s.Committed != 0 ? s.Committed : s.Posted ? 0 : s.DocumentAmount;

    public async Task<ProjectCostPolicyDto> PolicyAsync(long projectId)
    {
        await ViewAsync(projectId);
        return await repo.PolicyAsync(projectId);
    }

    public async Task<ProjectCostPolicyDto> SavePolicyAsync(long projectId, ProjectCostPolicyInput input)
    {
        await ManageAsync(projectId);
        if (!CostAllocationRules.MissingWbsRules.Contains(input.MissingWbsRule)) throw ValidationException.For("missingWbsRule", "Chỉ ALLOW, WARN hoặc BLOCK.");
        if (input.BudgetOverrunRule is { } o && !BudgetOverrunRules.All.Contains(o)) throw ValidationException.For("budgetOverrunRule", "Chỉ NONE, WARN hoặc BLOCK.");
        if (input.EacMethod is { } m && !EacMethods.All.Contains(m)) throw ValidationException.For("eacMethod", "Chỉ COMMITTED, BUDGET_REMAINING hoặc CPI.");
        byte[]? rv = null;
        if (!string.IsNullOrEmpty(input.RowVersion))
        {
            try { rv = Convert.FromBase64String(input.RowVersion); }
            catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
        }
        var before = await repo.PolicyAsync(projectId);
        var overrun = input.BudgetOverrunRule ?? before.BudgetOverrunRule;
        var eac = input.EacMethod ?? before.EacMethod;
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SavePolicyAsync(me.TenantId, projectId, input.MissingWbsRule, overrun, eac, rv, me.UserId))
                throw new ConflictException("Chính sách chi phí được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "fin.ProjectCostPolicy", projectId, new { before.MissingWbsRule, before.BudgetOverrunRule, before.EacMethod },
                new { input.MissingWbsRule, BudgetOverrunRule = overrun, EacMethod = eac });
        });
        return await repo.PolicyAsync(projectId);
    }
}

/// <summary>
/// The checks run by <see cref="LedgerPoster"/> before cost posts: "missing WBS" (project rule BLOCK) and, V064, "budget overrun" (project rule BLOCK):
/// a commitment that would take the committed cost of its cost code, or of the project, above the current budget is refused. Projects without a current
/// budget are not checked; reversals and other stages never are.
/// </summary>
public sealed class CostPolicyGate(ICostAllocationRepository repo)
{
    public async Task EnsureAsync(IReadOnlyList<LedgerPosting> postings)
    {
        await EnsureCostBearingAsync(postings);
        await EnsureWbsAsync(postings);
        await EnsureSettlementAsync(postings);
        await EnsureBudgetAsync(postings);
    }

    /// <summary>
    /// V067 / BAD-028: new cost (COST, COMMITTED / INCURRED, amount &gt; 0) of <b>any</b> source is refused (WBS_SETTLED) when it lands on a settled scope –
    /// the whole project, or a WBS item covered by an approved settlement. Where each posting lands follows fin.fn_ProjectCostAllocated: the split of its
    /// source line, else the split of the source, else the WBS on the posting, else the split it inherits (its contract's for an acceptance / variation /
    /// settlement, its order's for a purchase-order settlement / drop-ship confirmation). Reversals (amount &lt; 0) pass and show on the settlement as
    /// "posted after approval". The one gate for every cost source: <see cref="LedgerPoster"/> runs it before each posting (via <see cref="EnsureAsync"/>);
    /// it may also be called directly to check postings before anything is written.
    /// </summary>
    public async Task EnsureSettlementAsync(IReadOnlyList<LedgerPosting> postings)
    {
        var cost = postings.Where(p => p.Category == Ledger.Cost && p.Stage is Ledger.Committed or Ledger.Incurred && p.Amount > 0).ToList();
        foreach (var project in cost.GroupBy(p => p.ProjectId))
        {
            var scopes = await repo.SettledScopesAsync(project.Key);
            if (scopes.Count == 0) continue;
            if (scopes.FirstOrDefault(s => s.ScopeWbsItemId is null) is { } whole)
                throw new BusinessRuleException("WBS_SETTLED",
                    $"Chi phí dự án đã quyết toán ({whole.SettlementNo}) – không ghi thêm chi phí. Mở lại quyết toán (có duyệt) nếu cần ghi nhận.");
            var covered = scopes.Where(s => s.CoveredWbsItemId is not null).GroupBy(s => s.CoveredWbsItemId!.Value).ToDictionary(g => g.Key, g => g.First());
            foreach (var source in project.GroupBy(p => (p.SourceType, p.SourceId)))
            {
                var targets = await repo.AllocationTargetsAsync(project.Key, source.Key.SourceType, source.Key.SourceId);
                foreach (var w in source.SelectMany(p => LandingWbs(p, targets)))
                    if (w is { } id && covered.TryGetValue(id, out var s))
                        throw new BusinessRuleException("WBS_SETTLED",
                            $"Hạng mục WBS {s.ScopeWbsCode} đã quyết toán chi phí ({s.SettlementNo}) – không ghi thêm chi phí vào hạng mục này. "
                            + "Chọn hạng mục khác hoặc mở lại quyết toán (có duyệt).");
            }
        }
    }

    /// <summary>The WBS items a posting lands on, in the order of fin.fn_ProjectCostAllocated (LINE → OWN → DOCUMENT → CONTRACT / PO).</summary>
    public static IEnumerable<long?> LandingWbs(LedgerPosting p, IReadOnlyList<AllocationTarget> targets)
    {
        var line = targets.Where(t => t.Kind == "LINE" && t.SourceLineId == p.SourceLineId).ToList();
        if (line.Count > 0) return line.Select(t => t.WbsItemId);
        var own = targets.Where(t => t.Kind == "OWN").ToList();
        if (own.Count > 0) return own.Select(t => t.WbsItemId);
        if (p.WbsItemId is not null) return [p.WbsItemId];
        var contract = targets.Where(t => t.Kind == "CONTRACT").ToList();
        if (contract.Count > 0) return contract.Select(t => t.WbsItemId);
        var poLine = targets.Where(t => t.Kind == "PO" && t.SourceLineId is not null && t.SourceLineId == p.SourceLineId).ToList();
        if (poLine.Count > 0) return poLine.Select(t => t.WbsItemId);
        return targets.Where(t => t.Kind == "PO" && t.SourceLineId is null).Select(t => t.WbsItemId);
    }

    private async Task EnsureBudgetAsync(IReadOnlyList<LedgerPosting> postings)
    {
        var commitments = postings.Where(p => p.Category == Ledger.Cost && p.Stage == Ledger.Committed && p.Amount > 0
                                             && CostAllocationRules.Blockable.Contains(p.SourceType)).ToList();
        foreach (var project in commitments.GroupBy(p => p.ProjectId))
        {
            if (await repo.BudgetOverrunRuleAsync(project.Key) != BudgetOverrunRules.Block) continue;
            if (await repo.BudgetHeadroomAsync(project.Key) is not { } h) continue;
            // M-22: a commitment counts on the cost code(s) its allocation puts it on (as fin.fn_ProjectCostAllocated) – a contract / variation is
            // posted without a code, its split decides
            var byCode = new Dictionary<long, decimal>();
            foreach (var source in project.GroupBy(p => (p.SourceType, p.SourceId)))
            {
                var splits = await repo.CommitmentSplitsAsync(project.Key, source.Key.SourceType, source.Key.SourceId);
                foreach (var p in source)
                    foreach (var (code, amount) in CostCodeShares(p, splits))
                        if (code is { } c) byCode[c] = byCode.GetValueOrDefault(c) + amount;
            }
            foreach (var code in byCode)
            {
                var add = code.Value;
                var (name, budget, committed) = h.ByCode.TryGetValue(code.Key, out var c) ? c : (await CodeNameAsync(code.Key), 0m, 0m);
                if (committed + add > budget)
                    throw new BusinessRuleException("BUDGET_EXCEEDED",
                        $"Vượt ngân sách mã chi phí {name}: ngân sách {budget:N0}, đã cam kết {committed:N0}, chứng từ này {add:N0}. "
                        + "Điều chỉnh ngân sách (phiên bản mới) hoặc đổi quy tắc vượt ngân sách của dự án, rồi duyệt lại.");
            }
            var total = project.Sum(p => p.Amount);
            if (h.Committed + total > h.Budget)
                throw new BusinessRuleException("BUDGET_EXCEEDED",
                    $"Vượt tổng ngân sách dự án: ngân sách {h.Budget:N0}, đã cam kết {h.Committed:N0}, chứng từ này {total:N0}. "
                    + "Điều chỉnh ngân sách (phiên bản mới) hoặc đổi quy tắc vượt ngân sách của dự án, rồi duyệt lại.");
        }
    }

    /// <summary>
    /// Where a posting lands by cost code, following the allocation rules of fin.fn_ProjectCostAllocated: the split of its source line, else the
    /// document split, else – an acceptance / variation / settlement posted without WBS – the contract's split; a split line without a code keeps the
    /// posting's code. No split: the posting's own code.
    /// </summary>
    public static IEnumerable<(long? CostCodeId, decimal Amount)> CostCodeShares(LedgerPosting p, IReadOnlyList<CommitmentSplitRow> splits)
    {
        var lines = splits.Where(s => s.Kind == "LINE" && s.SourceLineId == p.SourceLineId).ToList();
        if (lines.Count == 0) lines = splits.Where(s => s.Kind == "OWN").ToList();
        if (lines.Count == 0 && p.WbsItemId is null) lines = splits.Where(s => s.Kind == "CONTRACT").ToList();
        var total = lines.Sum(l => l.BasisValue);
        if (lines.Count == 0 || total == 0) return [(p.CostCodeId, p.Amount)];
        return lines.Select(l => (l.CostCodeId ?? p.CostCodeId, p.Amount * l.BasisValue / total)).ToList();
    }

    /// <summary>V069: new cost may not be written on a WBS item set not to receive cost (a summary / heading item). Reversals pass.</summary>
    private async Task EnsureCostBearingAsync(IReadOnlyList<LedgerPosting> postings)
    {
        var ids = postings.Where(p => p.Category == Ledger.Cost && p.Amount > 0 && p.WbsItemId is not null).Select(p => p.WbsItemId!.Value).Distinct().ToList();
        if (ids.Count == 0) return;
        if ((await repo.NonCostBearingAsync(ids)).FirstOrDefault() is { Id: > 0 } bad)
            throw new BusinessRuleException("WBS_NOT_COST_BEARING",
                $"Hạng mục WBS {bad.WbsCode} được đặt không nhận chi phí (hạng mục tổng hợp) – chọn hạng mục con, hoặc bật “Nhận chi phí” ở WBS Builder.");
    }

    private async Task<string> CodeNameAsync(long costCodeId) => await repo.CostCodeNameAsync(costCodeId) ?? costCodeId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private async Task EnsureWbsAsync(IReadOnlyList<LedgerPosting> postings)
    {
        var checkedRules = new Dictionary<long, string>();
        var sources = postings
            .Where(p => p.Category == Ledger.Cost && p.Stage is Ledger.Committed or Ledger.Incurred && p.Amount > 0 && p.WbsItemId is null
                        && CostAllocationRules.Blockable.Contains(p.SourceType))
            .Select(p => (p.ProjectId, p.SourceType, p.SourceId)).Distinct();
        foreach (var (projectId, type, id) in sources)
        {
            if (!checkedRules.TryGetValue(projectId, out var rule)) checkedRules[projectId] = rule = await repo.MissingWbsRuleAsync(projectId);
            if (rule != CostAllocationRules.Block || await repo.HasWbsAllocationAsync(projectId, type, id)) continue;
            throw new BusinessRuleException("WBS_REQUIRED",
                "Dự án yêu cầu phân bổ WBS trước khi ghi chi phí: chọn hạng mục WBS trên chứng từ hoặc phân bổ ở Dự án → Tài chính → Phân bổ chi phí, rồi duyệt lại.");
        }
    }
}
