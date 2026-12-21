using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.CustomFields;

/// <summary>
/// The document types that may carry custom fields (whitelist; also the CHECK of core.CustomFieldDefinition.EntityType) and the permissions of the
/// source document that read / write their values. The table read to find the document is fixed here – never taken from the request.
/// </summary>
public sealed record CustomFieldEntity(string Code, string Name, string ViewPermission, string WritePermission);

public static class CustomFieldCatalog
{
    public static readonly IReadOnlyList<CustomFieldEntity> Entities =
    [
        new("PROJECT", "Dự án", Permissions.Project.View, Permissions.Project.Update),
        new("CONTRACT", "Hợp đồng", Permissions.Contract.View, Permissions.Contract.Manage),
        new("PARTNER", "Đối tác", Permissions.Core.PartnerView, Permissions.Core.PartnerManage),
        new("PURCHASE_ORDER", "Đơn mua hàng", Permissions.Purchase.OrderView, Permissions.Purchase.OrderManage),
        new("ACCEPTANCE", "Nghiệm thu", Permissions.Acceptance.View, Permissions.Acceptance.Manage),
    ];

    public static readonly IReadOnlyList<string> DataTypes = ["TEXT", "NUMBER", "DATE", "BOOL", "LOOKUP"];
    public const int TextMax = 1000;
    /// <summary>decimal(19,4): at most 15 digits before the point, 4 after.</summary>
    public const decimal NumberLimit = 999_999_999_999_999m;

    public static CustomFieldEntity? Find(string? code) => Entities.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase));
}

// ---------------------------------------------------------------------------------------------------------------- models

public sealed record CustomFieldDefinitionDto(long Id, string EntityType, string FieldCode, string Label, string DataType, bool IsRequired,
    DateTime? RequiredSince, long? LookupTypeId, string? LookupTypeCode, int? MaxLength, int SortOrder, bool IsActive, int ValueCount);

public sealed record CustomFieldDefinitionInput(string EntityType, string FieldCode, string Label, string DataType, bool IsRequired = false,
    string? LookupTypeCode = null, int? MaxLength = null, int SortOrder = 0);

/// <summary>Only the presentation and the rules can change; code, type and document type are fixed once created.</summary>
public sealed record CustomFieldDefinitionUpdate(string Label, bool IsRequired, int? MaxLength, int SortOrder, bool IsActive);

/// <summary>Typed value: exactly the member matching the field's data type is read; the others must be empty. All empty clears the value.</summary>
public sealed record CustomFieldValueInput(string FieldCode, string? Text = null, decimal? Number = null, DateOnly? Date = null, bool? Bool = null,
    long? LookupValueId = null);

public sealed record CustomFieldValuesInput(IReadOnlyList<CustomFieldValueInput> Values);

public sealed record CustomFieldValueDto(long DefinitionId, string FieldCode, string Label, string DataType, bool IsRequired, bool IsActive,
    long? LookupTypeId, int? MaxLength, int SortOrder, string? Text, decimal? Number, DateOnly? Date, bool? Bool, long? LookupValueId, string? LookupValueName);

public sealed record CustomFieldLookupType(long Id, string TypeCode, string TypeName);
public sealed record CustomFieldLookupValue(long Id, string ValueCode, string ValueName);

// persistence rows
public sealed record CustomFieldDefinitionRow(long Id, string EntityType, string FieldCode, string Label, string DataType, bool IsRequired,
    DateTime? RequiredSince, long? LookupTypeId, int? MaxLength, int SortOrder, bool IsActive);
public sealed record CustomFieldEntityRef(long? CompanyId, long? ProjectId);
public sealed record CustomFieldStoredValue(long DefinitionId, string? ValueText, decimal? ValueNumber, DateTime? ValueDate, bool? ValueBool, long? ValueLookupId);

public interface ICustomFieldRepository
{
    Task<IReadOnlyList<CustomFieldDefinitionDto>> DefinitionsAsync(long tenantId, string? entityType, bool includeInactive);
    Task<CustomFieldDefinitionRow?> DefinitionAsync(long tenantId, long id);
    Task<bool> CodeExistsAsync(long tenantId, string entityType, string fieldCode);
    Task<long?> LookupTypeIdAsync(string typeCode);
    Task<IReadOnlyList<CustomFieldLookupType>> LookupTypesAsync();
    Task<IReadOnlyList<CustomFieldLookupValue>> LookupValuesAsync(long tenantId, long lookupTypeId);
    Task<long> InsertDefinitionAsync(long tenantId, CustomFieldDefinitionInput input, long? lookupTypeId, DateTime? requiredSince, long userId);
    Task UpdateDefinitionAsync(long tenantId, long id, CustomFieldDefinitionUpdate input, DateTime? requiredSince, long userId);
    Task<int> ValueCountAsync(long id);
    Task DeleteDefinitionAsync(long tenantId, long id);
    Task<CustomFieldEntityRef?> EntityAsync(long tenantId, string entityType, long entityId);
    Task<IReadOnlyList<CustomFieldValueDto>> ValuesAsync(long tenantId, string entityType, long entityId);
    Task<IReadOnlyList<CustomFieldStoredValue>> StoredValuesAsync(long tenantId, string entityType, long entityId);
    Task<bool> LookupValueValidAsync(long tenantId, long lookupTypeId, long lookupValueId);
    Task UpsertValueAsync(long tenantId, long definitionId, long entityId, string? text, decimal? number, DateOnly? date, bool? flag, long? lookupValueId, long userId);
}

// ---------------------------------------------------------------------------------------------------------------- service

/// <summary>
/// Đợt 7 – custom fields (docs/conbase-audit/07_GROUP_CONSOLIDATION.md §2). Definitions: core.customfield.manage. Values: the permission of the source
/// document (read: its view permission and data scope; write: its manage / update permission), in the caller's company context – the document is looked
/// up in the caller's tenant and, for company documents, the caller's current company (otherwise 404, no existence leak). Values are stored typed
/// (no JSON / text parsing in SQL). A required field is checked whenever the values of a document are saved after it was made required; documents saved
/// before keep their (empty) values until someone edits them. A definition that has values is never deleted, only deactivated.
/// </summary>
public sealed partial class CustomFieldService(ICustomFieldRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IClock clock)
{
    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,49}$")] private static partial Regex CodePattern();

    // ------------------------------------------------------------------ definitions

    public async Task<IReadOnlyList<CustomFieldDefinitionDto>> DefinitionsAsync(string? entityType, bool includeInactive)
    {
        var entity = entityType is null ? null : CustomFieldCatalog.Find(entityType) ?? throw ValidationException.For("entityType", "Loại chứng từ không hỗ trợ trường tùy biến.");
        var manager = await authz.HasPermissionAsync(Permissions.Core.CustomFieldManage);
        if (!manager)
        {
            // readers of a document type see its active definitions (to show the form); the catalogue as a whole is for administrators
            if (entity is null) throw new ForbiddenException($"Bạn không có quyền '{Permissions.Core.CustomFieldManage}'.");
            await authz.EnsurePermissionAsync(entity.ViewPermission);
            includeInactive = false;
        }
        return await repo.DefinitionsAsync(me.TenantId, entity?.Code, includeInactive);
    }

    public async Task<IReadOnlyList<CustomFieldLookupType>> LookupTypesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CustomFieldManage);
        return await repo.LookupTypesAsync();
    }

    public async Task<CustomFieldDefinitionDto> CreateAsync(CustomFieldDefinitionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CustomFieldManage);
        var entity = CustomFieldCatalog.Find(input.EntityType) ?? throw ValidationException.For("entityType", "Loại chứng từ không hỗ trợ trường tùy biến.");
        var code = (input.FieldCode ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(code))
            throw ValidationException.For("fieldCode", "Mã trường gồm chữ cái không dấu, chữ số, dấu gạch dưới; bắt đầu bằng chữ cái; tối đa 50 ký tự.");
        var label = ValidLabel(input.Label);
        var dataType = (input.DataType ?? "").Trim().ToUpperInvariant();
        if (!CustomFieldCatalog.DataTypes.Contains(dataType)) throw ValidationException.For("dataType", "Kiểu dữ liệu phải là TEXT, NUMBER, DATE, BOOL hoặc LOOKUP.");
        long? lookupTypeId = null;
        if (dataType == "LOOKUP")
        {
            if (string.IsNullOrWhiteSpace(input.LookupTypeCode)) throw ValidationException.For("lookupTypeCode", "Trường danh mục cần chọn loại danh mục.");
            lookupTypeId = await repo.LookupTypeIdAsync(input.LookupTypeCode.Trim())
                ?? throw ValidationException.For("lookupTypeCode", "Loại danh mục không tồn tại.");
        }
        else if (!string.IsNullOrWhiteSpace(input.LookupTypeCode)) throw ValidationException.For("lookupTypeCode", "Chỉ trường danh mục mới chọn loại danh mục.");
        ValidMaxLength(dataType, input.MaxLength);
        if (await repo.CodeExistsAsync(me.TenantId, entity.Code, code))
            throw new ConflictException($"Mã trường '{code}' đã có cho {entity.Name}.", "CUSTOM_FIELD_CODE_EXISTS");
        var normalized = input with { EntityType = entity.Code, FieldCode = code, Label = label, DataType = dataType };
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertDefinitionAsync(me.TenantId, normalized, lookupTypeId, input.IsRequired ? clock.UtcNow : null, me.UserId);
            await audit.WriteAsync("CREATE", "core.CustomFieldDefinition", newId, null, normalized);
            return newId;
        });
        return (await repo.DefinitionsAsync(me.TenantId, entity.Code, true)).Single(d => d.Id == id);
    }

    public async Task<CustomFieldDefinitionDto> UpdateAsync(long id, CustomFieldDefinitionUpdate input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CustomFieldManage);
        var before = await repo.DefinitionAsync(me.TenantId, id) ?? throw new NotFoundException("Trường tùy biến", id);
        var label = ValidLabel(input.Label);
        ValidMaxLength(before.DataType, input.MaxLength);
        // turning "required" on starts now: values saved before are not re-checked until the document's custom fields are edited
        var requiredSince = input.IsRequired ? before.IsRequired ? before.RequiredSince : clock.UtcNow : null;
        await db.InTransactionAsync(async () =>
        {
            await repo.UpdateDefinitionAsync(me.TenantId, id, input with { Label = label }, requiredSince, me.UserId);
            await audit.WriteAsync("UPDATE", "core.CustomFieldDefinition", id, before, input with { Label = label });
        });
        return (await repo.DefinitionsAsync(me.TenantId, before.EntityType, true)).Single(d => d.Id == id);
    }

    /// <summary>Only a definition nobody has used can be deleted; one with values is deactivated instead (values kept).</summary>
    public async Task DeleteAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CustomFieldManage);
        var before = await repo.DefinitionAsync(me.TenantId, id) ?? throw new NotFoundException("Trường tùy biến", id);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.ValueCountAsync(id) > 0)
                throw new ConflictException("Trường đã có giá trị ở chứng từ – không xóa được, chỉ ngừng dùng.", "CUSTOM_FIELD_IN_USE");
            await repo.DeleteDefinitionAsync(me.TenantId, id);
            await audit.WriteAsync("DELETE", "core.CustomFieldDefinition", id, before, null);
        });
    }

    // ------------------------------------------------------------------ values

    public async Task<IReadOnlyList<CustomFieldValueDto>> ValuesAsync(string entityType, long entityId)
    {
        var entity = CustomFieldCatalog.Find(entityType) ?? throw new NotFoundException("Loại chứng từ", entityType);
        await EnsureDocumentAsync(entity, entityId, entity.ViewPermission);
        return await repo.ValuesAsync(me.TenantId, entity.Code, entityId);
    }

    public async Task<IReadOnlyList<CustomFieldLookupValue>> LookupOptionsAsync(long definitionId)
    {
        var def = await repo.DefinitionAsync(me.TenantId, definitionId) ?? throw new NotFoundException("Trường tùy biến", definitionId);
        var entity = CustomFieldCatalog.Find(def.EntityType)!;
        if (!await authz.HasPermissionAsync(Permissions.Core.CustomFieldManage)) await authz.EnsurePermissionAsync(entity.ViewPermission);
        if (def.LookupTypeId is not { } typeId) return [];
        return await repo.LookupValuesAsync(me.TenantId, typeId);
    }

    public async Task<IReadOnlyList<CustomFieldValueDto>> SaveValuesAsync(string entityType, long entityId, CustomFieldValuesInput input)
    {
        var entity = CustomFieldCatalog.Find(entityType) ?? throw new NotFoundException("Loại chứng từ", entityType);
        await EnsureDocumentAsync(entity, entityId, entity.WritePermission);
        var defs = (await repo.DefinitionsAsync(me.TenantId, entity.Code, true)).ToDictionary(d => d.FieldCode, StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string[]>();
        var changes = new List<(CustomFieldDefinitionDto Def, CustomFieldValueInput Value)>();
        foreach (var v in input.Values ?? [])
        {
            var key = (v.FieldCode ?? "").Trim();
            if (!defs.TryGetValue(key, out var def) || !def.IsActive) { errors[key] = ["Trường không tồn tại hoặc đã ngừng dùng."]; continue; }
            if (changes.Any(c => c.Def.Id == def.Id)) { errors[def.FieldCode] = ["Trường được gửi hai lần."]; continue; }
            if (await ValidateAsync(def, v) is { } error) { errors[def.FieldCode] = [error]; continue; }
            changes.Add((def, v with { Text = string.IsNullOrWhiteSpace(v.Text) ? null : v.Text.Trim() }));
        }
        // required: every active required field must hold a value once this save is applied
        var stored = (await repo.StoredValuesAsync(me.TenantId, entity.Code, entityId)).ToDictionary(s => s.DefinitionId);
        foreach (var def in defs.Values.Where(d => d.IsActive && d.IsRequired && !errors.ContainsKey(d.FieldCode)))
        {
            var change = changes.FirstOrDefault(c => c.Def.Id == def.Id);
            var has = change.Def is not null ? !IsEmpty(change.Value) : stored.TryGetValue(def.Id, out var s) && HasValue(s);
            if (!has) errors[def.FieldCode] = [$"\"{def.Label}\" là trường bắt buộc."];
        }
        if (errors.Count > 0) throw new ValidationException("Giá trị trường tùy biến không hợp lệ.", errors);
        await db.InTransactionAsync(async () =>
        {
            foreach (var (def, v) in changes)
                await repo.UpsertValueAsync(me.TenantId, def.Id, entityId, def.DataType == "TEXT" ? v.Text : null, def.DataType == "NUMBER" ? v.Number : null,
                    def.DataType == "DATE" ? v.Date : null, def.DataType == "BOOL" ? v.Bool : null, def.DataType == "LOOKUP" ? v.LookupValueId : null, me.UserId);
            await audit.WriteAsync("UPDATE_CUSTOM_FIELDS", entity.Code, entityId, stored.Values, changes.Select(c => c.Value));
        });
        return await repo.ValuesAsync(me.TenantId, entity.Code, entityId);
    }

    private static bool IsEmpty(CustomFieldValueInput v) =>
        v.Text is null && v.Number is null && v.Date is null && v.Bool is null && v.LookupValueId is null;

    private static bool HasValue(CustomFieldStoredValue s) =>
        s.ValueText is not null || s.ValueNumber is not null || s.ValueDate is not null || s.ValueBool is not null || s.ValueLookupId is not null;

    private async Task<string?> ValidateAsync(CustomFieldDefinitionDto def, CustomFieldValueInput v)
    {
        var text = string.IsNullOrWhiteSpace(v.Text) ? null : v.Text.Trim();
        // only the member of the field's own type may carry a value
        var others = def.DataType switch
        {
            "TEXT" => v.Number is not null || v.Date is not null || v.Bool is not null || v.LookupValueId is not null,
            "NUMBER" => text is not null || v.Date is not null || v.Bool is not null || v.LookupValueId is not null,
            "DATE" => text is not null || v.Number is not null || v.Bool is not null || v.LookupValueId is not null,
            "BOOL" => text is not null || v.Number is not null || v.Date is not null || v.LookupValueId is not null,
            _ => text is not null || v.Number is not null || v.Date is not null || v.Bool is not null,
        };
        if (others) return $"Trường kiểu {def.DataType} chỉ nhận giá trị đúng kiểu.";
        switch (def.DataType)
        {
            case "TEXT" when text is not null && text.Length > (def.MaxLength ?? CustomFieldCatalog.TextMax):
                return $"Tối đa {def.MaxLength ?? CustomFieldCatalog.TextMax} ký tự.";
            case "NUMBER" when v.Number is { } n && (Math.Abs(n) > CustomFieldCatalog.NumberLimit || decimal.Round(n, 4) != n):
                return "Số vượt giới hạn (tối đa 15 chữ số phần nguyên, 4 chữ số thập phân).";
            case "DATE" when v.Date is { } d && (d.Year < 1900 || d.Year > 9999):
                return "Ngày không hợp lệ.";
            case "LOOKUP" when v.LookupValueId is { } id && !await repo.LookupValueValidAsync(me.TenantId, def.LookupTypeId!.Value, id):
                return "Giá trị không thuộc danh mục của trường hoặc đã ngừng dùng.";
        }
        return null;
    }

    /// <summary>The document exists in the caller's tenant (and current company for company documents) and is within the caller's data scope.</summary>
    private async Task EnsureDocumentAsync(CustomFieldEntity entity, long entityId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var doc = await repo.EntityAsync(me.TenantId, entity.Code, entityId);
        if (doc is null || (doc.CompanyId is { } c && c != me.CompanyId)) throw new NotFoundException(entity.Name, entityId);
        if (doc.ProjectId is { } projectId) await authz.EnsureProjectAccessAsync(projectId, permission);
    }

    private static string ValidLabel(string? label)
    {
        var l = (label ?? "").Trim();
        if (l.Length is 0 or > 200) throw ValidationException.For("label", "Tên trường bắt buộc, tối đa 200 ký tự.");
        return l;
    }

    private static void ValidMaxLength(string dataType, int? maxLength)
    {
        if (maxLength is null) return;
        if (dataType != "TEXT") throw ValidationException.For("maxLength", "Chỉ trường văn bản có độ dài tối đa.");
        if (maxLength is < 1 or > CustomFieldCatalog.TextMax) throw ValidationException.For("maxLength", $"Độ dài tối đa từ 1 đến {CustomFieldCatalog.TextMax}.");
    }
}
