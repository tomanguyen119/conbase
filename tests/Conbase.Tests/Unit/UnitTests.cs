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
