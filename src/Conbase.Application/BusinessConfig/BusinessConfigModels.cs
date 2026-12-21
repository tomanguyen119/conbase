namespace Conbase.Application.BusinessConfig;

/// <summary>State of one module for the caller's tenant and company. TenantValue / CompanyValue: the stored rows (null = no row).</summary>
public sealed record ModuleStateDto(string Key, string Name, string Group, bool IsCore, string Description, bool Enabled, bool? TenantValue, bool? CompanyValue,
    int OpenDocuments, IReadOnlyList<string> DependsOn, IReadOnlyList<string> WebPaths);

public sealed record BusinessConfigOverview(IReadOnlyList<string> Models, IReadOnlyList<ModuleStateDto> Modules);

public sealed record RoleTemplateDto(string Code, string Name, string Description, string SuggestedScope, IReadOnlyList<string> Permissions, long? ExistingRoleId);

public sealed record BusinessModelDto(string Code, string Name, string Description, IReadOnlyList<string> Modules, IReadOnlyList<string> RoleTemplates,
    IReadOnlyList<PackLookup> Lookups, IReadOnlyList<PackSequence> Sequences);

public sealed record BusinessConfigCatalog(IReadOnlyList<BusinessModelDto> Models, IReadOnlyList<RoleTemplateDto> RoleTemplates, IReadOnlyList<ModuleStateDto> Modules);

public sealed record PackInput(IReadOnlyList<string>? Models);

public static class PackChangeKinds
{
    public const string Setting = "SETTING", Module = "MODULE", Role = "ROLE", Lookup = "LOOKUP", NumberSequence = "NUMBER_SEQUENCE";
}

public static class PackActions
{
    /// <summary>Will be (preview) / was (apply) added.</summary>
    public const string Add = "ADD";
    /// <summary>Exists already – left exactly as it is.</summary>
    public const string Keep = "KEEP";
    /// <summary>Cannot be added by this caller or in this database (reason in Detail) – skipped.</summary>
    public const string Blocked = "BLOCKED";
    /// <summary>Information only (e.g. a module the chosen models do not need – an administrator may switch it off by hand).</summary>
    public const string Info = "INFO";
}

public sealed record PackChange(string Kind, string Key, string Name, string Action, string? Detail);

/// <summary>Preview and apply return the same shape: apply's ADD rows are exactly what was written.</summary>
public sealed record PackPlan(IReadOnlyList<string> Models, IReadOnlyList<PackChange> Changes)
{
    public int AddCount => Changes.Count(c => c.Action == PackActions.Add);
}

public sealed record ModuleToggleInput(bool Enabled, string? Scope);

public sealed record ModelsInput(IReadOnlyList<string>? Models);

public sealed record DisabledModuleDto(string Key, string Name, IReadOnlyList<string> WebPaths);

/// <summary>What the menu needs (every signed-in user): the modules switched off for the current company and their menu paths.</summary>
public sealed record ModuleMenuState(IReadOnlyList<DisabledModuleDto> Disabled);

public sealed record SettingRow(long Id, long? CompanyId, string SettingKey, string? SettingValue);

/// <summary>Stored module rows of a tenant / company (cached briefly by the reader).</summary>
public sealed record ModuleSettingSnapshot(IReadOnlyDictionary<string, bool> Tenant, IReadOnlyDictionary<string, bool> Company)
{
    public bool? TenantValue(string key) => Tenant.TryGetValue(key, out var v) ? v : null;
    public bool? CompanyValue(string key) => Company.TryGetValue(key, out var v) ? v : null;
    /// <summary>Company override, else tenant row, else enabled. Core modules are always enabled.</summary>
    public bool IsEnabled(ModuleDefinition m) => m.IsCore || (CompanyValue(m.Key) ?? TenantValue(m.Key) ?? true);
}

/// <summary>Cached read of module settings (gate on every request). Invalidate after a change.</summary>
public interface IModuleStateReader
{
    Task<ModuleSettingSnapshot> GetAsync(long tenantId, long companyId);
    void Invalidate(long tenantId);
}

public interface IBusinessConfigRepository
{
    Task<IReadOnlyList<SettingRow>> SettingsAsync(long tenantId, long companyId, IReadOnlyList<string> keys);
    /// <summary>Inserts the row when (tenant, company, key) has no live row; true when inserted.</summary>
    Task<bool> InsertSettingIfMissingAsync(long tenantId, long? companyId, string key, string value, long userId);
    /// <summary>Insert or update the live row of (tenant, company, key); returns its id.</summary>
    Task<long> UpsertSettingAsync(long tenantId, long? companyId, string key, string value, long userId);
    Task<int> SoftDeleteSettingAsync(long tenantId, long companyId, string key, long userId);
    Task<IReadOnlyDictionary<string, int>> PendingApprovalsAsync(long tenantId, long companyId, IReadOnlyList<string> documentTypes);

    Task<IReadOnlyDictionary<string, long>> RolesByCodeAsync(long tenantId, IReadOnlyList<string> codes);
    Task<IReadOnlyList<(long Id, string Code)>> PermissionIdsAsync(IReadOnlyList<string> codes);
    /// <summary>Creates a (non-system) role with these permissions when no live role has the code; returns the new id or null.</summary>
    Task<long?> InsertRoleIfMissingAsync(long tenantId, string code, string name, string description, IReadOnlyList<long> permissionIds, long userId);

    Task<IReadOnlyDictionary<string, long>> LookupTypeIdsAsync(IReadOnlyList<string> typeCodes);
    /// <summary>(TypeCode, ValueCode) pairs visible to the tenant – system rows and the tenant's own, active or not.</summary>
    Task<IReadOnlyList<(string TypeCode, string ValueCode)>> ExistingLookupsAsync(long tenantId, IReadOnlyList<string> typeCodes);
    Task<bool> InsertLookupIfMissingAsync(long tenantId, long lookupTypeId, string valueCode, string valueName);

    Task<IReadOnlyList<string>> ExistingSequencesAsync(long companyId, string periodKey, IReadOnlyList<string> codes);
    Task<bool> InsertSequenceIfMissingAsync(long tenantId, long companyId, string code, string periodKey, string prefix, long userId);
}
