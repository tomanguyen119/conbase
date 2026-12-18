using System.Net;
using Conbase.Application.Workflow;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Assignee pickers: internal staff of the company (the caller included); portal accounts cannot list staff.</summary>
[Collection("api")]
public class StaffLookupTests(ConbaseFactory f)
{
    [Fact]
    public async Task Staff_lookup_lists_internal_colleagues_and_refuses_portal_accounts()
    {
        var admin = await f.LoginAsync();
        var all = await admin.OkAsync(admin.GetAsync<List<UserPick>>("/api/lookups/staff?search=admin"));
        Assert.Contains(all, u => u.UserName == "admin");      // unlike delegate candidates, the caller can be picked

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<List<UserPick>>($"/api/lookups/staff?search={new string('a', 101)}")).Status);

        var (approved, portal) = await Commercial.SupplierAsync(f, admin, "NCC tra cứu nhân viên");
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync<List<UserPick>>("/api/lookups/staff")).Status);
        // a portal account is never offered as an assignee
        Assert.DoesNotContain(await admin.OkAsync(admin.GetAsync<List<UserPick>>($"/api/lookups/staff?search={approved.PortalUserName}")),
            u => u.UserName == approved.PortalUserName);
    }
}
