using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Conbase.Application.Security;

// Watermark Management (V090, spec N §35–§40): catalogue, policy snapshot, pure resolution and text rendering.
// Everything in this file is pure (no I/O) so the precedence and the variable rules are unit-tested directly.

public static class WatermarkScopeTypes
{
    public const string System = "SYSTEM", Tenant = "TENANT", Role = "ROLE", User = "USER", Module = "MODULE", DocumentType = "DOCUMENT_TYPE",
        Classification = "CLASSIFICATION";
    /// <summary>Least → most specific. A more specific matching rule overrides every toggle it sets (NULL = inherit).</summary>
    public static readonly string[] Precedence = [System, Tenant, Role, User, Module, DocumentType, Classification];
    public static int Rank(string scopeType) => Array.IndexOf(Precedence, scopeType);
    /// <summary>ROLE rule value matching every tenant administrator (core.AppUser.IsTenantAdmin), who may hold no role assignment.</summary>
    public const string TenantAdminRole = "TENANT_ADMIN";
}

public static class WatermarkPositions
{
    public const string Center = "CENTER", TopLeft = "TOP_LEFT", TopRight = "TOP_RIGHT", BottomLeft = "BOTTOM_LEFT", BottomRight = "BOTTOM_RIGHT",
        DiagonalRepeat = "DIAGONAL_REPEAT", FullPagePattern = "FULL_PAGE_PATTERN";
    public static readonly string[] All = [Center, TopLeft, TopRight, BottomLeft, BottomRight, DiagonalRepeat, FullPagePattern];
    public static bool IsRepeat(string p) => p is DiagonalRepeat or FullPagePattern;
}

public static class WatermarkPurposes
{
    /// <summary>The on-screen watermark (not a file).</summary>
    public const string Ui = "UI";
    public static readonly string[] All = [Ui, ExportPurposes.Preview, ExportPurposes.Export, ExportPurposes.Print, ExportPurposes.Download];
}

public static class WatermarkLayers
{
    public const string Overlay = "OVERLAY", Background = "BACKGROUND";
    public static readonly string[] All = [Overlay, Background];
}

/// <summary>Fonts offered by the designer. PDF and images always render with the embedded DejaVu Sans (full Vietnamese); Office formats and the
/// on-screen watermark use the chosen family name (rendered by the viewer's installed fonts).</summary>
public static class WatermarkFonts
{
    public static readonly string[] All = ["DejaVu Sans", "Arial", "Calibri", "Times New Roman", "Tahoma", "Inter"];
}

/// <summary>Spec §36 variables. Identity variables are left empty when the dynamic watermark is off; e-mail, IP and session need an explicit policy flag.</summary>
public static class WatermarkVariables
{
    public const string CompanyName = "COMPANY_NAME", UserName = "USER_NAME", UserEmail = "USER_EMAIL", UserId = "USER_ID", TenantName = "TENANT_NAME",
        CurrentDateTime = "CURRENT_DATETIME", ExportDateTime = "EXPORT_DATETIME", DocumentCode = "DOCUMENT_CODE", DocumentClassification = "DOCUMENT_CLASSIFICATION",
        IpAddress = "IP_ADDRESS", SessionId = "SESSION_ID", CopyrightText = "COPYRIGHT_TEXT";
    public static readonly string[] All = [CompanyName, UserName, UserEmail, UserId, TenantName, CurrentDateTime, ExportDateTime, DocumentCode,
        DocumentClassification, IpAddress, SessionId, CopyrightText];
    /// <summary>Values that identify the person – only rendered when the dynamic watermark is on.</summary>
    public static readonly string[] Identity = [UserName, UserEmail, UserId, IpAddress, SessionId];
}

/// <summary>Screens that can show the UI watermark: the menu groups of the web app (codes = group keys) or ALL.</summary>
public static class WatermarkScreens
{
    public const string AllScreens = "ALL";
    public static readonly (string Code, string Label)[] Catalog =
    [
        ("home", "Tổng quan"), ("sales", "Kinh doanh"), ("projects", "Thi công"), ("estimation", "Thư viện dự toán"), ("requests", "Phiếu yêu cầu"),
        ("supply", "Mua hàng"), ("assets", "Tài sản"), ("stock", "Kho công trình"), ("finance", "Kế toán & tài chính"), ("accounting", "Sổ sách kế toán"),
        ("insight", "Phân tích & AI"), ("catalog", "Danh mục"), ("admin", "Hệ thống"),
    ];
}

public static class WatermarkLimits
{
    public const int MaxTemplates = 20, MaxRules = 200, MaxRenderedLength = 300, MaxLogoBytes = 1024 * 1024, MaxLogoSide = 4096;
}

// ---------------------------------------------------------------- policy snapshot (one immutable version)
public sealed record WatermarkTemplateDto(string TemplateKey, string TemplateName, string ContentText, string? HeaderText, string? FooterText,
    string FontFamily, decimal FontSize, string ColorHex, decimal Opacity, decimal RotationDegrees, string Position, decimal SpacingX, decimal SpacingY,
    long? LogoAssetId, string Layer);

public sealed record WatermarkRuleDto(int SortOrder, string ScopeType, string? ScopeValue, string? Format, string? Purpose, bool? EnableWatermark,
    bool? EnableUi, bool? EnableDocument, bool? EnableExport, bool? EnablePrint, bool? EnableDynamic, bool? EnableInvisible, bool? EnableConfidential,
    bool? EnableAudit, string? TemplateKey, string? Note);

public sealed record WatermarkSettingsDto(string? CopyrightText, bool AllowUserEmail, bool AllowIpAddress, bool AllowSessionId,
    IReadOnlyList<string> UiScreens, string? UiTemplateKey);

/// <summary>A policy version: settings, templates and rules. PolicyId/VersionId are null for an unsaved draft (preview).</summary>
public sealed record WatermarkPolicySnapshot(long? PolicyId, long? VersionId, int VersionNo, WatermarkSettingsDto Settings,
    IReadOnlyList<WatermarkTemplateDto> Templates, IReadOnlyList<WatermarkRuleDto> Rules);

/// <summary>Who the watermark is resolved for (server identity only).</summary>
public sealed record WatermarkSubject(long UserId, bool IsTenantAdmin, IReadOnlySet<long> RoleIds);

/// <summary>Values of the §36 variables, read from the database for the signed-in user (never from the request body).</summary>
public sealed record WatermarkIdentity(long UserId, string? UserName, string? UserEmail, string? CompanyName, string? TenantName, string? IpAddress,
    Guid? SessionId, long TenantId);

/// <summary>Effective toggles after applying every matching rule in precedence order.</summary>
public sealed record WatermarkFlags(bool Enabled, bool Ui, bool Document, bool Export, bool Print, bool Dynamic, bool Invisible, bool Confidential,
    bool Audit, string? TemplateKey, IReadOnlyList<string> MatchedRules);

public static class WatermarkResolver
{
    private static readonly TimeZoneInfo Vn = FindZone();

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Ho_Chi_Minh", "SE Asia Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT");
    }

    public static string VnTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Vn).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Does a rule apply to this subject and scope?</summary>
    public static bool Matches(WatermarkRuleDto r, WatermarkSubject who, WatermarkScope scope)
    {
        if (r.Format is { } f && !string.Equals(f, scope.Format, StringComparison.OrdinalIgnoreCase)) return false;
        if (r.Purpose is { } p && !string.Equals(p, scope.Purpose, StringComparison.OrdinalIgnoreCase)) return false;
        var v = r.ScopeValue?.Trim();
        return r.ScopeType switch
        {
            WatermarkScopeTypes.System or WatermarkScopeTypes.Tenant => true,
            WatermarkScopeTypes.Role => v == WatermarkScopeTypes.TenantAdminRole ? who.IsTenantAdmin
                : long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var roleId) && who.RoleIds.Contains(roleId),
            WatermarkScopeTypes.User => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var userId) && userId == who.UserId,
            WatermarkScopeTypes.Module => string.Equals(v, scope.Module, StringComparison.OrdinalIgnoreCase),
            WatermarkScopeTypes.DocumentType => string.Equals(v, scope.DocumentType, StringComparison.OrdinalIgnoreCase),
            WatermarkScopeTypes.Classification => string.Equals(v, scope.Classification, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>
    /// Folds the matching rules of the system defaults and of the tenant's current version: ordered by scope precedence
    /// (SYSTEM → TENANT → ROLE → USER → MODULE → DOCUMENT_TYPE → CLASSIFICATION), then by specificity (a rule limited to a format and/or purpose
    /// beats a general one of the same scope), then by SortOrder; every later rule overrides the toggles it sets (NULL = inherit).
    /// </summary>
    public static WatermarkFlags Flags(WatermarkPolicySnapshot system, WatermarkPolicySnapshot? tenant, WatermarkSubject who, WatermarkScope scope)
    {
        var rules = system.Rules.Select(r => (Rule: r, Source: 0))
            .Concat((tenant?.Rules ?? []).Where(r => r.ScopeType != WatermarkScopeTypes.System).Select(r => (Rule: r, Source: 1)))
            .Where(x => WatermarkScopeTypes.Rank(x.Rule.ScopeType) >= 0 && Matches(x.Rule, who, scope))
            .OrderBy(x => WatermarkScopeTypes.Rank(x.Rule.ScopeType))
            .ThenBy(x => x.Source)
            .ThenBy(x => (x.Rule.Format is null ? 0 : 1) + (x.Rule.Purpose is null ? 0 : 1))
            .ThenBy(x => x.Rule.SortOrder)
            .ToList();
        bool enabled = false, ui = false, doc = false, export = false, print = false, dynamic = true, invisible = false, confidential = true, audit = true;
        string? template = null;
        var matched = new List<string>();
        foreach (var (r, source) in rules)
        {
            enabled = r.EnableWatermark ?? enabled;
            ui = r.EnableUi ?? ui;
            doc = r.EnableDocument ?? doc;
            export = r.EnableExport ?? export;
            print = r.EnablePrint ?? print;
            dynamic = r.EnableDynamic ?? dynamic;
            invisible = r.EnableInvisible ?? invisible;
            confidential = r.EnableConfidential ?? confidential;
            audit = r.EnableAudit ?? audit;
            if (r.TemplateKey is { Length: > 0 } k && source == 1) template = k;
            matched.Add(r.ScopeType + (r.ScopeValue is null ? "" : ":" + r.ScopeValue) + (r.Format is null ? "" : " " + r.Format)
                        + (r.Purpose is null ? "" : " " + r.Purpose));
        }
        return new(enabled, ui, doc, export, print, dynamic, invisible, confidential, audit, template, matched);
    }

    public static bool PurposeOn(WatermarkFlags f, string purpose) => purpose switch
    {
        WatermarkPurposes.Ui => f.Ui,
        ExportPurposes.Preview => f.Document,
        ExportPurposes.Print => f.Print,
        _ => f.Export, // EXPORT and DOWNLOAD (files leaving Conbase)
    };

    /// <summary>Built-in texts per classification (spec §40) used when no template is chosen by the rules.</summary>
    public static WatermarkTemplateDto? BuiltIn(string classification) => classification switch
    {
        DocumentClassifications.Internal => new("BUILTIN_INTERNAL", "Mặc định – Nội bộ", "INTERNAL – {COMPANY_NAME}", null,
            "Tài liệu nội bộ {COMPANY_NAME} – không phát tán", "DejaVu Sans", 28, "#64748B", 0.12m, -35, WatermarkPositions.DiagonalRepeat, 300, 200, null,
            WatermarkLayers.Overlay),
        DocumentClassifications.Confidential => new("BUILTIN_CONFIDENTIAL", "Mặc định – Mật", "CONFIDENTIAL – {USER_NAME} – {EXPORT_DATETIME}", "CONFIDENTIAL",
            "Tài liệu mật – xuất bởi {USER_NAME} lúc {EXPORT_DATETIME}", "DejaVu Sans", 30, "#B91C1C", 0.18m, -35, WatermarkPositions.DiagonalRepeat, 320, 200,
            null, WatermarkLayers.Overlay),
        DocumentClassifications.HighlyConfidential => new("BUILTIN_HIGHLY_CONFIDENTIAL", "Mặc định – Tuyệt mật",
            "HIGHLY CONFIDENTIAL – {USER_NAME} – {COMPANY_NAME} – {EXPORT_DATETIME}", "HIGHLY CONFIDENTIAL – TÀI LIỆU TUYỆT MẬT",
            "Tuyệt mật – xuất bởi {USER_NAME} ({COMPANY_NAME}) lúc {EXPORT_DATETIME} – nghiêm cấm phát tán", "DejaVu Sans", 36, "#991B1B", 0.25m, -35,
            WatermarkPositions.DiagonalRepeat, 360, 220, null, WatermarkLayers.Overlay),
        _ => null,
    };

    private static string Label(string classification) => classification switch
    {
        DocumentClassifications.HighlyConfidential => "HIGHLY CONFIDENTIAL",
        DocumentClassifications.Confidential => "CONFIDENTIAL",
        DocumentClassifications.Internal => "INTERNAL",
        _ => "PUBLIC",
    };

    /// <summary>
    /// The full decision for one file or screen. <paramref name="operatorEnabled"/> is the operator's kill switch (configuration
    /// Security:Watermark:Enabled); false turns every watermark off for all tenants.
    /// </summary>
    public static WatermarkDecision Decide(WatermarkPolicySnapshot system, WatermarkPolicySnapshot? tenant, WatermarkSubject who, WatermarkIdentity id,
        WatermarkScope scope, bool operatorEnabled, DateTime nowUtc)
    {
        var policy = tenant ?? system;
        var flags = Flags(system, tenant, who, scope);
        var classification = DocumentClassifications.All.Contains(scope.Classification) ? scope.Classification : DocumentClassifications.Internal;
        WatermarkDecision Off(string note) => new(false, "", null, null, WatermarkStyle.Default, policy.PolicyId, policy.VersionId is null ? null : policy.VersionNo,
            null, [note]) { Classification = classification, AuditTracking = flags.Audit };

        if (!operatorEnabled) return Off("Watermark đang tắt ở cấp hệ thống (cấu hình vận hành).");
        if (!flags.Enabled) return Off("Watermark đang tắt theo chính sách.");
        var auto = flags.Confidential && classification is DocumentClassifications.Confidential or DocumentClassifications.HighlyConfidential;
        if (!PurposeOn(flags, scope.Purpose) && !auto) return Off($"Watermark không bật cho mục đích {scope.Purpose}.");

        var template = flags.TemplateKey is { } key ? policy.Templates.FirstOrDefault(t => t.TemplateKey == key) : null;
        var notes = new List<string>();
        if (template is null)
        {
            template = BuiltIn(classification);
            if (template is null) return Off("Tài liệu PUBLIC: không bắt buộc watermark (chưa chọn mẫu).");
            notes.Add($"Dùng mẫu mặc định theo mức bảo mật {classification}.");
        }

        var values = Values(policy.Settings, flags, id, scope, classification, nowUtc, notes);
        var text = Render(template.ContentText, values);
        var header = template.HeaderText is { Length: > 0 } h ? Render(h, values) : null;
        var footer = template.FooterText is { Length: > 0 } ft ? Render(ft, values) : null;
        var style = new WatermarkStyle(template.FontFamily, (double)template.FontSize, template.ColorHex, (double)template.Opacity,
            (double)template.RotationDegrees, template.Position, (double)template.SpacingX, (double)template.SpacingY, null, null) { Layer = template.Layer };
        if (auto)
        {
            // §35 "Enable Confidential Watermark": confidential files are always marked, with their label in the header
            var label = Label(classification);
            if (header is null || !header.Contains(label, StringComparison.OrdinalIgnoreCase)) header = Clean(label + (header is null ? "" : " – " + header));
            if (classification == DocumentClassifications.HighlyConfidential)
                style = style with { Opacity = Math.Max(style.Opacity, 0.25), FontSize = Math.Max(style.FontSize, 36) };
        }
        if (text.Length == 0) return Off("Nội dung watermark trống sau khi thay biến.");

        var mark = flags.Invisible
            ? $"conbase-wm;t={id.TenantId};u={id.UserId};at={nowUtc:yyyyMMddTHHmmssZ};v={policy.VersionNo};c={classification}"
            : null;
        return new WatermarkDecision(true, text, header, footer, style, policy.PolicyId, policy.VersionId is null ? null : policy.VersionNo, null, notes)
        {
            Classification = classification,
            Invisible = flags.Invisible,
            InvisibleMark = mark,
            AuditTracking = flags.Audit,
            ExportedBy = flags.Dynamic ? id.UserName : null,
            ExportedAt = scope.ExportedAt,
        };
    }

    /// <summary>Variable values: identity values only with the dynamic watermark; e-mail / IP / session only when the policy allows them.</summary>
    public static Dictionary<string, string?> Values(WatermarkSettingsDto s, WatermarkFlags f, WatermarkIdentity id, WatermarkScope scope,
        string classification, DateTime nowUtc, List<string>? notes = null)
    {
        var v = new Dictionary<string, string?>
        {
            [WatermarkVariables.CompanyName] = id.CompanyName,
            [WatermarkVariables.TenantName] = id.TenantName,
            [WatermarkVariables.CurrentDateTime] = VnTime(nowUtc),
            [WatermarkVariables.ExportDateTime] = VnTime(scope.ExportedAt),
            [WatermarkVariables.DocumentCode] = scope.DocumentCode,
            [WatermarkVariables.DocumentClassification] = Label(classification),
            [WatermarkVariables.CopyrightText] = s.CopyrightText,
        };
        if (f.Dynamic)
        {
            v[WatermarkVariables.UserName] = id.UserName;
            v[WatermarkVariables.UserId] = id.UserId.ToString(CultureInfo.InvariantCulture);
            if (s.AllowUserEmail) v[WatermarkVariables.UserEmail] = id.UserEmail;
            if (s.AllowIpAddress) v[WatermarkVariables.IpAddress] = id.IpAddress;
            // the session id is the refresh-token family id; only its first 8 characters are shown (enough to match the session list)
            if (s.AllowSessionId && id.SessionId is { } sid) v[WatermarkVariables.SessionId] = sid.ToString("N")[..8];
        }
        else notes?.Add("Watermark động đang tắt: không ghi thông tin người dùng.");
        return v;
    }

    private static readonly Regex VariablePattern = new(@"\{([A-Z_]{2,40})\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> VariablesIn(string? text) =>
        text is null ? [] : VariablePattern.Matches(text).Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>Single-pass substitution (a value containing "{X}" is never expanded again), then <see cref="Clean"/>.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values) =>
        Clean(VariablePattern.Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var val) ? val ?? "" : ""));

    private static bool IsSeparator(string token) => token is "–" or "—" or "-" or "|" or "·" or "•";

    /// <summary>Removes control characters, collapses whitespace, drops separators left dangling by empty variables, caps the length.</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text) sb.Append(char.IsControl(ch) || char.GetUnicodeCategory(ch) == UnicodeCategory.Format ? ' ' : ch);
        var tokens = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var kept = new List<string>();
        foreach (var t in tokens)
        {
            if (IsSeparator(t) && (kept.Count == 0 || IsSeparator(kept[^1]))) continue;
            kept.Add(t);
        }
        while (kept.Count > 0 && IsSeparator(kept[^1])) kept.RemoveAt(kept.Count - 1);
        var result = string.Join(' ', kept);
        return result.Length <= WatermarkLimits.MaxRenderedLength ? result : result[..WatermarkLimits.MaxRenderedLength].TrimEnd();
    }
}

/// <summary>
/// IFC has no visual watermark (its structure must not change): the watermark step describes the delivered model in a JSON manifest (exporter, time,
/// classification, SHA-256). One builder for the in-memory applier and for a streamed IFC, whose hash is known only after the last byte was sent.
/// </summary>
public static class IfcManifest
{
    public const string AppliedNote = "IFC: mô hình giữ nguyên; thông tin người xuất và mã băm nằm trong tệp manifest đi kèm.";

    private static readonly System.Text.Json.JsonSerializerOptions Json =
        new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ExportFile Build(string fileName, string sha256, long size, WatermarkDecision d)
    {
        var at = d.ExportedAt ?? DateTime.UtcNow;
        var manifest = new
        {
            file = fileName,
            sha256,
            size,
            classification = d.Classification ?? DocumentClassifications.Internal,
            exportedBy = d.ExportedBy,
            exportedAt = WatermarkResolver.VnTime(at) + " (giờ Việt Nam)",
            exportedAtUtc = at.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            watermarkPolicyVersion = d.PolicyVersion,
            label = d.Text,
            notice = "Tệp IFC không bị thay đổi (giữ nguyên cấu trúc mô hình). Việc tải đã được ghi nhật ký; không phát tán ngoài phạm vi được phép.",
        };
        return new ExportFile(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(manifest, Json), "application/json", fileName + ".manifest.json");
    }
}
