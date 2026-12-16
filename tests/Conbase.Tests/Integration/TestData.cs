using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Application.Projects;
using Conbase.Tests.Infrastructure;

namespace Conbase.Tests.Integration;

public static class TestData
{
    public const string Password = "User#Pass12345";
    private static int _seq;
    public static string Unique(string prefix) => $"{prefix}{Interlocked.Increment(ref _seq)}{Guid.NewGuid().ToString("N")[..6]}".ToUpperInvariant();

    public static async Task<long> CompanyIdAsync(ApiClient admin) =>
        (await admin.OkAsync(admin.GetAsync<Conbase.Application.Auth.MeResponse>("/api/auth/me"))).Companies[0].Id;

    public static async Task<long> RoleIdAsync(ApiClient admin, string code) =>
        (await admin.OkAsync(admin.GetAsync<List<RoleDto>>("/api/admin/roles"))).Single(r => r.RoleCode == code).Id;

    public static async Task<UserDetail> CreateUserAsync(ConbaseFactory f, ApiClient admin, string prefix, (string Role, string Scope, long? ProjectId)[] roles,
        long? inCompanyId = null)
    {
        var companyId = inCompanyId ?? await CompanyIdAsync(admin);
        var name = Unique(prefix).ToLowerInvariant();
        var user = await admin.OkAsync(admin.PostAsync<UserDetail>("/api/admin/users", new
        {
            userName = name, fullName = "User " + name, email = name + "@t1.test", password = Password, userType = "INTERNAL", companyIds = new[] { companyId },
        }));
        // Admin-created accounts must change their password at first login (enforced by the API); tests skip that step.
        using (var db = f.OpenDb())
            await Dapper.SqlMapper.ExecuteAsync(db, "UPDATE core.AppUser SET MustChangePassword = 0 WHERE Id = @Id", new { user.Id });
        foreach (var (role, scope, projectId) in roles)
        {
            await admin.OkAsync(admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{user.Id}/roles", new
            {
                roleId = await RoleIdAsync(admin, role), scopeType = scope,
                companyId = scope == "COMPANY" ? companyId : (long?)null, projectId,
            }));
        }
        return user;
    }

    public static Task<PartnerDetail> CreateInvestorAsync(ApiClient admin, string? taxCode = null) =>
        admin.OkAsync(admin.PostAsync<PartnerDetail>("/api/partners", new
        {
            partnerName = "Chủ đầu tư " + Unique("I"), partnerType = "ORGANIZATION", taxCode, isInvestor = true, isCustomer = true, status = "ACTIVE",
        }));

    public static async Task<ProjectDetail> CreateProjectAsync(ApiClient api, long investorId, long? pmUserId = null, bool complete = true) =>
        await api.OkAsync(api.PostAsync<ProjectDetail>("/api/projects", new
        {
            projectName = "Dự án " + Unique("P"), investorPartnerId = investorId, contractValue = 12_500_000_000m, budgetAmount = 11_000_000_000m,
            currencyCode = "VND", startDate = complete ? "2026-01-01" : null, plannedEndDate = complete ? "2026-12-31" : null, projectManagerUserId = pmUserId,
            location = "TP. Hồ Chí Minh",
        }));
}
