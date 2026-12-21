using Conbase.Application.Abstractions;
using Conbase.Application.CustomFields;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Đợt 7 – custom field definitions and typed values (V120). Every statement is filtered by tenant. SQL Server 2014 compatible.</summary>
public sealed class CustomFieldRepository(IDbSession db) : RepositoryBase(db), ICustomFieldRepository
{
    /// <summary>Where each document type lives – fixed text chosen by the whitelist code, never built from the request.</summary>
    private static readonly IReadOnlyDictionary<string, string> EntitySql = new Dictionary<string, string>
    {
        ["PROJECT"] = "SELECT CompanyId, Id AS ProjectId FROM prj.Project WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0",
        ["CONTRACT"] = "SELECT CompanyId, ProjectId FROM ctr.Contract WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0",
        ["PARTNER"] = "SELECT CAST(NULL AS bigint) AS CompanyId, CAST(NULL AS bigint) AS ProjectId FROM core.Partner WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0",
        ["PURCHASE_ORDER"] = "SELECT CompanyId, ProjectId FROM pur.PurchaseOrder WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0",
        ["ACCEPTANCE"] = "SELECT CompanyId, ProjectId FROM acp.Acceptance WHERE TenantId = @tenantId AND Id = @entityId AND IsDeleted = 0",
    };

    private static long? NullIfZero(long v) => v == 0 ? null : v;

    public async Task<IReadOnlyList<CustomFieldDefinitionDto>> DefinitionsAsync(long tenantId, string? entityType, bool includeInactive) =>
        (await QueryAsync<CustomFieldDefinitionDto>("""
            SELECT d.Id, d.EntityType, d.FieldCode, d.Label, d.DataType, d.IsRequired, d.RequiredSince, d.LookupTypeId, lt.TypeCode AS LookupTypeCode,
                   d.MaxLength, d.SortOrder, d.IsActive,
                   (SELECT COUNT(*) FROM core.CustomFieldValue v WHERE v.DefinitionId = d.Id) AS ValueCount
            FROM core.CustomFieldDefinition d LEFT JOIN core.LookupType lt ON lt.Id = d.LookupTypeId
            WHERE d.TenantId = @tenantId AND (@entityType IS NULL OR d.EntityType = @entityType) AND (@includeInactive = 1 OR d.IsActive = 1)
            ORDER BY d.EntityType, d.SortOrder, d.Label, d.Id
            """, new { tenantId, entityType, includeInactive })).ToList();

    public Task<CustomFieldDefinitionRow?> DefinitionAsync(long tenantId, long id) =>
        FirstAsync<CustomFieldDefinitionRow?>("""
            SELECT Id, EntityType, FieldCode, Label, DataType, IsRequired, RequiredSince, LookupTypeId, MaxLength, SortOrder, IsActive
            FROM core.CustomFieldDefinition WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id });

    public async Task<bool> CodeExistsAsync(long tenantId, string entityType, string fieldCode) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldDefinition WHERE TenantId = @tenantId AND EntityType = @entityType AND FieldCode = @fieldCode",
            new { tenantId, entityType, fieldCode }) > 0;

    public Task<long?> LookupTypeIdAsync(string typeCode) =>
        ScalarAsync<long?>("SELECT Id FROM core.LookupType WHERE TypeCode = @typeCode", new { typeCode });

    public async Task<IReadOnlyList<CustomFieldLookupType>> LookupTypesAsync() =>
        (await QueryAsync<CustomFieldLookupType>("SELECT Id, TypeCode, TypeName FROM core.LookupType ORDER BY TypeName, Id")).ToList();

    public async Task<IReadOnlyList<CustomFieldLookupValue>> LookupValuesAsync(long tenantId, long lookupTypeId) =>
        (await QueryAsync<CustomFieldLookupValue>("""
            SELECT Id, ValueCode, ValueName FROM core.LookupValue
            WHERE LookupTypeId = @lookupTypeId AND (TenantId IS NULL OR TenantId = @tenantId) AND IsActive = 1
            ORDER BY SortOrder, ValueName, Id
            """, new { tenantId, lookupTypeId })).ToList();

    public Task<long> InsertDefinitionAsync(long tenantId, CustomFieldDefinitionInput input, long? lookupTypeId, DateTime? requiredSince, long userId) =>
        ScalarAsync<long>("""
            INSERT core.CustomFieldDefinition (TenantId, EntityType, FieldCode, Label, DataType, IsRequired, RequiredSince, LookupTypeId, MaxLength, SortOrder, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @EntityType, @FieldCode, @Label, @DataType, @IsRequired, @requiredSince, @lookupTypeId, @MaxLength, @SortOrder, @userId)
            """, new { tenantId, input.EntityType, input.FieldCode, input.Label, input.DataType, input.IsRequired, requiredSince, lookupTypeId, input.MaxLength,
                input.SortOrder, userId = NullIfZero(userId) });

    public Task UpdateDefinitionAsync(long tenantId, long id, CustomFieldDefinitionUpdate input, DateTime? requiredSince, long userId) =>
        ExecAsync("""
            UPDATE core.CustomFieldDefinition
            SET Label = @Label, IsRequired = @IsRequired, RequiredSince = @requiredSince, MaxLength = @MaxLength, SortOrder = @SortOrder, IsActive = @IsActive,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND Id = @id
            """, new { tenantId, id, input.Label, input.IsRequired, requiredSince, input.MaxLength, input.SortOrder, input.IsActive, userId = NullIfZero(userId) });

    public Task<int> ValueCountAsync(long id) =>
        ScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldValue WITH (UPDLOCK, HOLDLOCK) WHERE DefinitionId = @id", new { id });

    public Task DeleteDefinitionAsync(long tenantId, long id) =>
        ExecAsync("""
            DELETE d FROM core.CustomFieldDefinition d
            WHERE d.TenantId = @tenantId AND d.Id = @id AND NOT EXISTS (SELECT 1 FROM core.CustomFieldValue v WHERE v.DefinitionId = d.Id)
            """, new { tenantId, id });

    public Task<CustomFieldEntityRef?> EntityAsync(long tenantId, string entityType, long entityId) =>
        EntitySql.TryGetValue(entityType, out var sql) ? FirstAsync<CustomFieldEntityRef?>(sql, new { tenantId, entityId }) : Task.FromResult<CustomFieldEntityRef?>(null);

    public async Task<IReadOnlyList<CustomFieldValueDto>> ValuesAsync(long tenantId, string entityType, long entityId) =>
        (await QueryAsync<ValueRow>("""
            SELECT d.Id AS DefinitionId, d.FieldCode, d.Label, d.DataType, d.IsRequired, d.IsActive, d.LookupTypeId, d.MaxLength, d.SortOrder,
                   v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBool, v.ValueLookupId, lv.ValueName AS LookupValueName
            FROM core.CustomFieldDefinition d
            LEFT JOIN core.CustomFieldValue v ON v.DefinitionId = d.Id AND v.EntityId = @entityId AND v.TenantId = @tenantId
            LEFT JOIN core.LookupValue lv ON lv.Id = v.ValueLookupId
            WHERE d.TenantId = @tenantId AND d.EntityType = @entityType
              AND (d.IsActive = 1 OR v.ValueText IS NOT NULL OR v.ValueNumber IS NOT NULL OR v.ValueDate IS NOT NULL OR v.ValueBool IS NOT NULL OR v.ValueLookupId IS NOT NULL)
            ORDER BY d.SortOrder, d.Label, d.Id
            """, new { tenantId, entityType, entityId }))
        .Select(r => new CustomFieldValueDto(r.DefinitionId, r.FieldCode, r.Label, r.DataType, r.IsRequired, r.IsActive, r.LookupTypeId, r.MaxLength, r.SortOrder,
            r.ValueText, r.ValueNumber, r.ValueDate is { } d ? DateOnly.FromDateTime(d) : null, r.ValueBool, r.ValueLookupId, r.LookupValueName)).ToList();

    private sealed record ValueRow(long DefinitionId, string FieldCode, string Label, string DataType, bool IsRequired, bool IsActive, long? LookupTypeId,
        int? MaxLength, int SortOrder, string? ValueText, decimal? ValueNumber, DateTime? ValueDate, bool? ValueBool, long? ValueLookupId, string? LookupValueName);

    public async Task<IReadOnlyList<CustomFieldStoredValue>> StoredValuesAsync(long tenantId, string entityType, long entityId) =>
        (await QueryAsync<CustomFieldStoredValue>("""
            SELECT v.DefinitionId, v.ValueText, v.ValueNumber, CAST(v.ValueDate AS datetime2) AS ValueDate, v.ValueBool, v.ValueLookupId
            FROM core.CustomFieldValue v JOIN core.CustomFieldDefinition d ON d.Id = v.DefinitionId
            WHERE v.TenantId = @tenantId AND d.TenantId = @tenantId AND d.EntityType = @entityType AND v.EntityId = @entityId
            """, new { tenantId, entityType, entityId })).ToList();

    public async Task<bool> LookupValueValidAsync(long tenantId, long lookupTypeId, long lookupValueId) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM core.LookupValue
            WHERE Id = @lookupValueId AND LookupTypeId = @lookupTypeId AND (TenantId IS NULL OR TenantId = @tenantId) AND IsActive = 1
            """, new { tenantId, lookupTypeId, lookupValueId }) > 0;

    public Task UpsertValueAsync(long tenantId, long definitionId, long entityId, string? text, decimal? number, DateOnly? date, bool? flag, long? lookupValueId,
        long userId) =>
        ExecAsync("""
            UPDATE core.CustomFieldValue WITH (UPDLOCK, HOLDLOCK)
            SET ValueText = @text, ValueNumber = @number, ValueDate = @date, ValueBool = @flag, ValueLookupId = @lookupValueId,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE TenantId = @tenantId AND DefinitionId = @definitionId AND EntityId = @entityId;
            IF @@ROWCOUNT = 0
                INSERT core.CustomFieldValue (TenantId, DefinitionId, EntityId, ValueText, ValueNumber, ValueDate, ValueBool, ValueLookupId, CreatedBy)
                VALUES (@tenantId, @definitionId, @entityId, @text, @number, @date, @flag, @lookupValueId, @userId);
            """, new { tenantId, definitionId, entityId, text, number, date = date?.ToDateTime(TimeOnly.MinValue), flag, lookupValueId, userId = NullIfZero(userId) });
}
