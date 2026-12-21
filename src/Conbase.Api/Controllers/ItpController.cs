using Conbase.Api.Infrastructure;
using Conbase.Application.Quality;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

/// <summary>
/// D6-05 (V127): kế hoạch kiểm tra và thử nghiệm (ITP) / điểm dừng – phân hệ "Hiện trường – chất lượng – an toàn" (ModuleCatalog: site).
/// Kiểm quyền và phạm vi dự án trong <see cref="ItpService"/>; tenant / công ty lấy từ danh tính đã xác thực.
/// </summary>
[Route("api/quality/itp")]
public sealed class ItpController(ItpService svc) : ApiControllerBase
{
    /// <summary>ITP của dự án (kèm ITP dùng chung) – không có projectId: ITP dùng chung của công ty.</summary>
    [HttpGet("plans")] public async Task<ActionResult<ApiResponse<IReadOnlyList<ItpPlanListItem>>>> List([FromQuery] long? projectId) => Ok(await svc.ListAsync(projectId));
    [HttpGet("plans/{id:long}")] public async Task<ActionResult<ApiResponse<ItpPlanDto>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPost("plans")] public async Task<ActionResult<ApiResponse<ItpPlanDto>>> Create(ItpPlanInput input) => Created(await svc.CreateAsync(input));
    [HttpPut("plans/{id:long}")] public async Task<ActionResult<ApiResponse<ItpPlanDto>>> Update(long id, ItpPlanInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpPost("plans/{id:long}/activate")] public async Task<ActionResult<ApiResponse<ItpPlanDto>>> Activate(long id, ItpStatusInput input) => Ok(await svc.SetStatusAsync(id, true, input));
    [HttpPost("plans/{id:long}/deactivate")] public async Task<ActionResult<ApiResponse<ItpPlanDto>>> Deactivate(long id, ItpStatusInput input) => Ok(await svc.SetStatusAsync(id, false, input));
    [HttpDelete("plans/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id, [FromQuery] string? rowVersion) { await svc.DeleteAsync(id, rowVersion); return Ok(true); }

    /// <summary>Trạng thái bước kiểm theo hạng mục WBS cấp cuối của dự án (dưới wbsItemId nếu có).</summary>
    [HttpGet("projects/{projectId:long}/status")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<HoldPointStatus>>>> Status(long projectId, [FromQuery] long? wbsItemId) => Ok(await svc.StatusAsync(projectId, wbsItemId));

    /// <summary>Cảnh báo / chặn trước khi báo cáo tiến độ (progressEntryId: báo cáo đã lập – xét theo thời điểm lập).</summary>
    [HttpGet("projects/{projectId:long}/check-progress")]
    public async Task<ActionResult<ApiResponse<HoldPointCheck>>> CheckProgress(long projectId, [FromQuery] long wbsItemId, [FromQuery] decimal progressPercent,
        [FromQuery] long? progressEntryId) => Ok(await svc.CheckProgressAsync(projectId, wbsItemId, progressPercent, progressEntryId));

    /// <summary>Gợi ý lập NCR cho phiếu kiểm tra FAIL – không lập gì; NCR lập qua POST /api/projects/{projectId}/ncrs sau khi người dùng xác nhận.</summary>
    [HttpGet("inspections/{inspectionId:long}/ncr-suggestion")]
    public async Task<ActionResult<ApiResponse<NcrSuggestion>>> NcrSuggestion(long inspectionId) => Ok(await svc.NcrSuggestionAsync(inspectionId));

    [HttpGet("settings")] public async Task<ActionResult<ApiResponse<ItpSettingsDto>>> Settings() => Ok(await svc.SettingsAsync());
    [HttpPut("settings")] public async Task<ActionResult<ApiResponse<ItpSettingsDto>>> SaveSettings(ItpSettingsInput input) => Ok(await svc.SaveSettingsAsync(input));
}
