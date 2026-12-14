using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Analytics.Semantic;

/// <summary>
/// The semantic layer's registry: data sources with business descriptions, approved relationships, conformed dimensions and the KPI /
/// formula registry. System definitions come from migrations and are read-only; a tenant adds its own measures and dimensions
/// (rpt.model.manage) and its own field-sensitivity policy (rpt.datasource.manage). Every change is versioned and audited.
/// </summary>
public sealed partial class SemanticModelService(IReportEngine engine, ISemanticModelRepository repo, IAuthorizationService authz, ICurrentUser me,
    IAuditService audit, IDbSession db)
{
    public const int MaxFormulaDepth = 10;
    public static readonly string[] Units = ["MONEY", "PERCENT", "COUNT", "NUMBER", "DAYS"];
    public static readonly string[] NullRules = ["ZERO", "NULL"];

    [GeneratedRegex("^[A-Z][A-Z0-9_]{1,49}$")] internal static partial Regex CodeRegex();

    private SemanticModel? _model;

    /// <summary>Loaded once per request (small tables). Tenant rows are filtered by the repository.</summary>
    public async Task<SemanticModel> LoadAsync()
    {
        if (_model is not null) return _model;
        var sources = await engine.SourcesAsync();
        _model = new SemanticModel
        {
            Sources = sources,
            SourceMeta = (await repo.SourceMetaAsync()).ToDictionary(x => x.Id),
            FieldMeta = (await repo.FieldMetaAsync()).ToDictionary(x => x.Id),
            Policies = (await repo.FieldPoliciesAsync(me.TenantId)).ToDictionary(x => x.FieldId),
            Dimensions = await repo.DimensionsAsync(me.TenantId),
            Bindings = await repo.BindingsAsync(me.TenantId),
            Joins = await repo.JoinsAsync(),
            Measures = await repo.MeasuresAsync(me.TenantId),
        };
        return _model;
    }

    private void Invalidate() => _model = null;

    internal async Task<IReadOnlySet<string>> EnsureReaderAsync()
    {
        var perms = await authz.GetPermissionsAsync();
        if (!perms.Contains(Permissions.Report.View) && !perms.Contains(Permissions.Report.Manage) && !perms.Contains(Permissions.Report.DashboardManage)
            && !perms.Contains(Permissions.Report.ModelManage) && !perms.Contains(Permissions.Report.DataSourceManage))
            throw new ForbiddenException();
        return perms;
    }

    // ------------------------------------------------------------------ read
    public async Task<SemanticModelDto> GetAsync()
    {
        var perms = await EnsureReaderAsync();
        var m = await LoadAsync();
        var technical = perms.Contains(Permissions.Report.DataSourceManage);
        var sources = m.Sources.Select(s =>
        {
            m.SourceMeta.TryGetValue(s.Source.Id, out var meta);
            return new ModelSourceDto(s.Source.Id, s.Source.SourceCode, s.Source.DisplayName, s.Source.ModuleCode, meta?.Description, meta?.EntityName, meta?.Grain,
                perms.Contains(s.Source.RequiredPermission),
                s.Fields.OrderBy(f => f.SortOrder).Select(f =>
                {
                    m.FieldMeta.TryGetValue(f.Id, out var fm);
                    return new ModelFieldDto(f.Id, f.FieldCode, f.DisplayName, f.DataType, fm?.FieldRole ?? "ATTRIBUTE", fm?.Description, f.IsFilterable,
                        f.IsGroupable, f.Aggregates, m.IsSensitive(f.Id), fm?.IsSensitive ?? false, m.Policies.ContainsKey(f.Id));
                }).ToList(),
                technical ? s.Source.ViewName : null, technical ? s.Source.RequiredPermission : null, s.Source.MaxRows);
        }).ToList();

        var relationships = m.Joins.Select(j =>
        {
            var l = m.Field(j.LeftFieldId);
            var r = m.Field(j.RightFieldId);
            return l is null || r is null ? null
                : new ModelRelationshipDto(j.Id, l.Value.Source.Source.SourceCode, l.Value.Field.FieldCode, r.Value.Source.Source.SourceCode, r.Value.Field.FieldCode,
                    j.Cardinality, j.JoinType, j.Description, j.IsActive);
        }).OfType<ModelRelationshipDto>().ToList();

        var dims = m.Dimensions.Select(d => new ModelDimensionDto(d.Id, d.DimensionCode, d.DisplayName, d.Description, d.DimensionType,
            d.HomeSourceId is { } h ? m.Source(h)?.Source.SourceCode : null, d.Hierarchy, d.IsSystem, d.IsActive,
            m.Bindings.Where(b => b.DimensionId == d.Id).Select(b =>
            {
                var s = m.Source(b.DataSourceId);
                var k = m.Field(b.KeyFieldId);
                var lf = b.LabelFieldId is { } lid ? m.Field(lid) : null;
                return s is null || k is null ? null : new ModelBindingDto(s.Source.SourceCode, s.Source.DisplayName, k.Value.Field.FieldCode, lf?.Field.FieldCode, b.Note);
            }).OfType<ModelBindingDto>().ToList())).ToList();

        var measures = m.Measures.Select(x => ToDto(m, x, perms)).ToList();
        return new SemanticModelDto(sources, relationships, dims, measures,
            new ModelCapabilities(perms.Contains(Permissions.Report.ModelManage), perms.Contains(Permissions.Report.DataSourceManage),
                perms.Contains(Permissions.Report.SensitiveView), technical),
            Formula.Functions.Values.Select(v => v.Help).ToList());
    }

    internal ModelMeasureDto ToDto(SemanticModel m, MeasureRow x, IReadOnlySet<string> perms)
    {
        var bases = SafeBases(m, x);
        var sources = bases.Select(b => b.DataSourceId is { } id ? m.Source(id) : null).OfType<DataSource>().DistinctBy(s => s.Source.Id).ToList();
        var accessible = sources.Count > 0 && sources.All(s => perms.Contains(s.Source.RequiredPermission));
        var sensitive = bases.Any(b => b.FieldId is { } f && m.IsSensitive(f));
        var field = x.FieldId is { } fid ? m.Field(fid) : null;
        var src = x.DataSourceId is { } sid ? m.Source(sid) : null;
        IReadOnlyList<string> refs = [];
        if (x.Kind == "FORMULA")
            try { refs = Formula.Parse(x.Expression).References; }
            catch (FormulaException) { refs = []; }
        var dims = m.Dimensions.Where(d => bases.Count > 0 && bases.All(b => SemanticPlanner.Resolve(m, d, b) is not null)).Select(d => d.DimensionCode).ToList();
        return new ModelMeasureDto(x.Id, x.MeasureCode, x.DisplayName, x.Description, x.Kind, src?.Source.SourceCode, src?.Source.DisplayName,
            field?.Field.FieldCode ?? (x.Kind == "BASE" ? "*" : null), field?.Field.DisplayName, x.Aggregate, SemanticModel.ParseFilters(x.FilterJson), x.Expression,
            refs, x.Unit, x.DecimalPlaces, x.NullRule, x.ScopeNote, x.OwnerName, x.Version, x.Status, x.IsSystem, accessible, sensitive, dims, x.RowVersion,
            x.UpdatedAt ?? x.CreatedAt);
    }

    /// <summary>Base measures behind a measure; empty when the definition is broken (never throws – used for listing).</summary>
    private static IReadOnlyList<MeasureRow> SafeBases(SemanticModel m, MeasureRow x)
    {
        try { return SemanticPlanner.BaseMeasures(m, x); }
        catch (Exception e) when (e is ValidationException or FormulaException) { return []; }
    }

    public async Task<IReadOnlyList<MeasureVersionDto>> VersionsAsync(long measureId)
    {
        await EnsureReaderAsync();
        var m = await LoadAsync();
        if (m.Measures.All(x => x.Id != measureId)) throw new NotFoundException("Chỉ số", measureId);
        return (await repo.MeasureVersionsAsync(measureId))
            .Select(v => new MeasureVersionDto(v.Version, JsonSerializer.Deserialize<JsonElement>(v.DefinitionJson), v.ChangeNote, v.ChangedAt, v.ChangedByName))
            .ToList();
    }

    public async Task<PagedResult<QueryLogRow>> QueryLogAsync(ListQuery q)
    {
        var perms = await EnsureReaderAsync();
        // BI administrators see every execution of the tenant, everyone else only their own
        return await repo.QueryLogAsync(me.TenantId, perms.Contains(Permissions.Report.DataSourceManage) ? null : me.UserId, q);
    }

    // ------------------------------------------------------------------ formulas
    public async Task<FormulaCheckResult> CheckFormulaAsync(FormulaCheckInput i)
    {
        await EnsureReaderAsync();
        var m = await LoadAsync();
        try
        {
            var ast = Formula.Parse(i.Expression);
            ValidateReferences(m, ast, i.MeasureCode);
            var probe = new MeasureRow(0, me.TenantId, i.MeasureCode ?? "__CHECK__", "", "", "FORMULA", null, null, null, null, i.Expression, "NUMBER", 0, "NULL",
                null, null, null, 1, "ACTIVE", false, DateTime.UtcNow, null, "");
            var bases = SemanticPlanner.BaseMeasures(m, probe);
            return new FormulaCheckResult(true, null, null, ast.Canonical, ast.References, bases.Select(b => b.MeasureCode).ToList(),
                bases.Select(b => b.DataSourceId is { } id ? m.Source(id)?.Source.DisplayName : null).OfType<string>().Distinct().ToList());
        }
        catch (FormulaException e) { return new FormulaCheckResult(false, e.Message, e.Position, null, [], [], []); }
        catch (ValidationException e) { return new FormulaCheckResult(false, e.Message, null, null, [], [], []); }
    }

    /// <summary>References must be existing, active measures (system or this tenant) and must not lead back to the measure itself.</summary>
    private static void ValidateReferences(SemanticModel m, FormulaAst ast, string? selfCode)
    {
        foreach (var r in ast.References)
        {
            if (r == selfCode) throw ValidationException.For("expression", $"Công thức không được tham chiếu chính nó ([{r}]).");
            var target = m.Measure(r) ?? throw ValidationException.For("expression", $"Chỉ số [{r}] không tồn tại.");
            if (target.Status != "ACTIVE") throw ValidationException.For("expression", $"Chỉ số [{r}] đã ngừng sử dụng.");
        }
        if (selfCode is null) return;
        // cycle: does any reference reach selfCode through other formulas?
        var stack = new Stack<(string Code, int Depth)>(ast.References.Select(r => (r, 1)));
        var seen = new HashSet<string>();
        while (stack.Count > 0)
        {
            var (code, depth) = stack.Pop();
            if (code == selfCode) throw ValidationException.For("expression", $"Công thức tạo vòng lặp: [{selfCode}] được dùng lại bởi chính các chỉ số nó tham chiếu.");
            if (depth > MaxFormulaDepth) throw ValidationException.For("expression", $"Công thức lồng nhau quá {MaxFormulaDepth} cấp.");
            if (!seen.Add(code)) continue;
            var x = m.Measure(code);
            if (x?.Kind != "FORMULA") continue;
            try { foreach (var r in Formula.Parse(x.Expression).References) stack.Push((r, depth + 1)); }
            catch (FormulaException) { /* a broken stored formula cannot be part of a cycle we create */ }
        }
    }

    // ------------------------------------------------------------------ measures
    public async Task<ModelMeasureDto> CreateMeasureAsync(MeasureInput i)
    {
        var perms = await EnsureManagerAsync();
        var m = await LoadAsync();
        var code = (i.MeasureCode ?? "").Trim().ToUpperInvariant();
        if (m.Measures.Any(x => x.MeasureCode == code)) throw ValidationException.For("measureCode", $"Mã chỉ số {code} đã tồn tại.");
        var w = Prepare(m, i with { MeasureCode = code }, perms);
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertMeasureAsync(me.TenantId, me.UserId, w);
            await repo.InsertMeasureVersionAsync(newId, 1, DefinitionJson(w), Note(i.ChangeNote) ?? "Tạo mới", me.UserId);
            await audit.WriteAsync("CREATE", "rpt.Measure", newId, null, w);
            return newId;
        });
        return await MeasureAsync(id, perms);
    }

    public async Task<ModelMeasureDto> UpdateMeasureAsync(long id, MeasureInput i)
    {
        var perms = await EnsureManagerAsync();
        var m = await LoadAsync();
        var current = Own(m, id);
        if (!string.Equals((i.MeasureCode ?? "").Trim(), current.MeasureCode, StringComparison.OrdinalIgnoreCase))
            throw ValidationException.For("measureCode", "Không đổi được mã chỉ số – báo cáo và công thức đang tham chiếu theo mã.");
        if (string.IsNullOrWhiteSpace(i.RowVersion)) throw ValidationException.For("rowVersion", "Thiếu phiên bản dữ liệu.");
        var w = Prepare(m, i with { MeasureCode = current.MeasureCode }, perms);
        if (DefinitionJson(w) == DefinitionJson(ToWrite(current)) && w.DisplayName == current.DisplayName && w.Description == current.Description
            && w.ScopeNote == current.ScopeNote)
            return ToDto(m, current, perms);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateMeasureAsync(id, me.TenantId, me.UserId, w, i.RowVersion))
                throw new ConflictException("Chỉ số đã được người khác sửa – tải lại để xem bản mới nhất.");
            await repo.InsertMeasureVersionAsync(id, current.Version + 1, DefinitionJson(w), Note(i.ChangeNote), me.UserId);
            await audit.WriteAsync("UPDATE", "rpt.Measure", id, ToWrite(current), w);
        });
        return await MeasureAsync(id, perms);
    }

    /// <summary>Retired measures stay readable (history, old reports explain themselves) but cannot be used in new queries or formulas.</summary>
    public async Task<ModelMeasureDto> SetMeasureStatusAsync(long id, bool active, string rowVersion)
    {
        var perms = await EnsureManagerAsync();
        var m = await LoadAsync();
        var current = Own(m, id);
        if (!active)
        {
            var users = m.Measures.Where(x => x.Status == "ACTIVE" && x.Kind == "FORMULA" && x.Id != id && RefersTo(x, current.MeasureCode)).Select(x => x.MeasureCode).ToList();
            if (users.Count > 0) throw ValidationException.For("status", $"Chỉ số đang được dùng trong công thức: {string.Join(", ", users)}.");
        }
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetMeasureStatusAsync(id, me.TenantId, me.UserId, active ? "ACTIVE" : "RETIRED", rowVersion))
                throw new ConflictException("Chỉ số đã được người khác sửa – tải lại để xem bản mới nhất.");
            await audit.WriteAsync(active ? "ACTIVATE" : "RETIRE", "rpt.Measure", id, new { current.Status }, new { Status = active ? "ACTIVE" : "RETIRED" });
        });
        return await MeasureAsync(id, perms);
    }

    private static bool RefersTo(MeasureRow x, string code)
    {
        try { return Formula.Parse(x.Expression).References.Contains(code); }
        catch (FormulaException) { return false; }
    }

    private async Task<ModelMeasureDto> MeasureAsync(long id, IReadOnlySet<string> perms)
    {
        Invalidate();
        var m = await LoadAsync();
        return ToDto(m, m.Measures.First(x => x.Id == id), perms);
    }

    private MeasureRow Own(SemanticModel m, long id)
    {
        var x = m.Measures.FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("Chỉ số", id);
        if (x.IsSystem || x.TenantId != me.TenantId) throw new ForbiddenException("Chỉ số hệ thống chỉ đọc – hãy tạo chỉ số riêng của doanh nghiệp.");
        return x;
    }

    private async Task<IReadOnlySet<string>> EnsureManagerAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Report.ModelManage);
        return await authz.GetPermissionsAsync();
    }

    private static string? Note(string? n) => string.IsNullOrWhiteSpace(n) ? null : n.Trim().Length > 500 ? n.Trim()[..500] : n.Trim();

    private static MeasureWrite ToWrite(MeasureRow x) => new(x.MeasureCode, x.DisplayName, x.Description, x.Kind, x.DataSourceId, x.FieldId, x.Aggregate,
        x.FilterJson, x.Expression, x.Unit, x.DecimalPlaces, x.NullRule, x.ScopeNote);

    /// <summary>The calculation part of a definition (what changes the number), stored per version.</summary>
    internal static string DefinitionJson(MeasureWrite w) => JsonSerializer.Serialize(new
    {
        kind = w.Kind, dataSourceId = w.DataSourceId, fieldId = w.FieldId, aggregate = w.Aggregate,
        filters = w.FilterJson is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(w.FilterJson), expression = w.Expression, unit = w.Unit,
        decimalPlaces = w.DecimalPlaces, nullRule = w.NullRule, name = w.DisplayName,
    }, AnalyticsService.Json);

    private static MeasureWrite Prepare(SemanticModel m, MeasureInput i, IReadOnlySet<string> perms)
    {
        var code = i.MeasureCode;
        if (!CodeRegex().IsMatch(code)) throw ValidationException.For("measureCode", "Mã chỉ số 2–50 ký tự: chữ in hoa, số, dấu _ và bắt đầu bằng chữ.");
        var name = (i.DisplayName ?? "").Trim();
        if (name.Length is 0 or > 255) throw ValidationException.For("displayName", "Nhập tên chỉ số (tối đa 255 ký tự).");
        var description = (i.Description ?? "").Trim();
        if (description.Length is < 10 or > 1000) throw ValidationException.For("description", "Định nghĩa nghiệp vụ từ 10 đến 1000 ký tự – nói rõ chỉ số tính gì.");
        var unit = (i.Unit ?? "").Trim().ToUpperInvariant();
        if (!Units.Contains(unit)) throw ValidationException.For("unit", "Đơn vị không hợp lệ.");
        var nullRule = (i.NullRule ?? "ZERO").Trim().ToUpperInvariant();
        if (!NullRules.Contains(nullRule)) throw ValidationException.For("nullRule", "Quy tắc giá trị trống không hợp lệ.");
        if (i.DecimalPlaces is < 0 or > 6) throw ValidationException.For("decimalPlaces", "Số chữ số thập phân từ 0 đến 6.");
        var scope = Note(i.ScopeNote);
        var kind = (i.Kind ?? "").Trim().ToUpperInvariant();
        switch (kind)
        {
            case "BASE":
            {
                var source = m.Source(i.SourceCode ?? "") ?? throw ValidationException.For("sourceCode", $"Nguồn dữ liệu '{i.SourceCode}' không có trong danh mục.");
                if (!perms.Contains(source.Source.RequiredPermission))
                    throw new ForbiddenException($"Bạn không có quyền xem dữ liệu “{source.Source.DisplayName}” nên không tạo được chỉ số trên nguồn này.");
                var agg = (i.Aggregate ?? "").Trim().ToUpperInvariant();
                var fieldCode = string.IsNullOrWhiteSpace(i.FieldCode) ? "*" : i.FieldCode.Trim();
                var filters = i.Filters ?? [];
                // same whitelist as every report: field, aggregate, operators and typed values from the catalogue only
                var validated = QueryValidator.Validate(source, new QuerySpec([new QueryColumn(fieldCode, agg)], filters));
                var field = validated.Columns[0].Field;
                var used = validated.Filters.Select(f => f.Field.Id).Concat(field is null ? [] : [field.Id]);
                if (used.Any(m.IsSensitive) && !perms.Contains(Permissions.Report.SensitiveView))
                    throw new ForbiddenException("Chỉ số dùng trường nhạy cảm – cần quyền xem dữ liệu nhạy cảm.");
                if (unit == "MONEY" && field is not null && field.DataType != "MONEY" && agg is not ("AVG" or "MIN" or "MAX" or "SUM"))
                    throw ValidationException.For("unit", "Đơn vị tiền chỉ dùng cho trường tiền.");
                var filterJson = filters.Count == 0 ? null : JsonSerializer.Serialize(filters, AnalyticsService.Json);
                if (filterJson is { Length: > 2000 }) throw ValidationException.For("filters", "Điều kiện lọc quá dài.");
                return new MeasureWrite(code, name, description, kind, source.Source.Id, field?.Id, agg, filterJson, null, unit, (byte)i.DecimalPlaces, nullRule, scope);
            }
            case "FORMULA":
            {
                FormulaAst ast;
                try { ast = Formula.Parse(i.Expression); }
                catch (FormulaException e) { throw ValidationException.For("expression", e.Message); }
                ValidateReferences(m, ast, code);
                return new MeasureWrite(code, name, description, kind, null, null, null, null, i.Expression!.Trim(), unit, (byte)i.DecimalPlaces, nullRule, scope);
            }
            default:
                throw ValidationException.For("kind", "Loại chỉ số là BASE (tổng hợp một trường) hoặc FORMULA (công thức trên các chỉ số).");
        }
    }

    // ------------------------------------------------------------------ field sensitivity
    public async Task<ModelFieldDto> SetFieldPolicyAsync(long fieldId, FieldPolicyInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.DataSourceManage);
        var m = await LoadAsync();
        var f = m.Field(fieldId) ?? throw new NotFoundException("Trường dữ liệu", fieldId);
        var before = m.IsSensitive(fieldId);
        await db.InTransactionAsync(async () =>
        {
            if (i.IsSensitive is null) await repo.DeleteFieldPolicyAsync(me.TenantId, fieldId);
            else await repo.UpsertFieldPolicyAsync(me.TenantId, fieldId, i.IsSensitive.Value, Note(i.Note), me.UserId);
            await audit.WriteAsync("FIELD_POLICY", "rpt.DataSourceField", fieldId, new { Sensitive = before },
                new { Sensitive = i.IsSensitive, Reset = i.IsSensitive is null, f.Source.Source.SourceCode, f.Field.FieldCode });
        });
        Invalidate();
        var model = await LoadAsync();
        model.FieldMeta.TryGetValue(fieldId, out var fm);
        return new ModelFieldDto(f.Field.Id, f.Field.FieldCode, f.Field.DisplayName, f.Field.DataType, fm?.FieldRole ?? "ATTRIBUTE", fm?.Description,
            f.Field.IsFilterable, f.Field.IsGroupable, f.Field.Aggregates, model.IsSensitive(fieldId), fm?.IsSensitive ?? false, model.Policies.ContainsKey(fieldId));
    }

    // ------------------------------------------------------------------ tenant dimensions
    public async Task<ModelDimensionDto> CreateDimensionAsync(DimensionInput i)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.ModelManage);
        var m = await LoadAsync();
        var code = (i.DimensionCode ?? "").Trim().ToUpperInvariant();
        if (!CodeRegex().IsMatch(code)) throw ValidationException.For("dimensionCode", "Mã chiều 2–50 ký tự: chữ in hoa, số, dấu _.");
        if (m.Dimensions.Any(d => d.DimensionCode == code)) throw ValidationException.For("dimensionCode", $"Mã chiều {code} đã tồn tại.");
        var name = (i.DisplayName ?? "").Trim();
        if (name.Length is 0 or > 255) throw ValidationException.For("displayName", "Nhập tên chiều (tối đa 255 ký tự).");
        if (i.Bindings is null || i.Bindings.Count is 0 or > 20) throw ValidationException.For("bindings", "Chọn từ 1 đến 20 nguồn có trường mang chiều này.");
        var bindings = new List<(long, long, long?)>();
        for (var k = 0; k < i.Bindings.Count; k++)
        {
            var b = i.Bindings[k];
            var s = m.Source(b.SourceCode ?? "") ?? throw ValidationException.For($"bindings[{k}].sourceCode", $"Nguồn '{b.SourceCode}' không có trong danh mục.");
            if (bindings.Any(x => x.Item1 == s.Source.Id)) throw ValidationException.For($"bindings[{k}].sourceCode", "Mỗi nguồn chỉ gắn một lần.");
            var key = s.Fields.FirstOrDefault(f => f.FieldCode == b.KeyField) ?? throw ValidationException.For($"bindings[{k}].keyField", $"Trường '{b.KeyField}' không có trong nguồn.");
            if (!key.IsGroupable || key.DataType is "DATE" or "DATETIME")
                throw ValidationException.For($"bindings[{k}].keyField", "Trường khóa phải nhóm được và không phải trường ngày (thời gian dùng chiều TIME).");
            long? label = null;
            if (!string.IsNullOrWhiteSpace(b.LabelField))
            {
                var l = s.Fields.FirstOrDefault(f => f.FieldCode == b.LabelField && f.IsGroupable)
                        ?? throw ValidationException.For($"bindings[{k}].labelField", $"Trường nhãn '{b.LabelField}' không hợp lệ.");
                label = l.Id;
            }
            bindings.Add((s.Source.Id, key.Id, label));
        }
        long? home = null;
        if (!string.IsNullOrWhiteSpace(i.HomeSource))
        {
            var hs = m.Source(i.HomeSource) ?? throw ValidationException.For("homeSource", "Nguồn gốc của chiều không hợp lệ.");
            if (bindings.All(b => b.Item1 != hs.Source.Id)) throw ValidationException.For("homeSource", "Nguồn gốc phải là một trong các nguồn đã gắn.");
            home = hs.Source.Id;
        }
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertDimensionAsync(me.TenantId, me.UserId, code, name, Note(i.Description), home, bindings);
            await audit.WriteAsync("CREATE", "rpt.Dimension", newId, null, new { code, name, Bindings = i.Bindings });
            return newId;
        });
        return (await GetAsync()).Dimensions.First(d => d.Id == id);
    }

    public async Task SetDimensionActiveAsync(long id, bool active)
    {
        await authz.EnsurePermissionAsync(Permissions.Report.ModelManage);
        var m = await LoadAsync();
        var d = m.Dimensions.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Chiều phân tích", id);
        if (d.IsSystem || d.TenantId != me.TenantId) throw new ForbiddenException("Chiều hệ thống chỉ đọc.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetDimensionActiveAsync(id, me.TenantId, me.UserId, active);
            await audit.WriteAsync(active ? "ACTIVATE" : "DEACTIVATE", "rpt.Dimension", id, new { d.IsActive }, new { IsActive = active });
        });
        Invalidate();
    }
}
