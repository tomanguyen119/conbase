using System.Globalization;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Security;

/// <summary>Operator settings (configuration section Security:Watermark) – never changed by a tenant.</summary>
public sealed class WatermarkOptions
{
    /// <summary>Kill switch for the whole installation: false = no watermark for any tenant (exports byte-identical). Default true (tenants decide).</summary>
    public bool Enabled { get; set; } = true;
}

// ---------------------------------------------------------------- DTOs
public sealed record WatermarkAssetDto(long Id, string AssetName, string AssetKind, string ContentType, int FileSize, int Width, int Height, bool IsArchived,
    DateTime CreatedAt, string? CreatedByName);
public sealed record WatermarkVersionItem(int VersionNo, DateTime CreatedAt, string? CreatedByName, string? ChangeNote, int TemplateCount, int RuleCount,
    bool IsCurrent);
public sealed record WatermarkOption(string Code, string Label);
public sealed record WatermarkCatalog(IReadOnlyList<string> ScopeTypes, IReadOnlyList<string> Positions, IReadOnlyList<string> Layers,
    IReadOnlyList<string> Fonts, IReadOnlyList<string> Variables, IReadOnlyList<string> Formats, IReadOnlyList<string> Purposes,
    IReadOnlyList<string> Classifications, IReadOnlyList<WatermarkOption> Screens, IReadOnlyList<WatermarkOption> Roles);
public sealed record WatermarkSettingsView(WatermarkPolicySnapshot Policy, bool IsSystemDefault, string? RowVersion, DateTime? UpdatedAt,
    string? UpdatedByName, WatermarkPolicySnapshot SystemDefaults, WatermarkCatalog Catalog, IReadOnlyList<WatermarkAssetDto> Assets, bool OperatorEnabled);

public sealed record WatermarkPolicyInput(WatermarkSettingsDto Settings, IReadOnlyList<WatermarkTemplateDto> Templates, IReadOnlyList<WatermarkRuleDto> Rules,
    string? ChangeNote, string? RowVersion);
public sealed record WatermarkRestoreInput(string? RowVersion);

/// <summary>What the preview / "before export" check shows: the decision without the logo bytes.</summary>
public sealed record WatermarkDecisionView(bool Apply, string Text, string? HeaderText, string? FooterText, string FontFamily, double FontSize, string ColorHex,
    double Opacity, double RotationDegrees, string Position, double SpacingX, double SpacingY, bool HasLogo, int? PolicyVersion, string Classification,
    bool Invisible, bool AuditTracking, IReadOnlyList<string> Notes)
{
    public static WatermarkDecisionView Of(WatermarkDecision d) => new(d.Apply, d.Text, d.HeaderText, d.FooterText, d.Style.FontFamily, d.Style.FontSize,
        d.Style.ColorHex, d.Style.Opacity, d.Style.RotationDegrees, d.Style.Position, d.Style.SpacingX, d.Style.SpacingY, d.Style.Logo is not null,
        d.PolicyVersion, d.Classification ?? DocumentClassifications.Internal, d.Invisible, d.AuditTracking, d.Notes);
}

public sealed class WatermarkScopeQuery
{
    public string? Module { get; set; }
    public string? DocumentType { get; set; }
    public string? Format { get; set; }
    public string? Classification { get; set; }
    public string? Purpose { get; set; }
    public string? DocumentCode { get; set; }
}

/// <summary>Preview: a draft (unsaved) policy or the current one, resolved for the signed-in admin and drawn on sample files by the real appliers.</summary>
/// <remarks><c>TemplateKey</c>: draw this template of the draft (the one open in the designer) whatever the rules pick; the toggles still apply.</remarks>
public sealed record WatermarkPreviewInput(WatermarkPolicyInput? Draft, string? Module, string? DocumentType, string? Format, string? Classification,
    string? Purpose, string? DocumentCode, string? TemplateKey = null);
public sealed record WatermarkPreviewResult(WatermarkDecisionView Decision, string? PngBase64, string? PdfBase64, IReadOnlyList<string> Notes);
public sealed record WatermarkUiView(bool Enabled, string Text, string FontFamily, double FontSize, string ColorHex, double Opacity, double RotationDegrees,
    string Position, double SpacingX, double SpacingY, IReadOnlyList<string> Screens);

public sealed record WatermarkHead(long PolicyId, int VersionNo, string RowVersion, DateTime UpdatedAt, string? UpdatedByName);
public sealed record WatermarkAssetRow(long Id, string ContentType, string StorageKey, bool IsArchived);

public interface IWatermarkRepository
{
    /// <summary>Current version of the tenant (null tenant = system defaults); null when the tenant never saved one. Versions are immutable (cached).</summary>
    Task<WatermarkPolicySnapshot?> CurrentAsync(long? tenantId);
    Task<WatermarkHead?> HeadAsync(long tenantId);
    Task<WatermarkPolicySnapshot?> VersionAsync(long tenantId, int versionNo);
    Task<IReadOnlyList<WatermarkVersionItem>> VersionsAsync(long tenantId);
    /// <summary>Writes a new version and moves the head (creating it for the first save). False when the row version no longer matches.</summary>
    Task<int?> SaveVersionAsync(long tenantId, WatermarkHead? head, byte[]? rowVersion, WatermarkPolicyInput input, long userId);
    Task<IReadOnlySet<long>> RoleIdsAsync(long tenantId, long userId, DateOnly today);
    Task<WatermarkIdentity> IdentityAsync(long tenantId, long companyId, long userId);
    Task<IReadOnlyList<WatermarkOption>> RolesAsync(long tenantId);
    Task<bool> RoleExistsAsync(long tenantId, long roleId);
    Task<bool> UserExistsAsync(long tenantId, long userId);
    Task<IReadOnlyList<WatermarkAssetDto>> AssetsAsync(long tenantId);
    Task<WatermarkAssetRow?> AssetAsync(long tenantId, long id);
    Task<long> InsertAssetAsync(long tenantId, string name, string kind, string contentType, int size, int width, int height, StoredFile file, long userId);
    Task<bool> SetAssetArchivedAsync(long tenantId, long id, bool archived);
    /// <summary>Bytes of a logo (cached; assets are immutable).</summary>
    Task<byte[]?> AssetBytesAsync(long tenantId, long id);
}

/// <summary>Format appliers (Infrastructure). Pure: no I/O, never throws for a damaged input (returns it unchanged with a note).</summary>
public interface IWatermarkApplier
{
    WatermarkApplication Apply(ExportFile file, string format, WatermarkDecision decision);
    /// <summary>Sample page (PDF) and sample screen image (PNG) for the designer preview.</summary>
    byte[] SamplePdf();
    byte[] SamplePng();
    /// <summary>Width/height of a PNG/JPG, or null when it cannot be decoded.</summary>
    (int Width, int Height)? ImageSize(byte[] image);
}

// ---------------------------------------------------------------- the shared Watermark Service used by the Export Security Pipeline
public sealed class WatermarkService(IWatermarkRepository repo, ICurrentUser me, IClock clock, IWatermarkApplier applier, WatermarkOptions options)
    : IWatermarkService
{
    internal async Task<(WatermarkPolicySnapshot System, WatermarkPolicySnapshot? Tenant)> PoliciesAsync() =>
        (await repo.CurrentAsync(null) ?? throw new InvalidOperationException("Watermark system defaults missing (V090)."), await repo.CurrentAsync(me.TenantId));

    internal async Task<(WatermarkSubject Who, WatermarkIdentity Id)> SubjectAsync()
    {
        var roles = await repo.RoleIdsAsync(me.TenantId, me.UserId, clock.Today);
        var id = await repo.IdentityAsync(me.TenantId, me.CompanyId, me.UserId);
        return (new WatermarkSubject(me.UserId, me.IsTenantAdmin, roles), id with { IpAddress = me.IpAddress, SessionId = me.SessionId });
    }

    /// <summary>Resolves against the tenant's CURRENT version (a changed policy only affects later exports – files already handed out keep theirs).</summary>
    public async Task<WatermarkDecision> ResolveAsync(WatermarkScope scope)
    {
        if (!me.IsAuthenticated) return WatermarkDecision.None("Không xác định được người dùng.");
        var (system, tenant) = await PoliciesAsync();
        return await DecideAsync(system, tenant, scope);
    }

    internal async Task<WatermarkDecision> DecideAsync(WatermarkPolicySnapshot system, WatermarkPolicySnapshot? tenant, WatermarkScope scope)
    {
        var (who, id) = await SubjectAsync();
        var decision = WatermarkResolver.Decide(system, tenant, who, id, scope, options.Enabled, clock.UtcNow);
        return await WithLogoAsync(decision, tenant, system, who, scope);
    }

    private async Task<WatermarkDecision> WithLogoAsync(WatermarkDecision d, WatermarkPolicySnapshot? tenant, WatermarkPolicySnapshot system, WatermarkSubject who,
        WatermarkScope scope)
    {
        if (!d.Apply || tenant is null) return d;
        var key = WatermarkResolver.Flags(system, tenant, who, scope).TemplateKey;
        var logoId = tenant.Templates.FirstOrDefault(t => t.TemplateKey == key)?.LogoAssetId;
        if (logoId is null) return d;
        var asset = await repo.AssetAsync(me.TenantId, logoId.Value);
        var bytes = asset is null ? null : await repo.AssetBytesAsync(me.TenantId, logoId.Value);
        if (asset is null || bytes is null) return d with { Notes = [.. d.Notes, "Không đọc được logo của mẫu watermark."] };
        return d with { Style = d.Style with { Logo = bytes, LogoContentType = asset.ContentType } };
    }

    public ExportFile Apply(ExportFile file, string format, WatermarkDecision decision) => applier.Apply(file, format, decision).File;

    public WatermarkApplication ApplyDetailed(ExportFile file, string format, WatermarkDecision decision) => applier.Apply(file, format, decision);

    public async Task<UiWatermark?> ForUiAsync()
    {
        if (!me.IsAuthenticated) return null;
        var (system, tenant) = await PoliciesAsync();
        var screens = (tenant ?? system).Settings.UiScreens;
        if (screens.Count == 0) return null;
        var scope = UiScope(clock.UtcNow);
        var d = await DecideAsync(system, tenant, scope);
        var uiKey = (tenant ?? system).Settings.UiTemplateKey;
        if (d.Apply && uiKey is not null && tenant?.Templates.FirstOrDefault(t => t.TemplateKey == uiKey) is { } ui)
        {
            // the screen template replaces the text/style of the rule-chosen one (screens often want a lighter mark than files)
            var (who, id) = await SubjectAsync();
            var flags = WatermarkResolver.Flags(system, tenant, who, scope);
            var values = WatermarkResolver.Values(tenant.Settings, flags, id, scope, DocumentClassifications.Internal, clock.UtcNow);
            d = d with
            {
                Text = WatermarkResolver.Render(ui.ContentText, values),
                Style = new WatermarkStyle(ui.FontFamily, (double)ui.FontSize, ui.ColorHex, (double)ui.Opacity, (double)ui.RotationDegrees, ui.Position,
                    (double)ui.SpacingX, (double)ui.SpacingY, null, null),
            };
        }
        return d.Apply && d.Text.Length > 0 ? new UiWatermark(true, d.Text, d.Style with { Logo = null, LogoContentType = null }, screens) : null;
    }

    public static WatermarkScope UiScope(DateTime nowUtc) =>
        new("UI", "SCREEN", ExportFormats.Other, DocumentClassifications.Internal, WatermarkPurposes.Ui, null, nowUtc);
}

// ---------------------------------------------------------------- Cài đặt → Bảo mật → Watermark
public sealed partial class WatermarkSettingsService(IWatermarkRepository repo, WatermarkService watermark, IWatermarkApplier applier, ICurrentUser me,
    IAuthorizationService authz, IAuditService audit, IDbSession db, IClock clock, IFileStorage storage, WatermarkOptions options)
{
    private Task EnsureManageAsync() => authz.EnsurePermissionAsync(Permissions.Security.WatermarkManage);

    public async Task<WatermarkSettingsView> GetAsync()
    {
        await EnsureManageAsync();
        var system = await repo.CurrentAsync(null) ?? throw new InvalidOperationException("Watermark system defaults missing (V090).");
        var tenant = await repo.CurrentAsync(me.TenantId);
        var head = await repo.HeadAsync(me.TenantId);
        var catalog = new WatermarkCatalog(WatermarkScopeTypes.Precedence.Where(s => s != WatermarkScopeTypes.System).ToList(), WatermarkPositions.All,
            WatermarkLayers.All, WatermarkFonts.All, WatermarkVariables.All, ExportFormats.All, WatermarkPurposes.All, DocumentClassifications.All,
            WatermarkScreens.Catalog.Select(s => new WatermarkOption(s.Code, s.Label)).ToList(),
            [new WatermarkOption(WatermarkScopeTypes.TenantAdminRole, "Quản trị doanh nghiệp (mọi tài khoản quản trị)"), .. await repo.RolesAsync(me.TenantId)]);
        // a tenant without its own policy starts from the system defaults (as an editable draft – saved as the tenant's version 1)
        var policy = tenant ?? system with { PolicyId = null, VersionId = null, VersionNo = 0, Rules = [] };
        return new WatermarkSettingsView(policy, tenant is null, head?.RowVersion, head?.UpdatedAt, head?.UpdatedByName, system, catalog,
            await repo.AssetsAsync(me.TenantId), options.Enabled);
    }

    public async Task<IReadOnlyList<WatermarkVersionItem>> VersionsAsync()
    {
        await EnsureManageAsync();
        return await repo.VersionsAsync(me.TenantId);
    }

    public async Task<WatermarkPolicySnapshot> VersionAsync(int versionNo)
    {
        await EnsureManageAsync();
        return await repo.VersionAsync(me.TenantId, versionNo) ?? throw new NotFoundException("Phiên bản chính sách watermark", versionNo);
    }

    public async Task<WatermarkSettingsView> SaveAsync(WatermarkPolicyInput input)
    {
        await EnsureManageAsync();
        var clean = await ValidateAsync(input);
        await SaveCoreAsync(clean, input.RowVersion);
        return await GetAsync();
    }

    public async Task<WatermarkSettingsView> RestoreAsync(int versionNo, WatermarkRestoreInput input)
    {
        await EnsureManageAsync();
        var old = await repo.VersionAsync(me.TenantId, versionNo) ?? throw new NotFoundException("Phiên bản chính sách watermark", versionNo);
        var draft = new WatermarkPolicyInput(old.Settings, old.Templates, old.Rules, $"Khôi phục từ phiên bản {versionNo}", input.RowVersion);
        // assets archived since then are still valid for a restore (they are immutable); the rest is validated again
        var clean = await ValidateAsync(draft, allowArchivedLogos: true);
        await SaveCoreAsync(clean, input.RowVersion);
        return await GetAsync();
    }

    private async Task SaveCoreAsync(WatermarkPolicyInput clean, string? rowVersion)
    {
        byte[]? rv = null;
        if (rowVersion is { Length: > 0 })
        {
            try { rv = Convert.FromBase64String(rowVersion); }
            catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản dữ liệu không hợp lệ."); }
        }
        var before = await repo.CurrentAsync(me.TenantId);
        await db.InTransactionAsync(async () =>
        {
            var head = await repo.HeadAsync(me.TenantId);
            if (head is not null && rv is null)
                throw new ConflictException("Chính sách watermark vừa được người khác lưu. Hãy tải lại trước khi lưu.", "CONCURRENCY_CONFLICT");
            var no = await repo.SaveVersionAsync(me.TenantId, head, rv, clean, me.UserId)
                     ?? throw new ConflictException("Chính sách watermark vừa được người khác lưu. Hãy tải lại trước khi lưu.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("WATERMARK_POLICY_SAVE", "sec.WatermarkPolicy", head?.PolicyId,
                before is null ? null : new { before.VersionNo, Rules = before.Rules.Count, Templates = before.Templates.Count },
                new { VersionNo = no, clean.ChangeNote, Rules = clean.Rules.Count, Templates = clean.Templates.Count, clean.Settings.UiScreens });
        });
    }

    // ------------------------------------------------------------ validation (server-side; the designer validates the same rules for the user)
    private static readonly Regex KeyPattern = KeyRegex();
    private static readonly Regex CodePattern = CodeRegex();
    private static readonly Regex ColorPattern = ColorRegex();

    internal async Task<WatermarkPolicyInput> ValidateAsync(WatermarkPolicyInput input, bool allowArchivedLogos = false)
    {
        if (input.Settings is null) throw ValidationException.For("settings", "Thiếu cấu hình chung.");
        var templates = input.Templates ?? [];
        var rules = input.Rules ?? [];
        if (templates.Count > WatermarkLimits.MaxTemplates) throw ValidationException.For("templates", $"Tối đa {WatermarkLimits.MaxTemplates} mẫu watermark.");
        if (rules.Count > WatermarkLimits.MaxRules) throw ValidationException.For("rules", $"Tối đa {WatermarkLimits.MaxRules} quy tắc.");
        var s = input.Settings;
        var settings = s with
        {
            CopyrightText = Opt(s.CopyrightText, "settings.copyrightText", 200),
            UiScreens = (s.UiScreens ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList(),
            UiTemplateKey = string.IsNullOrWhiteSpace(s.UiTemplateKey) ? null : s.UiTemplateKey.Trim(),
        };
        foreach (var screen in settings.UiScreens)
            if (screen != WatermarkScreens.AllScreens && WatermarkScreens.Catalog.All(c => c.Code != screen))
                throw ValidationException.For("settings.uiScreens", $"Màn hình '{screen}' không hợp lệ.");
        if (settings.UiScreens.Contains(WatermarkScreens.AllScreens)) settings = settings with { UiScreens = [WatermarkScreens.AllScreens] };

        var cleanTemplates = new List<WatermarkTemplateDto>();
        for (var i = 0; i < templates.Count; i++)
        {
            var t = templates[i];
            var f = $"templates[{i}]";
            var key = (t.TemplateKey ?? "").Trim().ToUpperInvariant();
            if (!KeyPattern.IsMatch(key)) throw ValidationException.For($"{f}.templateKey", "Mã mẫu chỉ gồm chữ in hoa, số, gạch dưới (tối đa 40 ký tự).");
            if (cleanTemplates.Any(x => x.TemplateKey == key)) throw ValidationException.For($"{f}.templateKey", $"Mã mẫu '{key}' bị trùng.");
            var c = t with
            {
                TemplateKey = key,
                TemplateName = Req(t.TemplateName, $"{f}.templateName", 150),
                ContentText = Req(t.ContentText, $"{f}.contentText", 500),
                HeaderText = Opt(t.HeaderText, $"{f}.headerText", 300),
                FooterText = Opt(t.FooterText, $"{f}.footerText", 300),
                FontFamily = (t.FontFamily ?? "").Trim(),
                ColorHex = (t.ColorHex ?? "").Trim().ToUpperInvariant(),
                Position = (t.Position ?? "").Trim().ToUpperInvariant(),
                Layer = string.IsNullOrWhiteSpace(t.Layer) ? WatermarkLayers.Overlay : t.Layer.Trim().ToUpperInvariant(),
            };
            if (!WatermarkFonts.All.Contains(c.FontFamily)) throw ValidationException.For($"{f}.fontFamily", "Phông chữ không hợp lệ.");
            if (c.FontSize is < 6 or > 144) throw ValidationException.For($"{f}.fontSize", "Cỡ chữ từ 6 đến 144.");
            if (!ColorPattern.IsMatch(c.ColorHex)) throw ValidationException.For($"{f}.colorHex", "Màu phải có dạng #RRGGBB.");
            if (c.Opacity is < 0.02m or > 1m) throw ValidationException.For($"{f}.opacity", "Độ trong suốt từ 0,02 đến 1.");
            if (c.RotationDegrees is < -90 or > 90) throw ValidationException.For($"{f}.rotationDegrees", "Góc xoay từ -90 đến 90 độ.");
            if (!WatermarkPositions.All.Contains(c.Position)) throw ValidationException.For($"{f}.position", "Vị trí không hợp lệ.");
            if (c.SpacingX is < 40 or > 2000 || c.SpacingY is < 40 or > 2000) throw ValidationException.For($"{f}.spacingX", "Khoảng cách lặp từ 40 đến 2000.");
            if (!WatermarkLayers.All.Contains(c.Layer)) throw ValidationException.For($"{f}.layer", "Kiểu hiển thị không hợp lệ.");
            foreach (var (text, field) in new[] { (c.ContentText, "contentText"), (c.HeaderText, "headerText"), (c.FooterText, "footerText") })
                CheckVariables(text, $"{f}.{field}", settings);
            if (c.LogoAssetId is { } logo)
            {
                var asset = await repo.AssetAsync(me.TenantId, logo);
                if (asset is null || (asset.IsArchived && !allowArchivedLogos)) throw ValidationException.For($"{f}.logoAssetId", "Logo không tồn tại.");
            }
            cleanTemplates.Add(c);
        }
        if (settings.UiTemplateKey is { } uiKey && cleanTemplates.All(t => t.TemplateKey != uiKey.ToUpperInvariant()))
            throw ValidationException.For("settings.uiTemplateKey", "Mẫu watermark cho màn hình không tồn tại.");
        settings = settings with { UiTemplateKey = settings.UiTemplateKey?.ToUpperInvariant() };

        var cleanRules = new List<WatermarkRuleDto>();
        for (var i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            var f = $"rules[{i}]";
            var type = (r.ScopeType ?? "").Trim().ToUpperInvariant();
            if (type == WatermarkScopeTypes.System) throw ValidationException.For($"{f}.scopeType", "Cấp hệ thống chỉ được đặt bởi đơn vị vận hành CONBASE.");
            if (WatermarkScopeTypes.Rank(type) < 0) throw ValidationException.For($"{f}.scopeType", "Phạm vi không hợp lệ.");
            var value = string.IsNullOrWhiteSpace(r.ScopeValue) ? null : r.ScopeValue.Trim();
            switch (type)
            {
                case WatermarkScopeTypes.Tenant:
                    value = null;
                    break;
                case WatermarkScopeTypes.Role:
                    if (value != WatermarkScopeTypes.TenantAdminRole
                        && !(long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var roleId) && await repo.RoleExistsAsync(me.TenantId, roleId)))
                        throw ValidationException.For($"{f}.scopeValue", "Vai trò không tồn tại.");
                    break;
                case WatermarkScopeTypes.User:
                    if (!(long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId) && await repo.UserExistsAsync(me.TenantId, userId)))
                        throw ValidationException.For($"{f}.scopeValue", "Người dùng không tồn tại.");
                    break;
                case WatermarkScopeTypes.Module or WatermarkScopeTypes.DocumentType:
                    value = value?.ToUpperInvariant();
                    if (value is null || !CodePattern.IsMatch(value)) throw ValidationException.For($"{f}.scopeValue", "Mã phân hệ / loại tài liệu chỉ gồm chữ in hoa, số, gạch dưới.");
                    break;
                case WatermarkScopeTypes.Classification:
                    value = value?.ToUpperInvariant();
                    if (value is null || !DocumentClassifications.All.Contains(value)) throw ValidationException.For($"{f}.scopeValue", "Mức bảo mật không hợp lệ.");
                    break;
            }
            var format = string.IsNullOrWhiteSpace(r.Format) ? null : r.Format.Trim().ToUpperInvariant();
            if (format is not null && !ExportFormats.All.Contains(format)) throw ValidationException.For($"{f}.format", "Định dạng không hợp lệ.");
            var purpose = string.IsNullOrWhiteSpace(r.Purpose) ? null : r.Purpose.Trim().ToUpperInvariant();
            if (purpose is not null && !WatermarkPurposes.All.Contains(purpose)) throw ValidationException.For($"{f}.purpose", "Mục đích không hợp lệ.");
            var template = string.IsNullOrWhiteSpace(r.TemplateKey) ? null : r.TemplateKey.Trim().ToUpperInvariant();
            if (template is not null && cleanTemplates.All(t => t.TemplateKey != template)) throw ValidationException.For($"{f}.templateKey", "Mẫu watermark không tồn tại.");
            cleanRules.Add(r with { SortOrder = i, ScopeType = type, ScopeValue = value, Format = format, Purpose = purpose, TemplateKey = template,
                Note = Opt(r.Note, $"{f}.note", 200) });
        }
        return new WatermarkPolicyInput(settings, cleanTemplates, cleanRules, Opt(input.ChangeNote, "changeNote", 500), input.RowVersion);
    }

    private static void CheckVariables(string? text, string field, WatermarkSettingsDto s)
    {
        foreach (var v in WatermarkResolver.VariablesIn(text))
        {
            if (!WatermarkVariables.All.Contains(v)) throw ValidationException.For(field, $"Biến {{{v}}} không được hỗ trợ.");
            if (v == WatermarkVariables.UserEmail && !s.AllowUserEmail) throw ValidationException.For(field, "Dùng {USER_EMAIL} cần bật “Cho phép hiển thị e-mail”.");
            if (v == WatermarkVariables.IpAddress && !s.AllowIpAddress) throw ValidationException.For(field, "Dùng {IP_ADDRESS} cần bật “Cho phép hiển thị địa chỉ IP”.");
            if (v == WatermarkVariables.SessionId && !s.AllowSessionId) throw ValidationException.For(field, "Dùng {SESSION_ID} cần bật “Cho phép hiển thị mã phiên”.");
        }
        if (text is not null && text.IndexOfAny(['\r', '\n', '\t']) >= 0) throw ValidationException.For(field, "Nội dung không được chứa xuống dòng.");
    }

    private static string Req(string? v, string field, int max)
    {
        var t = v?.Trim();
        if (string.IsNullOrEmpty(t)) throw ValidationException.For(field, "Không được để trống.");
        if (t.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return t;
    }

    private static string? Opt(string? v, string field, int max)
    {
        var t = v?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (t.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return t;
    }

    private static WatermarkScope ScopeOf(string? module, string? documentType, string? format, string? classification, string? purpose, string? code,
        DateTime now)
    {
        var fmt = string.IsNullOrWhiteSpace(format) ? ExportFormats.Pdf : format.Trim().ToUpperInvariant();
        if (!ExportFormats.All.Contains(fmt)) throw ValidationException.For("format", "Định dạng không hợp lệ.");
        var cls = string.IsNullOrWhiteSpace(classification) ? DocumentClassifications.Internal : classification.Trim().ToUpperInvariant();
        if (!DocumentClassifications.All.Contains(cls)) throw ValidationException.For("classification", "Mức bảo mật không hợp lệ.");
        var pur = string.IsNullOrWhiteSpace(purpose) ? ExportPurposes.Export : purpose.Trim().ToUpperInvariant();
        if (!WatermarkPurposes.All.Contains(pur)) throw ValidationException.For("purpose", "Mục đích không hợp lệ.");
        string Code(string? v, string field, string fallback)
        {
            var c = string.IsNullOrWhiteSpace(v) ? fallback : v.Trim().ToUpperInvariant();
            return CodePattern.IsMatch(c) ? c : throw ValidationException.For(field, "Mã chỉ gồm chữ in hoa, số, gạch dưới.");
        }
        var docCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        if (docCode is { Length: > 60 }) throw ValidationException.For("documentCode", "Tối đa 60 ký tự.");
        return new WatermarkScope(Code(module, "module", "REPORT"), Code(documentType, "documentType", "REPORT"), fmt, cls, pur, docCode, now);
    }

    /// <summary>Preview with the real appliers: the draft (unsaved) or current policy, resolved for the signed-in admin.</summary>
    public async Task<WatermarkPreviewResult> PreviewAsync(WatermarkPreviewInput input)
    {
        await EnsureManageAsync();
        var scope = ScopeOf(input.Module, input.DocumentType, input.Format, input.Classification, input.Purpose, input.DocumentCode ?? "MAU-001", clock.UtcNow);
        var (system, current) = await watermark.PoliciesAsync();
        var policy = current;
        if (input.Draft is not null)
        {
            var clean = await ValidateAsync(input.Draft);
            var rules = clean.Rules;
            var forced = input.TemplateKey?.Trim().ToUpperInvariant();
            if (forced is not null && clean.Templates.Any(t => t.TemplateKey == forced))
                // a last rule of the most specific scope that only picks the template (every toggle inherits)
                rules = [.. rules, new WatermarkRuleDto(rules.Count, WatermarkScopeTypes.Classification, scope.Classification, null, null, null, null, null, null,
                    null, null, null, null, null, forced, null)];
            policy = new WatermarkPolicySnapshot(current?.PolicyId, null, (current?.VersionNo ?? 0) + 1, clean.Settings, clean.Templates, rules);
        }
        var decision = await watermark.DecideAsync(system, policy, scope);
        if (input.Draft is not null && decision.Apply)
        {
            // logo of an unsaved draft template
            var who = (await watermark.SubjectAsync()).Who;
            var key = WatermarkResolver.Flags(system, policy, who, scope).TemplateKey;
            if (policy!.Templates.FirstOrDefault(t => t.TemplateKey == key)?.LogoAssetId is { } logo && await repo.AssetAsync(me.TenantId, logo) is { } a
                && await repo.AssetBytesAsync(me.TenantId, logo) is { } bytes)
                decision = decision with { Style = decision.Style with { Logo = bytes, LogoContentType = a.ContentType } };
        }
        var notes = new List<string>();
        string? png = null, pdf = null;
        if (decision.Apply)
        {
            var image = applier.Apply(new ExportFile(applier.SamplePng(), "image/png", "mau.png"), ExportFormats.Png, decision);
            png = Convert.ToBase64String(image.File.Content);
            notes.AddRange(image.Notes);
            var doc = applier.Apply(new ExportFile(applier.SamplePdf(), "application/pdf", "mau.pdf"), ExportFormats.Pdf, decision);
            pdf = Convert.ToBase64String(doc.File.Content);
            notes.AddRange(doc.Notes);
        }
        return new WatermarkPreviewResult(WatermarkDecisionView.Of(decision), png, pdf, notes.Distinct().ToList());
    }

    /// <summary>"Preview trước khi xuất": the watermark the signed-in user's export of this kind would carry (any signed-in user, own identity only).</summary>
    public async Task<WatermarkDecisionView> EffectiveAsync(WatermarkScopeQuery q)
    {
        var scope = ScopeOf(q.Module, q.DocumentType, q.Format, q.Classification, q.Purpose, q.DocumentCode, clock.UtcNow);
        return WatermarkDecisionView.Of(await watermark.ResolveAsync(scope));
    }

    public async Task<WatermarkUiView?> UiAsync()
    {
        var ui = await watermark.ForUiAsync();
        return ui is null ? null : new WatermarkUiView(true, ui.Text, ui.Style.FontFamily, ui.Style.FontSize, ui.Style.ColorHex, ui.Style.Opacity,
            ui.Style.RotationDegrees, ui.Style.Position, ui.Style.SpacingX, ui.Style.SpacingY, ui.Modules);
    }

    // ------------------------------------------------------------ logos
    public async Task<IReadOnlyList<WatermarkAssetDto>> AssetsAsync()
    {
        await EnsureManageAsync();
        return await repo.AssetsAsync(me.TenantId);
    }

    public async Task<WatermarkAssetDto> UploadAssetAsync(IncomingFile file, string? name, string? kind)
    {
        await EnsureManageAsync();
        var assetKind = string.IsNullOrWhiteSpace(kind) ? "COMPANY_LOGO" : kind.Trim().ToUpperInvariant();
        if (assetKind is not ("COMPANY_LOGO" or "CONBASE_LOGO")) throw ValidationException.For("kind", "Loại logo không hợp lệ.");
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > WatermarkLimits.MaxLogoBytes) throw ValidationException.For("file", "Logo tối đa 1 MB.");
        using var ms = new MemoryStream();
        await using (var s = file.Open()) await s.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (bytes.Length > WatermarkLimits.MaxLogoBytes) throw ValidationException.For("file", "Logo tối đa 1 MB.");
        // the content decides, not the name or the browser's content type
        var (contentType, ext) = bytes switch
        {
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => ("image/png", ".png"),
            [0xFF, 0xD8, 0xFF, ..] => ("image/jpeg", ".jpg"),
            _ => throw ValidationException.For("file", "Logo phải là ảnh PNG hoặc JPG."),
        };
        var size = applier.ImageSize(bytes) ?? throw ValidationException.For("file", "Không đọc được ảnh logo.");
        if (size.Width > WatermarkLimits.MaxLogoSide || size.Height > WatermarkLimits.MaxLogoSide)
            throw ValidationException.For("file", "Kích thước logo tối đa 4096 × 4096 điểm ảnh.");
        var assetName = Opt(name, "name", 150) ?? Opt(Path.GetFileNameWithoutExtension(file.FileName), "name", 150) ?? "Logo";
        var stored = await storage.SaveAsync(me.TenantId, new MemoryStream(bytes), ext, default);
        var id = await repo.InsertAssetAsync(me.TenantId, assetName, assetKind, contentType, bytes.Length, size.Width, size.Height, stored, me.UserId);
        await audit.WriteAsync("WATERMARK_ASSET_UPLOAD", "sec.WatermarkAsset", id, null, new { assetName, assetKind, contentType, bytes.Length, stored.Sha256 });
        return (await repo.AssetsAsync(me.TenantId)).Single(a => a.Id == id);
    }

    public async Task<(byte[] Content, string ContentType)> AssetContentAsync(long id)
    {
        await EnsureManageAsync();
        var asset = await repo.AssetAsync(me.TenantId, id) ?? throw new NotFoundException("Logo", id);
        var bytes = await repo.AssetBytesAsync(me.TenantId, id) ?? throw new NotFoundException("Logo", id);
        return (bytes, asset.ContentType);
    }

    public async Task<WatermarkAssetDto> ArchiveAssetAsync(long id, bool archived)
    {
        await EnsureManageAsync();
        if (!await repo.SetAssetArchivedAsync(me.TenantId, id, archived)) throw new NotFoundException("Logo", id);
        await audit.WriteAsync(archived ? "WATERMARK_ASSET_ARCHIVE" : "WATERMARK_ASSET_RESTORE", "sec.WatermarkAsset", id, null, new { archived });
        return (await repo.AssetsAsync(me.TenantId)).Single(a => a.Id == id);
    }

    [GeneratedRegex("^[A-Z0-9_]{1,40}$")] private static partial Regex KeyRegex();
    [GeneratedRegex("^[A-Z0-9_]{1,50}$")] private static partial Regex CodeRegex();
    [GeneratedRegex("^#[0-9A-F]{6}$")] private static partial Regex ColorRegex();
}
