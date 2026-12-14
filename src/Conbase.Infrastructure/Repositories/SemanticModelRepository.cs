using Conbase.Application.Abstractions;
using Conbase.Application.Analytics.Semantic;
using Conbase.Infrastructure.Data;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Semantic layer registry. System rows have TenantId NULL; a tenant only ever sees system rows and its own.</summary>
public sealed class SemanticModelRepository(IDbSession db) : RepositoryBase(db), ISemanticModelRepository
{
    public async Task<IReadOnlyList<SourceMetaRow>> SourceMetaAsync() =>
        (await QueryAsync<SourceMetaRow>("SELECT Id, Description, EntityName, Grain FROM rpt.DataSource")).ToList();

    public async Task<IReadOnlyList<FieldMetaRow>> FieldMetaAsync() =>
        (await QueryAsync<FieldMetaRow>("SELECT Id, Description, FieldRole, IsSensitive FROM rpt.DataSourceField")).ToList();

    public async Task<IReadOnlyList<FieldPolicyRow>> FieldPoliciesAsync(long tenantId) =>
        (await QueryAsync<FieldPolicyRow>("SELECT FieldId, IsSensitive, Note FROM rpt.FieldPolicy WHERE TenantId = @tenantId", new { tenantId })).ToList();

    public async Task<IReadOnlySet<long>> SensitiveFieldIdsAsync(long tenantId) =>
        (await QueryAsync<long>("""
            SELECT f.Id FROM rpt.DataSourceField f
            LEFT JOIN rpt.FieldPolicy p ON p.FieldId = f.Id AND p.TenantId = @tenantId
            WHERE ISNULL(p.IsSensitive, f.IsSensitive) = 1
            """, new { tenantId })).ToHashSet();

    public async Task<IReadOnlyList<DimensionRow>> DimensionsAsync(long tenantId) =>
        (await QueryAsync<DimensionRow>("""
            SELECT Id, TenantId, DimensionCode, DisplayName, Description, DimensionType, HomeSourceId, Hierarchy, IsSystem, IsActive
            FROM rpt.Dimension WHERE TenantId IS NULL OR TenantId = @tenantId
            ORDER BY IsSystem DESC, DisplayName
            """, new { tenantId })).ToList();

    public async Task<IReadOnlyList<BindingRow>> BindingsAsync(long tenantId) =>
        (await QueryAsync<BindingRow>("""
            SELECT b.Id, b.DimensionId, b.DataSourceId, b.KeyFieldId, b.LabelFieldId, b.Note
            FROM rpt.DimensionBinding b JOIN rpt.Dimension d ON d.Id = b.DimensionId
            WHERE d.TenantId IS NULL OR d.TenantId = @tenantId
            """, new { tenantId })).ToList();

    public async Task<IReadOnlyList<JoinRow>> JoinsAsync() =>
        (await QueryAsync<JoinRow>("""
            SELECT Id, LeftSourceId, RightSourceId, LeftFieldId, RightFieldId, JoinType, Cardinality, Description, IsActive FROM rpt.DataSourceJoin
            """)).ToList();

    public async Task<IReadOnlyList<MeasureRow>> MeasuresAsync(long tenantId) =>
        (await QueryAsync<MeasureRow>($"""
            SELECT m.Id, m.TenantId, m.MeasureCode, m.DisplayName, m.Description, m.Kind, m.DataSourceId, m.FieldId, m.Aggregate, m.FilterJson, m.Expression,
                   m.Unit, m.DecimalPlaces, m.NullRule, m.ScopeNote, m.OwnerUserId, u.FullName AS OwnerName, m.Version, m.Status, m.IsSystem, m.CreatedAt,
                   m.UpdatedAt, {RowVersionB64("m.RowVersion")} AS RowVersion
            FROM rpt.Measure m LEFT JOIN core.AppUser u ON u.Id = m.OwnerUserId
            WHERE m.TenantId IS NULL OR m.TenantId = @tenantId
            ORDER BY m.IsSystem DESC, m.Kind, m.DisplayName
            """, new { tenantId })).ToList();

    public async Task<IReadOnlyList<MeasureVersionRow>> MeasureVersionsAsync(long measureId) =>
        (await QueryAsync<MeasureVersionRow>("""
            SELECT v.Id, v.MeasureId, v.Version, v.DefinitionJson, v.ChangeNote, v.ChangedAt, u.FullName AS ChangedByName
            FROM rpt.MeasureVersion v LEFT JOIN core.AppUser u ON u.Id = v.ChangedBy
            WHERE v.MeasureId = @measureId ORDER BY v.Version DESC
            """, new { measureId })).ToList();

    public Task<long> InsertMeasureAsync(long tenantId, long userId, MeasureWrite m) =>
        ScalarAsync<long>("""
            INSERT rpt.Measure (TenantId, MeasureCode, DisplayName, Description, Kind, DataSourceId, FieldId, Aggregate, FilterJson, Expression, Unit,
                DecimalPlaces, NullRule, ScopeNote, OwnerUserId, Version, Status, IsSystem, CreatedBy)
            OUTPUT INSERTED.Id
            VALUES (@tenantId, @MeasureCode, @DisplayName, @Description, @Kind, @DataSourceId, @FieldId, @Aggregate, @FilterJson, @Expression, @Unit,
                @DecimalPlaces, @NullRule, @ScopeNote, @userId, 1, N'ACTIVE', 0, @userId)
            """, new
        {
            tenantId, userId, m.MeasureCode, m.DisplayName, m.Description, m.Kind, m.DataSourceId, m.FieldId, m.Aggregate, m.FilterJson, m.Expression,
            m.Unit, m.DecimalPlaces, m.NullRule, m.ScopeNote,
        });

    public async Task<bool> UpdateMeasureAsync(long id, long tenantId, long userId, MeasureWrite m, string rowVersion) =>
        await ExecAsync("""
            UPDATE rpt.Measure SET DisplayName = @DisplayName, Description = @Description, Kind = @Kind, DataSourceId = @DataSourceId, FieldId = @FieldId,
                Aggregate = @Aggregate, FilterJson = @FilterJson, Expression = @Expression, Unit = @Unit, DecimalPlaces = @DecimalPlaces, NullRule = @NullRule,
                ScopeNote = @ScopeNote, Version = Version + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsSystem = 0 AND RowVersion = @rv
            """, new
        {
            id, tenantId, userId, m.DisplayName, m.Description, m.Kind, m.DataSourceId, m.FieldId, m.Aggregate, m.FilterJson, m.Expression, m.Unit,
            m.DecimalPlaces, m.NullRule, m.ScopeNote, rv = Rv(rowVersion),
        }) == 1;

    public async Task<bool> SetMeasureStatusAsync(long id, long tenantId, long userId, string status, string rowVersion) =>
        await ExecAsync("""
            UPDATE rpt.Measure SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND TenantId = @tenantId AND IsSystem = 0 AND RowVersion = @rv
            """, new { id, tenantId, userId, status, rv = Rv(rowVersion) }) == 1;

    public Task InsertMeasureVersionAsync(long measureId, int version, string definitionJson, string? note, long userId) =>
        ExecAsync("""
            INSERT rpt.MeasureVersion (MeasureId, Version, DefinitionJson, ChangeNote, ChangedBy) VALUES (@measureId, @version, @definitionJson, @note, @userId)
            """, new { measureId, version, definitionJson, note, userId });

    public Task UpsertFieldPolicyAsync(long tenantId, long fieldId, bool isSensitive, string? note, long userId) =>
        ExecAsync("""
            MERGE rpt.FieldPolicy AS t
            USING (SELECT @tenantId AS TenantId, @fieldId AS FieldId) AS s ON t.TenantId = s.TenantId AND t.FieldId = s.FieldId
            WHEN MATCHED THEN UPDATE SET IsSensitive = @isSensitive, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHEN NOT MATCHED THEN INSERT (TenantId, FieldId, IsSensitive, Note, UpdatedBy) VALUES (@tenantId, @fieldId, @isSensitive, @note, @userId);
            """, new { tenantId, fieldId, isSensitive, note, userId });

    public Task DeleteFieldPolicyAsync(long tenantId, long fieldId) =>
        ExecAsync("DELETE rpt.FieldPolicy WHERE TenantId = @tenantId AND FieldId = @fieldId", new { tenantId, fieldId });

    public async Task<long> InsertDimensionAsync(long tenantId, long userId, string code, string name, string? description, long? homeSourceId,
        IReadOnlyList<(long SourceId, long KeyFieldId, long? LabelFieldId)> bindings)
    {
        var id = await ScalarAsync<long>("""
            INSERT rpt.Dimension (TenantId, DimensionCode, DisplayName, Description, DimensionType, HomeSourceId, IsSystem, IsActive, CreatedBy)
            OUTPUT INSERTED.Id VALUES (@tenantId, @code, @name, @description, N'ATTRIBUTE', @homeSourceId, 0, 1, @userId)
            """, new { tenantId, code, name, description, homeSourceId, userId });
        foreach (var b in bindings)
            await ExecAsync("""
                INSERT rpt.DimensionBinding (DimensionId, DataSourceId, KeyFieldId, LabelFieldId) VALUES (@id, @SourceId, @KeyFieldId, @LabelFieldId)
                """, new { id, b.SourceId, b.KeyFieldId, b.LabelFieldId });
        return id;
    }

    public async Task<bool> SetDimensionActiveAsync(long id, long tenantId, long userId, bool active) =>
        await ExecAsync("""
            UPDATE rpt.Dimension SET IsActive = @active, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @id AND TenantId = @tenantId AND IsSystem = 0
            """, new { id, tenantId, userId, active }) == 1;

    public Task WriteQueryLogAsync(QueryLogEntry e) =>
        ExecAsync("""
            INSERT rpt.QueryLog (TenantId, CompanyId, UserId, Origin, QueryHash, Measures, Dimensions, Sources, SubQueries, ResultRows, DurationMs, Outcome, ErrorMessage)
            VALUES (@TenantId, @CompanyId, @UserId, @Origin, @QueryHash, @Measures, @Dimensions, @Sources, @SubQueries, @ResultRows, @DurationMs, @Outcome, @ErrorMessage)
            """, e);

    public async Task<PagedResult<QueryLogRow>> QueryLogAsync(long tenantId, long? userId, ListQuery q)
    {
        var p = new { tenantId, userId, offset = (q.Page - 1) * q.PageSize, q.PageSize };
        const string where = "WHERE l.TenantId = @tenantId AND (@userId IS NULL OR l.UserId = @userId)";
        var total = await ScalarAsync<int>($"SELECT COUNT(*) FROM rpt.QueryLog l {where}", p);
        var items = (await QueryAsync<QueryLogRow>($"""
            SELECT l.Id, ISNULL(u.FullName, N'') AS UserName, l.Origin, l.Measures, l.Dimensions, l.Sources, l.SubQueries, l.ResultRows, l.DurationMs, l.Outcome,
                   l.ErrorMessage, l.CreatedAt
            FROM rpt.QueryLog l LEFT JOIN core.AppUser u ON u.Id = l.UserId
            {where}
            ORDER BY l.Id DESC OFFSET @offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p)).ToList();
        return new PagedResult<QueryLogRow>(items, q.Page, q.PageSize, total);
    }

    private static byte[] Rv(string b64)
    {
        try { return Convert.FromBase64String(b64); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
    }
}
