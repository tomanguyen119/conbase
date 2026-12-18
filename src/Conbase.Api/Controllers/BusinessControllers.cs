using ClosedXML.Excel;
using Conbase.Application.Dashboard;
using Conbase.Application.Documents;
using Conbase.Application.Notifications;
using Conbase.Application.Partners;
using Conbase.Application.Projects;
using Conbase.Application.Workflow;
using Conbase.Api.Infrastructure;
using Conbase.Application.Security;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/partners")]
public sealed class PartnersController(PartnerService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<PartnerListItem>>>> List([FromQuery] PartnerQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<PartnerDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<PartnerDetail>>> Create(PartnerInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<PartnerDetail>>> Update(long id, PartnerInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("{id:long}/contacts")] public async Task<ActionResult<ApiResponse<PartnerDetail>>> AddContact(long id, ContactInput input) => Ok(await svc.AddContactAsync(id, input));

    [HttpDelete("{id:long}/contacts/{contactId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveContact(long id, long contactId) { await svc.RemoveContactAsync(id, contactId); return Ok(true); }

    [HttpPost("{id:long}/bank-accounts")] public async Task<ActionResult<ApiResponse<PartnerDetail>>> AddBank(long id, BankAccountInput input) => Ok(await svc.AddBankAccountAsync(id, input));

    [HttpGet("export")]
    public async Task<ExportActionResult> Export([FromQuery] PartnerQuery q, [FromServices] Conbase.Application.Identity.ExportGuard guard)
    {
        await guard.EnsureAsync();
        q.Page = 1; q.PageSize = 200;
        var rows = new List<PartnerListItem>();
        PagedResult<PartnerListItem> page;
        do { page = await svc.ListAsync(q); rows.AddRange(page.Items); q.Page++; } while (rows.Count < page.Total && rows.Count < 50_000);
        var name = Excel.FileName("DoiTac");
        return await this.ExportAsync(new ExportRequest(ExportModules.Partner, ExportDocumentTypes.PartnerList, ExportFormats.Xlsx, name, RowCount: rows.Count),
            async () =>
            {
                await guard.RecordAsync("partners.xlsx", rows.Count);
                return Excel.Build("DoiTac", ["Mã", "Tên đối tác", "MST", "Điện thoại", "Email", "Vai trò", "Trạng thái"], rows.Select(r => new object?[]
                {
                    r.PartnerCode, r.PartnerName, r.TaxCode, r.Phone, r.Email,
                    string.Join(", ", new[] { r.IsInvestor ? "Chủ đầu tư" : null, r.IsCustomer ? "Khách hàng" : null, r.IsSupplier ? "NCC" : null, r.IsSubcontractor ? "Thầu phụ" : null }.Where(x => x is not null)),
                    r.Status,
                }), name);
            });
    }
}

[Route("api/projects")]
public sealed class ProjectsController(ProjectService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<ProjectListItem>>>> List([FromQuery] ProjectQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<ProjectDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<ProjectDetail>>> Create(ProjectInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<ProjectDetail>>> Update(long id, ProjectInput input) => Ok(await svc.UpdateAsync(id, input));

    [HttpDelete("{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id) { await svc.DeleteAsync(id); return Ok(true); }

    [HttpPost("{id:long}/submit-activation")]
    public async Task<ActionResult<ApiResponse<long>>> SubmitActivation(long id) => Ok(await svc.SubmitActivationAsync(id));

    [HttpPut("{id:long}/investor-contract")]
    public async Task<ActionResult<ApiResponse<ProjectDetail>>> SetInvestorContract(long id, InvestorContractInput input) => Ok(await svc.SetInvestorContractAsync(id, input));

    [HttpPost("{id:long}/status")] public async Task<ActionResult<ApiResponse<ProjectDetail>>> ChangeStatus(long id, StatusChangeInput input) => Ok(await svc.ChangeStatusAsync(id, input));
    [HttpPost("{id:long}/members")] public async Task<ActionResult<ApiResponse<ProjectDetail>>> AddMember(long id, MemberInput input) => Ok(await svc.AddMemberAsync(id, input));

    [HttpDelete("{id:long}/members/{memberId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveMember(long id, long memberId) { await svc.RemoveMemberAsync(id, memberId); return Ok(true); }

    [HttpGet("export")]
    public async Task<ExportActionResult> Export([FromQuery] ProjectQuery q, [FromServices] Conbase.Application.Identity.ExportGuard guard)
    {
        await guard.EnsureAsync();
        q.Page = 1; q.PageSize = 200;
        var rows = new List<ProjectListItem>();
        PagedResult<ProjectListItem> page;
        do { page = await svc.ListAsync(q); rows.AddRange(page.Items); q.Page++; } while (rows.Count < page.Total && rows.Count < 50_000);
        var name = Excel.FileName("DuAn");
        return await this.ExportAsync(new ExportRequest(ExportModules.Project, ExportDocumentTypes.ProjectList, ExportFormats.Xlsx, name, RowCount: rows.Count),
            async () =>
            {
                await guard.RecordAsync("projects.xlsx", rows.Count);
                return Excel.Build("DuAn", ["Mã dự án", "Tên dự án", "Chủ đầu tư", "Giá trị HĐ", "Ngân sách", "Tiến độ %", "Bắt đầu", "Kết thúc dự kiến", "Giám đốc DA", "Trạng thái"],
                    rows.Select(r => new object?[]
                    {
                        r.ProjectCode, r.ProjectName, r.InvestorName, r.ContractValue, r.BudgetAmount, r.ProgressPercent,
                        r.StartDate?.ToDateTime(TimeOnly.MinValue), r.PlannedEndDate?.ToDateTime(TimeOnly.MinValue), r.ProjectManagerName, r.Status,
                    }), name);
            });
    }
}

[Route("api/workflow")]
public sealed class WorkflowController(WorkflowService svc) : ApiControllerBase
{
    [HttpGet("definitions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<DefinitionDto>>>> Definitions() => Ok(await svc.ListDefinitionsAsync());
    [HttpPost("definitions")] public async Task<ActionResult<ApiResponse<DefinitionDto>>> SaveDefinition(DefinitionInput input) => Created(await svc.SaveDefinitionAsync(input));
    [HttpPost("definitions/{id:long}/deactivate")] public async Task<ActionResult<ApiResponse<DefinitionDto>>> Deactivate(long id) => Ok(await svc.DeactivateDefinitionAsync(id));
    [HttpGet("document-types")] public ActionResult<ApiResponse<IReadOnlyList<string>>> DocumentTypeList() => Ok(WorkflowService.DocumentTypeList);
    [HttpGet("delegate-candidates")] public async Task<ActionResult<ApiResponse<IReadOnlyList<UserPick>>>> DelegateCandidates([FromQuery] string? search) => Ok(await svc.DelegateCandidatesAsync(search));
    [HttpGet("delegations")] public async Task<ActionResult<ApiResponse<PagedResult<DelegationDto>>>> Delegations([FromQuery] DelegationQuery q) => Ok(await svc.ListDelegationsAsync(q));
    [HttpPost("delegations")] public async Task<ActionResult<ApiResponse<DelegationDto>>> Delegate(DelegationInput input) => Created(await svc.CreateDelegationAsync(input));
    [HttpPost("delegations/{id:long}/cancel")] public async Task<ActionResult<ApiResponse<DelegationDto>>> CancelDelegation(long id) => Ok(await svc.CancelDelegationAsync(id));
    [HttpGet("tasks")] public async Task<ActionResult<ApiResponse<PagedResult<TaskListItem>>>> MyTasks([FromQuery] TaskQuery q) => Ok(await svc.MyTasksAsync(q));
    [HttpPost("tasks/{taskId:long}/act")] public async Task<ActionResult<ApiResponse<InstanceDetail>>> Act(long taskId, ActRequest req) => Ok(await svc.ActAsync(taskId, req));
    // V093 – workflow aligned with the shared workflow-engine design: bulk decisions, simulation, condition fields
    [HttpPost("tasks/bulk-act")] public async Task<ActionResult<ApiResponse<BulkActResult>>> BulkAct(BulkActRequest req) => Ok(await svc.BulkActAsync(req));
    [HttpPost("simulate")] public async Task<ActionResult<ApiResponse<SimulationResult>>> Simulate(SimulationRequest req) => Ok(await svc.SimulateAsync(req));
    [HttpGet("simulate/documents")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SimulationDocument>>>> SimulationDocuments([FromQuery] string documentType, [FromQuery] string? search) =>
        Ok(await svc.SimulationDocumentsAsync(documentType, search));
    [HttpGet("condition-fields")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ConditionField>>>> ConditionFields([FromQuery] string documentType) => Ok(await svc.ConditionFieldsAsync(documentType));
    [HttpGet("instances/{id:long}")] public async Task<ActionResult<ApiResponse<InstanceDetail>>> Instance(long id) => Ok(await svc.GetInstanceAsync(id));

    [HttpPost("instances/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<bool>>> Cancel(long id, [FromBody] CancelRequest? req) { await svc.CancelAsync(id, req?.Comment); return Ok(true); }

    [HttpGet("documents/{documentType}/{documentId:long}")]
    public async Task<ActionResult<ApiResponse<InstanceDetail?>>> ForDocument(string documentType, long documentId) =>
        Ok(await svc.GetLatestForDocumentAsync(documentType.ToUpperInvariant(), documentId));

    public sealed record CancelRequest(string? Comment);
}

[Route("api/documents")]
public sealed class DocumentsController(DocumentService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<DocumentListItem>>>> List([FromQuery] DocumentQuery q) => Ok(await svc.ListAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<DocumentDetail>>> Get(long id) => Ok(await svc.GetAsync(id));

    [HttpPost, RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<DocumentDetail>>> Upload([FromForm] UploadForm form)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp.");
        var meta = new UploadMeta(form.Title ?? Path.GetFileNameWithoutExtension(form.File.FileName), form.Category ?? "OTHER", form.ProjectId, form.PartnerId,
            form.Confidentiality ?? "INTERNAL", form.Tags, form.Description, form.EntityName, form.EntityId);
        return Created(await svc.UploadAsync(meta, new IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream)));
    }

    [HttpPost("{id:long}/versions"), RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<DocumentDetail>>> NewVersion(long id, [FromForm] VersionForm form)
    {
        if (form.File is null) throw ValidationException.For("file", "Chưa chọn tệp.");
        return Ok(await svc.UploadVersionAsync(id, new IncomingFile(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream), form.ChangeNote));
    }

    [HttpGet("{id:long}/download")]
    public async Task<ExportActionResult> Download(long id, [FromQuery] int? version)
    {
        var file = await svc.DownloadAsync(id, version); // permission, company / project scope, RESTRICTED rule
        return await this.ExportStoredAsync(new ExportRequest(ExportModules.Document, ExportDocumentTypes.Document, ExportFormats.FromFileName(file.FileName),
            file.FileName, file.DocumentCode, "doc.Document", id, file.ProjectId, ExportFiles.ClassificationOf(file.Confidentiality),
            Purpose: ExportPurposes.Download), file);
    }

    public sealed class UploadForm
    {
        public IFormFile? File { get; set; }
        public string? Title { get; set; }
        public string? Category { get; set; }
        public long? ProjectId { get; set; }
        public long? PartnerId { get; set; }
        public string? Confidentiality { get; set; }
        public string? Tags { get; set; }
        public string? Description { get; set; }
        public string? EntityName { get; set; }
        public long? EntityId { get; set; }
    }

    public sealed class VersionForm
    {
        public IFormFile? File { get; set; }
        public string? ChangeNote { get; set; }
    }
}

[Route("api/dashboard")]
public sealed class DashboardController(DashboardService svc) : ApiControllerBase
{
    [HttpGet("summary")] public async Task<ActionResult<ApiResponse<DashboardSummary>>> Summary() => Ok(await svc.GetAsync());
}

[Route("api/notifications")]
public sealed class NotificationsController(NotificationQueryService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<NotificationDto>>>> List([FromQuery] bool unreadOnly, [FromQuery] ListQuery q) => Ok(await svc.ListAsync(unreadOnly, q));
    [HttpPost("read")] public async Task<ActionResult<ApiResponse<int>>> MarkAllRead() => Ok(await svc.MarkReadAsync(null));
    [HttpPost("{id:long}/read")] public async Task<ActionResult<ApiResponse<int>>> MarkRead(long id) => Ok(await svc.MarkReadAsync(id));
}

/// <summary>The caller's own preferences. Tenant and user come from the token; the key is whitelisted by the service.</summary>
[Route("api/me/preferences")]
public sealed class MyPreferencesController(Conbase.Application.Preferences.UserPreferenceService svc) : ApiControllerBase
{
    [HttpGet("{key}")] public async Task<ActionResult<ApiResponse<Conbase.Application.Preferences.UserPreferenceDto>>> Get(string key) => Ok(await svc.GetAsync(key));
    [HttpPut("{key}")][RequestSizeLimit(32_768)]
    public async Task<ActionResult<ApiResponse<Conbase.Application.Preferences.UserPreferenceDto>>> Save(string key, [FromBody] System.Text.Json.JsonElement value) => Ok(await svc.SaveAsync(key, value));
    [HttpDelete("{key}")] public async Task<ActionResult<ApiResponse<bool>>> Reset(string key) => Ok(await svc.ResetAsync(key));
}

/// <summary>Web Push on the caller's own devices (V095). Tenant and user come from the token.</summary>
[Route("api/push")]
public sealed class PushController(Conbase.Application.Notifications.PushSubscriptionService svc) : ApiControllerBase
{
    [HttpGet("config")] public ActionResult<ApiResponse<Conbase.Application.Notifications.PushConfigDto>> Config() => Ok(svc.Config());
    /// <summary>The caller's active devices; <paramref name="endpoint"/> marks this browser's own entry.</summary>
    [HttpPost("subscriptions/list")][RequestSizeLimit(4_096)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Conbase.Application.Notifications.PushDeviceDto>>>> List([FromBody] Conbase.Application.Notifications.PushUnsubscribeInput? current) =>
        Ok(await svc.ListAsync(current?.Endpoint));
    [HttpPost("subscriptions")][RequestSizeLimit(4_096)]
    public async Task<ActionResult<ApiResponse<long>>> Subscribe([FromBody] Conbase.Application.Notifications.PushSubscribeInput input) => Ok(await svc.SubscribeAsync(input));
    [HttpPost("subscriptions/remove")][RequestSizeLimit(4_096)]
    public async Task<ActionResult<ApiResponse<bool>>> Unsubscribe([FromBody] Conbase.Application.Notifications.PushUnsubscribeInput input) => Ok(await svc.UnsubscribeAsync(input));
    [HttpDelete("subscriptions/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> Revoke(long id) => Ok(await svc.RevokeAsync(id));
}

/// <summary>Plain list workbook (typed cells, text never as a formula). The file only reaches a caller through ExportResults.</summary>
internal static class Excel
{
    public static string FileName(string sheet) => $"{sheet}_{DateTime.UtcNow:yyyyMMddHHmm}.xlsx";

    public static ExportFile Build(string sheet, string[] headers, IEnumerable<object?[]> rows, string fileName)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(sheet);
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        ws.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = ws.Cell(r, c + 1);
                switch (row[c])
                {
                    case null: break;
                    case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = "#,##0"; break;
                    case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = "dd/MM/yyyy"; break;
                    case string s: cell.Value = s; break; // stored as text, never as a formula
                    default: cell.Value = row[c]!.ToString(); break;
                }
            }
            r++;
        }
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(r, 200));
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new ExportFile(ms.ToArray(), XlsxContentType, fileName);
    }

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
