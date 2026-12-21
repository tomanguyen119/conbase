using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.BusinessConfig;

/// <summary>
/// Đợt 7 (BAD-014) – tenant display labels of document statuses. Only the TEXT shown changes: the status codes, the CHECK constraints of the documents and
/// every rule built on them are untouched. Stored in core.Setting (tenant level) under <c>status.&lt;docType&gt;.&lt;code&gt;.label</c>.
/// The codes below mirror the CHECK constraints (V002) – a label can only be set for a code the database accepts.
/// </summary>
public static class StatusLabelCatalog
{
    public const string Prefix = "status.";
    public const string Suffix = ".label";
    public const int MaxLength = 100;

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Codes = new Dictionary<string, IReadOnlyList<string>>
    {
        ["PROJECT"] = ["PLANNING", "ACTIVE", "ON_HOLD", "COMPLETED", "CLOSED", "CANCELLED"],
        ["CONTRACT"] = ["DRAFT", "PENDING_APPROVAL", "ACTIVE", "SUSPENDED", "COMPLETED", "LIQUIDATED", "TERMINATED", "CANCELLED"],
        ["PURCHASE_ORDER"] = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "SENT", "PARTIALLY_RECEIVED", "RECEIVED", "CLOSED", "CANCELLED"],
        ["ACCEPTANCE"] = ["DRAFT", "PENDING_APPROVAL", "APPROVED", "REJECTED", "CANCELLED"],
        ["PAYMENT_CLAIM"] = ["DRAFT", "PENDING_APPROVAL", "SUBMITTED", "CERTIFIED", "REJECTED", "CANCELLED"],
    };

    public static string Key(string docType, string code) => Prefix + docType + "." + code + Suffix;

    /// <summary>(docType, code) of a stored key, or null when the key is not one of the catalogue.</summary>
    public static (string DocType, string Code)? Parse(string key)
    {
        if (!key.StartsWith(Prefix, StringComparison.Ordinal) || !key.EndsWith(Suffix, StringComparison.Ordinal)) return null;
        var parts = key[Prefix.Length..^Suffix.Length].Split('.');
        return parts.Length == 2 && Codes.TryGetValue(parts[0], out var codes) && codes.Contains(parts[1]) ? (parts[0], parts[1]) : null;
    }
}

public sealed record StatusLabelDto(string DocType, string Code, string Label);
public sealed record StatusLabelInput(string DocType, string Code, string? Label);
public sealed record StatusLabelCatalogDto(IReadOnlyDictionary<string, IReadOnlyList<string>> Codes, IReadOnlyList<StatusLabelDto> Labels);

public interface IStatusLabelRepository
{
    Task<IReadOnlyList<(string Key, string? Value)>> TenantSettingsAsync(long tenantId, string prefix);
    Task<long> UpsertTenantSettingAsync(long tenantId, string key, string value, long userId);
    Task<int> SoftDeleteTenantSettingAsync(long tenantId, string key, long userId);
}

public sealed class StatusLabelService(IStatusLabelRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    /// <summary>The tenant's overrides – any signed-in user (the screens show them); the codes are public knowledge of the product.</summary>
    public async Task<IReadOnlyList<StatusLabelDto>> LabelsAsync()
    {
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        return (await repo.TenantSettingsAsync(me.TenantId, StatusLabelCatalog.Prefix))
            .Select(s => (Parsed: StatusLabelCatalog.Parse(s.Key), s.Value))
            .Where(x => x.Parsed is not null && !string.IsNullOrWhiteSpace(x.Value))
            .Select(x => new StatusLabelDto(x.Parsed!.Value.DocType, x.Parsed.Value.Code, x.Value!))
            .OrderBy(x => x.DocType, StringComparer.Ordinal).ThenBy(x => x.Code, StringComparer.Ordinal).ToList();
    }

    public async Task<StatusLabelCatalogDto> CatalogAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);
        return new(StatusLabelCatalog.Codes, await LabelsAsync());
    }

    /// <summary>Sets (or, with an empty label, removes) the display label of one status. The status code itself never changes.</summary>
    public async Task<IReadOnlyList<StatusLabelDto>> SetAsync(StatusLabelInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);
        var docType = (input.DocType ?? "").Trim().ToUpperInvariant();
        var code = (input.Code ?? "").Trim().ToUpperInvariant();
        if (!StatusLabelCatalog.Codes.TryGetValue(docType, out var codes)) throw ValidationException.For("docType", "Loại chứng từ không hỗ trợ đổi nhãn trạng thái.");
        if (!codes.Contains(code)) throw ValidationException.For("code", "Mã trạng thái không có ở loại chứng từ này.");
        var label = input.Label?.Trim();
        if (label is { Length: > StatusLabelCatalog.MaxLength }) throw ValidationException.For("label", $"Nhãn tối đa {StatusLabelCatalog.MaxLength} ký tự.");
        var key = StatusLabelCatalog.Key(docType, code);
        await db.InTransactionAsync(async () =>
        {
            if (string.IsNullOrEmpty(label)) await repo.SoftDeleteTenantSettingAsync(me.TenantId, key, me.UserId);
            else await repo.UpsertTenantSettingAsync(me.TenantId, key, label, me.UserId);
            await audit.WriteAsync("SET_STATUS_LABEL", "core.Setting", null, null, new { DocType = docType, Code = code, Label = label });
        });
        return await LabelsAsync();
    }
}
