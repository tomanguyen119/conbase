using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Estimates;

// ============================================================== models

public sealed class CalcTemplateQuery : ListQuery
{
    /// <summary>Only the newest version of each template (default true).</summary>
    public bool LatestOnly { get; set; } = true;
}

public sealed record CalcTemplateLineDto(long Id, int SortOrder, string LineCode, string LineName, string Formula, decimal? RatePct, int? RoundDecimals,
    bool IsVisible, string? Note);

/// <summary>D4-01: an input variable the company declares on a template (chi phí thiết bị, QLDA, tư vấn, khác, chỉ số giá…), entered per estimate.</summary>
public sealed record CalcVariableDto(long Id, int SortOrder, string VariableCode, string VariableName, string ValueKind, bool IsRequired, string? Note);

public sealed record CalcVariableInput(string VariableCode, string VariableName, string ValueKind, bool IsRequired = true, string? Note = null);

public sealed record CalcTemplateListItem(long Id, string TemplateCode, string TemplateName, int VersionNo, string? FileType, string? LegalDocNo,
    string Status, bool IsCompat, int Lines, int UsedBy, DateTime CreatedAt);

public sealed record CalcTemplateDto(long Id, string TemplateCode, string TemplateName, int VersionNo, long? PreviousVersionId, string? FileType,
    long? LegalDocumentId, string? LegalDocNo, int? DefaultRoundDecimals, string? Description, string Status, bool IsCompat, int UsedBy, bool Editable,
    bool HasNewerVersion, string RowVersion, DateTime CreatedAt, IReadOnlyList<CalcTemplateLineDto> Lines,
    IReadOnlyList<CalcVariableDto>? Variables = null);

public sealed record CalcTemplateLineInput(string LineCode, string LineName, string Formula, decimal? RatePct = null, int? RoundDecimals = null,
    bool IsVisible = true, string? Note = null);

/// <summary><c>FromSkeleton</c> (create only, without lines): starts from the usual structure with every rate empty. <c>Variables</c> (D4-01): the
/// inputs the company declares beyond T, VL, NC, M, K – e.g. for a total investment (tổng mức đầu tư); null on update keeps none.</summary>
public sealed record CalcTemplateInput(string TemplateCode, string TemplateName, string? FileType = null, long? LegalDocumentId = null,
    int? DefaultRoundDecimals = null, string? Description = null, IReadOnlyList<CalcTemplateLineInput>? Lines = null, bool FromSkeleton = false,
    string? RowVersion = null, IReadOnlyList<CalcVariableInput>? Variables = null);

public sealed record CalcTemplateStatusInput(string? RowVersion);

/// <summary>Tries a template (or unsaved lines) on sample inputs. Nothing is written.</summary>
public sealed record CalcTemplateTestInput(decimal T, decimal VL, decimal NC, decimal M, IReadOnlyDictionary<string, decimal>? Rates = null,
    IReadOnlyList<CalcTemplateLineInput>? Lines = null, int? DefaultRoundDecimals = null, IReadOnlyDictionary<string, decimal>? Values = null,
    IReadOnlyList<CalcVariableInput>? Variables = null);

public sealed record CalcTestResult(bool Ok, string? Error, string? ErrorLine, IReadOnlyList<CalcLineResult> Lines, decimal? Total,
    IReadOnlyList<string> Problems);

public sealed record CalcTemplateRow(long Id, string TemplateCode, string TemplateName, int VersionNo, long? PreviousVersionId, string? FileType,
    long? LegalDocumentId, string? LegalDocNo, int? DefaultRoundDecimals, string? Description, string Status, bool IsCompat, int UsedBy, bool HasNewerVersion,
    string RowVersion, DateTime CreatedAt);

/// <summary>
/// Calculating an estimate (docs/19 §5.7). <c>CalcTemplateId</c> null = the compatible template, whose rates are <c>OverheadPct</c>, <c>ProfitPct</c>,
/// <c>VatPct</c> (the former fixed formula). With a template, <c>Rates</c> (line code → %) fills or overrides the template's rates for this calculation.
/// </summary>
public sealed record CalcLineView(string LineCode, string LineName, string Formula, decimal? RatePct, decimal Amount, bool IsVisible, decimal? Before,
    decimal? Delta);

public sealed record EstimateCalcPreview(long BoqId, long? CalcTemplateId, string TemplateName, bool IsCompat, IReadOnlyDictionary<string, decimal> Inputs,
    IReadOnlyList<CalcLineView> Lines, decimal Total, long? PreviousEstimateId, string? PreviousEstimateNo, decimal? PreviousTotal, bool PreviousIsStale);

public sealed record EstimateCostSummary(long EstimateId, string EstimateNo, long? CalcTemplateId, string TemplateName, bool IsCompat, bool IsLegacy,
    IReadOnlyDictionary<string, decimal> Inputs, IReadOnlyList<CalcLineResult> Lines, decimal Total);

public sealed record EstimateCompareLine(string LineCode, string LineName, decimal? AmountA, decimal? AmountB, decimal? RateA, decimal? RateB, decimal Delta);

public sealed record EstimateCompareResult(EstimateDto A, EstimateDto B, IReadOnlyList<EstimateCompareLine> Lines, decimal DeltaTotal);

/// <summary>What is stored on an estimate about its calculation.</summary>
public sealed record EstimateCalcRow(long Id, string EstimateNo, long BoqId, decimal DirectCost, decimal OverheadPct, decimal ProfitPct, decimal VatPct,
    decimal TotalAmount, long? CalcTemplateId, string? TemplateName, bool IsCompat, string? CalcInputs);

public sealed record DirectElements(decimal Material, decimal Labor, decimal Equipment);

public interface ICalcTemplateRepository
{
    Task<PagedResult<CalcTemplateListItem>> ListAsync(long tenantId, CalcTemplateQuery q);
    Task<CalcTemplateRow?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<CalcTemplateLineDto>> LinesAsync(long templateId);
    Task<bool> CodeTakenAsync(long tenantId, string code, long? exceptChainOf);
    Task<int> MaxVersionAsync(long tenantId, string code);
    Task<long> InsertAsync(long tenantId, CalcTemplateInput head, int versionNo, long? previousId, long userId);
    Task<bool> UpdateAsync(long id, CalcTemplateInput head, byte[] rowVersion, long userId);
    Task ReplaceLinesAsync(long templateId, IReadOnlyList<CalcTemplateLineInput> lines);
    Task<IReadOnlyList<CalcVariableDto>> VariablesAsync(long templateId);
    Task ReplaceVariablesAsync(long templateId, IReadOnlyList<CalcVariableInput> variables);
    Task<bool> SetStatusAsync(long id, string status, byte[] rowVersion, long userId);
    Task<bool> SoftDeleteAsync(long id, byte[] rowVersion, long userId);
    Task<bool> LegalExistsAsync(long tenantId, long legalId);
    /// <summary>Id of the tenant's compatible template, created (ACTIVE, with its lines) when missing – safe under concurrency.</summary>
    Task<long> EnsureCompatAsync(long tenantId, IReadOnlyList<CalcLineDef> lines, long userId);

    Task<DirectElements> DirectElementsAsync(long boqId);
    Task SetEstimateCalcAsync(long estimateId, long templateId, string inputs, string hash);
    Task InsertCostLinesAsync(long tenantId, long estimateId, IReadOnlyList<CalcLineResult> lines);
    Task<EstimateCalcRow?> EstimateCalcAsync(long tenantId, long companyId, long estimateId);
    Task<IReadOnlyList<CalcLineResult>> CostLinesAsync(long estimateId);
    Task<long?> LatestEstimateIdAsync(long boqId);
}

/// <summary>
/// Cost summary templates (mẫu tổng hợp kinh phí, docs/19 §5.7). The system writes no rate: a new template is blank or starts from a skeleton with
/// empty rates, which the estimator fills from the legal document the template follows. A template is edited while DRAFT; once ACTIVE it is used by
/// estimates and changed only through a new version (the old one stays, so an estimate can always be explained). The compatible template is made by
/// the system, reproduces the former fixed formula and is read-only.
/// Reading: est.boq.view; writing: est.template.manage.
/// </summary>
public sealed class CalcTemplateService(ICalcTemplateRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    public static readonly string[] Statuses = ["DRAFT", "ACTIVE", "RETIRED"];
    public const string CompatCode = "MAC_DINH_TUONG_THICH";

    public async Task<PagedResult<CalcTemplateListItem>> ListAsync(CalcTemplateQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        if (q.Status is { } s && !Statuses.Contains(s)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        return await repo.ListAsync(me.TenantId, q);
    }

    public async Task<CalcTemplateDto> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        return await DtoAsync(id);
    }

    public async Task<CalcTemplateDto> CreateAsync(CalcTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var (head, lines, variables) = await CleanAsync(input, null);
        if (await repo.CodeTakenAsync(me.TenantId, head.TemplateCode, null))
            throw ValidationException.For("templateCode", "Mã mẫu đã tồn tại – tạo phiên bản mới của mẫu đó thay vì mẫu trùng mã.");
        var id = await db.InTransactionAsync(async () =>
        {
            var newId = await repo.InsertAsync(me.TenantId, head, 1, null, me.UserId);
            await repo.ReplaceLinesAsync(newId, lines);
            await repo.ReplaceVariablesAsync(newId, variables);
            await audit.WriteAsync("CREATE", "est.CalcTemplate", newId, null,
                new { head.TemplateCode, head.TemplateName, lines = lines.Count, input.FromSkeleton, variables = variables.Select(v => v.VariableCode) });
            return newId;
        });
        return await DtoAsync(id);
    }

    public async Task<CalcTemplateDto> UpdateAsync(long id, CalcTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var before = await RowAsync(id);
        EnsureEditable(before);
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        var (head, lines, variables) = await CleanAsync(input with { TemplateCode = before.TemplateCode, FromSkeleton = false }, id);
        var oldLines = await repo.LinesAsync(id);
        var oldVariables = await repo.VariablesAsync(id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(id, head, rv, me.UserId))
                throw new ConflictException("Mẫu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceLinesAsync(id, lines);
            await repo.ReplaceVariablesAsync(id, variables);
            await audit.WriteAsync("UPDATE", "est.CalcTemplate", id, new { before.TemplateName, lines = oldLines, variables = oldVariables },
                new { head.TemplateName, lines, variables });
        });
        return await DtoAsync(id);
    }

    /// <summary>Puts a draft into use. Its lines must form a valid template; rates may stay empty (they are then given when calculating).</summary>
    public async Task<CalcTemplateDto> ActivateAsync(long id, CalcTemplateStatusInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var t = await RowAsync(id);
        EnsureEditable(t);
        var lines = await repo.LinesAsync(id);
        var problems = EstimateCalculator.Validate(Defs(lines), t.DefaultRoundDecimals, VarDefs(await repo.VariablesAsync(id)));
        if (problems.Count > 0) throw new BusinessRuleException(problems[0].Code, problems[0].Message);
        await ChangeStatusAsync(t, "ACTIVE", input);
        return await DtoAsync(id);
    }

    public async Task<CalcTemplateDto> RetireAsync(long id, CalcTemplateStatusInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var t = await RowAsync(id);
        if (t.IsCompat) throw new BusinessRuleException("TEMPLATE_SYSTEM", "Mẫu tương thích do hệ thống tạo – không ngừng áp dụng được.");
        if (t.Status != "ACTIVE") throw new BusinessRuleException("INVALID_STATUS", "Chỉ ngừng áp dụng mẫu đang áp dụng.");
        await ChangeStatusAsync(t, "RETIRED", input);
        return await DtoAsync(id);
    }

    /// <summary>A new version (DRAFT) copying the lines of an active or retired version, the only way to change a template that may be in use.</summary>
    public async Task<CalcTemplateDto> NewVersionAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var t = await RowAsync(id);
        if (t.IsCompat) throw new BusinessRuleException("TEMPLATE_SYSTEM", "Mẫu tương thích do hệ thống tạo – tạo mẫu mới thay vì phiên bản mới.");
        if (t.Status == "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Mẫu đang soạn – sửa trực tiếp, không cần phiên bản mới.");
        if (t.HasNewerVersion) throw new BusinessRuleException("TEMPLATE_HAS_NEWER", "Mẫu đã có phiên bản mới hơn – tạo từ phiên bản mới nhất.");
        var lines = await repo.LinesAsync(id);
        var variables = await repo.VariablesAsync(id);
        var newId = await db.InTransactionAsync(async () =>
        {
            var version = await repo.MaxVersionAsync(me.TenantId, t.TemplateCode) + 1;
            var created = await repo.InsertAsync(me.TenantId, new CalcTemplateInput(t.TemplateCode, t.TemplateName, t.FileType, t.LegalDocumentId,
                t.DefaultRoundDecimals, t.Description), version, t.Id, me.UserId);
            await repo.ReplaceLinesAsync(created, lines.Select(l => new CalcTemplateLineInput(l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals,
                l.IsVisible, l.Note)).ToList());
            await repo.ReplaceVariablesAsync(created, variables.Select(v => new CalcVariableInput(v.VariableCode, v.VariableName, v.ValueKind, v.IsRequired,
                v.Note)).ToList());
            await audit.WriteAsync("NEW_VERSION", "est.CalcTemplate", created, new { from = t.Id, t.VersionNo }, new { version });
            return created;
        });
        return await DtoAsync(newId);
    }

    public async Task DeleteAsync(long id, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.TemplateManage);
        var t = await RowAsync(id);
        EnsureEditable(t);
        if (t.UsedBy > 0) throw new BusinessRuleException("TEMPLATE_IN_USE", "Mẫu đã được dùng để lập dự toán – không xóa được.");
        var rv = PartnerService.ParseRowVersion(rowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SoftDeleteAsync(id, rv, me.UserId))
                throw new ConflictException("Mẫu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("DELETE", "est.CalcTemplate", id, new { t.TemplateCode, t.VersionNo }, null);
        });
    }

    /// <summary>Runs a template (saved, or the lines being edited) on sample inputs; problems come back as a result, not an error.</summary>
    public async Task<CalcTestResult> TestAsync(long? id, CalcTemplateTestInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Estimate.BoqView);
        IReadOnlyList<CalcLineDef> defs;
        IReadOnlyList<CalcVariableDef> vars;
        int? round;
        var rounding = MidpointRounding.AwayFromZero;
        if (input.Lines is { } lines)
        {
            defs = lines.Select(l => new CalcLineDef((l.LineCode ?? "").Trim().ToUpperInvariant(), (l.LineName ?? "").Trim(), (l.Formula ?? "").Trim(),
                l.RatePct, l.RoundDecimals, l.IsVisible)).ToList();
            vars = (input.Variables ?? []).Select(v => new CalcVariableDef((v.VariableCode ?? "").Trim().ToUpperInvariant(), (v.VariableName ?? "").Trim(),
                (v.ValueKind ?? "").Trim().ToUpperInvariant(), v.IsRequired)).ToList();
            round = input.DefaultRoundDecimals;
        }
        else if (id is { } templateId)
        {
            var t = await RowAsync(templateId);
            defs = Defs(await repo.LinesAsync(templateId));
            vars = VarDefs(await repo.VariablesAsync(templateId));
            round = t.DefaultRoundDecimals;
            if (t.IsCompat) rounding = MidpointRounding.ToEven;
        }
        else throw ValidationException.For("lines", "Chọn mẫu hoặc nhập các khoản để thử.");
        var problems = EstimateCalculator.Validate(defs, round, vars).Select(p => p.Message).ToList();
        if (problems.Count > 0) return new CalcTestResult(false, problems[0], null, [], null, problems);
        try
        {
            var inputs = new Dictionary<string, decimal>(EstimateCalculator.Inputs(input.T, input.VL, input.NC, input.M), StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in EstimateCalculator.VariableValues(vars, input.Values)) inputs[k] = v;
            var result = EstimateCalculator.Summarize(defs, inputs, input.Rates, round, rounding, vars);
            return new CalcTestResult(true, null, null, result, result[^1].Amount, []);
        }
        catch (CalcException ex) { return new CalcTestResult(false, ex.Message, ex.LineCode, [], null, [ex.Message]); }
    }

    // ------------------------------------------------------------------ helpers

    internal static IReadOnlyList<CalcLineDef> Defs(IEnumerable<CalcTemplateLineDto> lines) =>
        lines.OrderBy(l => l.SortOrder).Select(l => new CalcLineDef(l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals, l.IsVisible)).ToList();

    internal static IReadOnlyList<CalcVariableDef> VarDefs(IEnumerable<CalcVariableDto> variables) =>
        variables.OrderBy(v => v.SortOrder).Select(v => new CalcVariableDef(v.VariableCode, v.VariableName, v.ValueKind, v.IsRequired)).ToList();

    private async Task<CalcTemplateRow> RowAsync(long id) =>
        await repo.GetAsync(me.TenantId, id) ?? throw new NotFoundException("Mẫu tổng hợp kinh phí", id);

    private async Task<CalcTemplateDto> DtoAsync(long id)
    {
        var t = await RowAsync(id);
        return new CalcTemplateDto(t.Id, t.TemplateCode, t.TemplateName, t.VersionNo, t.PreviousVersionId, t.FileType, t.LegalDocumentId, t.LegalDocNo,
            t.DefaultRoundDecimals, t.Description, t.Status, t.IsCompat, t.UsedBy, t.Status == "DRAFT" && !t.IsCompat, t.HasNewerVersion, t.RowVersion,
            t.CreatedAt, await repo.LinesAsync(id), await repo.VariablesAsync(id));
    }

    private static void EnsureEditable(CalcTemplateRow t)
    {
        if (t.IsCompat) throw new BusinessRuleException("TEMPLATE_SYSTEM", "Mẫu tương thích do hệ thống tạo là chỉ đọc.");
        if (t.Status != "DRAFT")
            throw new BusinessRuleException("TEMPLATE_READ_ONLY", "Mẫu đã áp dụng là chỉ đọc – tạo phiên bản mới để điều chỉnh.");
    }

    private async Task ChangeStatusAsync(CalcTemplateRow t, string status, CalcTemplateStatusInput input)
    {
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetStatusAsync(t.Id, status, rv, me.UserId))
                throw new ConflictException("Mẫu đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync(status == "ACTIVE" ? "ACTIVATE" : "RETIRE", "est.CalcTemplate", t.Id, new { t.Status }, new { Status = status });
        });
    }

    private async Task<(CalcTemplateInput Head, List<CalcTemplateLineInput> Lines, List<CalcVariableInput> Variables)> CleanAsync(CalcTemplateInput i,
        long? id)
    {
        var code = AdminService.Required(i.TemplateCode, "templateCode", 50).ToUpperInvariant();
        if (code == CompatCode) throw ValidationException.For("templateCode", "Mã này dành cho mẫu tương thích của hệ thống.");
        var name = AdminService.Required(i.TemplateName, "templateName", 255);
        var fileType = AdminService.Optional(i.FileType, "fileType", 20)?.ToUpperInvariant();
        if (i.DefaultRoundDecimals is < 0 or > 6) throw ValidationException.For("defaultRoundDecimals", "Làm tròn từ 0 đến 6 chữ số.");
        if (i.LegalDocumentId is { } legal && !await repo.LegalExistsAsync(me.TenantId, legal))
            throw ValidationException.For("legalDocumentId", "Văn bản pháp lý không tồn tại.");
        var head = i with
        {
            TemplateCode = code, TemplateName = name, FileType = fileType,
            Description = AdminService.Optional(i.Description, "description", 2000),
        };
        var raw = i.Lines is { Count: > 0 } given
            ? given
            : id is null && i.FromSkeleton
                ? EstimateCalculator.SkeletonLines().Select(l => new CalcTemplateLineInput(l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals))
                    .ToList()
                : throw ValidationException.For("lines", "Mẫu cần ít nhất một khoản chi phí.");
        var lines = new List<CalcTemplateLineInput>(raw.Count);
        for (var n = 0; n < raw.Count; n++)
        {
            var l = raw[n];
            try
            {
                lines.Add(new CalcTemplateLineInput(AdminService.Required(l.LineCode, "lineCode", 20).ToUpperInvariant(),
                    AdminService.Required(l.LineName, "lineName", 300), AdminService.Required(l.Formula, "formula", FormulaEvaluator.MaxLength),
                    l.RatePct, l.RoundDecimals, l.IsVisible, AdminService.Optional(l.Note, "note", 500)));
            }
            catch (ValidationException ex) { throw EstimateService.RowError(n + 1, ex); }
            if (l.RatePct is { } r && r != Math.Round(r, 4)) throw ValidationException.For($"rows[{n}].ratePct", $"Dòng {n + 1}: tỷ lệ tối đa 4 chữ số thập phân.");
        }
        var rawVars = i.Variables ?? [];
        var variables = new List<CalcVariableInput>(rawVars.Count);
        for (var n = 0; n < rawVars.Count; n++)
        {
            var v = rawVars[n];
            try
            {
                variables.Add(new CalcVariableInput(AdminService.Required(v.VariableCode, "variableCode", 20).ToUpperInvariant(),
                    AdminService.Required(v.VariableName, "variableName", 300), AdminService.Required(v.ValueKind, "valueKind", 10).ToUpperInvariant(),
                    v.IsRequired, AdminService.Optional(v.Note, "note", 500)));
            }
            catch (ValidationException ex) { throw ValidationException.For($"variables[{n}]", $"Biến {n + 1}: {ex.Message}"); }
        }
        var varDefs = variables.Select(v => new CalcVariableDef(v.VariableCode, v.VariableName, v.ValueKind, v.IsRequired)).ToList();
        var problems = EstimateCalculator.Validate(lines.Select(l => new CalcLineDef(l.LineCode, l.LineName, l.Formula, l.RatePct, l.RoundDecimals, l.IsVisible))
            .ToList(), head.DefaultRoundDecimals, varDefs);
        if (problems.Count > 0)
        {
            var p = problems[0];
            var vIndex = p.Code.StartsWith("VARIABLE", StringComparison.Ordinal) && p.LineCode is not null
                ? variables.FindIndex(v => v.VariableCode == p.LineCode) : -1;
            if (vIndex >= 0 || p.Code.StartsWith("VARIABLE", StringComparison.Ordinal))
                throw ValidationException.For(vIndex < 0 ? "variables" : $"variables[{vIndex}]", p.Message);
            var index = p.LineCode is null ? -1 : lines.FindIndex(l => l.LineCode == p.LineCode);
            throw ValidationException.For(index < 0 ? "lines" : $"rows[{index}].formula", p.Message);
        }
        return (head, lines, variables);
    }

    // ------------------------------------------------------------------ shared with estimates

    /// <summary>Canonical JSON of the inputs of a calculation and its SHA-256 (hex): two estimates with the same hash were calculated from the same data.</summary>
    public static (string Json, string Hash) Fingerprint(object inputs)
    {
        var json = JsonSerializer.Serialize(inputs);
        return (json, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }
}
