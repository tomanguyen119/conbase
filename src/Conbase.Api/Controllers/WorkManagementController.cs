using Conbase.Application.Documents;
using Conbase.Application.Work;
using Conbase.Shared;
using Conbase.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Sec = Conbase.Application.Security;

namespace Conbase.Api.Controllers;

/// <summary>
/// Work Management (phase 1): project tasks with subtasks, a configurable status workflow, members, checklist, comments and attachments.
/// Every rule – scope, transitions, WIP limits, approval, optimistic concurrency – is enforced in <see cref="WorkTaskService"/>.
/// </summary>
[Route("api/work")]
public sealed class WorkManagementController(WorkTaskService svc) : ApiControllerBase
{
    [HttpGet("workflow")] public async Task<ActionResult<ApiResponse<TaskWorkflowDto>>> Workflow() => Ok(await svc.WorkflowAsync());
    [HttpPut("workflow")]
    public async Task<ActionResult<ApiResponse<TaskWorkflowDto>>> SaveWorkflow(TaskWorkflowInput input) => Ok(await svc.SaveWorkflowAsync(input));

    [HttpGet("my")] public async Task<ActionResult<ApiResponse<MyWork>>> MyWork() => Ok(await svc.MyWorkAsync());
    [HttpGet("board")] public async Task<ActionResult<ApiResponse<TaskBoard>>> Board([FromQuery] long projectId) => Ok(await svc.BoardAsync(projectId));

    [HttpGet("tasks")] public async Task<ActionResult<ApiResponse<PagedResult<TaskListItem>>>> List([FromQuery] TaskQuery q) => Ok(await svc.ListAsync(q));
    [HttpPost("tasks")] public async Task<ActionResult<ApiResponse<TaskDetail>>> Create(TaskInput input) => Created(await svc.CreateAsync(input));
    [HttpGet("tasks/{id:long}")] public async Task<ActionResult<ApiResponse<TaskDetail>>> Get(long id) => Ok(await svc.GetAsync(id));
    [HttpPut("tasks/{id:long}")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> Update(long id, TaskInput input) => Ok(await svc.UpdateAsync(id, input));
    [HttpDelete("tasks/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(long id, [FromQuery] string? rowVersion)
    {
        await svc.DeleteAsync(id, new TaskDeleteInput(rowVersion));
        return Ok(true);
    }

    [HttpPost("tasks/{id:long}/status")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> Status(long id, TaskStatusChangeInput input) => Ok(await svc.ChangeStatusAsync(id, input));
    [HttpPost("tasks/{id:long}/progress")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> Progress(long id, TaskProgressInput input) => Ok(await svc.SetProgressAsync(id, input));
    [HttpPost("tasks/{id:long}/sync-wbs")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> SyncWbs(long id) => Ok(await svc.SyncFromWbsAsync(id));

    [HttpPost("tasks/{id:long}/members")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> AddMember(long id, TaskMemberInput input) => Ok(await svc.AddMemberAsync(id, input));
    [HttpDelete("tasks/{id:long}/members/{memberId:long}")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> RemoveMember(long id, long memberId) => Ok(await svc.RemoveMemberAsync(id, memberId));
    [HttpPost("tasks/{id:long}/watch")] public async Task<ActionResult<ApiResponse<TaskDetail>>> Watch(long id) => Ok(await svc.WatchAsync(id));

    [HttpPost("tasks/{id:long}/checklist")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> AddChecklist(long id, TaskChecklistInput input) => Ok(await svc.AddChecklistAsync(id, input));
    [HttpPut("tasks/{id:long}/checklist/{itemId:long}")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> UpdateChecklist(long id, long itemId, TaskChecklistInput input) =>
        Ok(await svc.UpdateChecklistAsync(id, itemId, input));
    [HttpDelete("tasks/{id:long}/checklist/{itemId:long}")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> DeleteChecklist(long id, long itemId) => Ok(await svc.DeleteChecklistAsync(id, itemId));

    [HttpPost("tasks/{id:long}/comments")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> Comment(long id, TaskCommentInput input) => Ok(await svc.CommentAsync(id, input));

    [HttpPost("tasks/{id:long}/attachments"), RequestSizeLimit(DocumentService.MaxFileSize + 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<TaskDetail>>> AddAttachment(long id, [FromForm] AttachmentForm form) =>
        Ok(await svc.AddAttachmentAsync(id, form.Incoming()));

    [HttpGet("tasks/{id:long}/attachments/{documentId:long}")]
    public async Task<ExportActionResult> AttachmentFile(long id, long documentId)
    {
        var file = await svc.AttachmentFileAsync(id, documentId); // task visible to the caller + the document is attached to it, else 404
        return await this.ExportStoredAsync(new Sec.ExportRequest(Sec.ExportModules.Work, Sec.ExportDocumentTypes.TaskAttachment,
            Sec.ExportFormats.FromFileName(file.FileName), file.FileName, file.DocumentCode, "doc.Document", documentId, file.ProjectId,
            Sec.ExportFiles.ClassificationOf(file.Confidentiality), Purpose: Sec.ExportPurposes.Download), file);
    }

    public sealed class AttachmentForm
    {
        public IFormFile? File { get; set; }

        public IncomingFile Incoming() => File is null
            ? throw ValidationException.For("file", "Chưa chọn tệp.")
            : new IncomingFile(File.FileName, File.ContentType, File.Length, File.OpenReadStream);
    }
}

/// <summary>Gantt of a project's tasks (V085): read, preview a reschedule or a new link (nothing saved), apply what the user confirmed.</summary>
[Route("api/work/gantt")]
public sealed class GanttController(GanttService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<GanttView>>> Get([FromQuery] long projectId, [FromQuery] long? baselineId) =>
        Ok(await svc.GetAsync(projectId, baselineId));
    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<GanttPreview>>> Preview(GanttPreviewInput input) => Ok(await svc.PreviewAsync(input));
    [HttpPost("apply")] public async Task<ActionResult<ApiResponse<GanttView>>> Apply(GanttApplyInput input) => Ok(await svc.ApplyAsync(input));
    [HttpPost("dependencies")]
    public async Task<ActionResult<ApiResponse<GanttView>>> AddDependency(GanttDependencyInput input) => Ok(await svc.AddDependencyAsync(input));
    [HttpDelete("dependencies/{id:long}")]
    public async Task<ActionResult<ApiResponse<GanttView>>> RemoveDependency(long id, [FromQuery] long projectId) => Ok(await svc.RemoveDependencyAsync(projectId, id));
}
