using System.Net;
using Conbase.Application.Admin;
using Conbase.Application.Estimates;
using Conbase.Application.Materials;
using Conbase.Application.Projects;
using Conbase.Application.Rfqs;
using Conbase.Application.Sales;
using Conbase.Application.Vendors;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>Shared builders for phase-2 scenarios (all through the public HTTP API).</summary>
internal static class Commercial
{
    public static async Task<MaterialCatalog> CatalogAsync(ApiClient api) => await api.OkAsync(api.GetAsync<MaterialCatalog>("/api/materials/catalog"));

    public static async Task<CategoryDto> CategoryAsync(ApiClient admin) =>
        await admin.OkAsync(admin.PostAsync<CategoryDto>("/api/materials/categories", new { categoryCode = TestData.Unique("C"), categoryName = "Thép xây dựng", sortOrder = 1 }));

    public static async Task<MaterialDetail> ActiveMaterialAsync(ApiClient admin, string name, string uomCode = "KG")
    {
        var cat = await CategoryAsync(admin);
        var uom = (await CatalogAsync(admin)).Uoms.Single(u => u.UomCode == uomCode);
        var m = await admin.OkAsync(admin.PostAsync<MaterialDetail>("/api/materials", new
        {
            materialName = name + " " + TestData.Unique("M"), categoryId = cat.Id, baseUomId = uom.Id, specification = "CB300-V",
        }));
        return await admin.OkAsync(admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/status", new { status = "ACTIVE" }));
    }

    /// <summary>Public self-registration → approval with a portal account → first login with the forced password change.</summary>
    public static async Task<(ApproveRegistrationResult Approved, ApiClient Portal)> SupplierAsync(ConbaseFactory f, ApiClient admin, string name, string vendorType = "SUPPLIER")
    {
        var anon = new ApiClient(f.CreateClient());
        var tax = "0" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        await anon.OkAsync(anon.PostAsync<VendorRegistrationReceipt>("/api/public/vendor-registrations", new
        {
            tenantCode = "T1", companyName = name, taxCode = tax, email = $"{tax}@ncc.test", vendorType, phone = "0900000000",
        }));
        var regs = await admin.OkAsync(admin.GetAsync<PagedResult<VendorRegistrationDto>>($"/api/vendors/registrations?search={tax}"));
        var reg = Assert.Single(regs.Items);
        var approved = await admin.OkAsync(admin.PostAsync<ApproveRegistrationResult>($"/api/vendors/registrations/{reg.Id}/approve", new { createPortalUser = true }));
        Assert.NotNull(approved.TemporaryPassword);

        var portal = await f.LoginAsync(approved.PortalUserName!, approved.TemporaryPassword!);
        var blocked = await portal.GetAsync<object>("/api/portal/rfqs");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);
        Assert.Equal("PASSWORD_CHANGE_REQUIRED", blocked.Error!.Code);
        await portal.OkAsync(portal.PostAsync<object>("/api/auth/change-password", new { currentPassword = approved.TemporaryPassword, newPassword = TestData.Password }));
        portal = await f.LoginAsync(approved.PortalUserName!, TestData.Password);
        return (approved, portal);
    }

    public static async Task<ApiClient> DirectorAsync(ConbaseFactory f, ApiClient admin)
    {
        var dir = await TestData.CreateUserAsync(f, admin, "dir", [("DIRECTOR", "TENANT", null)]);
        return await f.LoginAsync(dir.UserName, TestData.Password);
    }

    public static async Task<InstanceDetail> ApproveAsync(ApiClient approver, long instanceId)
    {
        var tasks = await approver.OkAsync(approver.GetAsync<PagedResult<TaskListItem>>("/api/workflow/tasks?pageSize=200"));
        var task = Assert.Single(tasks.Items, t => t.InstanceId == instanceId);
        return await approver.OkAsync(approver.PostAsync<InstanceDetail>($"/api/workflow/tasks/{task.TaskId}/act", new { action = "APPROVE", comment = "Đồng ý" }));
    }

    public static object Quote(RfqDetail rfq, decimal unitPrice, decimal shippingCost = 1_000_000m, decimal otherCost = 0m, decimal discountAmount = 0m,
        decimal vatRate = 10m) => new
    {
        validUntil = "2027-12-31", deliveryDays = 7, paymentTerms = "30 ngày", warrantyMonths = 12, shippingCost, otherCost, discountAmount,
        lines = rfq.Lines.Select(l => new { rfqLineId = l.Id, unitPrice, vatRate, brandOffered = "Hòa Phát", origin = "Việt Nam" }).ToArray(),
    };
}

[Collection("api")]
public class MaterialTests(ConbaseFactory f)
{
    [Fact]
    public async Task Duplicate_material_is_detected_after_normalisation_and_codes_are_sequential()
    {
        var admin = await f.LoginAsync();
        var cat = await Commercial.CategoryAsync(admin);
        var kg = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "KG");
        var first = await admin.OkAsync(admin.PostAsync<MaterialDetail>("/api/materials", new
        {
            materialName = "Thép cuộn D10 " + cat.CategoryCode, categoryId = cat.Id, baseUomId = kg.Id, specification = "CB300-V",
        }));
        Assert.Equal($"{cat.CategoryCode}-00001", first.MaterialCode);
        Assert.Equal("DRAFT", first.Status);

        // same identity written differently (case, accents, punctuation)
        var dup = await admin.PostAsync<MaterialDetail>("/api/materials", new
        {
            materialName = "THEP CUON  d10 " + cat.CategoryCode.ToLowerInvariant(), categoryId = cat.Id, baseUomId = kg.Id, specification = "cb300 v",
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.Status);
        Assert.Equal("DUPLICATE_MATERIAL", dup.Error!.Code);

        var hints = await admin.OkAsync(admin.GetAsync<List<DuplicateCandidate>>($"/api/materials/duplicates?name=Thép cuộn D10 {cat.CategoryCode}&baseUomId={kg.Id}"));
        Assert.Contains(hints, h => h.Id == first.Id);

        var second = await admin.OkAsync(admin.PostAsync<MaterialDetail>("/api/materials", new
        {
            materialName = "Thép cuộn D12 " + cat.CategoryCode, categoryId = cat.Id, baseUomId = kg.Id, specification = "CB300-V",
        }));
        Assert.Equal($"{cat.CategoryCode}-00002", second.MaterialCode);
    }

    [Fact]
    public async Task International_codes_need_a_system_a_valid_format_and_four_eyes_verification()
    {
        var admin = await f.LoginAsync();
        var m = await Commercial.ActiveMaterialAsync(admin, "Xi măng PCB40", "BAO");
        var systems = (await Commercial.CatalogAsync(admin)).ClassificationSystems;
        var unspsc = systems.Single(s => s.SystemCode == "UNSPSC");

        var noSystem = await admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/codes", new { codeType = "INTERNATIONAL", code = "30111601" });
        Assert.Equal(HttpStatusCode.BadRequest, noSystem.Status);
        var internalCode = await admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/codes",
            new { codeType = "INTERNATIONAL", code = m.MaterialCode, classificationSystemId = unspsc.Id });
        Assert.Equal(HttpStatusCode.BadRequest, internalCode.Status); // an internal code can never pass as UNSPSC

        var mapped = await admin.OkAsync(admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/codes",
            new { codeType = "INTERNATIONAL", code = "30111601", classificationSystemId = unspsc.Id }));
        var code = Assert.Single(mapped.Codes, c => c.CodeType == "INTERNATIONAL");
        Assert.False(code.IsVerified);

        var self = await admin.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/codes/{code.Id}/verify", null);
        Assert.Equal(HttpStatusCode.Forbidden, self.Status);

        var director = await Commercial.DirectorAsync(f, admin);
        var verified = await director.OkAsync(director.PostAsync<MaterialDetail>($"/api/materials/{m.Id}/codes/{code.Id}/verify", null));
        Assert.True(verified.Codes.Single(c => c.Id == code.Id).IsVerified);

        var withVerified = await admin.OkAsync(admin.GetAsync<PagedResult<MaterialListItem>>($"/api/materials?hasVerifiedCode=true&search={m.MaterialCode}"));
        Assert.Contains(withVerified.Items, x => x.Id == m.Id && x.VerifiedCodes == 1);
    }

    [Fact]
    public async Task Only_unused_drafts_can_be_deleted_and_viewers_cannot_write()
    {
        var admin = await f.LoginAsync();
        var cat = await Commercial.CategoryAsync(admin);
        var uom = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        var draft = await admin.OkAsync(admin.PostAsync<MaterialDetail>("/api/materials", new { materialName = "Cát vàng " + cat.CategoryCode, categoryId = cat.Id, baseUomId = uom.Id }));
        await admin.OkAsync(admin.DeleteAsync<bool>($"/api/materials/{draft.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync<MaterialDetail>($"/api/materials/{draft.Id}")).Status);

        var active = await Commercial.ActiveMaterialAsync(admin, "Đá 1x2", "M3");
        var del = await admin.DeleteAsync<bool>($"/api/materials/{active.Id}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, del.Status);

        var viewer = await TestData.CreateUserAsync(f, admin, "mview", [("VIEWER", "COMPANY", null)]);
        var api = await f.LoginAsync(viewer.UserName, TestData.Password);
        await api.OkAsync(api.GetAsync<PagedResult<MaterialListItem>>("/api/materials"));
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsync<MaterialDetail>("/api/materials", new { materialName = "x", categoryId = cat.Id, baseUomId = uom.Id })).Status);
    }
}

[Collection("api")]
public class SupplierPortalAndSealedRfqTests(ConbaseFactory f)
{
    private async Task<(RfqDetail Rfq, ProjectDetail Project, MaterialDetail Material)> OpenRfqAsync(ApiClient admin, params long[] partnerIds)
    {
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var material = await Commercial.ActiveMaterialAsync(admin, "Thép D16");
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>("/api/rfqs", new
        {
            projectId = project.Id, title = "Thép cho móng", rfqType = "MATERIAL", deadlineAt = DateTime.UtcNow.AddDays(3), currencyCode = "VND",
            deliveryLocation = "Công trường", lines = new[] { new { materialId = material.Id, quantity = 12_000m } },
        }));
        Assert.Equal("DRAFT", rfq.Status);
        await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/invitations", new { partnerIds }));
        rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/issue", null));
        Assert.Equal("OPEN", rfq.Status);
        return (rfq, project, material);
    }

    [Fact]
    public async Task Supplier_never_sees_competitor_quotations_and_prices_stay_sealed_until_opened()
    {
        var admin = await f.LoginAsync();
        var (a, portalA) = await Commercial.SupplierAsync(f, admin, "Công ty Thép An Phát");
        var (b, portalB) = await Commercial.SupplierAsync(f, admin, "Công ty Thép Bình Minh");
        var (rfq, _, material) = await OpenRfqAsync(admin, a.PartnerId, b.PartnerId);

        // both vendors see the invitation in their portal
        Assert.Contains((await portalA.OkAsync(portalA.GetAsync<PagedResult<PortalRfqListItem>>("/api/portal/rfqs"))).Items, x => x.Id == rfq.Id && x.CanSubmit);
        await portalA.OkAsync(portalA.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 17_777m)));
        var revised = await portalA.OkAsync(portalA.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 16_555m)));
        Assert.Equal(2, revised.MyQuotations.Count);
        Assert.Equal("SUPERSEDED", revised.MyQuotations.Single(q => q.RevisionNo == 1).Status);
        await portalB.OkAsync(portalB.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 15_999m)));

        // supplier B: only its own quotation, never A's prices – whatever endpoint it tries
        var seenByB = await portalB.GetAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}");
        Assert.Equal(HttpStatusCode.OK, seenByB.Status);
        Assert.All(seenByB.Data!.MyQuotations, q => Assert.Equal(15_999m, q.Lines.Single().UnitPrice));
        Assert.DoesNotContain("16555", seenByB.Body);
        Assert.DoesNotContain("17777", seenByB.Body);
        Assert.DoesNotContain("An Phát", seenByB.Body);
        Assert.Equal(HttpStatusCode.Forbidden, (await portalB.GetAsync<RfqDetail>($"/api/rfqs/{rfq.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await portalB.GetAsync<ComparisonDto>($"/api/rfqs/{rfq.Id}/comparison")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await portalB.GetAsync<object>("/api/rfqs")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await portalB.GetAsync<object>($"/api/materials/{material.Id}/prices")).Status);

        // a vendor that was not invited gets 404 (no existence leak)
        var (_, portalC) = await Commercial.SupplierAsync(f, admin, "Công ty Thép Cửu Long");
        Assert.Equal(HttpStatusCode.NotFound, (await portalC.GetAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await portalC.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 1m))).Status);

        // internal users cannot see amounts while sealed either
        var sealedView = await admin.OkAsync(admin.GetAsync<RfqDetail>($"/api/rfqs/{rfq.Id}"));
        Assert.False(sealedView.PricesVisible);
        Assert.Equal(2, sealedView.Quotations.Count);
        Assert.All(sealedView.Quotations, q => Assert.Null(q.TotalAmount));
        var early = await admin.GetAsync<ComparisonDto>($"/api/rfqs/{rfq.Id}/comparison");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.Status);
        Assert.Equal("RFQ_SEALED", early.Error!.Code);
        var director = await Commercial.DirectorAsync(f, admin);
        Assert.Equal("RFQ_NOT_CLOSED", (await director.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null)).Error!.Code);

        // everyone answered → can close before the deadline; late submissions are refused
        await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/close", null));
        var late = await portalA.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 1m));
        Assert.Equal("RFQ_DEADLINE_PASSED", late.Error!.Code);

        // four-eyes on price disclosure: the RFQ's author cannot unseal it, even holding the permission
        var self = await admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, self.Status);
        Assert.Equal("RFQ_OPEN_SAME_USER", self.Error!.Code);
        var opened = await director.OkAsync(director.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null));
        Assert.True(opened.PricesVisible);
        var cmp = await admin.OkAsync(admin.GetAsync<ComparisonDto>($"/api/rfqs/{rfq.Id}/comparison"));
        var lowest = Assert.Single(cmp.Suppliers, s => s.IsLowestTotal);
        Assert.Equal(b.PartnerId, lowest.PartnerId);
        Assert.Equal(100m, lowest.PriceScore);
        Assert.Equal(16_555m, cmp.Lines.Single().Cells.Single(c => c.QuotationId == cmp.Suppliers.Single(s => s.PartnerId == a.PartnerId).QuotationId).UnitPrice);

        // award → QUOTE_AWARD workflow → approved by someone else → price history + vendor-specific result
        var proposed = await admin.OkAsync(admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/award", new { quotationId = lowest.QuotationId, reason = "Giá thấp nhất, đủ năng lực" }));
        var award = Assert.Single(proposed.Awards);
        Assert.Equal("PENDING_APPROVAL", award.Status);
        Assert.Equal("AWARD_EXISTS", (await admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/award", new { quotationId = lowest.QuotationId })).Error!.Code);
        await Commercial.ApproveAsync(director, award.WorkflowInstanceId!.Value);

        var awarded = await admin.OkAsync(admin.GetAsync<RfqDetail>($"/api/rfqs/{rfq.Id}"));
        Assert.Equal("AWARDED", awarded.Status);
        Assert.Equal("APPROVED", awarded.Awards.Single().Status);
        var prices = await admin.OkAsync(admin.GetAsync<List<PriceDto>>($"/api/materials/{material.Id}/prices"));
        Assert.Contains(prices, p => p.UnitPrice == 15_999m && p.SourceType == "QUOTATION" && p.PartnerId == b.PartnerId);
        Assert.Equal("SELECTED", (await portalB.OkAsync(portalB.GetAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}"))).Result);
        var resultA = await portalA.GetAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}");
        Assert.Equal("NOT_SELECTED", resultA.Data!.Result);
        Assert.DoesNotContain("15999", resultA.Body);
    }

    [Fact]
    public async Task Deadline_is_enforced_on_the_server_and_unsealing_needs_its_own_permission()
    {
        var admin = await f.LoginAsync();
        var (a, portalA) = await Commercial.SupplierAsync(f, admin, "NCC Hạn Chót");
        var (rfq, project, _) = await OpenRfqAsync(admin, a.PartnerId);
        using (var db = f.OpenDb())
            await db.ExecuteAsync("UPDATE pur.Rfq SET DeadlineAt = DATEADD(minute, -1, sysutcdatetime()) WHERE Id = @Id", new { rfq.Id });

        var late = await portalA.PostAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}/quotations", Commercial.Quote(rfq, 1000m));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, late.Status);
        Assert.False((await portalA.OkAsync(portalA.GetAsync<PortalRfqDetail>($"/api/portal/rfqs/{rfq.Id}"))).CanSubmit);

        // procurement staff can run the RFQ but not unseal it
        var buyer = await TestData.CreateUserAsync(f, admin, "buyer", [("PROCUREMENT", "COMPANY", null)]);
        var buyerApi = await f.LoginAsync(buyer.UserName, TestData.Password);
        await buyerApi.OkAsync(buyerApi.GetAsync<RfqDetail>($"/api/rfqs/{rfq.Id}"));
        Assert.Equal(HttpStatusCode.Forbidden, (await buyerApi.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null)).Status);
        var director = await Commercial.DirectorAsync(f, admin);
        var opened = await director.OkAsync(director.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/open", null)); // closes automatically after the deadline
        Assert.Equal("OPENED", opened.Status);
        Assert.Equal(project.Id, opened.ProjectId);
    }

    [Fact]
    public async Task Portal_is_closed_to_internal_users_and_vendors_cannot_receive_internal_roles()
    {
        var admin = await f.LoginAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync<object>("/api/portal/rfqs")).Status);
        var (a, _) = await Commercial.SupplierAsync(f, admin, "NCC Không Vai Trò");
        var role = await admin.PostAsync<RoleAssignmentDto>($"/api/admin/users/{a.PortalUserId}/roles", new
        {
            roleId = await TestData.RoleIdAsync(admin, "DIRECTOR"), scopeType = "TENANT",
        });
        Assert.Equal("EXTERNAL_USER_ROLE", role.Error!.Code);

        // a vendor that was suspended cannot be invited
        await admin.OkAsync(admin.PostAsync<VendorDetail>($"/api/vendors/{a.PartnerId}/approval", new { status = "SUSPENDED", note = "Giao hàng trễ" }));
        var investor = await TestData.CreateInvestorAsync(admin);
        var project = await TestData.CreateProjectAsync(admin, investor.Id);
        var material = await Commercial.ActiveMaterialAsync(admin, "Gạch ống");
        var rfq = await admin.OkAsync(admin.PostAsync<RfqDetail>("/api/rfqs", new
        {
            projectId = project.Id, title = "Gạch", rfqType = "MATERIAL", deadlineAt = DateTime.UtcNow.AddDays(2), currencyCode = "VND",
            lines = new[] { new { materialId = material.Id, quantity = 1000m } },
        }));
        var invite = await admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/invitations", new { partnerIds = new[] { a.PartnerId } });
        Assert.Equal("VENDOR_NOT_APPROVED", invite.Error!.Code);
        Assert.Equal("RFQ_NO_INVITATIONS", (await admin.PostAsync<RfqDetail>($"/api/rfqs/{rfq.Id}/issue", null)).Error!.Code);
    }

    [Fact]
    public async Task Vendor_registration_is_validated_and_legal_documents_expire()
    {
        var anon = new ApiClient(f.CreateClient());
        var bad = await anon.PostAsync<VendorRegistrationReceipt>("/api/public/vendor-registrations", new
        {
            tenantCode = "T1", companyName = "X", taxCode = "123", email = "x@y.vn", vendorType = "SUPPLIER",
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.True(bad.Error!.Details!.ContainsKey("taxCode"));

        // PUB-1: an unknown tenant code and a second file for a pending tax code get the same receipt as a new file
        var tax = "0" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        object Reg(string tenant) => new { tenantCode = tenant, companyName = "NCC Liệt Kê", taxCode = tax, email = $"{tax}@ncc.test", vendorType = "SUPPLIER" };
        var first = await anon.OkAsync(anon.PostAsync<VendorRegistrationReceipt>("/api/public/vendor-registrations", Reg("T1")));
        var again = await anon.PostAsync<VendorRegistrationReceipt>("/api/public/vendor-registrations", Reg("T1"));
        var ghost = await anon.PostAsync<VendorRegistrationReceipt>("/api/public/vendor-registrations", Reg("NO-SUCH-TENANT"));
        foreach (var r in new[] { again, ghost })
        {
            Assert.Equal(HttpStatusCode.Created, r.Status);
            Assert.Equal(first.Message, r.Data!.Message);
            Assert.Matches(@"^DK-\d{8}-[0-9A-F]{6}$", r.Data.RegistrationNo);
        }

        var admin = await f.LoginAsync();
        Assert.Single((await admin.OkAsync(admin.GetAsync<PagedResult<VendorRegistrationDto>>($"/api/vendors/registrations?search={tax}"))).Items);
        var (a, portal) = await Commercial.SupplierAsync(f, admin, "NCC Pháp Lý");
        var today = new Conbase.Infrastructure.Services.SystemClock().Today; // business date (Asia/Ho_Chi_Minh), as the API computes DaysLeft
        await portal.OkAsync(portal.PostAsync<VendorDetail>("/api/portal/legal-documents", new
        {
            docType = "BUSINESS_LICENSE", docNo = "GP-01", issueDate = today.AddYears(-1).ToString("yyyy-MM-dd"), expiryDate = today.AddDays(10).ToString("yyyy-MM-dd"),
        }));
        var expiring = await admin.OkAsync(admin.GetAsync<List<ExpiringDocumentDto>>("/api/vendors/expiring-documents?days=30"));
        var doc = Assert.Single(expiring, d => d.PartnerId == a.PartnerId);
        Assert.Equal(10, doc.DaysLeft);

        var vendor = await admin.OkAsync(admin.PostAsync<VendorDetail>($"/api/vendors/{a.PartnerId}/legal-documents/{doc.Id}/verify", null));
        Assert.NotNull(vendor.LegalDocuments.Single().VerifiedAt);
        Assert.Equal("LEGAL_DOC_VERIFIED", (await admin.DeleteAsync<VendorDetail>($"/api/vendors/{a.PartnerId}/legal-documents/{doc.Id}")).Error!.Code);
        var own = await portal.OkAsync(portal.GetAsync<VendorDetail>("/api/portal/profile"));
        Assert.Equal(a.PartnerId, own.PartnerId);
    }
}

[Collection("api")]
public class TenderAndEstimateTests(ConbaseFactory f)
{
    [Fact]
    public async Task Opportunity_to_tender_with_boq_estimate_and_approved_bid_price_until_won()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var customer = await TestData.CreateInvestorAsync(admin);
        var opp = await admin.OkAsync(admin.PostAsync<OpportunityDetail>("/api/crm/opportunities", new
        {
            opportunityName = "Nhà xưởng KCN Tân Uyên", customerPartnerId = customer.Id, estimatedValue = 40_000_000_000m, winProbability = 40m,
        }));
        Assert.Equal(16_000_000_000m, opp.ExpectedRevenue);
        await admin.OkAsync(admin.PostAsync<ActivityDto>("/api/crm/activities", new { activityType = "MEETING", subject = "Gặp CĐT", opportunityId = opp.Id }));

        var tender = await admin.OkAsync(admin.PostAsync<TenderDetail>("/api/tenders", new
        {
            packageName = "Gói thầu xây lắp nhà xưởng", opportunityId = opp.Id, investorPartnerId = customer.Id, estimatedValue = 40_000_000_000m,
            plannedBudget = 0m, bidSecurityAmount = 400_000_000m, submissionDeadline = DateTime.UtcNow.AddDays(10), contractType = "LUMP_SUM",
        }));
        Assert.Equal("PRICE_NOT_APPROVED", (await admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/submit", null)).Error!.Code);

        // tender BOQ: section + two lines, total recalculated, approval by a different person
        var boq = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ dự thầu", boqType = "TENDER", tenderPackageId = tender.Id, currencyCode = "VND" }));
        var m3 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M3");
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new { itemNo = "A", itemType = "SECTION", description = "Phần móng", quantity = 0m, unitPrice = 0m, sortOrder = 1 }));
        var section = boq.Items.Single();
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.1", itemType = "WORK", description = "Bê tông móng M300", uomId = m3.Id, quantity = 120m, unitPrice = 1_850_000m, sortOrder = 2,
        }));
        boq = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            parentItemId = section.Id, itemNo = "A.2", itemType = "WORK", description = "Bê tông lót M100", uomId = m3.Id, quantity = 20m, unitPrice = 1_200_000m, sortOrder = 3,
        }));
        Assert.Equal(120m * 1_850_000m + 20m * 1_200_000m, boq.TotalAmount);
        boq = await EstimateReview.ApproveBoqAsync(admin, director, boq.Id);
        Assert.Equal("APPROVED", boq.Status);
        Assert.Equal("BOQ_LOCKED", (await admin.PostAsync<BoqDetail>($"/api/boqs/{boq.Id}/items", new
        {
            itemNo = "A.3", itemType = "WORK", description = "x", uomId = m3.Id, quantity = 1m, unitPrice = 1m, sortOrder = 4,
        })).Error!.Code);

        // estimate: (direct + 6.5% overhead) + 5.5% profit, then 8% VAT
        var est = await admin.OkAsync(admin.PostAsync<EstimateDto>("/api/estimates", new { boqId = boq.Id, estimateType = "TENDER", overheadPct = 6.5m, profitPct = 5.5m, vatPct = 8m }));
        Assert.Equal(EstimateService.EstimateTotal(boq.TotalAmount, 6.5m, 5.5m, 8m), est.TotalAmount);
        var unapproved = await admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/price-revisions", new { estimateId = est.Id, bidPrice = 1m, discountPct = 0m });
        Assert.Equal(HttpStatusCode.BadRequest, unapproved.Status);
        await EstimateReview.ApproveEstimateAsync(admin, director, est.Id);

        // bid price → TENDER_PRICE workflow → approved price becomes the package bid price
        var priced = await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/price-revisions", new
        {
            estimateId = est.Id, bidPrice = 266_000_000m, discountPct = 2m, reason = "Giảm 2% để cạnh tranh",
        }));
        Assert.Equal("PRICE_APPROVAL", priced.Status);
        await Commercial.ApproveAsync(director, priced.Revisions.Single().WorkflowInstanceId!.Value);
        var approved = await admin.OkAsync(admin.GetAsync<TenderDetail>($"/api/tenders/{tender.Id}"));
        Assert.Equal(266_000_000m, approved.BidPrice);
        Assert.Equal("PREPARING", approved.Status);
        Assert.Equal("APPROVED", approved.Revisions.Single().Status);

        await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/submit", null));
        await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/competitors", new { competitorName = "Nhà thầu X", bidPrice = 270_000_000m, rank = 2, isWinner = false }));
        var noReason = await admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/result", new { result = "LOST", resultDate = "2026-12-01" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.Status);
        var won = await admin.OkAsync(admin.PostAsync<TenderDetail>($"/api/tenders/{tender.Id}/result", new { result = "WON", resultDate = "2026-12-01" }));
        Assert.Equal("WON", won.Status);
        Assert.Single(won.Competitors);
        Assert.Equal("WON", (await admin.OkAsync(admin.GetAsync<OpportunityDetail>($"/api/crm/opportunities/{opp.Id}"))).Stage);
        var pipeline = await admin.OkAsync(admin.GetAsync<List<PipelineStage>>("/api/crm/pipeline"));
        Assert.Contains(pipeline, s => s.Stage == "WON" && s.Count >= 1);

        // V046: every status change is in the package history; the result appears in the results history
        var history = await admin.OkAsync(admin.GetAsync<List<TenderHistoryDto>>($"/api/tenders/{tender.Id}/history"));
        Assert.Equal(["PREPARING", "PRICE_APPROVAL", "PREPARING", "SUBMITTED", "WON"], history.Select(h => h.ToStatus));
        Assert.Equal(266_000_000m, history.Single(h => h.ToStatus == "SUBMITTED").BidPrice);
        Assert.Equal(new DateOnly(2026, 12, 1), history.Last().ResultDate);
        Assert.All(history, h => Assert.False(h.IsBackfill));
        var report = await admin.OkAsync(admin.GetAsync<TenderResultsReport>($"/api/tenders/results?from=2026-12-01&to=2026-12-01&investorPartnerId={customer.Id}"));
        var row = Assert.Single(report.Packages);
        Assert.Equal((tender.Id, "WON", 1), (row.Id, row.Status, row.CompetitorCount));
        Assert.Equal((1, 1, 0, 100m), (report.Summary.Finished, report.Summary.Won, report.Summary.Lost, report.Summary.WinRate));
        Assert.Equal("Nhà thầu X", Assert.Single(report.Competitors).CompetitorName);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync<TenderResultsReport>("/api/tenders/results?from=2026-12-02&to=2026-12-01")).Status);
    }

    [Fact]
    public async Task Project_boq_follows_project_scope_and_new_versions_keep_the_tree()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var pm = await TestData.CreateUserAsync(f, admin, "pmboq", [("PROJECT_MANAGER", "ASSIGNED_PROJECTS", null)]);
        var investor = await TestData.CreateInvestorAsync(admin);
        var mine = await TestData.CreateProjectAsync(admin, investor.Id, pm.Id);
        var other = await TestData.CreateProjectAsync(admin, investor.Id);
        var m2 = (await Commercial.CatalogAsync(admin)).Uoms.Single(u => u.UomCode == "M2");

        var boqMine = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ hợp đồng", boqType = "CONTRACT", projectId = mine.Id, currencyCode = "VND" }));
        var boqOther = await admin.OkAsync(admin.PostAsync<BoqDetail>("/api/boqs", new { boqName = "BOQ khác", boqType = "CONTRACT", projectId = other.Id, currencyCode = "VND" }));
        var pmApi = await f.LoginAsync(pm.UserName, TestData.Password);
        var list = await pmApi.OkAsync(pmApi.GetAsync<PagedResult<BoqListItem>>("/api/boqs?pageSize=200"));
        Assert.Contains(list.Items, b => b.Id == boqMine.Id);
        Assert.DoesNotContain(list.Items, b => b.Id == boqOther.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await pmApi.GetAsync<BoqDetail>($"/api/boqs/{boqOther.Id}")).Status);

        var b = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boqMine.Id}/items", new { itemNo = "1", itemType = "SECTION", description = "Hoàn thiện", quantity = 0m, unitPrice = 0m, sortOrder = 1 }));
        b = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boqMine.Id}/items", new
        {
            parentItemId = b.Items[0].Id, itemNo = "1.1", itemType = "WORK", description = "Sơn nước", uomId = m2.Id, quantity = 500m, unitPrice = 65_000m, sortOrder = 2,
        }));
        Assert.Equal("ITEM_IN_USE", (await admin.DeleteAsync<BoqDetail>($"/api/boqs/{boqMine.Id}/items/{b.Items[0].Id}")).Error!.Code);
        await EstimateReview.ApproveBoqAsync(admin, director, boqMine.Id);
        var v2 = await admin.OkAsync(admin.PostAsync<BoqDetail>($"/api/boqs/{boqMine.Id}/versions", new { boqType = "BASELINE" }));
        Assert.Equal(2, v2.VersionNo);
        Assert.Equal(boqMine.BoqNo, v2.BoqNo);
        Assert.Equal("DRAFT", v2.Status);
        Assert.Equal(32_500_000m, v2.TotalAmount);
        var child = v2.Items.Single(i => i.ItemNo == "1.1");
        Assert.Equal(v2.Items.Single(i => i.ItemNo == "1").Id, child.ParentItemId);
        Assert.Equal("SUPERSEDED", (await admin.OkAsync(admin.GetAsync<BoqDetail>($"/api/boqs/{boqMine.Id}"))).Status);
    }
}
