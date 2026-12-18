using Conbase.Application.Materials;
using Conbase.Application.Rfqs;
using Conbase.Application.Vendors;
using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;
using Microsoft.AspNetCore.RateLimiting;

namespace Conbase.Api.Controllers;

[Route("api/materials")]
public sealed class MaterialsController(MaterialService svc) : ApiControllerBase
{
    [HttpGet("catalog")] public async Task<ActionResult<ApiResponse<MaterialCatalog>>> Catalog() => Ok(await svc.CatalogAsync());
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<MaterialListItem>>>> List([FromQuery] MaterialQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> Get(long id) => Ok(await svc.GetAsync(id));

    [HttpGet("duplicates")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DuplicateCandidate>>>> Duplicates([FromQuery] string? name, [FromQuery] string? specification,
        [FromQuery] long? brandId, [FromQuery] long? baseUomId, [FromQuery] long? excludeId) =>
        Ok(await svc.FindDuplicatesAsync(name, specification, brandId, baseUomId, excludeId));

    [HttpPost] public async Task<ActionResult<ApiResponse<MaterialDetail>>> Create(MaterialInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> Update(long id, MaterialInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/status")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> Status(long id, MaterialStatusInput input) => Ok(await svc.ChangeStatusAsync(id, input));

    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }

    [HttpPost("{id:long}/codes")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> AddCode(long id, MaterialCodeInput input) => Ok(await svc.AddCodeAsync(id, input));
    [HttpPost("{id:long}/codes/{codeId:long}/verify")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> VerifyCode(long id, long codeId) => Ok(await svc.VerifyCodeAsync(id, codeId));
    [HttpDelete("{id:long}/codes/{codeId:long}")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> RemoveCode(long id, long codeId) => Ok(await svc.RemoveCodeAsync(id, codeId));
    [HttpGet("{id:long}/prices")] public async Task<ActionResult<ApiResponse<IReadOnlyList<PriceDto>>>> Prices(long id) => Ok(await svc.PricesAsync(id));
    [HttpPost("{id:long}/prices")] public async Task<ActionResult<ApiResponse<MaterialDetail>>> AddPrice(long id, ManualPriceInput input) => Ok(await svc.AddPriceAsync(id, input));

    [HttpPost("categories")] public async Task<ActionResult<ApiResponse<CategoryDto>>> CreateCategory(CategoryInput input) => Created(await svc.SaveCategoryAsync(null, input));
    [HttpPut("categories/{id:long}")] public async Task<ActionResult<ApiResponse<CategoryDto>>> UpdateCategory(long id, CategoryInput input) => Ok(await svc.SaveCategoryAsync(id, input));
    [HttpPost("groups")] public async Task<ActionResult<ApiResponse<GroupDto>>> CreateGroup(GroupInput input) => Created(await svc.CreateGroupAsync(input));
    [HttpPost("brands")] public async Task<ActionResult<ApiResponse<BrandDto>>> CreateBrand(BrandInput input) => Created(await svc.CreateBrandAsync(input));
    [HttpPost("manufacturers")] public async Task<ActionResult<ApiResponse<ManufacturerDto>>> CreateManufacturer(ManufacturerInput input) => Created(await svc.CreateManufacturerAsync(input));
    [HttpPost("uoms")] public async Task<ActionResult<ApiResponse<UomDto>>> CreateUom(UomInput input) => Created(await svc.CreateUomAsync(input));
    [HttpGet("uom-conversions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<UomConversionDto>>>> Conversions([FromQuery] long? materialId) => Ok(await svc.ConversionsAsync(materialId));
    [HttpPost("uom-conversions")] public async Task<ActionResult<ApiResponse<UomConversionDto>>> CreateConversion(UomConversionInput input) => Created(await svc.CreateConversionAsync(input));
    [HttpDelete("uom-conversions/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteConversion(long id) { await svc.DeleteConversionAsync(id); return Ok(true); }
}

/// <summary>Anonymous self-registration for suppliers/subcontractors (rate-limited like login).</summary>
[ApiController]
[Route("api/public")]
[AllowAnonymous]
[Produces("application/json")]
public sealed class PublicController(VendorService svc, Conbase.Application.Auth.TenantSiteResolver sites) : ControllerBase
{
    [HttpPost("vendor-registrations"), EnableRateLimiting("auth")]
    public async Task<ActionResult<ApiResponse<VendorRegistrationReceipt>>> Register(VendorRegistrationInput input) =>
        StatusCode(201, ApiResponse<VendorRegistrationReceipt>.Ok(
            await svc.RegisterAsync(input with { TenantCode = await sites.TenantCodeAsync(Request.Host.Host, input.TenantCode) }), HttpContext.TraceIdentifier));
}

[Route("api/vendors")]
public sealed class VendorsController(VendorService svc) : ApiControllerBase
{
    [HttpGet("registrations")] public async Task<ActionResult<ApiResponse<PagedResult<VendorRegistrationDto>>>> Registrations([FromQuery] ListQuery q) => Ok(await svc.ListRegistrationsAsync(q));
    [HttpPost("registrations/{id:long}/approve")] public async Task<ActionResult<ApiResponse<ApproveRegistrationResult>>> Approve(long id, ApproveRegistrationInput input) => Ok(await svc.ApproveRegistrationAsync(id, input));

    [HttpPost("registrations/{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<bool>>> Reject(long id, RejectInput input) { await svc.RejectRegistrationAsync(id, input); return Ok(true); }

    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<VendorListItem>>>> List([FromQuery] VendorQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("expiring-documents")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ExpiringDocumentDto>>>> Expiring([FromQuery] int days = 30) => Ok(await svc.ExpiringDocumentsAsync(days));
    [HttpGet("{partnerId:long}")] public async Task<ActionResult<ApiResponse<VendorDetail>>> Get(long partnerId) => Ok(await svc.GetAsync(partnerId));
    [HttpPut("{partnerId:long}/profile")] public async Task<ActionResult<ApiResponse<VendorDetail>>> SaveProfile(long partnerId, VendorProfileInput input) => Ok(await svc.SaveProfileAsync(partnerId, input));
    [HttpPost("{partnerId:long}/approval")] public async Task<ActionResult<ApiResponse<VendorDetail>>> SetApproval(long partnerId, VendorApprovalInput input) => Ok(await svc.SetApprovalAsync(partnerId, input));
    [HttpPost("{partnerId:long}/legal-documents")] public async Task<ActionResult<ApiResponse<VendorDetail>>> AddLegal(long partnerId, LegalDocumentInput input) => Ok(await svc.AddLegalDocumentAsync(partnerId, input));
    [HttpPost("{partnerId:long}/legal-documents/{docId:long}/verify")] public async Task<ActionResult<ApiResponse<VendorDetail>>> VerifyLegal(long partnerId, long docId) => Ok(await svc.VerifyLegalDocumentAsync(partnerId, docId));
    [HttpDelete("{partnerId:long}/legal-documents/{docId:long}")] public async Task<ActionResult<ApiResponse<VendorDetail>>> RemoveLegal(long partnerId, long docId) => Ok(await svc.RemoveLegalDocumentAsync(partnerId, docId));
    [HttpPost("{partnerId:long}/materials")] public async Task<ActionResult<ApiResponse<VendorDetail>>> AddMaterial(long partnerId, VendorMaterialInput input) => Ok(await svc.AddMaterialAsync(partnerId, input));
    [HttpDelete("{partnerId:long}/materials/{id:long}")] public async Task<ActionResult<ApiResponse<VendorDetail>>> RemoveMaterial(long partnerId, long id) => Ok(await svc.RemoveMaterialAsync(partnerId, id));
    [HttpPost("{partnerId:long}/trades")] public async Task<ActionResult<ApiResponse<VendorDetail>>> SaveTrade(long partnerId, VendorTradeInput input) => Ok(await svc.SaveTradeAsync(partnerId, input));
}

[Route("api/rfqs")]
public sealed class RfqsController(RfqService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<RfqListItem>>>> List([FromQuery] RfqQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<RfqDetail>>> Create(RfqInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Update(long id, RfqInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/invitations")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Invite(long id, InviteInput input) => Ok(await svc.InviteAsync(id, input));
    [HttpDelete("{id:long}/invitations/{invitationId:long}")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Uninvite(long id, long invitationId) => Ok(await svc.RemoveInvitationAsync(id, invitationId));
    [HttpPost("{id:long}/issue")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Issue(long id) => Ok(await svc.IssueAsync(id));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Close(long id) => Ok(await svc.CloseAsync(id));
    [HttpPost("{id:long}/open")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Open(long id) => Ok(await svc.OpenAsync(id));
    [HttpPost("{id:long}/cancel")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Cancel(long id, ReasonInput input) => Ok(await svc.CancelAsync(id, input));
    [HttpGet("{id:long}/comparison")] public async Task<ActionResult<ApiResponse<ComparisonDto>>> Comparison(long id) => Ok(await svc.ComparisonAsync(id));
    [HttpPost("{id:long}/evaluations")] public async Task<ActionResult<ApiResponse<ComparisonDto>>> Evaluate(long id, EvaluationInput input) => Ok(await svc.EvaluateAsync(id, input));
    [HttpPost("{id:long}/award")] public async Task<ActionResult<ApiResponse<RfqDetail>>> Award(long id, AwardInput input) => Ok(await svc.ProposeAwardAsync(id, input));
}

/// <summary>Supplier / subcontractor portal. Services refuse internal accounts and filter every query by the caller's partner.</summary>
[Route("api/portal")]
public sealed class PortalController(VendorPortalService vendor, PortalRfqService rfqs, Conbase.Application.Purchasing.PortalPoService orders,
    Conbase.Application.Documents.PortalFileService files, Conbase.Application.Purchasing.PortalDeliveryService deliveries) : ApiControllerBase
{
    [HttpGet("purchase-orders/{id:long}/deliveries")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Purchasing.PortalDeliveryDto>>>> Deliveries(long id) => Ok(await deliveries.ListAsync(id));
    [HttpPost("deliveries/{id:long}/dispatch")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Purchasing.PortalDeliveryDto>>> Dispatch(long id, Conbase.Application.Purchasing.DeliveryDispatchInput input) => Ok(await deliveries.DispatchAsync(id, input));
    [HttpPost("deliveries/{id:long}/reschedule")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Purchasing.PortalDeliveryDto>>> Reschedule(long id, Conbase.Application.Purchasing.DeliveryRescheduleInput input) => Ok(await deliveries.RescheduleAsync(id, input));
    [HttpGet("files")] public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.Documents.PortalFileDto>>>> Files([FromQuery] ListQuery q) => Ok(await files.ListAsync(q));

    [HttpPost("files"), RequestSizeLimit(Conbase.Application.Documents.DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Documents.PortalFileDto>>> Upload([FromForm] PortalFileForm form)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp.");
        return Created(await files.UploadAsync(form.Title,
            new Conbase.Application.Documents.IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream)));
    }

    [HttpGet("files/{id:long}/download")]
    public async Task<ExportActionResult> Download(long id)
    {
        var f = await files.DownloadAsync(id); // only the portal partner's own files, else 404
        await using var _ = f.Content;
        return await this.ExportAsync(new Sec.ExportRequest(Sec.ExportModules.SupplierPortal, Sec.ExportDocumentTypes.PortalFile,
            Sec.ExportFormats.FromFileName(f.FileName), f.FileName, f.DocumentCode, "doc.Document", id, Purpose: Sec.ExportPurposes.Download),
            () => Sec.ExportFiles.ReadAsync(f));
    }

    public sealed class PortalFileForm
    {
        public IFormFile? File { get; set; }
        public string? Title { get; set; }
    }

    [HttpGet("purchase-orders")] public async Task<ActionResult<ApiResponse<PagedResult<Conbase.Application.Purchasing.PortalPoListItem>>>> Orders([FromQuery] ListQuery q) => Ok(await orders.ListAsync(q));
    [HttpGet("purchase-orders/{id:long}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Purchasing.PortalPoDetail>>> Order(long id) => Ok(await orders.GetAsync(id));
    [HttpGet("profile")] public async Task<ActionResult<ApiResponse<VendorDetail>>> Profile() => Ok(await vendor.GetAsync());
    [HttpPut("profile")] public async Task<ActionResult<ApiResponse<VendorDetail>>> SaveProfile(VendorProfileInput input) => Ok(await vendor.SaveProfileAsync(input));
    [HttpPost("legal-documents")] public async Task<ActionResult<ApiResponse<VendorDetail>>> AddLegal(LegalDocumentInput input) => Ok(await vendor.AddLegalDocumentAsync(input));
    [HttpGet("rfqs")] public async Task<ActionResult<ApiResponse<PagedResult<PortalRfqListItem>>>> Rfqs([FromQuery] ListQuery q) => Ok(await rfqs.ListAsync(q));
    [HttpGet("rfqs/{id:long}")] public async Task<ActionResult<ApiResponse<PortalRfqDetail>>> Rfq(long id) => Ok(await rfqs.GetAsync(id));
    [HttpPost("rfqs/{id:long}/quotations")] public async Task<ActionResult<ApiResponse<PortalRfqDetail>>> Submit(long id, QuotationInput input) => Ok(await rfqs.SubmitAsync(id, input));
    [HttpPost("rfqs/{id:long}/decline")] public async Task<ActionResult<ApiResponse<PortalRfqDetail>>> Decline(long id) => Ok(await rfqs.DeclineAsync(id));
}
