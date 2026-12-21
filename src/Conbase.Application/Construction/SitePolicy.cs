using Conbase.Application.Abstractions;
using Conbase.Application.BusinessConfig;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Construction;

/// <summary>
/// D6-04 (BAD-030 phương án A): company policies of the site / acceptance chain, stored in core.Setting (company row, else tenant row, else default –
/// no row means the default, so tenants that never configured anything get it, old and new alike):
/// <list type="bullet">
/// <item><c>acceptance.quantityCap</c> – NONE / WARN (default) / BLOCK: a subcontract acceptance whose cumulative quantity for the contract goes past the
/// site quantity verified for that same contract (ops.ProgressEntry.ContractId). Captured on the acceptance when it is created (only acceptances made
/// afterwards follow it). It adds to – never replaces – the project rule of BAD-002 (verified site quantity of the whole stream).</item>
/// <item><c>site.crewLaborCost.enabled</c> – "true" / "false" (default false): approved crew attendance with a piece rate posts INCURRED labour cost.</item>
/// </list>
/// </summary>
public static class SitePolicyKeys
{
    public const string QuantityCap = "acceptance.quantityCap";
    public const string CrewLaborCost = "site.crewLaborCost.enabled";
    public static readonly string[] All = [QuantityCap, CrewLaborCost];
}

public static class QuantityCapRules
{
    public const string None = "NONE";
    public const string Warn = "WARN";
    public const string Block = "BLOCK";
    public const string Default = Warn;
    public static readonly string[] All = [None, Warn, Block];
}

public sealed record SitePolicyDto(string QuantityCap, bool CrewLaborCostEnabled, bool CanManage);
/// <summary>Either value may be left out (null): it is kept.</summary>
public sealed record SitePolicyInput(string? QuantityCap, bool? CrewLaborCostEnabled);

public sealed class SitePolicyService(IBusinessConfigRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    private async Task<IReadOnlyDictionary<string, string?>> ValuesAsync()
    {
        var rows = await repo.SettingsAsync(me.TenantId, me.CompanyId, SitePolicyKeys.All);
        // company row first, else the tenant row
        return SitePolicyKeys.All.ToDictionary(k => k, k =>
            (rows.FirstOrDefault(r => r.SettingKey == k && r.CompanyId == me.CompanyId) ?? rows.FirstOrDefault(r => r.SettingKey == k && r.CompanyId is null))
            ?.SettingValue);
    }

    public static string ParseQuantityCap(string? value)
    {
        var v = (value ?? "").Trim().ToUpperInvariant();
        return QuantityCapRules.All.Contains(v) ? v : QuantityCapRules.Default;
    }

    public static bool ParseEnabled(string? value) => string.Equals((value ?? "").Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The company rule in force (no check of the caller's permissions: used inside acceptance / attendance services that checked them).</summary>
    public async Task<string> QuantityCapAsync() => ParseQuantityCap((await ValuesAsync())[SitePolicyKeys.QuantityCap]);

    public async Task<bool> CrewLaborCostEnabledAsync() => ParseEnabled((await ValuesAsync())[SitePolicyKeys.CrewLaborCost]);

    /// <summary>Any signed-in user of the company may read the policy (screens explain why an acceptance warns or a cost is not posted).</summary>
    public async Task<SitePolicyDto> GetAsync()
    {
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        var v = await ValuesAsync();
        return new(ParseQuantityCap(v[SitePolicyKeys.QuantityCap]), ParseEnabled(v[SitePolicyKeys.CrewLaborCost]),
            await authz.HasPermissionAsync(Permissions.Core.ConfigManage));
    }

    /// <summary>Company configuration (core.config.manage); written at company level, audited. Takes effect for documents created / approved afterwards.</summary>
    public async Task<SitePolicyDto> SaveAsync(SitePolicyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);
        if (me.CompanyId <= 0) throw new BusinessRuleException("NO_COMPANY", "Tài khoản chưa được gán công ty nào nên chưa cấu hình được.");
        if (input is null || (input.QuantityCap is null && input.CrewLaborCostEnabled is null))
            throw ValidationException.For("quantityCap", "Chọn chính sách cần cập nhật.");
        string? cap = null;
        if (input.QuantityCap is not null)
        {
            cap = input.QuantityCap.Trim().ToUpperInvariant();
            if (!QuantityCapRules.All.Contains(cap)) throw ValidationException.For("quantityCap", "Chỉ NONE, WARN hoặc BLOCK.");
        }
        var before = await GetAsync();
        await db.InTransactionAsync(async () =>
        {
            if (cap is not null) await repo.UpsertSettingAsync(me.TenantId, me.CompanyId, SitePolicyKeys.QuantityCap, cap, me.UserId);
            if (input.CrewLaborCostEnabled is { } on)
                await repo.UpsertSettingAsync(me.TenantId, me.CompanyId, SitePolicyKeys.CrewLaborCost, on ? "true" : "false", me.UserId);
            await audit.WriteAsync("UPDATE_SITE_POLICY", "core.Setting", null, new { before.QuantityCap, before.CrewLaborCostEnabled },
                new { QuantityCap = cap ?? before.QuantityCap, CrewLaborCostEnabled = input.CrewLaborCostEnabled ?? before.CrewLaborCostEnabled });
        });
        return await GetAsync();
    }
}
