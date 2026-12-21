using System.Collections.Concurrent;
using Conbase.Application.Abstractions;
using Conbase.Application.BusinessConfig;
using Conbase.Infrastructure.Data;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Đợt 5 – business configuration on existing tables only (core.Setting, core.Role / core.RolePermission, core.LookupValue, core.NumberSequence).
/// Every insert is guarded by NOT EXISTS under UPDLOCK / HOLDLOCK so concurrent applies cannot duplicate rows; nothing here deletes data
/// (a company override of a module is soft-deleted, the row stays). SQL Server 2014 compatible (no STRING_SPLIT / JSON functions).
/// </summary>
public sealed class BusinessConfigRepository(IDbSession db) : RepositoryBase(db), IBusinessConfigRepository
{
    public async Task<IReadOnlyList<SettingRow>> SettingsAsync(long tenantId, long companyId, IReadOnlyList<string> keys) =>
        (await QueryAsync<SettingRow>("""
            SELECT Id, CompanyId, SettingKey, SettingValue FROM core.Setting
            WHERE TenantId = @tenantId AND (CompanyId IS NULL OR CompanyId = @companyId) AND SettingKey IN @keys AND IsDeleted = 0
            """, new { tenantId, companyId, keys })).ToList();

    public async Task<bool> InsertSettingIfMissingAsync(long tenantId, long? companyId, string key, string value, long userId) =>
        await ExecAsync("""
            INSERT core.Setting (TenantId, CompanyId, SettingKey, SettingValue, CreatedBy)
            SELECT @tenantId, @companyId, @key, @value, @userId
            WHERE NOT EXISTS (SELECT 1 FROM core.Setting WITH (UPDLOCK, HOLDLOCK)
                              WHERE TenantId = @tenantId AND ((@companyId IS NULL AND CompanyId IS NULL) OR CompanyId = @companyId)
                                AND SettingKey = @key AND IsDeleted = 0)
            """, new { tenantId, companyId, key, value, userId = NullIfZero(userId) }) == 1;

    public async Task<long> UpsertSettingAsync(long tenantId, long? companyId, string key, string value, long userId)
    {
        var p = new { tenantId, companyId, key, value, userId = NullIfZero(userId) };
        var id = await ScalarAsync<long?>("""
            SELECT Id FROM core.Setting WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenantId AND ((@companyId IS NULL AND CompanyId IS NULL) OR CompanyId = @companyId) AND SettingKey = @key AND IsDeleted = 0
            """, p);
        if (id is { } existing)
        {
            await ExecAsync("UPDATE core.Setting SET SettingValue = @value, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @existing",
                new { value, userId = NullIfZero(userId), existing });
            return existing;
        }
        return await ScalarAsync<long>("""
            INSERT core.Setting (TenantId, CompanyId, SettingKey, SettingValue, CreatedBy) OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @key, @value, @userId)
            """, p);
    }

    public Task<int> SoftDeleteSettingAsync(long tenantId, long companyId, string key, long userId) => ExecAsync("""
        UPDATE core.Setting SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE TenantId = @tenantId AND CompanyId = @companyId AND SettingKey = @key AND IsDeleted = 0
        """, new { tenantId, companyId, key, userId = NullIfZero(userId) });

    public async Task<IReadOnlyDictionary<string, int>> PendingApprovalsAsync(long tenantId, long companyId, IReadOnlyList<string> documentTypes)
    {
        if (documentTypes.Count == 0) return new Dictionary<string, int>();
        return (await QueryAsync<(string DocumentType, int Cnt)>("""
            SELECT DocumentType, COUNT(*) FROM wf.WorkflowInstance
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Status = N'PENDING' AND IsDeleted = 0 AND DocumentType IN @documentTypes
            GROUP BY DocumentType
            """, new { tenantId, companyId, documentTypes })).ToDictionary(x => x.DocumentType, x => x.Cnt, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyDictionary<string, long>> RolesByCodeAsync(long tenantId, IReadOnlyList<string> codes)
    {
        if (codes.Count == 0) return new Dictionary<string, long>();
        return (await QueryAsync<(string RoleCode, long Id)>(
                "SELECT RoleCode, Id FROM core.Role WHERE TenantId = @tenantId AND RoleCode IN @codes AND IsDeleted = 0", new { tenantId, codes }))
            .GroupBy(x => x.RoleCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Min(x => x.Id), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<(long Id, string Code)>> PermissionIdsAsync(IReadOnlyList<string> codes) =>
        codes.Count == 0 ? [] : (await QueryAsync<(long Id, string Code)>("SELECT Id, PermissionCode FROM core.Permission WHERE PermissionCode IN @codes", new { codes })).ToList();

    public async Task<long?> InsertRoleIfMissingAsync(long tenantId, string code, string name, string description, IReadOnlyList<long> permissionIds, long userId)
    {
        var roleId = await ScalarAsync<long?>("""
            INSERT core.Role (TenantId, RoleCode, RoleName, Description, IsSystem, CreatedBy)
            OUTPUT inserted.Id
            SELECT @tenantId, @code, @name, @description, 0, @userId
            WHERE NOT EXISTS (SELECT 1 FROM core.Role WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND RoleCode = @code AND IsDeleted = 0)
            """, new { tenantId, code, name, description, userId = NullIfZero(userId) });
        if (roleId is null) return null;
        if (permissionIds.Count > 0)
            await ExecAsync("""
                INSERT core.RolePermission (TenantId, RoleId, PermissionId, CreatedBy)
                SELECT @tenantId, @roleId, p.Id, @userId FROM core.Permission p WHERE p.Id IN @permissionIds
                """, new { tenantId, roleId, permissionIds, userId = NullIfZero(userId) });
        return roleId;
    }

    public async Task<IReadOnlyDictionary<string, long>> LookupTypeIdsAsync(IReadOnlyList<string> typeCodes) =>
        typeCodes.Count == 0 ? new Dictionary<string, long>()
        : (await QueryAsync<(string TypeCode, long Id)>("SELECT TypeCode, Id FROM core.LookupType WHERE TypeCode IN @typeCodes", new { typeCodes }))
            .ToDictionary(x => x.TypeCode, x => x.Id, StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<(string TypeCode, string ValueCode)>> ExistingLookupsAsync(long tenantId, IReadOnlyList<string> typeCodes) =>
        typeCodes.Count == 0 ? [] : (await QueryAsync<(string TypeCode, string ValueCode)>("""
            SELECT t.TypeCode, v.ValueCode FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId
            WHERE t.TypeCode IN @typeCodes AND (v.TenantId IS NULL OR v.TenantId = @tenantId)
            """, new { tenantId, typeCodes })).ToList();

    public async Task<bool> InsertLookupIfMissingAsync(long tenantId, long lookupTypeId, string valueCode, string valueName) =>
        await ExecAsync("""
            INSERT core.LookupValue (TenantId, LookupTypeId, ValueCode, ValueName, SortOrder, IsActive)
            SELECT @tenantId, @lookupTypeId, @valueCode, @valueName,
                   ISNULL((SELECT MAX(x.SortOrder) FROM core.LookupValue x WHERE x.LookupTypeId = @lookupTypeId AND (x.TenantId IS NULL OR x.TenantId = @tenantId)), 0) + 1, 1
            WHERE NOT EXISTS (SELECT 1 FROM core.LookupValue WITH (UPDLOCK, HOLDLOCK)
                              WHERE LookupTypeId = @lookupTypeId AND ValueCode = @valueCode AND (TenantId IS NULL OR TenantId = @tenantId))
            """, new { tenantId, lookupTypeId, valueCode, valueName }) == 1;

    public async Task<IReadOnlyList<string>> ExistingSequencesAsync(long companyId, string periodKey, IReadOnlyList<string> codes) =>
        codes.Count == 0 ? [] : (await QueryAsync<string>(
            "SELECT SequenceCode FROM core.NumberSequence WHERE CompanyId = @companyId AND PeriodKey = @periodKey AND SequenceCode IN @codes",
            new { companyId, periodKey, codes })).ToList();

    public async Task<bool> InsertSequenceIfMissingAsync(long tenantId, long companyId, string code, string periodKey, string prefix, long userId) =>
        await ExecAsync("""
            INSERT core.NumberSequence (TenantId, CompanyId, SequenceCode, PeriodKey, Prefix, Padding, CurrentValue, CreatedBy)
            SELECT @tenantId, @companyId, @code, @periodKey, @prefix, 5, 0, @userId
            WHERE NOT EXISTS (SELECT 1 FROM core.NumberSequence WITH (UPDLOCK, HOLDLOCK, INDEX(UX_core_NumberSequence_1))
                              WHERE CompanyId = @companyId AND SequenceCode = @code AND PeriodKey = @periodKey)
            """, new { tenantId, companyId, code, periodKey, prefix, userId = NullIfZero(userId) }) == 1;

    private static long? NullIfZero(long v) => v == 0 ? null : v;
}

/// <summary>
/// Module settings read on every API request (ModuleGateFilter): cached for 30 s per tenant + company; a change on this instance bumps the
/// tenant version so it applies at once here (other instances within the cache window).
/// </summary>
public sealed class ModuleStateReader(IDbSession db, IMemoryCache cache) : RepositoryBase(db), IModuleStateReader
{
    private static readonly ConcurrentDictionary<long, int> Versions = new();

    public async Task<ModuleSettingSnapshot> GetAsync(long tenantId, long companyId)
    {
        var key = $"modules:{tenantId}:{companyId}:{Versions.GetOrAdd(tenantId, 0)}";
        if (cache.TryGetValue(key, out ModuleSettingSnapshot? hit) && hit is not null) return hit;
        var rows = (await QueryAsync<SettingRow>("""
            SELECT Id, CompanyId, SettingKey, SettingValue FROM core.Setting
            WHERE TenantId = @tenantId AND (CompanyId IS NULL OR CompanyId = @companyId) AND IsDeleted = 0
              AND SettingKey LIKE N'module.%' AND SettingKey LIKE N'%.enabled'
            """, new { tenantId, companyId })).ToList();
        Dictionary<string, bool> tenant = new(StringComparer.OrdinalIgnoreCase), company = new(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            if (r.SettingKey.Length <= ModuleCatalog.SettingPrefix.Length + ModuleCatalog.SettingSuffix.Length) continue;
            var k = r.SettingKey[ModuleCatalog.SettingPrefix.Length..^ModuleCatalog.SettingSuffix.Length];
            if (ModuleCatalog.ParseEnabled(r.SettingValue) is not { } v) continue;
            (r.CompanyId is null ? tenant : company)[k] = v;
        }
        var snap = new ModuleSettingSnapshot(tenant, company);
        cache.Set(key, snap, TimeSpan.FromSeconds(30));
        return snap;
    }

    public void Invalidate(long tenantId) => Versions.AddOrUpdate(tenantId, 1, (_, v) => v + 1);
}
