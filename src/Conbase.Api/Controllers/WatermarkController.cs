using Conbase.Api.Infrastructure;
using Conbase.Application.Documents;
using Conbase.Application.Security;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// Cài đặt → Bảo mật → Watermark (V090). Settings, versions, preview and logos need sec.watermark.manage (checked in
/// <see cref="WatermarkSettingsService"/>); "ui" and "effective" return only the signed-in user's own watermark (any signed-in user).
/// </summary>
[Route("api/security/watermark")]
public sealed class WatermarkController(WatermarkSettingsService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<WatermarkSettingsView>>> Get() => Ok(await svc.GetAsync());
    [HttpPut] public async Task<ActionResult<ApiResponse<WatermarkSettingsView>>> Save(WatermarkPolicyInput input) => Ok(await svc.SaveAsync(input));

    [HttpGet("versions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<WatermarkVersionItem>>>> Versions() => Ok(await svc.VersionsAsync());
    [HttpGet("versions/{versionNo:int}")]
    public async Task<ActionResult<ApiResponse<WatermarkPolicySnapshot>>> Version(int versionNo) => Ok(await svc.VersionAsync(versionNo));
    [HttpPost("versions/{versionNo:int}/restore")]
    public async Task<ActionResult<ApiResponse<WatermarkSettingsView>>> Restore(int versionNo, WatermarkRestoreInput input) =>
        Ok(await svc.RestoreAsync(versionNo, input));

    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<WatermarkPreviewResult>>> Preview(WatermarkPreviewInput input) => Ok(await svc.PreviewAsync(input));

    [HttpGet("effective")]
    public async Task<ActionResult<ApiResponse<WatermarkDecisionView>>> Effective([FromQuery] WatermarkScopeQuery q) => Ok(await svc.EffectiveAsync(q));

    [HttpGet("ui")]
    public async Task<ActionResult<ApiResponse<WatermarkUiView?>>> Ui()
    {
        Response.Headers.CacheControl = "private, no-store";
        return Ok(await svc.UiAsync());
    }

    [HttpGet("assets")] public async Task<ActionResult<ApiResponse<IReadOnlyList<WatermarkAssetDto>>>> Assets() => Ok(await svc.AssetsAsync());

    [HttpPost("assets"), RequestSizeLimit(WatermarkLimits.MaxLogoBytes + 64 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<WatermarkAssetDto>>> Upload([FromForm] AssetForm form) =>
        Created(await svc.UploadAssetAsync(form.Incoming(), form.Name, form.Kind));

    [HttpGet("assets/{id:long}/content")]
    public async Task<ExportActionResult> AssetContent(long id)
    {
        // sec.watermark.manage + tenant checked in the service (404 otherwise), then the Export Security Pipeline like every other file
        var (content, contentType) = await svc.AssetContentAsync(id);
        var name = $"watermark-logo-{id}" + (contentType == "image/png" ? ".png" : ".jpg");
        return await this.ExportAsync(new ExportRequest(ExportModules.Security, ExportDocumentTypes.WatermarkLogo, ExportFormats.FromFileName(name), name,
            EntityName: "sec.WatermarkAsset", EntityId: id, Purpose: ExportPurposes.Download), () => Task.FromResult(new ExportFile(content, contentType, name)));
    }

    [HttpPost("assets/{id:long}/archive")]
    public async Task<ActionResult<ApiResponse<WatermarkAssetDto>>> Archive(long id, [FromQuery] bool archived = true) => Ok(await svc.ArchiveAssetAsync(id, archived));

    public sealed class AssetForm
    {
        public IFormFile? File { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }

        public IncomingFile Incoming() => File is null
            ? throw ValidationException.For("file", "Chưa chọn tệp.")
            : new IncomingFile(File.FileName, File.ContentType, File.Length, File.OpenReadStream);
    }
}
