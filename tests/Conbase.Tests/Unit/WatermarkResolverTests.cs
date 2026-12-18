using Conbase.Application.Security;

namespace Conbase.Tests.Unit;

/// <summary>V090 – watermark resolution: precedence of scopes, toggles per purpose, classification defaults (§40), variables (§36), kill switch.</summary>
public class WatermarkResolverTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 3, 30, 0, DateTimeKind.Utc); // 10:30 in Vietnam

    internal static WatermarkRuleDto Rule(string scope, string? value = null, bool? enable = null, bool? export = null, string? template = null,
        string? format = null, string? purpose = null, bool? ui = null, bool? dynamic = null, bool? confidential = null, bool? invisible = null,
        bool? print = null, bool? document = null, int sort = 0) =>
        new(sort, scope, value, format, purpose, enable, ui, document, export, print, dynamic, invisible, confidential, null, template, null);

    internal static WatermarkTemplateDto Template(string key, string text, string? header = null, string? footer = null) =>
        new(key, key, text, header, footer, "DejaVu Sans", 24, "#334155", 0.2m, -30, WatermarkPositions.DiagonalRepeat, 260, 180, null, WatermarkLayers.Overlay);

    // the system defaults written by V090: everything off, dynamic + confidential + audit on
    internal static readonly WatermarkPolicySnapshot System = new(1, 1, 1, new WatermarkSettingsDto("© CONBASE", false, false, false, [], null), [],
        [Rule(WatermarkScopeTypes.System, enable: false, export: false, ui: false, print: false, document: false, dynamic: true, confidential: true, invisible: false)]);

    internal static WatermarkPolicySnapshot Tenant(IReadOnlyList<WatermarkRuleDto> rules, IReadOnlyList<WatermarkTemplateDto>? templates = null,
        WatermarkSettingsDto? settings = null, int version = 3) =>
        new(10, 100 + version, version, settings ?? new WatermarkSettingsDto("© ABC", false, false, false, ["ALL"], null),
            templates ?? [Template("STD", "CONBASE – TÀI LIỆU NỘI BỘ – {COMPANY_NAME}"), Template("USER", "{USER_NAME} – {EXPORT_DATETIME}")], rules);

    private static readonly WatermarkSubject User = new(7, false, new HashSet<long> { 21 });
    private static readonly WatermarkSubject Admin = new(1, true, new HashSet<long>());
    private static readonly WatermarkIdentity Id = new(7, "Nguyễn Văn A", "a@example.test", "ABC CONSTRUCTION", "ABC", "10.1.2.3",
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"), 5);

    private static WatermarkScope Scope(string format = "PDF", string classification = "INTERNAL", string purpose = "EXPORT", string module = "FINANCE",
        string docType = "CASH_VOUCHER") => new(module, docType, format, classification, purpose, "PT-0001", Now);

    private static WatermarkDecision Decide(WatermarkPolicySnapshot? tenant, WatermarkScope? scope = null, WatermarkSubject? who = null, bool op = true) =>
        WatermarkResolver.Decide(System, tenant, who ?? User, Id, scope ?? Scope(), op, Now);

    [Fact]
    public void System_default_is_off_and_tenant_master_switch_turns_it_on_and_off()
    {
        // §44.1: no tenant policy → off everywhere (exports stay byte-identical)
        var none = Decide(null);
        Assert.False(none.Apply);
        Assert.True(none.AuditTracking);
        // §44.2: the tenant turns watermark + export on
        var on = Decide(Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD")]));
        Assert.True(on.Apply);
        Assert.Equal("CONBASE – TÀI LIỆU NỘI BỘ – ABC CONSTRUCTION", on.Text);
        Assert.Equal(3, on.PolicyVersion);
        // master switch off beats the export toggle
        Assert.False(Decide(Tenant([Rule(WatermarkScopeTypes.Tenant, enable: false, export: true, template: "STD")])).Apply);
        // operator kill switch beats everything
        var killed = Decide(Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD")]), op: false);
        Assert.False(killed.Apply);
        Assert.Contains(killed.Notes, n => n.Contains("cấp hệ thống"));
    }

    [Fact]
    public void Tenant_rules_never_leak_into_another_tenant()
    {
        // §44.3: tenant A on, tenant B has no policy (or its own off policy) – the decision only ever reads the caller's tenant snapshot
        var a = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD")]);
        var b = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: false)]);
        Assert.True(Decide(a).Apply);
        Assert.False(Decide(b).Apply);
        Assert.False(Decide(null).Apply);
    }

    [Fact]
    public void More_specific_scopes_win_in_the_documented_order()
    {
        var rules = new List<WatermarkRuleDto>
        {
            Rule(WatermarkScopeTypes.Classification, "CONFIDENTIAL", template: "USER"),
            Rule(WatermarkScopeTypes.Module, "FINANCE", export: true),
            Rule(WatermarkScopeTypes.Role, "21", export: false),
            Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD"),
            Rule(WatermarkScopeTypes.User, "7", export: false),
        };
        var p = Tenant(rules);
        // role says no, user says no, module (more specific) says yes → on
        Assert.True(Decide(p).Apply);
        // another module: the user rule wins over tenant → off
        Assert.False(Decide(p, Scope(module: "BIM")).Apply);
        // classification picks the template (most specific)
        var conf = Decide(p, Scope(classification: "CONFIDENTIAL"));
        Assert.StartsWith("Nguyễn Văn A – 14/12/2026 10:30", conf.Text);
        var flags = WatermarkResolver.Flags(System, p, User, Scope());
        Assert.Equal(["SYSTEM", "TENANT", "ROLE:21", "USER:7", "MODULE:FINANCE"], flags.MatchedRules);
        // document type rule beats the module rule
        var withDoc = Tenant([.. rules, Rule(WatermarkScopeTypes.DocumentType, "CASH_VOUCHER", export: false)]);
        Assert.False(Decide(withDoc).Apply);
        // a format-specific rule beats the general rule of the same scope
        var csvOff = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD"), Rule(WatermarkScopeTypes.Tenant, export: false, format: "CSV")]);
        Assert.True(Decide(csvOff).Apply);
        Assert.False(Decide(csvOff, Scope(format: "CSV")).Apply);
    }

    [Fact]
    public void Admin_and_user_roles_can_have_different_policies()
    {
        // §44.4: users get the watermark, tenant administrators do not (TENANT_ADMIN matches IsTenantAdmin, also without role assignments)
        var p = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "USER"),
            Rule(WatermarkScopeTypes.Role, WatermarkScopeTypes.TenantAdminRole, export: false)]);
        Assert.True(Decide(p, who: User).Apply);
        Assert.False(Decide(p, who: Admin).Apply);
        // a role id the user does not hold does not match
        var other = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD"), Rule(WatermarkScopeTypes.Role, "99", export: false)]);
        Assert.True(Decide(other).Apply);
    }

    [Fact]
    public void Purpose_toggles_are_separate_and_confidential_files_are_always_marked()
    {
        var p = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: false, ui: true, print: true, template: "STD")]);
        Assert.False(Decide(p).Apply);                                        // export off
        Assert.True(Decide(p, Scope(purpose: "PRINT")).Apply);                 // print on
        Assert.False(Decide(p, Scope(purpose: "PREVIEW")).Apply);              // online view off
        Assert.False(Decide(p, Scope(purpose: "DOWNLOAD")).Apply);             // downloads follow the export toggle
        // "Enable Confidential": a confidential export is marked even with export off, with its label in the header
        var conf = Decide(p, Scope(classification: "CONFIDENTIAL"));
        Assert.True(conf.Apply);
        Assert.StartsWith("CONFIDENTIAL", conf.HeaderText);
        var off = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: false, confidential: false, template: "STD")]);
        Assert.False(Decide(off, Scope(classification: "CONFIDENTIAL")).Apply);
    }

    [Fact]
    public void Classification_defaults_follow_spec_40()
    {
        var p = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true)], templates: []);
        Assert.False(Decide(p, Scope(classification: "PUBLIC")).Apply);
        var internalDoc = Decide(p, Scope(classification: "INTERNAL"));
        Assert.Equal("INTERNAL – ABC CONSTRUCTION", internalDoc.Text);
        var conf = Decide(p, Scope(classification: "CONFIDENTIAL"));
        Assert.Equal("CONFIDENTIAL – Nguyễn Văn A – 14/12/2026 10:30", conf.Text);
        Assert.Equal("Nguyễn Văn A", conf.ExportedBy);
        var high = Decide(p, Scope(classification: "HIGHLY_CONFIDENTIAL"));
        Assert.Contains("HIGHLY CONFIDENTIAL", high.Text);
        Assert.Contains("HIGHLY CONFIDENTIAL", high.HeaderText);
        Assert.True(high.Style.Opacity >= 0.25 && high.Style.FontSize >= 36);
        // unknown classification → INTERNAL
        Assert.Equal("INTERNAL", Decide(p, Scope(classification: "SECRET")).Classification);
    }

    [Fact]
    public void Identity_variables_need_dynamic_mode_and_email_ip_session_need_explicit_permission()
    {
        var t = Template("ALL", "{USER_NAME} | {USER_EMAIL} | {IP_ADDRESS} | {SESSION_ID} | {USER_ID} | {TENANT_NAME} | {DOCUMENT_CODE} | {DOCUMENT_CLASSIFICATION} | {COPYRIGHT_TEXT}");
        var rules = new[] { Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "ALL") };
        // nothing extra allowed: e-mail, IP and session stay empty, their separators are dropped
        var plain = Decide(Tenant(rules, [t]));
        Assert.Equal("Nguyễn Văn A | 7 | ABC | PT-0001 | INTERNAL | © ABC", plain.Text);
        var allowed = Decide(Tenant(rules, [t], new WatermarkSettingsDto("© ABC", true, true, true, [], null)));
        Assert.Equal("Nguyễn Văn A | a@example.test | 10.1.2.3 | 0f8fad5b | 7 | ABC | PT-0001 | INTERNAL | © ABC", allowed.Text);
        // dynamic off: no personal data at all
        var anonymous = Decide(Tenant([.. rules, Rule(WatermarkScopeTypes.Tenant, dynamic: false, sort: 1)], [t], new WatermarkSettingsDto("© ABC", true, true, true, [], null)));
        Assert.Equal("ABC | PT-0001 | INTERNAL | © ABC", anonymous.Text);
        Assert.Null(anonymous.ExportedBy);
    }

    [Fact]
    public void Rendering_is_single_pass_strips_control_characters_and_is_bounded()
    {
        var values = new Dictionary<string, string?> { ["USER_NAME"] = "{COMPANY_NAME}\u0007\u202E x", ["COMPANY_NAME"] = "SECRET" };
        Assert.Equal("{COMPANY_NAME} x – SECRET", WatermarkResolver.Render("{USER_NAME} – {COMPANY_NAME}", values));
        Assert.Equal("A – B", WatermarkResolver.Render("– A – – {UNKNOWN_VAR} – B –", values));
        Assert.Equal(WatermarkLimits.MaxRenderedLength, WatermarkResolver.Render(new string('x', 600), values).Length);
        Assert.Equal(["USER_NAME", "COMPANY_NAME"], WatermarkResolver.VariablesIn("{USER_NAME} {COMPANY_NAME} {USER_NAME}"));
    }

    [Fact]
    public void Invisible_mark_carries_no_secret_and_the_decision_names_its_version()
    {
        var d = Decide(Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, invisible: true, template: "STD")], version: 9));
        Assert.True(d.Invisible);
        Assert.Equal("conbase-wm;t=5;u=7;at=20261214T033000Z;v=9;c=INTERNAL", d.InvisibleMark);
        Assert.Equal(9, d.PolicyVersion);
        // a draft (unsaved) policy has no version number to audit
        var draft = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD")]) with { VersionId = null };
        Assert.Null(Decide(draft).PolicyVersion);
    }

    [Fact]
    public void A_changed_policy_only_affects_later_decisions()
    {
        // §44.15: every decision reads the snapshot it is given (the service always passes the CURRENT version); an old version's text is gone
        var v1 = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "STD")], version: 1);
        var v2 = Tenant([Rule(WatermarkScopeTypes.Tenant, enable: true, export: true, template: "USER")], version: 2);
        var first = Decide(v1);
        var second = Decide(v2);
        Assert.Equal((1, "CONBASE – TÀI LIỆU NỘI BỘ – ABC CONSTRUCTION"), (first.PolicyVersion!.Value, first.Text));
        Assert.Equal(2, second.PolicyVersion);
        Assert.DoesNotContain("TÀI LIỆU NỘI BỘ", second.Text);
    }
}
