using Conbase.Application.Abstractions;
using Conbase.Application.Construction;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Work;

// ---- D6-04 (V126, BAD-030 §3.2): work orders ----------------------------------------------------------------------------------------------------
// A work order is a project task (prj.ProjectTask, TaskType = WORK_ORDER) carrying a BOQ item, an assigned quantity and who does it – a subcontract
// of the project OR a crew. No second task system: status, assignee, members, comments, attachments, board and Gantt are the task's own. Cancelling
// the task (status in the CANCELLED group) frees its quantity. The quantity actually executed comes from progress reports by contract
// (ops.ProgressEntry.ContractId) and the subcontract acceptances, both shown next to the assigned quantity.

public static class WorkOrderValues
{
    public const string TaskType = "WORK_ORDER";
}

public sealed record WorkOrderInput(long ProjectId, long BoqItemId, decimal AssignedQuantity, long? ContractId, long? CrewId, string? Title, string? Description,
    long? AssigneeUserId, DateOnly? StartDate, DateOnly? DueDate, string Priority = "MEDIUM");
public sealed record WorkOrderQuantityInput(decimal AssignedQuantity);

/// <summary>A work order with the quantity verified on site for its subcontract and the quantity accepted (approved acceptances) on that contract.
/// For a crew, verified / accepted are null (progress is reported by contract, not by crew).</summary>
public sealed record WorkOrderItem(long TaskId, string? TaskNo, long ProjectId, string Title, string StatusCode, string StatusName, string Category,
    long BoqItemId, string? ItemNo, string? BoqDescription, string? UomCode, decimal AssignedQuantity, long? ContractId, string? ContractNo,
    string? PartnerName, long? CrewId, string? CrewName, long? AssigneeUserId, string? AssigneeName, DateOnly? DueDate, decimal? Verified, decimal? Accepted);

/// <summary>A subcontract line usable for a work order: the contract quantity (incl. approved variations) and what open work orders already hold.</summary>
public sealed record WorkOrderContractLine(long ContractId, string ContractNo, string ContractType, string Direction, string Status, decimal ContractQuantity,
    decimal Assigned);

public interface IWorkOrderRepository
{
    Task<PagedResult<WorkOrderItem>> ListAsync(long tenantId, long projectId, long? contractId, long? crewId, bool openOnly, int page, int pageSize);
    Task<WorkOrderItem?> GetAsync(long tenantId, long taskId);
    Task<WorkOrderContractLine?> ContractLineAsync(long tenantId, long companyId, long projectId, long contractId, long boqItemId, long? exceptTaskId);
    Task SetWorkOrderAsync(long taskId, long boqItemId, decimal quantity, long? contractId, long? crewId, long userId);
    Task<bool> SetQuantityAsync(long taskId, decimal quantity, long userId);
}

public sealed class WorkOrderService(IWorkOrderRepository repo, WorkTaskService tasks, IConstructionRepository construction, ISiteResourceRepository crews,
    ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    public async Task<PagedResult<WorkOrderItem>> ListAsync(long projectId, long? contractId, long? crewId, bool openOnly, int page, int pageSize)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        _ = await construction.ProjectAsync(me.TenantId, me.CompanyId, projectId) ?? throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, Permissions.WorkTask.View);
        return await repo.ListAsync(me.TenantId, projectId, contractId, crewId, openOnly, Math.Max(1, page), Math.Clamp(pageSize, 1, 200));
    }

    public async Task<WorkOrderItem> GetAsync(long taskId)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.View);
        var w = await repo.GetAsync(me.TenantId, taskId) ?? throw new NotFoundException("Lệnh giao việc", taskId);
        await authz.EnsureProjectAccessAsync(w.ProjectId, Permissions.WorkTask.View);
        return w;
    }

    public async Task<WorkOrderItem> CreateAsync(WorkOrderInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        _ = await construction.ProjectAsync(me.TenantId, me.CompanyId, input.ProjectId) ?? throw new NotFoundException("Dự án", input.ProjectId);
        await authz.EnsureProjectAccessAsync(input.ProjectId, Permissions.WorkTask.Manage);
        var boq = await construction.BoqQuantityAsync(me.TenantId, input.ProjectId, input.BoqItemId, null)
            ?? throw ValidationException.For("boqItemId", "Công tác BOQ phải thuộc BOQ đã duyệt của dự án.");
        var qty = ValidateQuantity(input.AssignedQuantity);
        if ((input.ContractId is null) == (input.CrewId is null))
            throw ValidationException.For("contractId", "Giao cho đúng một bên: hợp đồng thầu phụ HOẶC tổ đội.");
        string assignee;
        if (input.CrewId is { } crewId)
        {
            var crew = await crews.CrewRowAsync(me.TenantId, me.CompanyId, crewId) ?? throw ValidationException.For("crewId", "Tổ đội không tồn tại.");
            if (!crew.IsActive) throw ValidationException.For("crewId", "Tổ đội đã ngừng hoạt động.");
            assignee = crew.CrewName;
        }
        else assignee = (await ContractLineAsync(input.ProjectId, input.ContractId!.Value, input.BoqItemId, qty, null)).ContractNo;
        var title = string.IsNullOrWhiteSpace(input.Title) ? $"Giao việc {boq.ItemNo} – {qty:0.###} – {assignee}" : input.Title.Trim();
        if (title.Length > 300) title = title[..300];
        return await db.InTransactionAsync(async () =>
        {
            var task = await tasks.CreateAsync(new TaskInput(input.ProjectId, null, title, input.Description, input.Priority, input.AssigneeUserId,
                boq.WbsItemId, input.StartDate, input.DueDate, null, null, false));
            var id = task.Task.Id;
            // re-checked inside the transaction: two orders on the same contract line at once cannot both pass
            if (input.ContractId is { } cid) await ContractLineAsync(input.ProjectId, cid, input.BoqItemId, qty, id);
            await repo.SetWorkOrderAsync(id, input.BoqItemId, qty, input.ContractId, input.CrewId, me.UserId);
            await audit.WriteAsync("CREATE_WORK_ORDER", TaskValues.EntityName, id, null,
                new { input.ProjectId, input.BoqItemId, AssignedQuantity = qty, input.ContractId, input.CrewId });
            return (await repo.GetAsync(me.TenantId, id))!;
        });
    }

    public async Task<WorkOrderItem> SetQuantityAsync(long taskId, WorkOrderQuantityInput input)
    {
        var w = await repo.GetAsync(me.TenantId, taskId) ?? throw new NotFoundException("Lệnh giao việc", taskId);
        await authz.EnsurePermissionAsync(Permissions.WorkTask.Manage);
        await authz.EnsureProjectAccessAsync(w.ProjectId, Permissions.WorkTask.Manage);
        if (!TaskValues.Open.Contains(w.Category)) throw new BusinessRuleException("TASK_CLOSED", "Lệnh giao việc đã hoàn thành hoặc đã hủy.");
        var qty = ValidateQuantity(input.AssignedQuantity);
        if (w.Verified is { } v && qty < v)
            throw ValidationException.For("assignedQuantity", $"Khối lượng giao không nhỏ hơn khối lượng hiện trường đã xác nhận ({v:0.###}).");
        return await db.InTransactionAsync(async () =>
        {
            if (w.ContractId is { } cid) await ContractLineAsync(w.ProjectId, cid, w.BoqItemId, qty, taskId);
            if (!await repo.SetQuantityAsync(taskId, qty, me.UserId)) throw new NotFoundException("Lệnh giao việc", taskId);
            await audit.WriteAsync("UPDATE_WORK_ORDER", TaskValues.EntityName, taskId, new { w.AssignedQuantity }, new { AssignedQuantity = qty });
            return (await repo.GetAsync(me.TenantId, taskId))!;
        });
    }

    private static decimal ValidateQuantity(decimal q)
    {
        if (q <= 0 || q > 999_999_999m || Math.Round(q, 6) != q)
            throw ValidationException.For("assignedQuantity", "Khối lượng giao phải lớn hơn 0 (tối đa 6 chữ số lẻ).");
        return q;
    }

    /// <summary>Subcontract of the project with a line on the BOQ item; open work orders on that line may not exceed its quantity.</summary>
    private async Task<WorkOrderContractLine> ContractLineAsync(long projectId, long contractId, long boqItemId, decimal qty, long? exceptTaskId)
    {
        var c = await repo.ContractLineAsync(me.TenantId, me.CompanyId, projectId, contractId, boqItemId, exceptTaskId)
            ?? throw ValidationException.For("contractId", "Hợp đồng không thuộc dự án hoặc không có dòng cho công tác BOQ đã chọn.");
        if (c.ContractType != "SUBCONTRACT" || c.Direction != "COST")
            throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} không phải hợp đồng thầu phụ.");
        if (c.Status != ContractStatus.Active) throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} chưa có hiệu lực hoặc đã kết thúc.");
        if (c.Assigned + qty > c.ContractQuantity)
            throw new BusinessRuleException("WORK_ORDER_EXCEEDS_CONTRACT",
                $"Khối lượng giao lũy kế {c.Assigned + qty:0.###} vượt khối lượng hợp đồng {c.ContractQuantity:0.###} của {c.ContractNo} cho công tác này.");
        return c;
    }
}
