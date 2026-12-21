using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public sealed class AcceptanceQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? ContractId { get; set; }
    public string? AcceptanceType { get; set; }
    /// <summary>Only approved acceptances that are not yet in a payment claim.</summary>
    public bool Unclaimed { get; set; }
}

public sealed record AcceptanceListItem(long Id, string AcceptanceNo, string AcceptanceType, long ProjectId, string ProjectCode, string ProjectName,
    long? ContractId, string? ContractNo, string? Direction, string? PartnerName, DateOnly AcceptanceDate, DateOnly? PeriodFrom, DateOnly? PeriodTo,
    bool IsInternal, decimal TotalAmount, string Status, long? ClaimId, string? ClaimNo);
public sealed record AcceptanceLineDto(long Id, long? BoqItemId, string? ItemNo, string Description, string? UomCode, long? ContractLineId,
    decimal ContractQuantity, decimal PreviousQuantity, decimal CurrentQuantity, decimal CumulativeQuantity, decimal UnitPrice, decimal Amount, string? Note);
public sealed record AcceptanceDetail(long Id, string AcceptanceNo, string AcceptanceType, long ProjectId, string ProjectCode, string ProjectName,
    long? ContractId, string? ContractNo, string? ContractName, string? Direction, long? PartnerId, string? PartnerName, long? WbsItemId, string? WbsName,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, DateOnly AcceptanceDate, bool IsInternal, decimal TotalAmount, long? WorkflowInstanceId, DateTime? ApprovedAt,
    string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName, long? ClaimId, string? ClaimNo, decimal LedgerIncurred,
    IReadOnlyList<AcceptanceLineDto> Lines)
{
    /// <summary>V098: share of the contract's adjustment lines (award discount / shipping / other) carried by this acceptance – included in TotalAmount.</summary>
    public decimal AdjustmentAmount { get; init; }
    /// <summary>V104: reason given by the author for accepting more than the verified site quantity (null = none).</summary>
    public string? OverSiteReason { get; init; }
    /// <summary>V104: at least one BOQ item goes past the verified site quantity (allowed only with a reason, project rule SECOND_APPROVER).</summary>
    public bool OverSiteQuantity { get; init; }
}
/// <summary>
/// V098: figures to spread a contract's adjustment lines over its measured acceptances. LinesBase: contract line value (quantity × price, without
/// variations); AcceptedBefore / AdjustedBefore: line value and adjustment share of the contract's other approved acceptances; LinesNow: this one's.
/// </summary>
public sealed record ContractAdjustmentBasis(decimal Adjustments, decimal LinesBase, decimal AcceptedBefore, decimal AdjustedBefore, decimal LinesNow,
    string CurrencyCode)
{
    /// <summary>Cumulative share (capped at the full adjustment once the contract line value is reached) minus what approved acceptances carry.</summary>
    public decimal Share()
    {
        if (Adjustments == 0 || LinesBase <= 0) return 0;
        var cumulative = AcceptedBefore + LinesNow;
        var cum = cumulative >= LinesBase ? Adjustments
            : Math.Round(Adjustments * cumulative / LinesBase, Rfqs.AwardAdjustments.Decimals(CurrencyCode), MidpointRounding.AwayFromZero);
        return LinesNow == 0 ? 0 : cum - AdjustedBefore;
    }
}
/// <summary>
/// A line of an acceptance. With BOQ lines: <paramref name="BoqItemId"/> and the quantity. V072 – contract without BOQ lines (lump sum): no BOQ item,
/// <paramref name="Description"/> names the stage accepted and <paramref name="Quantity"/> is the value accepted this time (contract currency, before VAT).
/// </summary>
public sealed record AcceptanceLineInput(long? BoqItemId, decimal Quantity, string? Note, string? Description = null);
public sealed record AcceptanceInput(string AcceptanceType, long ProjectId, long? ContractId, long? WbsItemId, DateOnly? PeriodFrom, DateOnly? PeriodTo,
    DateOnly? AcceptanceDate, IReadOnlyList<AcceptanceLineInput> Lines, string? RowVersion = null, string? OverSiteReason = null);

public sealed record AcceptanceRow(long Id, long TenantId, long CompanyId, string AcceptanceNo, string AcceptanceType, long ProjectId, long? ContractId,
    long? PartnerId, DateOnly AcceptanceDate, bool IsInternal, decimal TotalAmount, string Status, long? CreatedBy, long? WbsItemId,
    string? OverSiteReason = null, bool OverSiteQuantity = false);
public sealed record AcceptanceLineRow(long Id, long? BoqItemId, long? ContractLineId, decimal CurrentQuantity, decimal UnitPrice, decimal Amount,
    decimal ContractQuantity = 0);
public sealed record CleanAcceptanceLine(long? BoqItemId, long? ContractLineId, decimal ContractQuantity, decimal PreviousQuantity, decimal CurrentQuantity,
    decimal UnitPrice, string? Note, string? Description = null);
/// <summary>Commercial terms of a contract needed by acceptance, claims and settlement.</summary>
public sealed record ContractRef(long Id, long TenantId, long CompanyId, string ContractNo, string ContractType, string Direction, long ProjectId, long PartnerId,
    string PartnerName, string Status, decimal OriginalValue, decimal ApprovedVariationValue, decimal AdvancePercent, decimal RetentionPercent, decimal VatRate,
    int WarrantyMonths, bool IsFramework = false)
{
    public decimal CurrentValue => OriginalValue + ApprovedVariationValue;
}
public sealed record ContractLineRef(long Id, long BoqItemId, decimal ContractQuantity, decimal VariationQuantity, decimal AcceptedQuantity, decimal UnitPrice)
{
    public decimal TotalQuantity => ContractQuantity + VariationQuantity;
}
public sealed record BoqItemQty(long Id, string ItemNo, decimal Quantity);
/// <summary>V104: site quantity of a BOQ item – Tracked when the item has any progress report (not deleted / rejected); Verified: sum of VERIFIED ones.</summary>
public sealed record SiteQuantity(long BoqItemId, string ItemNo, bool Tracked, decimal Verified);
/// <summary>V104: per project – BLOCK (default): no acceptance past the verified site quantity; SECOND_APPROVER: allowed with a reason and two approvers.</summary>
public sealed record AcceptanceSitePolicyDto(long ProjectId, string AcceptanceOverSiteRule);
public sealed record AcceptanceSitePolicyInput(string AcceptanceOverSiteRule);

public static class AcceptanceOverSiteRules
{
    public const string Block = "BLOCK";
    public const string SecondApprover = "SECOND_APPROVER";
    public static readonly string[] All = [Block, SecondApprover];
}

public interface IAcceptanceRepository
{
    Task<ContractRef?> ContractAsync(long tenantId, long id, bool forUpdate = false);
    Task<IReadOnlyList<ContractLineRef>> ContractLinesAsync(long contractId, bool forUpdate = false);
    Task<string?> ProjectStatusAsync(long tenantId, long companyId, long projectId);
    Task<bool> WbsItemExistsAsync(long projectId, long wbsItemId);
    Task<BoqItemQty?> ApprovedBoqItemAsync(long tenantId, long projectId, long boqItemId);
    Task<decimal> InternalAcceptedAsync(long projectId, long boqItemId, long? excludeAcceptanceId);
    /// <summary>Quantities of other acceptances of the contract that are waiting for approval, per contract line.</summary>
    Task<IReadOnlyDictionary<long, decimal>> PendingByContractLineAsync(long contractId, long? excludeAcceptanceId);
    /// <summary>V072: value of lump-sum lines (no BOQ item) of the contract's other acceptances – approved, and waiting for approval.</summary>
    Task<(decimal Approved, decimal Pending)> LumpSumAcceptedAsync(long contractId, long? excludeAcceptanceId);
    Task SetPreviousQuantityAsync(long acceptanceLineId, decimal previousQuantity, long userId);

    Task<PagedResult<AcceptanceListItem>> ListAsync(long tenantId, long companyId, AcceptanceQuery q, ProjectScope scope, long userId);
    Task<AcceptanceRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<AcceptanceDetail?> GetAsync(long tenantId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string no, AcceptanceInput i, DateOnly date, bool isInternal, long? partnerId, long userId);
    Task<bool> UpdateAsync(long id, AcceptanceInput i, DateOnly date, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long tenantId, long acceptanceId, IReadOnlyList<CleanAcceptanceLine> lines, long userId);
    Task<IReadOnlyList<AcceptanceLineRow>> LinesAsync(long acceptanceId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    /// <summary>Applies (or with a negative delta, takes back) accepted quantity on a contract line and freezes the line's previous quantity.</summary>
    Task ApplyContractLineAsync(long contractLineId, long acceptanceLineId, decimal previousQuantity, decimal delta, long userId);
    Task<string?> ClaimNoOfAcceptanceAsync(long acceptanceId);
    Task<ContractAdjustmentBasis> ContractAdjustmentBasisAsync(long contractId, long acceptanceId);
    Task SetAdjustmentAsync(long acceptanceId, decimal amount, long userId);

    // ---- V104 (D1-02): BOQ / site-quantity guards
    /// <summary>Locks the BOQ items (UPDLOCK, in Id order) so that two submissions / approvals on the same items queue instead of both passing.</summary>
    Task LockBoqItemsAsync(IReadOnlyCollection<long> boqItemIds);
    /// <summary>Quantity on the BOQ items of the project's other acceptances of one stream: internal (<paramref name="direction"/> null) or contracts of
    /// that direction (COST / REVENUE). Approved, plus waiting for approval when <paramref name="includePending"/>.</summary>
    Task<IReadOnlyDictionary<long, decimal>> AcceptedByStreamAsync(long projectId, IReadOnlyCollection<long> boqItemIds, string? direction, long? excludeAcceptanceId,
        bool includePending);
    Task<IReadOnlyDictionary<long, SiteQuantity>> SiteQuantitiesAsync(long projectId, IReadOnlyCollection<long> boqItemIds);
    Task<string> OverSiteRuleAsync(long projectId);
    Task SaveOverSiteRuleAsync(long tenantId, long projectId, string rule, long userId);
    Task SetOverSiteAsync(long acceptanceId, string? reason, bool overSite, long userId);
    /// <summary>Distinct people who approved a step of the workflow instance, not counting <paramref name="excludeUserId"/>.</summary>
    Task<int> DistinctApproversAsync(long instanceId, long? excludeUserId);
}

/// <summary>
/// Đợt 1 – D1-02 guards shared by <see cref="AcceptanceService"/> (save / submit) and <see cref="AcceptanceHandler"/> (approval).
/// <list type="bullet">
/// <item>H-08 / Q1: a new acceptance needs an ACTIVE project; one made before the project went ON_HOLD can still be edited, submitted and approved.</item>
/// <item>M-07: internal acceptances – cumulative quantity ≤ BOQ, re-checked at submission (approved + waiting) and approval (approved) under a BOQ item lock.</item>
/// <item>M-08 / Q2: per BOQ item and stream (internal / cost contracts / revenue contracts) the cumulative accepted quantity may not exceed the site
/// quantity verified in progress reports (ops.ProgressEntry VERIFIED). Only items with site reports are capped. Going over needs a reason AND the
/// project rule SECOND_APPROVER; such an acceptance is then approved only by at least two people other than its author.</item>
/// </list>
/// </summary>
internal static class AcceptanceGuards
{
    public sealed record SiteExcess(long BoqItemId, string ItemNo, decimal Cumulative, decimal Verified);

    public static async Task EnsureProjectOpenAsync(IAcceptanceRepository repo, long tenantId, long companyId, long projectId, bool isNew)
    {
        var status = await repo.ProjectStatusAsync(tenantId, companyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (status == ProjectStatus.Active || (status == ProjectStatus.OnHold && !isNew)) return;
        throw new BusinessRuleException("PROJECT_NOT_ACTIVE", status == ProjectStatus.OnHold
            ? "Dự án đang tạm dừng – không lập biên bản nghiệm thu mới (biên bản đã lập trước khi tạm dừng vẫn được sửa, trình và duyệt)."
            : "Chỉ nghiệm thu khối lượng cho dự án đang thi công.");
    }

    /// <summary>M-07: internal lines against the BOQ quantity – the current approved BOQ, else the BOQ quantity recorded on the line.</summary>
    public static async Task EnsureInternalWithinBoqAsync(IAcceptanceRepository repo, long tenantId, long projectId, IReadOnlyList<AcceptanceLineRow> lines,
        long acceptanceId, bool includePending)
    {
        var ids = lines.Where(l => l.BoqItemId is not null).Select(l => l.BoqItemId!.Value).Distinct().ToList();
        var others = await repo.AcceptedByStreamAsync(projectId, ids, null, acceptanceId, includePending);
        foreach (var l in lines.Where(l => l.BoqItemId is not null))
        {
            var item = await repo.ApprovedBoqItemAsync(tenantId, projectId, l.BoqItemId!.Value);
            var boqQty = item?.Quantity ?? l.ContractQuantity;
            var before = others.GetValueOrDefault(l.BoqItemId!.Value);
            if (before + l.CurrentQuantity > boqQty)
                throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_BOQ",
                    $"Hạng mục {item?.ItemNo}: lũy kế {before + l.CurrentQuantity:0.###} (đã nghiệm thu{(includePending ? " và đang chờ duyệt" : "")} {before:0.###}, " +
                    $"đợt này {l.CurrentQuantity:0.###}) vượt khối lượng BOQ {boqQty:0.###}.");
        }
    }

    /// <summary>M-08: the lines whose cumulative quantity in the stream would pass the verified site quantity (items without site reports are not capped).</summary>
    public static async Task<IReadOnlyList<SiteExcess>> SiteExcessAsync(IAcceptanceRepository repo, long projectId, string? direction,
        IEnumerable<(long BoqItemId, decimal Quantity)> lines, long? acceptanceId, bool includePending)
    {
        var list = lines.ToList();
        if (list.Count == 0) return [];
        var site = await repo.SiteQuantitiesAsync(projectId, list.Select(l => l.BoqItemId).Distinct().ToList());
        var tracked = site.Values.Where(s => s.Tracked).Select(s => s.BoqItemId).ToList();
        if (tracked.Count == 0) return [];
        var others = await repo.AcceptedByStreamAsync(projectId, tracked, direction, acceptanceId, includePending);
        var excess = new List<SiteExcess>();
        foreach (var l in list)
        {
            if (!site.TryGetValue(l.BoqItemId, out var s) || !s.Tracked) continue;
            var cumulative = others.GetValueOrDefault(l.BoqItemId) + l.Quantity;
            if (cumulative > s.Verified) excess.Add(new SiteExcess(l.BoqItemId, s.ItemNo, cumulative, s.Verified));
        }
        return excess;
    }

    /// <summary>Q2: no excess → false; an excess with a reason on a SECOND_APPROVER project → true (the acceptance is flagged); otherwise refused.</summary>
    public static async Task<bool> ResolveOverSiteAsync(IAcceptanceRepository repo, long projectId, IReadOnlyList<SiteExcess> excess, string? reason)
    {
        if (excess.Count == 0) return false;
        var detail = string.Join("; ", excess.Select(e => $"{e.ItemNo}: lũy kế {e.Cumulative:0.###} > đã xác nhận {e.Verified:0.###}"));
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_SITE_QUANTITY",
                $"Khối lượng nghiệm thu lũy kế vượt khối lượng hiện trường đã xác nhận ({detail}). Nghiệm thu vượt cần lý do và dự án cho phép vượt có người duyệt thứ hai.");
        if (await repo.OverSiteRuleAsync(projectId) != AcceptanceOverSiteRules.SecondApprover)
            throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_SITE_QUANTITY",
                $"Khối lượng nghiệm thu lũy kế vượt khối lượng hiện trường đã xác nhận ({detail}). Dự án không cho phép nghiệm thu vượt khối lượng hiện trường.");
        return true;
    }

    public static IEnumerable<(long, decimal)> BoqLines(IEnumerable<AcceptanceLineRow> lines) =>
        lines.Where(l => l.BoqItemId is not null).Select(l => (l.BoqItemId!.Value, l.CurrentQuantity));
}

/// <summary>
/// Acceptance of executed quantities (biên bản nghiệm thu khối lượng). With a contract, lines are the contract's BOQ lines at contract unit prices and the
/// cumulative accepted quantity can never exceed contract + approved variation quantity (checked at save, submit, approval and by a database CHECK).
/// Approval (workflow ACCEPTANCE) updates the contract's accepted quantities and posts the value as INCURRED (cost or revenue) in the project ledger.
/// Internal acceptances (no contract) record quantities against the approved BOQ only and carry no money.
/// </summary>
public sealed class AcceptanceService(IAcceptanceRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, WorkflowService workflow, LedgerPoster ledger, IClock clock)
{
    public static readonly string[] Types = ["WORK", "STAGE", "SUBCONTRACTOR", "INVESTOR"];

    /// <summary>
    /// V098: a measured acceptance of a contract with adjustment lines (award discount / shipping / other) carries its share of them, so claims and
    /// the final settlement (both built on acceptance totals) end on the contract value. Recomputed at approval against the approved acceptances.
    /// </summary>
    internal static async Task<decimal> ApplyAdjustmentShareAsync(IAcceptanceRepository repo, long acceptanceId, long? contractId, long userId)
    {
        if (contractId is not { } cid) return 0;
        var share = (await repo.ContractAdjustmentBasisAsync(cid, acceptanceId)).Share();
        await repo.SetAdjustmentAsync(acceptanceId, share, userId);
        return share;
    }

    public async Task<PagedResult<AcceptanceListItem>> ListAsync(AcceptanceQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.View);
        if (q.Status is not null && !AcceptanceStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.AcceptanceType is not null && !Types.Contains(q.AcceptanceType)) throw ValidationException.For("acceptanceType", "Loại nghiệm thu không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Acceptance.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<AcceptanceDetail> GetAsync(long id)
    {
        await RowAsync(id, Permissions.Acceptance.View);
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AcceptanceDetail> CreateAsync(AcceptanceInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.Manage);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.Acceptance.Manage);
        var id = await db.InTransactionAsync(async () =>
        {
            var (contract, date, lines) = await ValidateAsync(input, null);
            var (reason, overSite) = await OverSiteAtSaveAsync(input, contract, lines, null);
            var no = await numbering.NextAsync("ACCEPTANCE", "NT");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, input, date, contract is null, contract?.PartnerId, me.UserId);
            await repo.ReplaceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await repo.SetOverSiteAsync(newId, reason, overSite, me.UserId);
            var adjustment = await ApplyAdjustmentShareAsync(repo, newId, contract?.Id, me.UserId);
            await audit.WriteAsync("CREATE", "acp.Acceptance", newId, null, new { input.AcceptanceType, input.ContractId, date, lines, adjustment, reason, overSite });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AcceptanceDetail> UpdateAsync(long id, AcceptanceInput input)
    {
        var row = await EditableAsync(id);
        if (input.ProjectId != row.ProjectId || input.ContractId != row.ContractId)
            throw ValidationException.For("contractId", "Không đổi dự án hoặc hợp đồng của biên bản nghiệm thu.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var (contract, date, lines) = await ValidateAsync(input, id);
            var (reason, overSite) = await OverSiteAtSaveAsync(input, contract, lines, id);
            if (!await repo.UpdateAsync(id, input, date, rv, me.UserId))
                throw new ConflictException("Biên bản đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.SetAdjustmentAsync(id, 0, me.UserId); // the lines are rewritten below: the share is recomputed on top of them
            await repo.ReplaceLinesAsync(me.TenantId, id, lines, me.UserId);
            await repo.SetOverSiteAsync(id, reason, overSite, me.UserId);
            var adjustment = await ApplyAdjustmentShareAsync(repo, id, row.ContractId, me.UserId);
            await audit.WriteAsync("UPDATE", "acp.Acceptance", id, null, new { input.AcceptanceType, date, lines, adjustment, reason, overSite });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AcceptanceDetail> SubmitAsync(long id)
    {
        var row = await EditableAsync(id);
        var lines = await repo.LinesAsync(id);
        if (lines.Count == 0) throw new BusinessRuleException("ACCEPTANCE_EMPTY", "Biên bản chưa có khối lượng nghiệm thu.");
        await db.InTransactionAsync(async () =>
        {
            // H-08 / Q1: an acceptance made before the project went on hold can be submitted; closed / cancelled / completed projects cannot
            await AcceptanceGuards.EnsureProjectOpenAsync(repo, me.TenantId, me.CompanyId, row.ProjectId, isNew: false);
            string? direction = null;
            if (row.ContractId is { } cid)
            {
                var contract = (await repo.ContractAsync(me.TenantId, cid, forUpdate: true))!;
                if (contract.Status is not (ContractStatus.Active or ContractStatus.Completed))
                    throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực – không thể trình nghiệm thu.");
                await EnsureWithinContractAsync(contract, lines, id);
                direction = contract.Direction;
            }
            // M-07 / M-08: BOQ items locked, then the quantities waiting for approval count as well
            await repo.LockBoqItemsAsync(lines.Where(l => l.BoqItemId is not null).Select(l => l.BoqItemId!.Value).ToList());
            if (row.ContractId is null)
                await AcceptanceGuards.EnsureInternalWithinBoqAsync(repo, me.TenantId, row.ProjectId, lines, id, includePending: true);
            var excess = await AcceptanceGuards.SiteExcessAsync(repo, row.ProjectId, direction, AcceptanceGuards.BoqLines(lines), id, includePending: true);
            var overSite = await AcceptanceGuards.ResolveOverSiteAsync(repo, row.ProjectId, excess, row.OverSiteReason);
            await repo.SetOverSiteAsync(id, row.OverSiteReason, overSite, me.UserId);
            var title = $"Nghiệm thu {row.AcceptanceNo}" + (row.IsInternal ? " (nội bộ)" : "");
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.Acceptance, id, row.AcceptanceNo, title, row.TotalAmount, row.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "acp.Acceptance", id, new { row.Status }, new { Status = AcceptanceStatus.PendingApproval, instanceId });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    public async Task<AcceptanceDetail> CancelAsync(long id)
    {
        var row = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.SetStatusAsync(id, AcceptanceStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "acp.Acceptance", id, new { row.Status }, new { Status = AcceptanceStatus.Cancelled });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>
    /// Takes back an approved acceptance that is not part of any payment claim (wrong quantities found after approval): accepted quantities
    /// are returned to the contract and the INCURRED postings are reversed. Requires acp.acceptance.approve and a reason; nothing is deleted.
    /// </summary>
    public async Task<AcceptanceDetail> RevokeAsync(long id, string? reason)
    {
        var row = await RowAsync(id, Permissions.Acceptance.Approve);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Status != AcceptanceStatus.Approved) throw new BusinessRuleException("INVALID_STATUS", "Chỉ thu hồi biên bản đã duyệt.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != AcceptanceStatus.Approved) throw new ConflictException("Biên bản vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (await repo.ClaimNoOfAcceptanceAsync(id) is { } claimNo)
                throw new BusinessRuleException("ACCEPTANCE_IN_CLAIM", $"Biên bản đã nằm trong hồ sơ thanh toán {claimNo} – không thể thu hồi.");
            var reversed = 0;
            if (locked.ContractId is { } cid)
            {
                var contract = (await repo.ContractAsync(me.TenantId, cid, forUpdate: true))!;
                var contractLines = (await repo.ContractLinesAsync(cid, forUpdate: true)).ToDictionary(l => l.Id);
                foreach (var l in (await repo.LinesAsync(id)).Where(l => l.ContractLineId is not null))
                {
                    var cl = contractLines[l.ContractLineId!.Value];
                    if (cl.AcceptedQuantity < l.CurrentQuantity)
                        throw new BusinessRuleException("ACCEPTED_QUANTITY_MISMATCH", "Khối lượng nghiệm thu của hợp đồng không khớp – liên hệ quản trị.");
                    await repo.ApplyContractLineAsync(cl.Id, l.Id, cl.AcceptedQuantity - l.CurrentQuantity, -l.CurrentQuantity, me.UserId);
                }
                reversed = await ledger.ReverseAsync(contract.CompanyId, Ledger.SourceAcceptance, id, $"Thu hồi nghiệm thu {locked.AcceptanceNo}: {why}");
            }
            await repo.SetStatusAsync(id, AcceptanceStatus.Cancelled, me.UserId);
            await audit.WriteAsync("REVOKE", "acp.Acceptance", id, new { locked.Status }, new { Status = AcceptanceStatus.Cancelled, reason = why, reversed });
        });
        return (await repo.GetAsync(me.TenantId, id))!;
    }

    /// <summary>V104: the project's rule for acceptances past the verified site quantity (BLOCK unless set).</summary>
    public async Task<AcceptanceSitePolicyDto> SitePolicyAsync(long projectId)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.View);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Acceptance.View);
        _ = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        return new AcceptanceSitePolicyDto(projectId, await repo.OverSiteRuleAsync(projectId));
    }

    /// <summary>V104: set by whoever manages the project's cost policy (fin.budget.manage) – the rule lives in fin.ProjectCostPolicy.</summary>
    public async Task<AcceptanceSitePolicyDto> SaveSitePolicyAsync(long projectId, AcceptanceSitePolicyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Finance.BudgetManage);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Finance.BudgetManage);
        _ = await repo.ProjectStatusAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        if (input is null || !AcceptanceOverSiteRules.All.Contains(input.AcceptanceOverSiteRule))
            throw ValidationException.For("acceptanceOverSiteRule", "Chỉ BLOCK hoặc SECOND_APPROVER.");
        await db.InTransactionAsync(async () =>
        {
            var before = await repo.OverSiteRuleAsync(projectId);
            await repo.SaveOverSiteRuleAsync(me.TenantId, projectId, input.AcceptanceOverSiteRule, me.UserId);
            await audit.WriteAsync("UPDATE", "fin.ProjectCostPolicy", projectId, new { AcceptanceOverSiteRule = before },
                new { input.AcceptanceOverSiteRule });
        });
        return new AcceptanceSitePolicyDto(projectId, await repo.OverSiteRuleAsync(projectId));
    }

    // ------------------------------------------------------------ helpers
    private async Task<AcceptanceRow> RowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Biên bản nghiệm thu", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        return row;
    }

    private async Task<AcceptanceRow> EditableAsync(long id)
    {
        var row = await RowAsync(id, Permissions.Acceptance.Manage);
        if (row.Status != AcceptanceStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa/trình/hủy biên bản ở trạng thái Nháp.");
        return row;
    }

    private async Task EnsureWithinContractAsync(ContractRef contract, IReadOnlyList<AcceptanceLineRow> lines, long acceptanceId)
    {
        var contractId = contract.Id;
        if (lines.Any(l => l.ContractLineId is null))
        {
            var (done, waitingLump) = await repo.LumpSumAcceptedAsync(contractId, acceptanceId);
            var current = lines.Where(l => l.ContractLineId is null).Sum(l => l.CurrentQuantity);
            if (done + waitingLump + current > contract.CurrentValue)
                throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                    $"Giá trị nghiệm thu lũy kế vượt giá trị hợp đồng (đã nghiệm thu {done:#,0.##}, đang chờ duyệt {waitingLump:#,0.##}, đợt này {current:#,0.##}, " +
                    $"hợp đồng + phát sinh {contract.CurrentValue:#,0.##}).");
            if (lines.All(l => l.ContractLineId is null)) return;
        }
        var contractLines = (await repo.ContractLinesAsync(contractId)).ToDictionary(l => l.Id);
        var pending = await repo.PendingByContractLineAsync(contractId, acceptanceId);
        foreach (var l in lines.Where(l => l.ContractLineId is not null))
        {
            var cl = contractLines.GetValueOrDefault(l.ContractLineId ?? 0)
                     ?? throw new BusinessRuleException("LINE_NOT_IN_CONTRACT", "Hạng mục không còn thuộc hợp đồng.");
            var waiting = pending.GetValueOrDefault(cl.Id);
            if (cl.AcceptedQuantity + waiting + l.CurrentQuantity > cl.TotalQuantity)
                throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                    $"Khối lượng lũy kế vượt khối lượng hợp đồng (đã nghiệm thu {cl.AcceptedQuantity:0.###}, đang chờ duyệt {waiting:0.###}, " +
                    $"đợt này {l.CurrentQuantity:0.###}, hợp đồng + phát sinh {cl.TotalQuantity:0.###}).");
        }
    }

    private async Task<(ContractRef?, DateOnly, IReadOnlyList<CleanAcceptanceLine>)> ValidateAsync(AcceptanceInput i, long? id)
    {
        if (!Types.Contains(i.AcceptanceType))
            throw ValidationException.For("acceptanceType", "Loại nghiệm thu không hợp lệ (vật tư đầu vào được kiểm tra ở phiếu nhập kho / kiểm tra chất lượng).");
        // H-08 / Q1: new acceptances need an ACTIVE project; editing one made before the project went ON_HOLD is allowed
        await AcceptanceGuards.EnsureProjectOpenAsync(repo, me.TenantId, me.CompanyId, i.ProjectId, isNew: id is null);
        var date = i.AcceptanceDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("acceptanceDate", "Ngày nghiệm thu không được ở tương lai.");
        if (i.PeriodFrom is { } pf && i.PeriodTo is { } pt && pt < pf) throw ValidationException.For("periodTo", "Kỳ nghiệm thu: đến ngày phải sau từ ngày.");
        if (i.PeriodTo is { } end && end > date) throw ValidationException.For("periodTo", "Kỳ nghiệm thu không được kết thúc sau ngày nghiệm thu.");
        if (i.WbsItemId is { } wbs && !await repo.WbsItemExistsAsync(i.ProjectId, wbs)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án hoặc đang ngừng sử dụng.");
        if (i.Lines is null || i.Lines.Count == 0) throw ValidationException.For("lines", "Cần ít nhất một dòng khối lượng.");
        var boqIds = i.Lines.Where(l => l.BoqItemId is not null).Select(l => l.BoqItemId).ToList();
        if (boqIds.Distinct().Count() != boqIds.Count) throw ValidationException.For("lines", "Mỗi hạng mục chỉ xuất hiện một lần.");

        ContractRef? contract = null;
        var lines = new List<CleanAcceptanceLine>();
        if (i.ContractId is { } cid)
        {
            contract = await repo.ContractAsync(me.TenantId, cid);
            if (contract is null || contract.CompanyId != me.CompanyId || contract.ProjectId != i.ProjectId)
                throw ValidationException.For("contractId", "Hợp đồng không thuộc dự án.");
            if (contract.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Chỉ nghiệm thu theo hợp đồng đang hiệu lực.");
            if (contract.IsFramework)
                throw new BusinessRuleException("FRAMEWORK_CONTRACT", "Hợp đồng nguyên tắc được thực hiện qua đơn hàng – nhận hàng bằng phiếu nhập kho theo đơn.");
            var typeOk = i.AcceptanceType switch
            {
                "INVESTOR" => contract.Direction == "REVENUE",
                "SUBCONTRACTOR" => contract.ContractType == "SUBCONTRACT",
                _ => true,
            };
            if (!typeOk) throw ValidationException.For("acceptanceType", "Loại nghiệm thu không phù hợp với hợp đồng (chủ đầu tư ↔ HĐ doanh thu, thầu phụ ↔ HĐ thầu phụ).");
            var contractLines = (await repo.ContractLinesAsync(cid)).ToDictionary(l => l.BoqItemId);
            if (contractLines.Count == 0) return (contract, date, await LumpSumLinesAsync(contract, i, id));
            for (var n = 0; n < i.Lines.Count; n++)
            {
                var l = i.Lines[n];
                if (l.BoqItemId is not { } boqItemId) throw ValidationException.For($"lines[{n}].boqItemId", "Hợp đồng có bảng khối lượng – nghiệm thu theo hạng mục của hợp đồng.");
                var cl = contractLines.GetValueOrDefault(boqItemId) ?? throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục không thuộc hợp đồng.");
                if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Khối lượng nghiệm thu đợt này phải > 0.");
                if (cl.AcceptedQuantity + l.Quantity > cl.TotalQuantity)
                    throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                        $"Dòng {n + 1}: lũy kế {cl.AcceptedQuantity + l.Quantity:0.###} vượt khối lượng hợp đồng + phát sinh {cl.TotalQuantity:0.###}.");
                lines.Add(new CleanAcceptanceLine(boqItemId, cl.Id, cl.TotalQuantity, cl.AcceptedQuantity, l.Quantity, cl.UnitPrice,
                    AdminService.Optional(l.Note, $"lines[{n}].note", 500)));
            }
        }
        else
        {
            if (i.AcceptanceType is "INVESTOR" or "SUBCONTRACTOR")
                throw ValidationException.For("contractId", "Nghiệm thu với chủ đầu tư / thầu phụ phải gắn hợp đồng.");
            for (var n = 0; n < i.Lines.Count; n++)
            {
                var l = i.Lines[n];
                if (l.BoqItemId is not { } boqItemId) throw ValidationException.For($"lines[{n}].boqItemId", "Nghiệm thu nội bộ theo hạng mục của BOQ đã duyệt.");
                var item = await repo.ApprovedBoqItemAsync(me.TenantId, i.ProjectId, boqItemId)
                           ?? throw ValidationException.For($"lines[{n}].boqItemId", "Hạng mục phải thuộc BOQ đã duyệt của dự án.");
                if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Khối lượng nghiệm thu đợt này phải > 0.");
                var previous = await repo.InternalAcceptedAsync(i.ProjectId, boqItemId, id);
                if (previous + l.Quantity > item.Quantity)
                    throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_BOQ", $"Dòng {n + 1}: lũy kế {previous + l.Quantity:0.###} vượt khối lượng BOQ {item.Quantity:0.###}.");
                lines.Add(new CleanAcceptanceLine(boqItemId, null, item.Quantity, previous, l.Quantity, 0, AdminService.Optional(l.Note, $"lines[{n}].note", 500)));
            }
        }
        return (contract, date, lines);
    }

    /// <summary>M-08: at save, approved quantities of the stream + this acceptance against the verified site quantity (pending ones count at submission).</summary>
    private async Task<(string? Reason, bool OverSite)> OverSiteAtSaveAsync(AcceptanceInput input, ContractRef? contract, IReadOnlyList<CleanAcceptanceLine> lines, long? id)
    {
        var reason = AdminService.Optional(input.OverSiteReason, "overSiteReason", 1000);
        var excess = await AcceptanceGuards.SiteExcessAsync(repo, input.ProjectId, contract?.Direction,
            lines.Where(l => l.BoqItemId is not null).Select(l => (l.BoqItemId!.Value, l.CurrentQuantity)), id, includePending: false);
        return (reason, await AcceptanceGuards.ResolveOverSiteAsync(repo, input.ProjectId, excess, reason));
    }

    /// <summary>
    /// V072: a contract without BOQ lines (lump sum) is accepted by value: each line names the stage and the value accepted this time. Values already
    /// approved plus those waiting for approval plus this acceptance can never exceed the contract's current value (original + approved variations).
    /// </summary>
    private async Task<IReadOnlyList<CleanAcceptanceLine>> LumpSumLinesAsync(ContractRef contract, AcceptanceInput i, long? id)
    {
        var (approved, pending) = await repo.LumpSumAcceptedAsync(contract.Id, id);
        var lines = new List<CleanAcceptanceLine>();
        for (var n = 0; n < i.Lines.Count; n++)
        {
            var l = i.Lines[n];
            if (l.BoqItemId is not null) throw ValidationException.For($"lines[{n}].boqItemId", "Hợp đồng không có bảng khối lượng – nghiệm thu theo giá trị từng giai đoạn.");
            var what = AdminService.Required(l.Description, $"lines[{n}].description", 500);
            if (l.Quantity <= 0) throw ValidationException.For($"lines[{n}].quantity", "Giá trị nghiệm thu đợt này phải > 0.");
            if (decimal.Round(l.Quantity, 4) != l.Quantity) throw ValidationException.For($"lines[{n}].quantity", "Giá trị tối đa 4 chữ số thập phân.");
            lines.Add(new CleanAcceptanceLine(null, null, contract.CurrentValue, approved + lines.Sum(x => x.CurrentQuantity), l.Quantity, 1m,
                AdminService.Optional(l.Note, $"lines[{n}].note", 500), what));
        }
        var total = lines.Sum(x => x.CurrentQuantity);
        if (approved + pending + total > contract.CurrentValue)
            throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                $"Giá trị nghiệm thu lũy kế vượt giá trị hợp đồng (đã nghiệm thu {approved:#,0.##}, đang chờ duyệt {pending:#,0.##}, đợt này {total:#,0.##}, " +
                $"hợp đồng + phát sinh {contract.CurrentValue:#,0.##}).");
        return lines;
    }
}

/// <summary>ACCEPTANCE approval: contract accepted quantities move and the value is posted INCURRED (cost or revenue) in the project ledger.</summary>
public sealed class AcceptanceHandler(IAcceptanceRepository repo, LedgerPoster ledger, IAuditService audit, ICurrentUser me, IAuthorizationService authz,
    INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.Acceptance;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var a = await repo.RowAsync(me.TenantId, documentId);
        if (a is null) return false;
        try { await authz.EnsureProjectAccessAsync(a.ProjectId, Permissions.Acceptance.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var a = await repo.RowAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Biên bản nghiệm thu", instance.DocumentId);
        if (a.Status != AcceptanceStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Biên bản không ở trạng thái chờ duyệt.");
        var lines = await repo.LinesAsync(a.Id);
        await GuardAtApprovalAsync(a, lines, instance);
        if (a.ContractId is { } cid)
        {
            var c = await repo.ContractAsync(a.TenantId, cid, forUpdate: true) ?? throw new NotFoundException("Hợp đồng", cid);
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực – không thể duyệt nghiệm thu.");
            var contractLines = (await repo.ContractLinesAsync(cid, forUpdate: true)).ToDictionary(l => l.Id);
            var postings = new List<LedgerPosting>();
            // V072: lump-sum lines (no contract line) are capped by the contract value; their "previous" is frozen at approval
            var (lumpApproved, _) = await repo.LumpSumAcceptedAsync(cid, a.Id);
            var lumpNow = lines.Where(l => l.ContractLineId is null).Sum(l => l.CurrentQuantity);
            if (lumpNow > 0 && lumpApproved + lumpNow > c.CurrentValue)
                throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                    $"Giá trị nghiệm thu lũy kế vượt giá trị hợp đồng ({lumpApproved + lumpNow:#,0.##} > {c.CurrentValue:#,0.##}) – biên bản khác đã được duyệt trước.");
            foreach (var l in lines)
            {
                if (l.ContractLineId is null)
                {
                    await repo.SetPreviousQuantityAsync(l.Id, lumpApproved, me.UserId);
                    lumpApproved += l.CurrentQuantity;
                    if (l.Amount != 0)
                        postings.Add(new LedgerPosting(a.ProjectId, c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost, Ledger.Incurred, null, c.PartnerId, l.Amount,
                            Ledger.SourceAcceptance, a.Id, l.Id, $"Nghiệm thu {a.AcceptanceNo} – HĐ {c.ContractNo}", WbsItemId: a.WbsItemId));
                    continue;
                }
                var cl = contractLines.GetValueOrDefault(l.ContractLineId ?? 0) ?? throw new BusinessRuleException("LINE_NOT_IN_CONTRACT", "Hạng mục không còn thuộc hợp đồng.");
                if (cl.AcceptedQuantity + l.CurrentQuantity > cl.TotalQuantity)
                    throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT",
                        $"Khối lượng lũy kế vượt hợp đồng ({cl.AcceptedQuantity + l.CurrentQuantity:0.###} > {cl.TotalQuantity:0.###}) – biên bản khác đã được duyệt trước.");
                await repo.ApplyContractLineAsync(cl.Id, l.Id, cl.AcceptedQuantity, l.CurrentQuantity, me.UserId);
                if (l.Amount != 0)
                    postings.Add(new LedgerPosting(a.ProjectId, c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost, Ledger.Incurred, null, c.PartnerId, l.Amount,
                        Ledger.SourceAcceptance, a.Id, l.Id, $"Nghiệm thu {a.AcceptanceNo} – HĐ {c.ContractNo}", WbsItemId: a.WbsItemId));
            }
            // V098: share of the contract's adjustment lines, against the acceptances approved so far (source line 0 – apart from the lines)
            var adjustment = await AcceptanceService.ApplyAdjustmentShareAsync(repo, a.Id, cid, me.UserId);
            if (adjustment != 0)
                postings.Add(new LedgerPosting(a.ProjectId, c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost, Ledger.Incurred, null, c.PartnerId, adjustment,
                    Ledger.SourceAcceptance, a.Id, 0, $"Nghiệm thu {a.AcceptanceNo} – HĐ {c.ContractNo}: điều chỉnh theo báo giá", WbsItemId: a.WbsItemId));
            await ledger.PostAsync(a.TenantId, a.CompanyId, postings);
        }
        await repo.SetStatusAsync(a.Id, AcceptanceStatus.Approved, me.UserId);
        await audit.WriteAsync("APPROVE", "acp.Acceptance", a.Id, new { a.Status }, new { Status = AcceptanceStatus.Approved, a.TotalAmount, WorkflowInstanceId = instance.Id });
        if (a.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "ACCEPTANCE", $"Biên bản nghiệm thu {a.AcceptanceNo} đã được duyệt", null, "acp.Acceptance", a.Id);
    }

    /// <summary>
    /// H-08: project ACTIVE or ON_HOLD. M-07 / M-08 under the BOQ item locks (taken after the contract lock, as at submission): approved quantities of the
    /// stream + this one – the other acceptances waiting are checked at their own approval. An acceptance past the verified site quantity needs its
    /// reason, the project rule SECOND_APPROVER and at least two approvers other than its author (e.g. a second step on overSiteQuantity = YES).
    /// </summary>
    private async Task GuardAtApprovalAsync(AcceptanceRow a, IReadOnlyList<AcceptanceLineRow> lines, InstanceRow instance)
    {
        await AcceptanceGuards.EnsureProjectOpenAsync(repo, a.TenantId, a.CompanyId, a.ProjectId, isNew: false);
        string? direction = null;
        if (a.ContractId is { } cid) direction = (await repo.ContractAsync(a.TenantId, cid, forUpdate: true))?.Direction;
        await repo.LockBoqItemsAsync(lines.Where(l => l.BoqItemId is not null).Select(l => l.BoqItemId!.Value).ToList());
        if (a.ContractId is null)
            await AcceptanceGuards.EnsureInternalWithinBoqAsync(repo, a.TenantId, a.ProjectId, lines, a.Id, includePending: false);
        var excess = await AcceptanceGuards.SiteExcessAsync(repo, a.ProjectId, direction, AcceptanceGuards.BoqLines(lines), a.Id, includePending: false);
        var overSite = await AcceptanceGuards.ResolveOverSiteAsync(repo, a.ProjectId, excess, a.OverSiteReason);
        if (overSite)
        {
            var approvers = await repo.DistinctApproversAsync(instance.Id, a.CreatedBy);
            if (me.UserId == a.CreatedBy || approvers < 2)
                throw new BusinessRuleException("ACCEPTANCE_SECOND_APPROVER_REQUIRED",
                    "Biên bản nghiệm thu vượt khối lượng hiện trường đã xác nhận cần ít nhất hai người duyệt khác người lập " +
                    "(quy trình ACCEPTANCE cần bước duyệt thứ hai, ví dụ theo điều kiện \"Vượt khối lượng hiện trường\" = Có).");
        }
        if (overSite != a.OverSiteQuantity) await repo.SetOverSiteAsync(a.Id, a.OverSiteReason, overSite, me.UserId);
    }

    /// <summary>V104: step conditions may read whether the acceptance goes past the verified site quantity (set at submission).</summary>
    public IReadOnlyList<ConditionField> ConditionFields { get; } =
        [new("overSiteQuantity", "Vượt khối lượng hiện trường đã xác nhận", "enum", [new("YES", "Có"), new("NO", "Không")])];

    public async Task<IReadOnlyDictionary<string, string?>> ConditionValuesAsync(long documentId) =>
        new Dictionary<string, string?> { ["overSiteQuantity"] = (await repo.RowAsync(me.TenantId, documentId))?.OverSiteQuantity == true ? "YES" : "NO" };

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, AcceptanceStatus.Rejected);
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, AcceptanceStatus.Draft);
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, AcceptanceStatus.Draft);

    private async Task SetAsync(InstanceRow instance, string status)
    {
        var a = await repo.RowAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Biên bản nghiệm thu", instance.DocumentId);
        await repo.SetStatusAsync(a.Id, status, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + status, "acp.Acceptance", a.Id, new { a.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
        if (status == AcceptanceStatus.Rejected && a.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "ACCEPTANCE", $"Biên bản nghiệm thu {a.AcceptanceNo} bị từ chối", null, "acp.Acceptance", a.Id);
    }
}
