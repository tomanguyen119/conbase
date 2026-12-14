using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Ai;

/// <summary>Provider configuration (encrypted keys, one active provider), monthly token/cost budgets and the usage log.</summary>
public sealed class AiAdminService(IAiRepository repo, ISecretProtector secrets, ILlmClient llm, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, IClock clock, Security.OutboundOptions outbound)
{
    public async Task<IReadOnlyList<ProviderDto>> ProvidersAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        return (await repo.ProvidersAsync(me.TenantId)).Select(ToDto).ToList();
    }

    public async Task<ProviderDto> CreateProviderAsync(ProviderInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        var clean = Clean(input, requireKey: true, outbound);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertProviderAsync(me.TenantId, clean, secrets.Protect(clean.ApiKey!), me.UserId);
            if (clean.IsActive) await repo.DeactivateOthersAsync(me.TenantId, newId, me.UserId);
            await audit.WriteAsync("CREATE", "ai.Provider", newId, null, Safe(clean, keyChanged: true));
            return newId;
        });
        return ToDto((await repo.ProviderAsync(me.TenantId, id))!);
    }

    public async Task<ProviderDto> UpdateProviderAsync(long id, ProviderInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        var before = await repo.ProviderAsync(me.TenantId, id) ?? throw new NotFoundException("Nhà cung cấp AI", id);
        var clean = Clean(input, requireKey: false, outbound);
        // a stored key is bound to the server it was entered for: moving the provider to another host needs the key again
        if (clean.ApiKey is null && Security.OutboundPolicy.CredentialAudience(before.BaseUrl, before.ProviderCode)
            != Security.OutboundPolicy.CredentialAudience(clean.BaseUrl, clean.ProviderCode))
            throw ValidationException.For("apiKey", "Đổi nhà cung cấp hoặc địa chỉ máy chủ cần nhập lại khóa API.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var key = clean.ApiKey is null ? null : secrets.Protect(clean.ApiKey);
            if (!await repo.UpdateProviderAsync(id, clean, key, rv, me.UserId))
                throw new ConflictException("Cấu hình đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            if (clean.IsActive) await repo.DeactivateOthersAsync(me.TenantId, id, me.UserId);
            await audit.WriteAsync("UPDATE", "ai.Provider", id, Safe(before), Safe(clean, keyChanged: clean.ApiKey is not null));
        });
        return ToDto((await repo.ProviderAsync(me.TenantId, id))!);
    }

    public async Task DeleteProviderAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        var before = await repo.ProviderAsync(me.TenantId, id) ?? throw new NotFoundException("Nhà cung cấp AI", id);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteProviderAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "ai.Provider", id, Safe(before), null);
        });
    }

    /// <summary>One tiny request to check the key and model. Counted in the usage log and the budget like any call.</summary>
    public async Task<ProviderTestResult> TestProviderAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        var p = await repo.ProviderAsync(me.TenantId, id) ?? throw new NotFoundException("Nhà cung cấp AI", id);
        var period = Period(clock);
        var budget = await repo.EnsureBudgetAsync(me.TenantId, period);
        if (budget is not null && Exhausted(budget)) return new ProviderTestResult(false, "Đã hết ngân sách AI tháng này.", 0, 0);
        try
        {
            var r = await llm.CompleteAsync(Endpoint(p, secrets), new LlmRequest(p.DefaultModel, "Reply with the single word OK.",
                [new LlmMessage("user", "ping")], [], 32));
            await repo.AddUsageAsync(me.TenantId, period, p.Id, me.UserId, p.DefaultModel, "TEST", r.TokensIn, r.TokensOut, Cost(p, r.TokensIn, r.TokensOut));
            return new ProviderTestResult(true, "Kết nối thành công.", r.TokensIn, r.TokensOut);
        }
        catch (LlmException ex)
        {
            return new ProviderTestResult(false, ex.Message, 0, 0);
        }
    }

    public async Task<IReadOnlyList<BudgetDto>> BudgetsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        return await repo.BudgetsAsync(me.TenantId);
    }

    public async Task<BudgetDto> SetBudgetAsync(string period, BudgetInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", out var first)) throw ValidationException.For("period", "Kỳ phải có dạng yyyy-MM.");
        if (first < new DateOnly(clock.Today.Year, clock.Today.Month, 1)) throw ValidationException.For("period", "Không sửa ngân sách của tháng đã qua.");
        if (input.TokenLimit is < 0) throw ValidationException.For("tokenLimit", "Giới hạn token không được âm.");
        if (input.CostLimit is < 0) throw ValidationException.For("costLimit", "Giới hạn chi phí không được âm.");
        return await db.InTransactionAsync(async () =>
        {
            var b = await repo.UpsertBudgetAsync(me.TenantId, period, input.TokenLimit, input.CostLimit, me.UserId);
            await audit.WriteAsync("UPDATE", "ai.UsageBudget", b.Id, null, new { period, input.TokenLimit, input.CostLimit });
            return b;
        });
    }

    public async Task<UsageReport> UsageAsync(DateOnly? from, DateOnly? to)
    {
        await authz.EnsurePermissionAsync(Permissions.Ai.ProviderManage);
        var f = from ?? new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        var t = to ?? clock.Today;
        if (t < f) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        if (t.DayNumber - f.DayNumber > 366) throw ValidationException.For("to", "Tối đa 1 năm.");
        var rows = await repo.UsageAsync(me.TenantId, f, t);
        return new UsageReport(f, t, rows.Sum(r => r.TokensIn), rows.Sum(r => r.TokensOut), rows.Sum(r => r.Cost), rows);
    }

    // ------------------------------------------------------------------ shared helpers
    public static string Period(IClock clock) => clock.Today.ToString("yyyy-MM");

    public static bool Exhausted(BudgetDto b) =>
        (b.TokenLimit is { } t && b.UsedTokens >= t) || (b.CostLimit is { } c && b.UsedCost >= c);

    public static decimal Cost(ProviderRow p, int tokensIn, int tokensOut) =>
        Math.Round((tokensIn * (p.InputCostPerMTok ?? 0m) + tokensOut * (p.OutputCostPerMTok ?? 0m)) / 1_000_000m, 4);

    public static LlmEndpoint Endpoint(ProviderRow p, ISecretProtector secrets)
    {
        string key;
        try { key = secrets.Unprotect(p.ApiKeyEncrypted); }
        catch (Exception) { throw new BusinessRuleException("AI_KEY_UNREADABLE", "Không giải mã được khóa API của nhà cung cấp AI. Quản trị viên cần nhập lại khóa."); }
        return new LlmEndpoint(p.ProviderCode, p.BaseUrl, key);
    }

    private ProviderDto ToDto(ProviderRow p)
    {
        string hint;
        try
        {
            var k = secrets.Unprotect(p.ApiKeyEncrypted);
            hint = k.Length <= 8 ? "••••" : "••••" + k[^4..];
        }
        catch (Exception) { hint = "(không đọc được – cần nhập lại)"; }
        return new ProviderDto(p.Id, p.ProviderCode, p.DisplayName, p.BaseUrl, p.DefaultModel, p.IsActive, hint, p.InputCostPerMTok, p.OutputCostPerMTok, p.RowVersion, p.SmallModel, p.LargeModel);
    }

    private static object Safe(ProviderRow p) => new { p.ProviderCode, p.DisplayName, p.BaseUrl, p.DefaultModel, p.SmallModel, p.LargeModel, p.IsActive, p.InputCostPerMTok, p.OutputCostPerMTok };
    private static object Safe(ProviderInput p, bool keyChanged) =>
        new { p.ProviderCode, p.DisplayName, p.BaseUrl, p.DefaultModel, p.SmallModel, p.LargeModel, p.IsActive, p.InputCostPerMTok, p.OutputCostPerMTok, ApiKeyChanged = keyChanged };

    private static ProviderInput Clean(ProviderInput i, bool requireKey, Security.OutboundOptions outbound)
    {
        var code = (i.ProviderCode ?? "").Trim().ToUpperInvariant();
        if (!AiProviderCodes.All.Contains(code)) throw ValidationException.For("providerCode", "Nhà cung cấp không được hỗ trợ.");
        var name = AdminService.Required(i.DisplayName, "displayName");
        var model = AdminService.Required(i.DefaultModel, "defaultModel", 100);
        var key = AdminService.Optional(i.ApiKey, "apiKey", 500);
        if (requireKey && key is null) throw ValidationException.For("apiKey", "Trường bắt buộc.");
        var baseUrl = AdminService.Optional(i.BaseUrl, "baseUrl", 500)?.TrimEnd('/');
        if (baseUrl is null && code is AiProviderCodes.AzureOpenAi or AiProviderCodes.Compatible)
            throw ValidationException.For("baseUrl", "Nhà cung cấp này cần địa chỉ máy chủ.");
        if (baseUrl is not null) baseUrl = Security.OutboundPolicy.ValidateBaseUrl(baseUrl, "baseUrl", outbound);
        if (i.InputCostPerMTok is < 0 || i.OutputCostPerMTok is < 0) throw ValidationException.For("inputCostPerMTok", "Đơn giá không được âm.");
        var small = AdminService.Optional(i.SmallModel, "smallModel", 100);
        var large = AdminService.Optional(i.LargeModel, "largeModel", 100);
        return i with { ProviderCode = code, DisplayName = name, DefaultModel = model, ApiKey = key, BaseUrl = baseUrl, SmallModel = small, LargeModel = large };
    }

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
