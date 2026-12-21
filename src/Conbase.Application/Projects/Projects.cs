using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Partners;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Projects;

public sealed class ProjectQuery : ListQuery
{
    public long? ProjectManagerUserId { get; set; }
    public long? InvestorPartnerId { get; set; }
}

public sealed record ProjectListItem(long Id, string ProjectCode, string ProjectName, long InvestorPartnerId, string InvestorName, decimal ContractValue,
    decimal BudgetAmount, decimal ProgressPercent, DateOnly? StartDate, DateOnly? PlannedEndDate, long? ProjectManagerUserId, string? ProjectManagerName,
    string Status, bool IsDelayed);

public sealed record ProjectMemberDto(long Id, long UserId, string FullName, string? Email, string ProjectRole, DateOnly? FromDate, DateOnly? ToDate, bool IsActive);

/// <summary>Counts of linked records across modules – the project is the data hub.</summary>
public sealed record ProjectLinks(int Contracts, int Boqs, int PurchaseRequests, int PurchaseOrders, int WorkPackages, int Acceptances,
    int Documents, int OpenPayables, int Risks, int Tasks);

public sealed record ProjectDetail(long Id, string ProjectCode, string ProjectName, long InvestorPartnerId, string InvestorName,
    long? MainContractorPartnerId, string? MainContractorName, long? ProjectTypeId, string? ProjectTypeName, long? BranchId, string? BranchName,
    long? OpportunityId, string? Location, decimal ContractValue, decimal BudgetAmount, long CurrencyId, string CurrencyCode,
    DateOnly? StartDate, DateOnly? PlannedEndDate, DateOnly? ActualEndDate, long? ProjectManagerUserId, string? ProjectManagerName,
    decimal ProgressPercent, string? Description, string Status, string RowVersion, DateTime CreatedAt,
    IReadOnlyList<ProjectMemberDto> Members, ProjectLinks Links, ProjectContractRef? InvestorContract = null);

/// <summary>The project's main revenue contract (with the investor or the main contractor). Its current value is the project's contract value.</summary>
public sealed record ProjectContractRef(long Id, string ContractNo, string ContractName, string ContractType, long PartnerId, string PartnerName,
    decimal CurrentValue, DateOnly? SignedDate, string Status);

public sealed record InvestorContractInput(long? ContractId);

public sealed record ProjectInput(string? ProjectCode, string ProjectName, long InvestorPartnerId, long? MainContractorPartnerId, long? ProjectTypeId,
    long? BranchId, long? OpportunityId, string? Location, decimal ContractValue, decimal BudgetAmount, string CurrencyCode, DateOnly? StartDate,
    DateOnly? PlannedEndDate, long? ProjectManagerUserId, string? Description, string? RowVersion = null);

public sealed record StatusChangeInput(string Status, string? Reason);
public sealed record MemberInput(long UserId, string ProjectRole, DateOnly? FromDate, DateOnly? ToDate);

public interface IProjectRepository
{
    Task<PagedResult<ProjectListItem>> ListAsync(long tenantId, long companyId, ProjectQuery q, ProjectScope scope, long userId, DateOnly today);
    Task<ProjectDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<bool> CodeExistsAsync(long companyId, string code, long? excludeId);
    Task<long> InsertAsync(long tenantId, long companyId, ProjectInput input, long currencyId, long userId);
    Task<bool> UpdateAsync(long tenantId, long companyId, long id, ProjectInput input, long currencyId, byte[] rowVersion, long userId);
    Task SetStatusAsync(long id, string status, DateOnly? actualEndDate, long userId);
    /// <summary>Moves the project only while it is still in <paramref name="from"/>; false when someone else changed the status first.</summary>
    Task<bool> TransitionStatusAsync(long id, string from, string to, DateOnly? actualEndDate, long userId);
    /// <summary>Documents of the project that are not finished yet – they block COMPLETED / CLOSED.</summary>
    Task<ProjectOpenItems> OpenItemsAsync(long projectId);
    Task<bool> IsInScopeAsync(long tenantId, long companyId, long id, ProjectScope scope, long userId);
    Task<long?> FindCurrencyIdAsync(string code);
    Task<bool> LookupValueValidAsync(long tenantId, long id, string typeCode);
    Task<bool> BranchValidAsync(long tenantId, long companyId, long id);
    Task<bool> UserValidAsync(long tenantId, long id);
    Task<bool> OpportunityValidAsync(long tenantId, long companyId, long id);
    Task<long> AddMemberAsync(long tenantId, long projectId, MemberInput input, long userId);
    Task<bool> MemberExistsAsync(long projectId, long userId, string role);
    Task<bool> RemoveMemberAsync(long projectId, long memberId);
    /// <summary>True when any business transaction references the project (then it can never be deleted).</summary>
    Task<bool> HasTransactionsAsync(long projectId);
    Task SoftDeleteAsync(long id, long userId);
    /// <summary>A contract of the company as a candidate investor contract (any project, so the caller can check it belongs to this one).</summary>
    Task<InvestorContractCandidate?> InvestorContractCandidateAsync(long tenantId, long companyId, long contractId);
    /// <summary>Sets or clears the link. When set, ContractValue is copied from the contract's current value in the same statement.</summary>
    Task SetInvestorContractAsync(long projectId, long? contractId, long userId);
}

/// <summary>
/// Unfinished documents of a project: acceptances (DRAFT / PENDING_APPROVAL), payment claims (DRAFT / PENDING_APPROVAL / SUBMITTED),
/// NCRs (OPEN / IN_PROGRESS), final settlements of its contracts (DRAFT / PENDING_APPROVAL) and – BAD-018 – equipment still assigned to it (an
/// ACTIVE assignment: the machine is IN_USE on the site; its daily rate would otherwise be charged after the project is completed / closed).
/// </summary>
public sealed record ProjectOpenItems(int Acceptances, int PaymentClaims, int Ncrs, int FinalSettlements, int Equipment)
{
    public bool Any => Acceptances + PaymentClaims + Ncrs + FinalSettlements + Equipment > 0;

    /// <summary>W2: the open documents themselves (first ones of each kind) for the error details; empty when not read.</summary>
    public IReadOnlyList<ProjectOpenItem> Items { get; init; } = [];

    /// <summary>W2: error details – kind (acceptances / paymentClaims / ncrs / finalSettlements / equipment) → "id|số|trạng thái" (final settlement: id and số
    /// of its contract; equipment: id and code of the machine, status IN_USE).</summary>
    public IReadOnlyDictionary<string, string[]> Details() =>
        Items.GroupBy(i => i.Kind).ToDictionary(g => g.Key, g => g.Select(i => $"{i.Id}|{i.DocNo}|{i.Status}").ToArray());

    public string Describe()
    {
        var parts = new List<string>();
        if (Acceptances > 0) parts.Add($"{Acceptances} biên bản nghiệm thu chưa duyệt");
        if (PaymentClaims > 0) parts.Add($"{PaymentClaims} hồ sơ thanh toán chưa hoàn tất");
        if (Ncrs > 0) parts.Add($"{Ncrs} NCR chưa đóng");
        if (FinalSettlements > 0) parts.Add($"{FinalSettlements} quyết toán chưa duyệt");
        if (Equipment > 0) parts.Add($"{Equipment} thiết bị đang điều động (thu hồi trước)");
        return string.Join(", ", parts);
    }
}

/// <summary>W2: one open document blocking completion / closing (<see cref="ProjectOpenItems.Details"/>).</summary>
public sealed record ProjectOpenItem(string Kind, long Id, string DocNo, string Status);

/// <summary>PROJECT_HAS_OPEN_ITEMS (422) with the open documents in the error details, so the client can list and link them.</summary>
public sealed class ProjectHasOpenItemsException(string message, IReadOnlyDictionary<string, string[]> details)
    : AppException("PROJECT_HAS_OPEN_ITEMS", message, 422, details);

public sealed record InvestorContractCandidate(long Id, long ProjectId, string ContractNo, string ContractType, long PartnerId, string Status);

public sealed class ProjectService(
    IProjectRepository repo, IPartnerRepository partners, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    INumberingService numbering, WorkflowService workflow, IClock clock, IBusinessEvents events, WorkflowObsoleteCanceller obsoleteWorkflow,
    ProjectCloseChecks closeChecks)
{
    public async Task<PagedResult<ProjectListItem>> ListAsync(ProjectQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        if (q.Status is not null && !ProjectStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Project.View);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, clock.Today);
    }

    public async Task<ProjectDetail> GetAsync(long id)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.View);
        return await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
    }

    public async Task<ProjectDetail> CreateAsync(ProjectInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.Create);
        var (clean, currencyId) = await ValidateAsync(input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            var code = clean.ProjectCode ?? await numbering.NextAsync("PROJECT", "DA");
            if (clean.ProjectCode is null && await repo.CodeExistsAsync(me.CompanyId, code, null))
                throw new ConflictException("Mã dự án tự sinh bị trùng, vui lòng nhập mã thủ công.");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, clean with { ProjectCode = code }, currencyId, me.UserId);
            if (clean.ProjectManagerUserId is { } pm)
                await repo.AddMemberAsync(me.TenantId, newId, new MemberInput(pm, "PROJECT_MANAGER", clean.StartDate, null), me.UserId);
            await audit.WriteAsync("CREATE", "prj.Project", newId, null, clean with { ProjectCode = code });
            await events.PublishAsync(AiOs.BusinessEventTypes.ProjectCreated, "prj.Project", newId,
                new { projectId = newId, projectCode = code, projectName = clean.ProjectName, budgetAmount = clean.BudgetAmount, startDate = clean.StartDate },
                newId, $"project:{newId}:created");
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<ProjectDetail> UpdateAsync(long id, ProjectInput input)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.Update);
        var before = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
        if (before.Status is ProjectStatus.Closed or ProjectStatus.Cancelled)
            throw new BusinessRuleException("PROJECT_LOCKED", "Dự án đã đóng/hủy, không thể chỉnh sửa.");
        var (clean, currencyId) = await ValidateAsync(input with { ProjectCode = input.ProjectCode ?? before.ProjectCode }, id);
        if (before.InvestorContract is { } link)
        {
            // The contract value comes from the linked investor contract; the counterpart must stay the party of that contract.
            clean = clean with { ContractValue = before.ContractValue };
            if (!PartnerMatches(link.ContractType, link.PartnerId, clean.InvestorPartnerId, clean.MainContractorPartnerId))
                throw ValidationException.For(link.ContractType == "INVESTOR" ? "investorPartnerId" : "mainContractorPartnerId",
                    $"Phải khớp với bên ký hợp đồng {link.ContractNo} ({link.PartnerName}) đã chọn làm HĐ chủ đầu tư của dự án – bỏ liên kết trước nếu cần đổi.");
        }
        if (before.Status != ProjectStatus.Planning && clean.ContractValue != before.ContractValue)
            throw new BusinessRuleException("CONTRACT_VALUE_LOCKED", "Giá trị hợp đồng chỉ thay đổi qua phụ lục/phát sinh sau khi dự án kích hoạt.");
        var rv = PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateAsync(me.TenantId, me.CompanyId, id, clean, currencyId, rv, me.UserId))
                throw new ConflictException("Dự án đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var after = await repo.GetAsync(me.TenantId, me.CompanyId, id);
            await audit.WriteAsync("UPDATE", "prj.Project", id, before, after);
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>
    /// Chooses which revenue contract of the project is its contract with the investor (or with the main contractor when the company is a subcontractor).
    /// The contract must belong to this project, be signed with the project's investor / main contractor and not be cancelled. The project's contract
    /// value then follows that contract (original value + approved variations). Clearing the link keeps the last value.
    /// </summary>
    public async Task<ProjectDetail> SetInvestorContractAsync(long id, InvestorContractInput input)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.Update);
        await authz.EnsurePermissionAsync(Permissions.Contract.View);
        var p = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
        if (p.Status is ProjectStatus.Closed or ProjectStatus.Cancelled)
            throw new BusinessRuleException("PROJECT_LOCKED", "Dự án đã đóng/hủy, không thể chỉnh sửa.");
        if (input.ContractId is { } cid)
        {
            var c = await repo.InvestorContractCandidateAsync(me.TenantId, me.CompanyId, cid);
            if (c is null || c.ProjectId != id) throw ValidationException.For("contractId", "Hợp đồng không thuộc dự án này.");
            if (c.ContractType is not ("INVESTOR" or "MAIN_CONTRACTOR"))
                throw ValidationException.For("contractId", "Chỉ chọn hợp đồng với chủ đầu tư hoặc tổng thầu (hợp đồng doanh thu).");
            if (c.Status is ContractStatus.Cancelled) throw ValidationException.For("contractId", "Hợp đồng đã hủy.");
            if (!PartnerMatches(c.ContractType, c.PartnerId, p.InvestorPartnerId, p.MainContractorPartnerId))
                throw ValidationException.For("contractId", c.ContractType == "INVESTOR"
                    ? "Bên ký hợp đồng phải là chủ đầu tư của dự án."
                    : "Bên ký hợp đồng phải là tổng thầu của dự án (nhập Tổng thầu trong thông tin dự án trước).");
        }
        if (p.InvestorContract?.Id == input.ContractId) return p;
        await db.InTransactionAsync(async () =>
        {
            await repo.SetInvestorContractAsync(id, input.ContractId, me.UserId);
            var after = await repo.GetAsync(me.TenantId, me.CompanyId, id);
            await audit.WriteAsync("LINK_INVESTOR_CONTRACT", "prj.Project", id,
                new { InvestorContractId = p.InvestorContract?.Id, p.ContractValue }, new { InvestorContractId = input.ContractId, after!.ContractValue });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    /// <summary>INVESTOR contracts are signed with the project's investor; MAIN_CONTRACTOR contracts with its main contractor (the investor when none is set).</summary>
    public static bool PartnerMatches(string contractType, long contractPartnerId, long investorPartnerId, long? mainContractorPartnerId) =>
        contractType == "INVESTOR" ? contractPartnerId == investorPartnerId : contractPartnerId == (mainContractorPartnerId ?? investorPartnerId);

    /// <summary>PLANNING → ACTIVE requires approval through the workflow engine.</summary>
    public async Task<long> SubmitActivationAsync(long id)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.Update);
        var p = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
        if (p.Status != ProjectStatus.Planning) throw new BusinessRuleException("INVALID_STATUS", "Chỉ dự án ở trạng thái Lập kế hoạch mới được trình kích hoạt.");
        if (p.ProjectManagerUserId is null || p.StartDate is null || p.PlannedEndDate is null)
            throw new BusinessRuleException("INCOMPLETE_PROJECT", "Cần có Giám đốc dự án, ngày bắt đầu và ngày kết thúc dự kiến trước khi trình kích hoạt.");
        return await db.InTransactionAsync(() => workflow.SubmitAsync(new SubmitRequest(
            DocumentTypes.ProjectActivation, p.Id, p.ProjectCode, $"Kích hoạt dự án {p.ProjectCode} – {p.ProjectName}", p.ContractValue, p.Id, p.BranchId)));
    }

    public async Task<ProjectDetail> ChangeStatusAsync(long id, StatusChangeInput input)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.Approve);
        var p = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
        if (!ProjectStatus.CanTransition(p.Status, input.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển trạng thái {p.Status} → {input.Status}.");
        var reason = AdminService.Optional(input.Reason, "reason", 1000);
        if (input.Status is ProjectStatus.Cancelled or ProjectStatus.OnHold && reason is null) throw ValidationException.For("reason", "Vui lòng nhập lý do.");
        await db.InTransactionAsync(async () =>
        {
            // BAD-001/BAD-018 open documents (always on, PROJECT_HAS_OPEN_ITEMS) + D6-03 checks the company switched on (PROJECT_CLOSE_BLOCKED)
            if (input.Status is ProjectStatus.Completed or ProjectStatus.Closed)
                await closeChecks.EnsureCanCloseAsync(id, input.Status, await repo.OpenItemsAsync(id));
            if (!await repo.TransitionStatusAsync(id, p.Status, input.Status, input.Status == ProjectStatus.Completed ? clock.Today : null, me.UserId))
                throw new ConflictException("Trạng thái dự án vừa được người khác thay đổi. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            // A request to activate the project that is still pending must not re-open it once it is cancelled / on hold.
            if (input.Status is ProjectStatus.Cancelled or ProjectStatus.OnHold)
                await obsoleteWorkflow.CancelAsync(DocumentTypes.ProjectActivation, id,
                    $"Dự án đã chuyển sang trạng thái {input.Status} – yêu cầu kích hoạt không còn hiệu lực. Lý do: {reason}");
            await audit.WriteAsync("CHANGE_STATUS", "prj.Project", id, new { p.Status }, new { input.Status, reason });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<ProjectDetail> AddMemberAsync(long projectId, MemberInput input)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Project.MemberManage);
        if (!ProjectRoles.All.Contains(input.ProjectRole)) throw ValidationException.For("projectRole", "Vai trò dự án không hợp lệ.");
        if (!await repo.UserValidAsync(me.TenantId, input.UserId)) throw ValidationException.For("userId", "Người dùng không hợp lệ.");
        if (input.FromDate is { } f && input.ToDate is { } t && t < f) throw ValidationException.For("toDate", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (await repo.MemberExistsAsync(projectId, input.UserId, input.ProjectRole)) throw new ConflictException("Thành viên đã có vai trò này trong dự án.");
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.AddMemberAsync(me.TenantId, projectId, input, me.UserId);
            await audit.WriteAsync("ADD_MEMBER", "prj.Project", projectId, null, new { memberId = id, input.UserId, input.ProjectRole });
        });
        authz.InvalidateTenantCache(me.TenantId);
        return (await repo.GetAsync(me.TenantId, me.CompanyId, projectId))!;
    }

    public async Task RemoveMemberAsync(long projectId, long memberId)
    {
        await authz.EnsureProjectAccessAsync(projectId, Permissions.Project.MemberManage);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.RemoveMemberAsync(projectId, memberId)) throw new NotFoundException("Thành viên", memberId);
            await audit.WriteAsync("REMOVE_MEMBER", "prj.Project", projectId, new { memberId }, null);
        });
        authz.InvalidateTenantCache(me.TenantId);
    }

    /// <summary>Only empty PLANNING projects can be removed (soft delete). Projects with transactions must be cancelled/closed instead.</summary>
    public async Task DeleteAsync(long id)
    {
        await authz.EnsureProjectAccessAsync(id, Permissions.Project.Update);
        var p = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Dự án", id);
        if (p.Status != ProjectStatus.Planning || await repo.HasTransactionsAsync(id))
            throw new BusinessRuleException("PROJECT_HAS_TRANSACTIONS", "Dự án đã phát sinh nghiệp vụ hoặc đã kích hoạt – không được xóa, hãy hủy hoặc đóng dự án.");
        await db.InTransactionAsync(async () =>
        {
            await repo.SoftDeleteAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "prj.Project", id, p, null);
        });
    }

    private async Task<(ProjectInput, long)> ValidateAsync(ProjectInput i, long? id)
    {
        var clean = i with
        {
            ProjectCode = string.IsNullOrWhiteSpace(i.ProjectCode) ? null : AdminService.NormalizeCode(i.ProjectCode, "projectCode"),
            ProjectName = AdminService.Required(i.ProjectName, "projectName"),
            Location = AdminService.Optional(i.Location, "location", 500),
            Description = AdminService.Optional(i.Description, "description", 4000),
        };
        if (clean.ContractValue < 0) throw ValidationException.For("contractValue", "Giá trị hợp đồng không được âm.");
        if (clean.BudgetAmount < 0) throw ValidationException.For("budgetAmount", "Ngân sách không được âm.");
        if (clean.StartDate is { } s && clean.PlannedEndDate is { } e && e < s) throw ValidationException.For("plannedEndDate", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (clean.ProjectCode is not null && await repo.CodeExistsAsync(me.CompanyId, clean.ProjectCode, id)) throw ValidationException.For("projectCode", "Mã dự án đã tồn tại.");
        var investor = await partners.GetAsync(me.TenantId, clean.InvestorPartnerId);
        if (investor is null || !(investor.IsInvestor || investor.IsCustomer) || investor.Status != "ACTIVE")
            throw ValidationException.For("investorPartnerId", "Chủ đầu tư phải là đối tác đang hoạt động có vai trò Chủ đầu tư/Khách hàng.");
        if (clean.MainContractorPartnerId is { } mc && await partners.GetAsync(me.TenantId, mc) is null) throw ValidationException.For("mainContractorPartnerId", "Tổng thầu không tồn tại.");
        if (clean.ProjectTypeId is { } pt && !await repo.LookupValueValidAsync(me.TenantId, pt, "PROJECT_TYPE")) throw ValidationException.For("projectTypeId", "Loại dự án không hợp lệ.");
        if (clean.BranchId is { } b && !await repo.BranchValidAsync(me.TenantId, me.CompanyId, b)) throw ValidationException.For("branchId", "Chi nhánh không hợp lệ.");
        if (clean.ProjectManagerUserId is { } u && !await repo.UserValidAsync(me.TenantId, u)) throw ValidationException.For("projectManagerUserId", "Giám đốc dự án không hợp lệ.");
        if (clean.OpportunityId is { } o && !await repo.OpportunityValidAsync(me.TenantId, me.CompanyId, o)) throw ValidationException.For("opportunityId", "Cơ hội không hợp lệ.");
        var currencyId = await repo.FindCurrencyIdAsync((clean.CurrencyCode ?? "").ToUpperInvariant()) ?? throw ValidationException.For("currencyCode", "Tiền tệ không hợp lệ.");
        return (clean, currencyId);
    }
}

/// <summary>Workflow callback: approval of PROJECT_ACTIVATION moves the project to ACTIVE.</summary>
public sealed class ProjectActivationHandler(IProjectRepository repo, IAuditService audit, ICurrentUser me, IAuthorizationService authz) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.ProjectActivation;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        try { await authz.EnsureProjectAccessAsync(documentId, Permissions.Project.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        // Only a project still in PLANNING can be activated: a cancelled / otherwise moved project is never brought back by an old request.
        if (!await repo.TransitionStatusAsync(instance.DocumentId, ProjectStatus.Planning, ProjectStatus.Active, null, me.UserId))
            throw new BusinessRuleException("INVALID_STATUS", "Dự án không còn ở trạng thái Lập kế hoạch – không thể kích hoạt theo yêu cầu này.");
        await audit.WriteAsync("ACTIVATE", "prj.Project", instance.DocumentId, new { Status = ProjectStatus.Planning }, new { Status = ProjectStatus.Active, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => Task.CompletedTask;
    public Task OnReturnedAsync(InstanceRow instance) => Task.CompletedTask;
    public Task OnCancelledAsync(InstanceRow instance) => Task.CompletedTask;
}
