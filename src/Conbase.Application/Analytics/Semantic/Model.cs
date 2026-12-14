using System.Text.Json;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

// ------------------------------------------------------------------ rows (rpt.Dimension / DimensionBinding / DataSourceJoin / Measure …)
public sealed record SourceMetaRow(long Id, string? Description, string? EntityName, string? Grain);
public sealed record FieldMetaRow(long Id, string? Description, string FieldRole, bool IsSensitive);
public sealed record FieldPolicyRow(long FieldId, bool IsSensitive, string? Note);

public sealed record DimensionRow(long Id, long? TenantId, string DimensionCode, string DisplayName, string? Description, string DimensionType,
    long? HomeSourceId, string? Hierarchy, bool IsSystem, bool IsActive);
public sealed record BindingRow(long Id, long DimensionId, long DataSourceId, long KeyFieldId, long? LabelFieldId, string? Note);
public sealed record JoinRow(long Id, long LeftSourceId, long RightSourceId, long LeftFieldId, long RightFieldId, string JoinType, string Cardinality,
    string? Description, bool IsActive);

public sealed record MeasureRow(long Id, long? TenantId, string MeasureCode, string DisplayName, string Description, string Kind, long? DataSourceId,
    long? FieldId, string? Aggregate, string? FilterJson, string? Expression, string Unit, byte DecimalPlaces, string NullRule, string? ScopeNote,
    long? OwnerUserId, string? OwnerName, int Version, string Status, bool IsSystem, DateTime CreatedAt, DateTime? UpdatedAt, string RowVersion);

public sealed record MeasureVersionRow(long Id, long MeasureId, int Version, string DefinitionJson, string? ChangeNote, DateTime ChangedAt, string? ChangedByName);

public sealed record QueryLogEntry(long TenantId, long CompanyId, long UserId, string Origin, string QueryHash, string? Measures, string? Dimensions,
    string? Sources, int SubQueries, int ResultRows, int DurationMs, string Outcome, string? ErrorMessage);
public sealed record QueryLogRow(long Id, string UserName, string Origin, string? Measures, string? Dimensions, string? Sources, int SubQueries, int ResultRows,
    int DurationMs, string Outcome, string? ErrorMessage, DateTime CreatedAt);

public sealed record MeasureWrite(string MeasureCode, string DisplayName, string Description, string Kind, long? DataSourceId, long? FieldId, string? Aggregate,
    string? FilterJson, string? Expression, string Unit, byte DecimalPlaces, string NullRule, string? ScopeNote);

public interface ISemanticModelRepository
{
    Task<IReadOnlyList<SourceMetaRow>> SourceMetaAsync();
    Task<IReadOnlyList<FieldMetaRow>> FieldMetaAsync();
    Task<IReadOnlyList<FieldPolicyRow>> FieldPoliciesAsync(long tenantId);
    /// <summary>Fields sensitive for this tenant: the catalogue default unless the tenant policy says otherwise.</summary>
    Task<IReadOnlySet<long>> SensitiveFieldIdsAsync(long tenantId);
    Task<IReadOnlyList<DimensionRow>> DimensionsAsync(long tenantId);
    Task<IReadOnlyList<BindingRow>> BindingsAsync(long tenantId);
    Task<IReadOnlyList<JoinRow>> JoinsAsync();
    /// <summary>System measures and the tenant's own, active and retired.</summary>
    Task<IReadOnlyList<MeasureRow>> MeasuresAsync(long tenantId);
    Task<IReadOnlyList<MeasureVersionRow>> MeasureVersionsAsync(long measureId);

    Task<long> InsertMeasureAsync(long tenantId, long userId, MeasureWrite m);
    /// <summary>Optimistic concurrency on RowVersion; bumps Version. False when the row changed meanwhile.</summary>
    Task<bool> UpdateMeasureAsync(long id, long tenantId, long userId, MeasureWrite m, string rowVersion);
    Task<bool> SetMeasureStatusAsync(long id, long tenantId, long userId, string status, string rowVersion);
    Task InsertMeasureVersionAsync(long measureId, int version, string definitionJson, string? note, long userId);

    Task UpsertFieldPolicyAsync(long tenantId, long fieldId, bool isSensitive, string? note, long userId);
    Task DeleteFieldPolicyAsync(long tenantId, long fieldId);

    Task<long> InsertDimensionAsync(long tenantId, long userId, string code, string name, string? description, long? homeSourceId,
        IReadOnlyList<(long SourceId, long KeyFieldId, long? LabelFieldId)> bindings);
    Task<bool> SetDimensionActiveAsync(long id, long tenantId, long userId, bool active);

    Task WriteQueryLogAsync(QueryLogEntry e);
    Task<PagedResult<QueryLogRow>> QueryLogAsync(long tenantId, long? userId, ListQuery q);
}

// ------------------------------------------------------------------ loaded model (one request; small tables)
public sealed class SemanticModel
{
    public required IReadOnlyList<DataSource> Sources { get; init; }
    public required IReadOnlyDictionary<long, SourceMetaRow> SourceMeta { get; init; }
    public required IReadOnlyDictionary<long, FieldMetaRow> FieldMeta { get; init; }
    public required IReadOnlyDictionary<long, FieldPolicyRow> Policies { get; init; }
    public required IReadOnlyList<DimensionRow> Dimensions { get; init; }
    public required IReadOnlyList<BindingRow> Bindings { get; init; }
    public required IReadOnlyList<JoinRow> Joins { get; init; }
    public required IReadOnlyList<MeasureRow> Measures { get; init; }

    private Dictionary<long, DataSource>? _byId;
    private Dictionary<long, (DataSource Source, DataFieldRow Field)>? _fields;

    public DataSource? Source(long id) => (_byId ??= Sources.ToDictionary(s => s.Source.Id)).GetValueOrDefault(id);
    public DataSource? Source(string code) => Sources.FirstOrDefault(s => s.Source.SourceCode == code);

    public (DataSource Source, DataFieldRow Field)? Field(long fieldId) =>
        (_fields ??= Sources.SelectMany(s => s.Fields.Select(f => (s, f))).ToDictionary(x => x.f.Id, x => (x.s, x.f))).TryGetValue(fieldId, out var v) ? v : null;

    /// <summary>The tenant policy wins over the catalogue default.</summary>
    public bool IsSensitive(long fieldId) =>
        Policies.TryGetValue(fieldId, out var p) ? p.IsSensitive : FieldMeta.TryGetValue(fieldId, out var m) && m.IsSensitive;

    /// <summary>Tenant definitions shadow nothing: codes are unique across system + tenant (checked on save).</summary>
    public MeasureRow? Measure(string code) => Measures.FirstOrDefault(m => m.MeasureCode == code);
    public DimensionRow? Dimension(string code) => Dimensions.FirstOrDefault(d => d.DimensionCode == code && d.IsActive);
    public BindingRow? Binding(long dimensionId, long sourceId) => Bindings.FirstOrDefault(b => b.DimensionId == dimensionId && b.DataSourceId == sourceId);
    public JoinRow? ManyToOne(long fromSourceId, long toSourceId) =>
        Joins.FirstOrDefault(j => j.IsActive && j.Cardinality == "MANY_TO_ONE" && j.LeftSourceId == fromSourceId && j.RightSourceId == toSourceId);

    /// <summary>Same model plus transient measures (report calculations) – the registry itself is not changed.</summary>
    public SemanticModel WithMeasures(IEnumerable<MeasureRow> extra) => new()
    {
        Sources = Sources, SourceMeta = SourceMeta, FieldMeta = FieldMeta, Policies = Policies, Dimensions = Dimensions, Bindings = Bindings, Joins = Joins,
        Measures = Measures.Concat(extra).ToList(),
    };

    public static IReadOnlyList<QueryFilter> ParseFilters(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<QueryFilter>>(json, AnalyticsService.Json) ?? [];
}

// ------------------------------------------------------------------ API shapes
public sealed record ModelFieldDto(long Id, string FieldCode, string DisplayName, string DataType, string Role, string? Description, bool Filterable,
    bool Groupable, IReadOnlyList<string> Aggregates, bool Sensitive, bool SensitiveDefault, bool HasTenantPolicy);
public sealed record ModelSourceDto(long Id, string SourceCode, string DisplayName, string ModuleCode, string? Description, string? EntityName, string? Grain,
    bool Accessible, IReadOnlyList<ModelFieldDto> Fields, string? ViewName, string? RequiredPermission, int MaxRows);
public sealed record ModelRelationshipDto(long Id, string FromSource, string FromField, string ToSource, string ToField, string Cardinality, string JoinType,
    string? Description, bool IsActive);
public sealed record ModelBindingDto(string SourceCode, string SourceName, string KeyField, string? LabelField, string? Note);
public sealed record ModelDimensionDto(long Id, string DimensionCode, string DisplayName, string? Description, string DimensionType, string? HomeSource,
    string? Hierarchy, bool IsSystem, bool IsActive, IReadOnlyList<ModelBindingDto> Bindings);
public sealed record ModelMeasureDto(long Id, string MeasureCode, string DisplayName, string Description, string Kind, string? SourceCode, string? SourceName,
    string? FieldCode, string? FieldName, string? Aggregate, IReadOnlyList<QueryFilter> Filters, string? Expression, IReadOnlyList<string> References,
    string Unit, int DecimalPlaces, string NullRule, string? ScopeNote, string? OwnerName, int Version, string Status, bool IsSystem, bool Accessible,
    bool Sensitive, IReadOnlyList<string> Dimensions, string RowVersion, DateTime? UpdatedAt);
public sealed record ModelCapabilities(bool ManageModel, bool ManageFields, bool ViewSensitive, bool Technical);
public sealed record SemanticModelDto(IReadOnlyList<ModelSourceDto> Sources, IReadOnlyList<ModelRelationshipDto> Relationships,
    IReadOnlyList<ModelDimensionDto> Dimensions, IReadOnlyList<ModelMeasureDto> Measures, ModelCapabilities Capabilities,
    IReadOnlyList<string> Functions);

public sealed record MeasureInput(string MeasureCode, string DisplayName, string Description, string Kind, string? SourceCode, string? FieldCode,
    string? Aggregate, IReadOnlyList<QueryFilter>? Filters, string? Expression, string Unit, int DecimalPlaces = 0, string NullRule = "ZERO",
    string? ScopeNote = null, string? ChangeNote = null, string? RowVersion = null);
public sealed record FormulaCheckInput(string Expression, string? MeasureCode = null);
public sealed record FormulaCheckResult(bool Valid, string? Error, int? Position, string? Canonical, IReadOnlyList<string> References,
    IReadOnlyList<string> BaseMeasures, IReadOnlyList<string> Sources);
public sealed record FieldPolicyInput(bool? IsSensitive, string? Note);
public sealed record DimensionBindingInput(string SourceCode, string KeyField, string? LabelField);
public sealed record DimensionInput(string DimensionCode, string DisplayName, string? Description, string? HomeSource, IReadOnlyList<DimensionBindingInput> Bindings);
public sealed record MeasureVersionDto(int Version, JsonElement Definition, string? ChangeNote, DateTime ChangedAt, string? ChangedBy);
