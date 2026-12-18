using System.Globalization;
using System.Text;
using Conbase.Application.Abstractions;
using Conbase.Application.Security;
using Conbase.Shared;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Export control / DLP (V091): pre-flight for export buttons, classification rules and export policies (sec.export.manage), the export log
/// (sec.export.audit) and export approval requests. Every rule is enforced in <see cref="ExportSecurityPipeline"/> / <see cref="ExportPolicyService"/>.
/// </summary>
[Route("api/security/exports")]
public sealed class ExportSecurityController(ExportSecurityPipeline pipeline, ExportPolicyService svc) : ApiControllerBase
{
    /// <summary>What an export button should know before the click (allowed, classification, MFA / approval, CSV warning, limits).</summary>
    [HttpGet("preflight")]
    public async Task<ActionResult<ApiResponse<ExportPreflight>>> Preflight([FromQuery] string module, [FromQuery] string documentType, [FromQuery] string format,
        [FromQuery] string purpose = ExportPurposes.Export) =>
        Ok(await pipeline.PreflightAsync((module ?? "").ToUpperInvariant(), (documentType ?? "").ToUpperInvariant(), (format ?? "").ToUpperInvariant(),
            (purpose ?? "").ToUpperInvariant()));

    [HttpGet("catalog")] public async Task<ActionResult<ApiResponse<ExportCatalog>>> Catalog() => Ok(await svc.CatalogAsync());

    // ---- classification rules
    [HttpGet("classifications")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ClassificationRuleDto>>>> Classifications() => Ok(await svc.ClassificationsAsync());
    [HttpPost("classifications")]
    public async Task<ActionResult<ApiResponse<ClassificationRuleDto>>> CreateClassification(ClassificationRuleInput input) =>
        Created(await svc.SaveClassificationAsync(null, input));
    [HttpPut("classifications/{id:long}")]
    public async Task<ActionResult<ApiResponse<ClassificationRuleDto>>> UpdateClassification(long id, ClassificationRuleInput input) =>
        Ok(await svc.SaveClassificationAsync(id, input));
    [HttpDelete("classifications/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteClassification(long id, [FromQuery] string? rowVersion)
    {
        await svc.DeleteClassificationAsync(id, rowVersion);
        return Ok(true);
    }
    [HttpGet("classifications/{id:long}/history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PolicyChangeDto>>>> ClassificationHistory(long id) =>
        Ok(await svc.HistoryAsync(ExportPolicyService.ClassificationEntity, id));

    // ---- export policies
    [HttpGet("policies")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ExportPolicyDto>>>> Policies() => Ok(await svc.PoliciesAsync());
    [HttpPost("policies")]
    public async Task<ActionResult<ApiResponse<ExportPolicyDto>>> CreatePolicy(ExportPolicyInput input) => Created(await svc.SavePolicyAsync(null, input));
    [HttpPut("policies/{id:long}")]
    public async Task<ActionResult<ApiResponse<ExportPolicyDto>>> UpdatePolicy(long id, ExportPolicyInput input) => Ok(await svc.SavePolicyAsync(id, input));
    [HttpDelete("policies/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeletePolicy(long id, [FromQuery] string? rowVersion)
    {
        await svc.DeletePolicyAsync(id, rowVersion);
        return Ok(true);
    }
    [HttpGet("policies/{id:long}/history")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PolicyChangeDto>>>> PolicyHistory(long id) =>
        Ok(await svc.HistoryAsync(ExportPolicyService.PolicyEntity, id));

    // ---- export log
    [HttpGet("audit")] public async Task<ActionResult<ApiResponse<PagedResult<ExportAuditRow>>>> Audit([FromQuery] ExportAuditQuery q) => Ok(await svc.AuditAsync(q));
    [HttpGet("audit/stats")] public async Task<ActionResult<ApiResponse<ExportAuditStats>>> Stats([FromQuery] ExportAuditQuery q) => Ok(await svc.StatsAsync(q));

    /// <summary>The export log itself, as XLSX or CSV – through the pipeline like every other export (SECURITY / EXPORT_AUDIT_LOG).</summary>
    [HttpGet("audit/export")]
    public async Task<IActionResult> ExportAudit([FromQuery] ExportAuditQuery q, [FromServices] IExportSecurityPipeline exports, [FromQuery] string format = "xlsx")
    {
        var csv = format.Equals("csv", StringComparison.OrdinalIgnoreCase);
        var rows = await svc.AuditRowsForExportAsync(q); // permission sec.export.audit is checked here, before the pipeline
        if (rows.Count > ExportPolicyService.MaxAuditExportRows)
            throw new BusinessRuleException("EXPORT_TOO_MANY_ROWS", $"Tối đa {ExportPolicyService.MaxAuditExportRows:N0} dòng mỗi lần xuất. Hãy lọc theo thời gian.");
        var name = $"LichSuXuatTaiLieu_{DateTime.UtcNow.AddHours(7):yyyyMMdd_HHmm}";
        var request = new ExportRequest("SECURITY", "EXPORT_AUDIT_LOG", csv ? ExportFormats.Csv : ExportFormats.Xlsx, name + (csv ? ".csv" : ".xlsx"),
            RowCount: rows.Count, Classification: DocumentClassifications.Confidential);
        var result = await exports.ExportAsync(request, () => Task.FromResult(csv ? AuditCsv(rows, request.FileName) : AuditXlsx(rows, request.FileName)));
        return this.ExportFile(result);
    }

    // ---- approval requests
    [HttpGet("approvals")]
    public async Task<ActionResult<ApiResponse<PagedResult<ExportApprovalRow>>>> Approvals([FromQuery] string? box, [FromQuery] ListQuery q) =>
        Ok(await svc.ApprovalsAsync(box, q));

    private static readonly string[] Headers =
        ["Thời gian (giờ VN)", "Người xuất", "Tài khoản", "Tác nhân", "Phân hệ", "Loại tài liệu", "Định dạng", "Mục đích", "Mức bảo mật", "Tên tệp", "Mã tài liệu",
         "Kết quả", "Lý do", "Chính sách xuất", "Watermark", "Phiên bản chính sách watermark", "Số dòng", "Dung lượng (byte)", "SHA-256", "IP", "Thiết bị"];

    private static object?[] Cells(ExportAuditRow r) =>
    [
        r.CreatedAt.AddHours(7).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), r.FullName ?? (r.ActorType == "SYSTEM" ? "Hệ thống" : null),
        r.UserName, r.ActorType == "SYSTEM" ? $"Hệ thống{(r.ActorDetail is null ? "" : " – " + r.ActorDetail)}" : "Người dùng", r.Module, r.DocumentType,
        r.ExportFormat, r.Purpose, r.Classification, r.FileName, r.DocumentCode, r.Result, r.ReasonCode,
        r.ExportPolicyId is null ? null : $"#{r.ExportPolicyId} v{r.ExportPolicyVersion}", r.Watermarked ? "Có" : "Không",
        r.WatermarkPolicyId is null ? null : $"#{r.WatermarkPolicyId} v{r.WatermarkPolicyVersion}",
        r.RowCountValue is { } n ? (decimal)n : null, r.FileSize is { } s ? (decimal)s : null, r.FileSha256, r.IpAddress, r.DeviceName ?? r.UserAgent,
    ];

    private static ExportFile AuditXlsx(IReadOnlyList<ExportAuditRow> rows, string fileName) =>
        new(Excel.File("LichSuXuat", Headers, rows.Select(Cells)).FileContents, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);

    private static ExportFile AuditCsv(IReadOnlyList<ExportAuditRow> rows, string fileName)
    {
        static string Csv(object? v)
        {
            var s = v switch { null => "", decimal d => d.ToString(CultureInfo.InvariantCulture), _ => v.ToString() ?? "" };
            if (v is not decimal && s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s; // never a formula in a spreadsheet
            return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', Headers.Select(Csv)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', Cells(r).Select(Csv)));
        return new ExportFile(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", fileName);
    }
}

/// <summary>
/// Signed download links (no public file URL): GET /api/files/signed/{token}. The token alone authenticates (it is short-lived and bound to one user,
/// tenant, company and file); the request then runs AS that user with the rights they hold now, and the resource's handler re-checks permission and
/// produces the file through the Export Security Pipeline. Any invalid, expired or foreign token answers 404.
/// </summary>
[Route("api/files/signed")]
public sealed class SignedDownloadController(DownloadTokenService tokens, IEnumerable<ISignedDownloadHandler> handlers, SystemActor system,
    ExportActorContext actorContext) : ApiControllerBase
{
    [AllowAnonymous, HttpGet("{token}")]
    public async Task<IActionResult> Download(string token)
    {
        var grant = await tokens.RedeemAsync(token);
        var handler = handlers.FirstOrDefault(h => h.Resource == grant.Resource) ?? throw new NotFoundException("Liên kết tải", "—");
        system.ActAsRecipient(grant.TenantId, grant.CompanyId, grant.UserId, grant.IsTenantAdmin);
        actorContext.MarkSignedLink();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return this.ExportFile(await handler.DownloadAsync(grant.Key));
    }
}

public static class ExportFileResults
{
    /// <summary>Sends a pipeline result: the file plus non-secret headers the screen may show (classification, watermark yes/no, audit id).</summary>
    public static FileContentResult ExportFile(this ControllerBase c, ExportResult r)
    {
        c.Response.Headers["X-Export-Audit-Id"] = r.AuditId?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (r.Classification is { } cls) c.Response.Headers["X-Export-Classification"] = cls;
        c.Response.Headers["X-Export-Watermarked"] = r.Watermarked ? "1" : "0";
        return c.File(r.File.Content, r.File.ContentType, r.File.FileName);
    }
}
