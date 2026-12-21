using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.CustomFields;
using Conbase.Domain;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Đợt 7 – trường tùy biến (docs/conbase-audit/07_GROUP_CONSOLIDATION.md §2): typed storage, server-side validation, permissions, tenant isolation.</summary>
[Collection("api")]
public class CustomFieldTests(ConbaseFactory f)
{
    private const string Defs = "/api/custom-fields/definitions";

    private static Task<CustomFieldDefinitionDto> DefineAsync(ApiClient api, string entityType, string code, string dataType, bool required = false,
        string? lookupTypeCode = null, int? maxLength = null, int sortOrder = 0) =>
        api.OkAsync(api.PostAsync<CustomFieldDefinitionDto>(Defs, new
        {
            entityType, fieldCode = code, label = "Trường " + code, dataType, isRequired = required, lookupTypeCode, maxLength, sortOrder,
        }));

    private static string Values(string entityType, long id) => $"/api/custom-fields/values/{entityType}/{id}";

    [Fact]
    public async Task Definitions_are_validated_and_values_are_stored_typed_with_required_fields_checked_on_save()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);

        // ---- definitions: whitelist of document types, code format, type rules, unique code
        async Task<HttpStatusCode> Bad(object body) => (await admin.PostAsync<CustomFieldDefinitionDto>(Defs, body)).Status;
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "STOCK_DOCUMENT", fieldCode = "A", label = "A", dataType = "TEXT" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "1A", label = "A", dataType = "TEXT" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "A", label = "A", dataType = "JSON" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "A", label = "A", dataType = "LOOKUP" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "A", label = "A", dataType = "NUMBER", maxLength = 10 }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "A", label = "A", dataType = "TEXT", lookupTypeCode = "PROJECT_TYPE" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Bad(new { entityType = "PROJECT", fieldCode = "A", label = "", dataType = "TEXT" }));

        var permit = await DefineAsync(admin, "project", "permit_no", "TEXT", maxLength: 20, sortOrder: 1);
        Assert.Equal(("PROJECT", "PERMIT_NO", (int?)20), (permit.EntityType, permit.FieldCode, permit.MaxLength));
        Assert.Equal("CUSTOM_FIELD_CODE_EXISTS", (await admin.PostAsync<CustomFieldDefinitionDto>(Defs,
            new { entityType = "PROJECT", fieldCode = "PERMIT_NO", label = "Lặp", dataType = "TEXT" })).Error!.Code);
        var area = await DefineAsync(admin, "PROJECT", "SITE_AREA", "NUMBER", sortOrder: 2);
        var handover = await DefineAsync(admin, "PROJECT", "HANDOVER", "DATE", sortOrder: 3);
        var green = await DefineAsync(admin, "PROJECT", "GREEN", "BOOL", sortOrder: 4);
        var kind = await DefineAsync(admin, "PROJECT", "KIND", "LOOKUP", lookupTypeCode: "PROJECT_TYPE", sortOrder: 5);
        Assert.Equal("PROJECT_TYPE", kind.LookupTypeCode);
        var options = await admin.OkAsync(admin.GetAsync<List<CustomFieldLookupValue>>($"{Defs}/{kind.Id}/options"));
        var civil = options.Single(o => o.ValueCode == "CIVIL").Id;
        await using var db = f.OpenDb();
        var otherTypeValue = await db.ExecuteScalarAsync<long>(
            "SELECT TOP 1 v.Id FROM core.LookupValue v JOIN core.LookupType t ON t.Id = v.LookupTypeId WHERE t.TypeCode = N'TRADE' AND v.TenantId IS NULL");

        // ---- values: each field takes only a value of its own type, within its limits
        async Task<Dictionary<string, string[]>> Refused(params object[] values)
        {
            var r = await admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id), new { values });
            Assert.Equal(HttpStatusCode.BadRequest, r.Status);
            return r.Error!.Details!;
        }
        Assert.True((await Refused(new { fieldCode = "SITE_AREA", text = "100" })).ContainsKey("SITE_AREA"));
        Assert.True((await Refused(new { fieldCode = "SITE_AREA", number = 1.23456m })).ContainsKey("SITE_AREA"));
        Assert.True((await Refused(new { fieldCode = "PERMIT_NO", text = new string('x', 21) })).ContainsKey("PERMIT_NO"));
        Assert.True((await Refused(new { fieldCode = "KIND", lookupValueId = otherTypeValue })).ContainsKey("KIND"));
        Assert.True((await Refused(new { fieldCode = "NOPE", text = "x" })).ContainsKey("NOPE"));
        Assert.True((await Refused(new { fieldCode = "GREEN", @bool = true }, new { fieldCode = "GREEN", @bool = false })).ContainsKey("GREEN"));

        var saved = await admin.OkAsync(admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id), new
        {
            values = new object[]
            {
                new { fieldCode = "permit_no", text = "  GP-123/2026 " }, new { fieldCode = "SITE_AREA", number = 1234.5m },
                new { fieldCode = "HANDOVER", date = "2026-11-30" }, new { fieldCode = "GREEN", @bool = true }, new { fieldCode = "KIND", lookupValueId = civil },
            },
        }));
        Assert.Equal(["PERMIT_NO", "SITE_AREA", "HANDOVER", "GREEN", "KIND"], saved.Select(v => v.FieldCode));
        Assert.Equal("GP-123/2026", saved[0].Text);
        Assert.Equal(1234.5m, saved[1].Number);
        Assert.Equal(new DateOnly(2026, 11, 30), saved[2].Date);
        Assert.True(saved[3].Bool);
        Assert.Equal((civil, "Dân dụng"), (saved[4].LookupValueId!.Value, saved[4].LookupValueName));
        // stored in the typed columns – nothing to parse in SQL
        var row = await db.QuerySingleAsync<(string? T, decimal? N, DateTime? D, bool? B, long? L)>(
            "SELECT ValueText, ValueNumber, ValueDate, ValueBool, ValueLookupId FROM core.CustomFieldValue WHERE DefinitionId = @Id", new { area.Id });
        Assert.Equal((null, 1234.5m, null, null, null), row);

        // ---- required: a field made required afterwards does not lock the document; it is checked the next time its values are saved
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        await admin.OkAsync(admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", other.Id), new { values = new[] { new { fieldCode = "SITE_AREA", number = 10m } } }));
        var required = await admin.OkAsync(admin.PutAsync<CustomFieldDefinitionDto>($"{Defs}/{permit.Id}", new { label = "Số giấy phép xây dựng", isRequired = true, maxLength = 20, sortOrder = 1, isActive = true }));
        Assert.True(required.IsRequired);
        Assert.NotNull(required.RequiredSince);
        Assert.Equal(10m, (await admin.OkAsync(admin.GetAsync<List<CustomFieldValueDto>>(Values("PROJECT", other.Id)))).Single(v => v.FieldCode == "SITE_AREA").Number);
        var missing = await admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", other.Id), new { values = new[] { new { fieldCode = "SITE_AREA", number = 11m } } });
        Assert.Equal(HttpStatusCode.BadRequest, missing.Status);
        Assert.Contains("PERMIT_NO", missing.Error!.Details!.Keys);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id),
            new { values = new[] { new { fieldCode = "PERMIT_NO", text = " " } } })).Status); // clearing a required value
        await admin.OkAsync(admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", other.Id), new
        {
            values = new object[] { new { fieldCode = "SITE_AREA", number = 11m }, new { fieldCode = "PERMIT_NO", text = "GP-9" } },
        }));
        // the project's own update is not blocked by custom fields (separate save)
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldDefinition WHERE TenantId = @tenantId AND IsRequired = 1", new { tenantId }));

        // ---- a used definition is never deleted, only deactivated (its values stay readable); an unused one can be deleted
        Assert.Equal("CUSTOM_FIELD_IN_USE", (await admin.DeleteAsync<bool>($"{Defs}/{area.Id}")).Error!.Code);
        await admin.OkAsync(admin.PutAsync<CustomFieldDefinitionDto>($"{Defs}/{area.Id}", new { label = area.Label, isRequired = false, maxLength = (int?)null, sortOrder = 2, isActive = false }));
        var afterDeactivate = await admin.OkAsync(admin.GetAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id)));
        Assert.False(afterDeactivate.Single(v => v.FieldCode == "SITE_AREA").IsActive);
        Assert.True((await Refused(new { fieldCode = "SITE_AREA", number = 1m })).ContainsKey("SITE_AREA")); // inactive: no new values
        var unused = await DefineAsync(admin, "CONTRACT", "UNUSED", "TEXT");
        await admin.OkAsync(admin.DeleteAsync<bool>($"{Defs}/{unused.Id}"));
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.CustomFieldDefinition WHERE Id = @Id", new { unused.Id }));
        Assert.Equal(5, (await admin.OkAsync(admin.GetAsync<List<CustomFieldDefinitionDto>>($"{Defs}?entityType=PROJECT&includeInactive=true"))).Count);
        Assert.Equal(4, (await admin.OkAsync(admin.GetAsync<List<CustomFieldDefinitionDto>>($"{Defs}?entityType=PROJECT"))).Count);
    }

    [Fact]
    public async Task Values_follow_the_source_document_permission_company_and_tenant()
    {
        var (admin, tenant, _) = await IdentityKit.NewTenantAsync(f);
        var a = await TestData.CompanyIdAsync(admin);
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        await DefineAsync(admin, "PROJECT", "PERMIT_NO", "TEXT");
        await DefineAsync(admin, "PARTNER", "RATING", "NUMBER");
        await admin.OkAsync(admin.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id), new { values = new[] { new { fieldCode = "PERMIT_NO", text = "GP-1" } } }));

        // a reader of projects (VIEWER) reads the values and the active definitions of projects, but cannot write or manage definitions
        var viewerRole = await TestData.RoleIdAsync(admin, "VIEWER");
        var viewerUser = await TestData.CreateUserAsync(f, admin, "cfv", [("VIEWER", "TENANT", null)], a);
        var viewer = await f.LoginAsync(viewerUser.UserName, TestData.Password, tenant);
        Assert.Equal("GP-1", Assert.Single(await viewer.OkAsync(viewer.GetAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id)))).Text);
        Assert.Single(await viewer.OkAsync(viewer.GetAsync<List<CustomFieldDefinitionDto>>($"{Defs}?entityType=PROJECT")));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id),
            new { values = new[] { new { fieldCode = "PERMIT_NO", text = "GP-2" } } })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync<List<CustomFieldDefinitionDto>>(Defs)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync<CustomFieldDefinitionDto>(Defs,
            new { entityType = "PROJECT", fieldCode = "X", label = "X", dataType = "TEXT" })).Status);
        Assert.NotEqual(0, viewerRole);

        // a project of another company of the same tenant is not found from company A's context
        var b = await admin.OkAsync(admin.PostAsync<CompanyDto>("/api/admin/companies", new { companyCode = TestData.Unique("CF"), companyName = "Công ty B", baseCurrencyCode = "VND" }));
        admin.UseCompany(b.Id);
        var projectB = await TestData.CreateProjectAsync(admin, investor.Id);
        admin.UseCompany(a);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<List<CustomFieldValueDto>>(Values("PROJECT", projectB.Id))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<List<CustomFieldValueDto>>(Values("STOCK_DOCUMENT", project.Id))).Status);

        // partners (tenant-wide documents) take values too
        await admin.OkAsync(admin.PutAsync<List<CustomFieldValueDto>>(Values("PARTNER", investor.Id), new { values = new[] { new { fieldCode = "RATING", number = 4.5m } } }));

        // another tenant sees none of it: definitions, values, or the definition by id
        var (other, _, _) = await IdentityKit.NewTenantAsync(f);
        Assert.Empty(await other.OkAsync(other.GetAsync<List<CustomFieldDefinitionDto>>(Defs)));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync<List<CustomFieldValueDto>>(Values("PROJECT", project.Id))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync<List<CustomFieldValueDto>>(Values("PARTNER", investor.Id))).Status);
        var defId = (await admin.OkAsync(admin.GetAsync<List<CustomFieldDefinitionDto>>(Defs))).First().Id;
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsync<CustomFieldDefinitionDto>($"{Defs}/{defId}",
            new { label = "Chiếm", isRequired = false, maxLength = (int?)null, sortOrder = 0, isActive = false })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync<bool>($"{Defs}/{defId}")).Status);
        // the other tenant may use the same codes for its own fields
        await DefineAsync(other, "PROJECT", "PERMIT_NO", "TEXT");
        Assert.Equal(Permissions.Project.Update, CustomFieldCatalog.Find("project")!.WritePermission);
    }
}
