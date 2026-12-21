using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

/// <summary>
/// D6-04 (BAD-P28 → BAD-030): site quantity of a subcontract and the company rule <c>acceptance.quantityCap</c>.
/// Per BOQ item of a subcontract (ContractType SUBCONTRACT) acceptance: <paramref name="Verified"/> = quantity of the progress reports VERIFIED for this
/// contract (ops.ProgressEntry.ContractId), <paramref name="Accepted"/> / <paramref name="Pending"/> = quantities of the contract's other acceptances
/// approved / waiting for approval, <paramref name="Current"/> = this acceptance; <paramref name="Exceeds"/> when Accepted (+ Pending at submission) +
/// Current &gt; Verified.
/// </summary>
public sealed record ContractSiteLine(long BoqItemId, string ItemNo, string? Description, decimal Verified, decimal Accepted, decimal Pending, decimal Current,
    bool Exceeds);

/// <summary>Per contract line: what the site verified for this contract against what its acceptances took (screen of a new subcontract acceptance).</summary>
public sealed record ContractSiteOverview(long BoqItemId, string ItemNo, string? Description, string? UomCode, long ContractLineId, decimal ContractQuantity,
    decimal Verified, decimal Submitted, decimal Accepted, decimal Pending)
{
    /// <summary>Verified for the contract and not yet accepted / waiting (never below 0).</summary>
    public decimal Available => Math.Max(0, Verified - Accepted - Pending);
}

public interface IContractSiteRepository
{
    Task<IReadOnlyDictionary<long, decimal>> VerifiedByContractAsync(long contractId, IReadOnlyCollection<long> boqItemIds);
    Task<IReadOnlyDictionary<long, (decimal Approved, decimal Pending)>> AcceptedByContractAsync(long contractId, IReadOnlyCollection<long> boqItemIds,
        long? excludeAcceptanceId);
    Task<IReadOnlyDictionary<long, (string? ItemNo, string? Description)>> BoqItemsAsync(IReadOnlyCollection<long> boqItemIds);
    Task<string?> RuleAsync(long acceptanceId);
    Task SetRuleAsync(long acceptanceId, string? rule);
    Task<IReadOnlyList<ContractSiteOverview>> OverviewAsync(long contractId);
    /// <summary>D6-04: man-day (CONG) lines among the BOQ items while approved crew attendance was costed at this contract's man-day rate.</summary>
    Task<bool> CrewLaborOverlapAsync(long contractId, IReadOnlyCollection<long> boqItemIds);
}

/// <summary>
/// The rule is captured on the acceptance at creation (<see cref="RuleForNewAsync"/>): acceptances made before V126 carry none and are never checked,
/// so no historical document changes. NONE: only shown. WARN (default): the acceptance lists the excess (<c>ContractSite</c>, flag Exceeds). BLOCK:
/// saving, submitting (approved + waiting) and approving (approved, under the BOQ item locks taken by the acceptance) are refused with
/// ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY. The BAD-002 rule on the stream (M-08) is checked as before, independently.
/// </summary>
public sealed class ContractSiteGuard(IContractSiteRepository repo, SitePolicyService policy)
{
    public static bool IsSubcontract(ContractRef? c) => c is { Direction: "COST", ContractType: "SUBCONTRACT" };

    public async Task<string?> RuleForNewAsync(ContractRef? contract) => IsSubcontract(contract) ? await policy.QuantityCapAsync() : null;

    public Task<string?> RuleAsync(long acceptanceId) => repo.RuleAsync(acceptanceId);
    public Task SetRuleAsync(long acceptanceId, string? rule) => repo.SetRuleAsync(acceptanceId, rule);

    public async Task<IReadOnlyList<ContractSiteLine>> LinesAsync(long contractId, IEnumerable<(long BoqItemId, decimal Quantity)> lines, long? acceptanceId,
        bool includePending)
    {
        var list = lines.GroupBy(l => l.BoqItemId).Select(g => (BoqItemId: g.Key, Quantity: g.Sum(x => x.Quantity))).ToList();
        if (list.Count == 0) return [];
        var ids = list.Select(l => l.BoqItemId).ToList();
        var verified = await repo.VerifiedByContractAsync(contractId, ids);
        var accepted = await repo.AcceptedByContractAsync(contractId, ids, acceptanceId);
        var items = await repo.BoqItemsAsync(ids);
        return list.Select(l =>
        {
            var (approved, pending) = accepted.GetValueOrDefault(l.BoqItemId);
            var v = verified.GetValueOrDefault(l.BoqItemId);
            var before = approved + (includePending ? pending : 0);
            var item = items.GetValueOrDefault(l.BoqItemId);
            return new ContractSiteLine(l.BoqItemId, item.ItemNo ?? l.BoqItemId.ToString(), item.Description, v, approved, pending, l.Quantity, before + l.Quantity > v);
        }).ToList();
    }

    /// <summary>
    /// D6-04: a piece-work contract whose man-day rate already costed approved crew attendance (CREW_LABOR) cannot accept its man-day lines as well –
    /// the same labour would be costed twice (LABOR_COST_OVERLAP). Other lines of the contract are accepted as usual.
    /// </summary>
    public async Task EnsureNoCrewLaborOverlapAsync(long? contractId, IEnumerable<(long BoqItemId, decimal Quantity)> lines)
    {
        if (contractId is not { } cid) return;
        var ids = lines.Select(l => l.BoqItemId).Distinct().ToList();
        if (ids.Count == 0 || !await repo.CrewLaborOverlapAsync(cid, ids)) return;
        throw new BusinessRuleException("LABOR_COST_OVERLAP",
            "Chi phí nhân công khoán theo đơn giá công của hợp đồng này đã được ghi từ chấm công tổ đội. Nghiệm thu thêm dòng công (đơn vị Công) sẽ tính trùng chi phí – " +
            "bỏ dòng công khỏi biên bản hoặc điều chỉnh chấm công.");
    }

    /// <summary>BLOCK refuses when a line goes past the quantity verified for the contract; NONE / WARN / no rule never refuse.</summary>
    public async Task EnsureAsync(string? rule, long? contractId, IEnumerable<(long BoqItemId, decimal Quantity)> lines, long? acceptanceId, bool includePending)
    {
        if (rule != QuantityCapRules.Block || contractId is not { } cid) return;
        var over = (await LinesAsync(cid, lines, acceptanceId, includePending)).Where(l => l.Exceeds).ToList();
        if (over.Count == 0) return;
        var detail = string.Join("; ", over.Select(l =>
            $"{l.ItemNo}: lũy kế {l.Accepted + (includePending ? l.Pending : 0) + l.Current:0.###} > đã xác nhận theo hợp đồng {l.Verified:0.###}"));
        throw new BusinessRuleException("ACCEPTANCE_EXCEEDS_CONTRACT_SITE_QUANTITY",
            $"Khối lượng nghiệm thu thầu phụ vượt khối lượng hiện trường đã xác nhận của chính hợp đồng này ({detail}). " +
            "Công ty đặt chính sách chặn (acceptance.quantityCap = BLOCK) – báo cáo và xác nhận khối lượng hiện trường theo hợp đồng trước khi nghiệm thu.");
    }
}

/// <summary>D6-04: read side of the subcontract site quantity for the acceptance screens.</summary>
public sealed class ContractSiteService(IContractSiteRepository repo, IAcceptanceRepository acceptances, ICurrentUser me, IAuthorizationService authz,
    SitePolicyService policy)
{
    public sealed record Overview(long ContractId, string ContractNo, string QuantityCap, IReadOnlyList<ContractSiteOverview> Lines);

    public async Task<Overview> GetAsync(long contractId)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.View);
        var c = await acceptances.ContractAsync(me.TenantId, contractId);
        if (c is null || c.CompanyId != me.CompanyId) throw new NotFoundException("Hợp đồng", contractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Acceptance.View);
        return new(c.Id, c.ContractNo, await policy.QuantityCapAsync(), await repo.OverviewAsync(contractId));
    }
}
