using System.IO.Compression;
using Conbase.Application.Security;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>Export control rules (V091): how policies combine, how a document is classified, what counts as MFA, the approval fingerprint, zipping.</summary>
public class ExportPolicyEvaluatorTests
{
    private static long _id;
    private static ExportPolicyDto P(string action, long? tenant = 1, long? role = null, string? module = null, string? docType = null,
        string? cls = null, string? format = null, string? purpose = null, long? limit = null, bool active = true) =>
        new(Interlocked.Increment(ref _id), tenant, action, action, role, null, module, docType, cls, format, purpose, limit, null, active, 1,
            DateTime.UtcNow, null, null, "");

    private static ExportFacts F(string cls = "INTERNAL", string format = "XLSX", string purpose = "EXPORT", params long[] roles) =>
        new("FINANCE", "CASH_VOUCHER", cls, format, purpose, roles);

    [Fact]
    public void No_policy_allows_everything()
    {
        var d = ExportPolicyEvaluator.Evaluate([], F());
        Assert.True(d.Allowed);
        Assert.Null(d.MfaRule);
        Assert.Null(d.ApprovalRule);
        Assert.Null(d.MaxRows);
    }

    [Fact]
    public void Deny_matches_only_its_scope_and_inactive_policies_are_ignored()
    {
        var deny = P("DENY", module: "FINANCE", format: "CSV");
        Assert.False(ExportPolicyEvaluator.Evaluate([deny], F(format: "CSV")).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([deny], F(format: "XLSX")).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([P("DENY", active: false)], F()).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([P("DENY", module: "BIM")], F()).Allowed);
        // classification and purpose
        Assert.False(ExportPolicyEvaluator.Evaluate([P("DENY", cls: "HIGHLY_CONFIDENTIAL")], F(cls: "HIGHLY_CONFIDENTIAL")).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([P("DENY", cls: "HIGHLY_CONFIDENTIAL")], F(cls: "CONFIDENTIAL")).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([P("DENY", purpose: "PRINT")], F(purpose: "EXPORT")).Allowed);
    }

    [Fact]
    public void Role_scoped_policies_apply_to_holders_of_the_role_only()
    {
        var deny = P("DENY", role: 7);
        Assert.False(ExportPolicyEvaluator.Evaluate([deny], F(roles: [3, 7])).Allowed);
        Assert.True(ExportPolicyEvaluator.Evaluate([deny], F(roles: [3])).Allowed);
    }

    [Fact]
    public void The_most_specific_access_rule_wins_and_deny_wins_a_tie()
    {
        var denyAll = P("DENY");
        var allowAccountants = P("ALLOW", role: 5, module: "FINANCE");
        Assert.True(ExportPolicyEvaluator.Evaluate([denyAll, allowAccountants], F(roles: [5])).Allowed);
        Assert.False(ExportPolicyEvaluator.Evaluate([denyAll, allowAccountants], F(roles: [6])).Allowed);
        // same specificity: deny wins
        Assert.False(ExportPolicyEvaluator.Evaluate([P("ALLOW", module: "FINANCE"), P("DENY", module: "FINANCE")], F()).Allowed);
        // a more specific deny beats a broad allow
        Assert.False(ExportPolicyEvaluator.Evaluate([P("ALLOW"), P("DENY", format: "CSV")], F(format: "CSV")).Allowed);
    }

    [Fact]
    public void Tenant_policies_outrank_system_policies()
    {
        var systemDeny = P("DENY", tenant: null, module: "FINANCE", docType: "CASH_VOUCHER");
        var tenantAllow = P("ALLOW", module: "FINANCE");
        Assert.True(ExportPolicyEvaluator.Evaluate([systemDeny, tenantAllow], F()).Allowed);
        Assert.False(ExportPolicyEvaluator.Evaluate([systemDeny], F()).Allowed);
    }

    [Fact]
    public void Limits_take_the_most_specific_then_the_smallest()
    {
        var everyone = P("MAX_ROWS", limit: 1000);
        var admins = P("MAX_ROWS", role: 1, limit: 100_000);
        Assert.Equal(100_000, ExportPolicyEvaluator.Evaluate([everyone, admins], F(roles: [1])).MaxRows);
        Assert.Equal(1000, ExportPolicyEvaluator.Evaluate([everyone, admins], F(roles: [2])).MaxRows);
        Assert.Equal(500, ExportPolicyEvaluator.Evaluate([P("MAX_ROWS", limit: 2000), P("MAX_ROWS", limit: 500)], F()).MaxRows);
        Assert.Equal(1024, ExportPolicyEvaluator.Evaluate([P("MAX_FILE_SIZE", module: "FINANCE", limit: 1024)], F()).MaxFileSize);
    }

    [Fact]
    public void Requirements_are_cumulative()
    {
        var d = ExportPolicyEvaluator.Evaluate([P("REQUIRE_MFA", tenant: null), P("REQUIRE_APPROVAL", cls: "CONFIDENTIAL"), P("ALLOW", role: 9)],
            F(cls: "CONFIDENTIAL", roles: [9]));
        Assert.True(d.Allowed);
        Assert.NotNull(d.MfaRule);
        Assert.NotNull(d.ApprovalRule);
        Assert.Null(ExportPolicyEvaluator.Evaluate([P("REQUIRE_APPROVAL", cls: "CONFIDENTIAL")], F(cls: "INTERNAL")).ApprovalRule);
    }

    private static ClassificationRuleDto R(string module, string? docType, string cls, long? tenant = 1, bool active = true) =>
        new(Interlocked.Increment(ref _id), tenant, module, docType, cls, null, active, 1, DateTime.UtcNow, null, null, "");

    [Fact]
    public void Classification_order_exact_tenant_then_system_then_module_proposal_then_module_wide_then_internal()
    {
        Assert.Equal("INTERNAL", ExportPolicyEvaluator.Classify([], "FINANCE", "CASH_VOUCHER", null));
        Assert.Equal("CONFIDENTIAL", ExportPolicyEvaluator.Classify([], "FINANCE", "CASH_VOUCHER", "CONFIDENTIAL"));
        Assert.Equal("INTERNAL", ExportPolicyEvaluator.Classify([], "FINANCE", "CASH_VOUCHER", "NOT_A_LEVEL"));
        var moduleWide = R("FINANCE", null, "PUBLIC");
        Assert.Equal("PUBLIC", ExportPolicyEvaluator.Classify([moduleWide], "FINANCE", "CASH_VOUCHER", null));
        Assert.Equal("CONFIDENTIAL", ExportPolicyEvaluator.Classify([moduleWide], "FINANCE", "CASH_VOUCHER", "CONFIDENTIAL"));
        var systemExact = R("FINANCE", "CASH_VOUCHER", "HIGHLY_CONFIDENTIAL", tenant: null);
        Assert.Equal("HIGHLY_CONFIDENTIAL", ExportPolicyEvaluator.Classify([moduleWide, systemExact], "FINANCE", "CASH_VOUCHER", "CONFIDENTIAL"));
        var tenantExact = R("FINANCE", "CASH_VOUCHER", "INTERNAL");
        Assert.Equal("INTERNAL", ExportPolicyEvaluator.Classify([moduleWide, systemExact, tenantExact], "FINANCE", "CASH_VOUCHER", "CONFIDENTIAL"));
        Assert.Equal("HIGHLY_CONFIDENTIAL",
            ExportPolicyEvaluator.Classify([moduleWide, systemExact, tenantExact with { IsActive = false }], "FINANCE", "CASH_VOUCHER", null));
        Assert.Equal("INTERNAL", ExportPolicyEvaluator.Classify([R("BIM", null, "PUBLIC")], "FINANCE", "CASH_VOUCHER", null));
    }

    [Fact]
    public void Csv_of_confidential_data_carries_a_warning()
    {
        Assert.NotNull(ExportPolicyEvaluator.Warning("CSV", "CONFIDENTIAL"));
        Assert.NotNull(ExportPolicyEvaluator.Warning("CSV", "HIGHLY_CONFIDENTIAL"));
        Assert.Null(ExportPolicyEvaluator.Warning("CSV", "INTERNAL"));
        Assert.Null(ExportPolicyEvaluator.Warning("XLSX", "HIGHLY_CONFIDENTIAL"));
    }

    [Fact]
    public void Only_a_second_factor_step_up_counts_as_mfa()
    {
        var now = DateTime.UtcNow;
        SessionStepUp S(string? stepUpMethod, string? mfa, string auth = "PASSWORD", int minutes = 3, long tenant = 1, long user = 2, DateTime? revoked = null) =>
            new(tenant, user, revoked, now.AddMinutes(-10), now.AddMinutes(minutes), stepUpMethod, auth, mfa);
        Assert.True(ExportPolicyEvaluator.HasRecentMfa(S("TOTP", null), 1, 2, now));
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S("PASSWORD", "TOTP"), 1, 2, now)); // a later password step-up replaces the sign-in factor
        Assert.True(ExportPolicyEvaluator.HasRecentMfa(S(null, "TOTP"), 1, 2, now));        // sign-in with a second factor, still fresh
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S(null, null), 1, 2, now));          // password-only sign-in
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S(null, "TRUSTED_DEVICE"), 1, 2, now));
        Assert.True(ExportPolicyEvaluator.HasRecentMfa(S(null, null, auth: "PASSKEY"), 1, 2, now));
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S("TOTP", null, minutes: -1), 1, 2, now)); // expired
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S("TOTP", null, tenant: 9), 1, 2, now));   // someone else's session
        Assert.False(ExportPolicyEvaluator.HasRecentMfa(S("TOTP", null, revoked: now), 1, 2, now));
    }

    [Fact]
    public void Approval_fingerprint_is_bound_to_user_document_format_and_purpose_but_not_the_file_name()
    {
        var r = new ExportRequest("FINANCE", "CASH_VOUCHER", "PDF", "a.pdf", "PC-001", "fin.CashVoucher", 5);
        var fp = ExportPolicyEvaluator.Fingerprint(1, 2, r, "CONFIDENTIAL");
        Assert.Equal(64, fp.Length);
        Assert.Equal(fp, ExportPolicyEvaluator.Fingerprint(1, 2, r with { FileName = "b.pdf" }, "CONFIDENTIAL"));
        Assert.NotEqual(fp, ExportPolicyEvaluator.Fingerprint(1, 3, r, "CONFIDENTIAL"));
        Assert.NotEqual(fp, ExportPolicyEvaluator.Fingerprint(1, 2, r with { Format = "XLSX" }, "CONFIDENTIAL"));
        Assert.NotEqual(fp, ExportPolicyEvaluator.Fingerprint(1, 2, r with { EntityId = 6 }, "CONFIDENTIAL"));
        Assert.NotEqual(fp, ExportPolicyEvaluator.Fingerprint(1, 2, r with { Purpose = "PRINT" }, "CONFIDENTIAL"));
    }

    [Fact]
    public void Sidecars_are_zipped_with_the_file_under_unique_names()
    {
        var main = new ExportFile([1, 2, 3], "text/csv", "DuLieu.csv");
        var zip = ExportSecurityPipeline.Zip(main, [new ExportFile("README"u8.ToArray(), "text/plain", "README.txt"),
            new ExportFile("x"u8.ToArray(), "text/plain", "README.txt")]);
        Assert.Equal("DuLieu.zip", zip.FileName);
        Assert.Equal("application/zip", zip.ContentType);
        using var archive = new ZipArchive(new MemoryStream(zip.Content));
        Assert.Equal(["DuLieu.csv", "README.txt", "README (2).txt"], archive.Entries.Select(e => e.FullName).ToArray());
        using var s = archive.GetEntry("DuLieu.csv")!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        Assert.Equal(new byte[] { 1, 2, 3 }, ms.ToArray());
    }

    [Fact]
    public void Codes_are_upper_case_identifiers()
    {
        Assert.True(ExportPolicyEvaluator.ValidCode("REPORT_STUDIO", 40));
        Assert.False(ExportPolicyEvaluator.ValidCode("report", 40));
        Assert.False(ExportPolicyEvaluator.ValidCode("A", 40));
        Assert.False(ExportPolicyEvaluator.ValidCode("X'; DROP", 40));
        Assert.False(ExportPolicyEvaluator.ValidCode(new string('A', 41), 40));
    }
}
