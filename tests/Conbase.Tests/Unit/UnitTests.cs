using System.Text.RegularExpressions;
using Conbase.Application.Auth;
using Conbase.Domain;
using Conbase.Infrastructure.Security;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

public class PasswordHasherTests
{
    private readonly Pbkdf2PasswordHasher _hasher = new();

    [Fact]
    public void Hash_then_verify_roundtrips_and_salts_are_unique()
    {
        var h1 = _hasher.Hash("Secret#12345");
        var h2 = _hasher.Hash("Secret#12345");
        Assert.NotEqual(h1, h2);
        Assert.True(_hasher.Verify("Secret#12345", h1));
        Assert.False(_hasher.Verify("secret#12345", h1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("PBKDF2$SHA256$abc$xx$yy")]
    [InlineData("PBKDF2$SHA256$1000$%%%$%%%")]
    public void Verify_rejects_malformed_hashes(string stored) => Assert.False(_hasher.Verify("x", stored));
}

public class PasswordPolicyTests
{
    [Theory]
    [InlineData("Short1!")]
    [InlineData("alllowercase1!")]
    [InlineData("ALLUPPERCASE1!")]
    [InlineData("NoDigitsHere!!")]
    [InlineData("NoSpecial12345")]
    public void Weak_passwords_are_rejected(string pwd) => Assert.Throws<ValidationException>(() => PasswordPolicy.Validate(pwd));

    [Fact]
    public void Strong_password_is_accepted() => PasswordPolicy.Validate("Good#Passw0rd");
}

public class ProjectStatusTests
{
    [Theory]
    [InlineData("ACTIVE", "ON_HOLD", true)]
    [InlineData("ON_HOLD", "ACTIVE", true)]
    [InlineData("ACTIVE", "COMPLETED", true)]
    [InlineData("COMPLETED", "CLOSED", true)]
    [InlineData("PLANNING", "CANCELLED", true)]
    [InlineData("PLANNING", "ACTIVE", false)] // only via approval workflow
    [InlineData("CLOSED", "ACTIVE", false)]
    [InlineData("COMPLETED", "ACTIVE", false)]
    [InlineData("ACTIVE", "CANCELLED", false)]
    public void Transitions_follow_the_state_machine(string from, string to, bool allowed) =>
        Assert.Equal(allowed, ProjectStatus.CanTransition(from, to));
}

public class ListQueryTests
{
    private static readonly Dictionary<string, string> Whitelist = new() { ["name"] = "p.ProjectName" };

    [Fact]
    public void Sort_uses_whitelist_and_ignores_injection()
    {
        var q = new ListQuery { Sort = "name; DROP TABLE x", Desc = true };
        Assert.Equal("p.Id DESC", q.ResolveSort(Whitelist, "p.Id"));
        q.Sort = "name";
        Assert.Equal("p.ProjectName DESC", q.ResolveSort(Whitelist, "p.Id"));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(3, 3)]
    public void Page_is_clamped(int input, int expected) => Assert.Equal(expected, new ListQuery { Page = input }.Page);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(500, 200)]
    [InlineData(50, 50)]
    public void PageSize_is_clamped(int input, int expected) => Assert.Equal(expected, new ListQuery { PageSize = input }.PageSize);
}

public partial class PermissionCatalogueTests
{
    [GeneratedRegex(@"^[a-z]+\.[a-z]+\.[a-z]+$")] private static partial Regex Format();

    [Fact]
    public void Permission_codes_are_unique_and_well_formed()
    {
        var all = Permissions.All().ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, p => Assert.Matches(Format(), p));
        Assert.Contains(Permissions.Project.View, all);
    }
}

public class TokenServiceTests
{
    [Fact]
    public void Refresh_tokens_are_random_and_hash_deterministically()
    {
        var svc = new TokenService(new JwtOptions { SigningKey = new string('k', 40) }, new SystemClock());
        var (p1, h1) = svc.CreateRefreshToken();
        var (p2, _) = svc.CreateRefreshToken();
        Assert.NotEqual(p1, p2);
        Assert.Equal(h1, svc.HashRefreshToken(p1));
        Assert.True(p1.Length >= 60);
    }

    [Fact]
    public void Short_signing_key_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => new JwtOptions { SigningKey = "short" }.GetKey());
}

public class CommercialRuleTests
{
    [Theory]
    [InlineData("Thép cuộn Ø10 – CB300-V", "thep cuon 10 cb300 v")]
    [InlineData("  ĐÁ 1x2  ", "da 1x2")]
    [InlineData("Xi măng PCB40 (Hà Tiên)", "xi mang pcb40 ha tien")]
    [InlineData(null, "")]
    public void Material_key_ignores_case_accents_and_punctuation(string? input, string expected) =>
        Assert.Equal(expected, MaterialKey.Normalize(input));

    [Fact]
    public void Material_identity_includes_spec_brand_and_unit()
    {
        Assert.Equal(MaterialKey.Build("Thép D10", "CB300-V", null, 5), MaterialKey.Build("THEP d10", "cb300 v", null, 5));
        Assert.NotEqual(MaterialKey.Build("Thép D10", "CB300-V", null, 5), MaterialKey.Build("Thép D10", "CB300-V", null, 6));
        Assert.NotEqual(MaterialKey.Build("Thép D10", "CB300-V", 1, 5), MaterialKey.Build("Thép D10", "CB300-V", 2, 5));
        Assert.Equal(MaterialKey.MaxLength, MaterialKey.Build(new string('a', 600), null, null, 1).Length);
        Assert.True(8 + 2 * MaterialKey.MaxLength <= 900);   // unique index TenantId + key within the SQL Server 2014 limit (V101)
    }

    [Theory]
    [InlineData("UNSPSC", "30111601", true)]
    [InlineData("UNSPSC", "3011160", false)]
    [InlineData("UNSPSC", "THEP-00001", false)]
    [InlineData("MASTERFORMAT", "03 21 00", true)]
    [InlineData("MASTERFORMAT", "03 21 00.13", true)]
    [InlineData("MASTERFORMAT", "032100", false)]
    [InlineData("OMNICLASS", "23-13 35 11", true)]
    [InlineData("OMNICLASS", "23.13.35", false)]
    [InlineData("UNICLASS", "Pr_20_85_08_82", true)]
    [InlineData("UNICLASS", "PR-20-85", false)]
    public void International_codes_must_match_the_published_structure(string system, string code, bool ok) =>
        Assert.Equal(ok, ClassificationFormats.Check(system, code).Ok);

    [Fact]
    public void Estimate_total_applies_overhead_then_profit_then_vat()
    {
        // 1 000 000 direct, 10% OH → 1 100 000, 5% profit → 1 155 000, 8% VAT → 1 247 400
        Assert.Equal(1_247_400m, Conbase.Application.Estimates.EstimateService.EstimateTotal(1_000_000m, 10m, 5m, 8m));
        Assert.Equal(0m, Conbase.Application.Estimates.EstimateService.EstimateTotal(0m, 10m, 5m, 8m));
    }
}
