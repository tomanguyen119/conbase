using Conbase.Application.Admin;
using Conbase.Application.Workflow;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

[Route("api/admin/companies")]
public sealed class CompaniesController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<CompanyDto>>>> List() => Ok(await svc.ListCompaniesAsync());
    [HttpPost] public async Task<ActionResult<ApiResponse<CompanyDto>>> Create(CompanyInput input) => Created(await svc.CreateCompanyAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<CompanyDto>>> Update(long id, CompanyInput input) => Ok(await svc.UpdateCompanyAsync(id, input));
}

[Route("api/admin/branches")]
public sealed class BranchesController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<BranchDto>>>> List() => Ok(await svc.ListBranchesAsync());
    [HttpPost] public async Task<ActionResult<ApiResponse<BranchDto>>> Create(BranchInput input) => Created(await svc.SaveBranchAsync(null, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<BranchDto>>> Update(long id, BranchInput input) => Ok(await svc.SaveBranchAsync(id, input));
}

[Route("api/admin/departments")]
public sealed class DepartmentsController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<DepartmentDto>>>> List() => Ok(await svc.ListDepartmentsAsync());
    [HttpPost] public async Task<ActionResult<ApiResponse<DepartmentDto>>> Create(DepartmentInput input) => Created(await svc.SaveDepartmentAsync(null, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<DepartmentDto>>> Update(long id, DepartmentInput input) => Ok(await svc.SaveDepartmentAsync(id, input));
}

[Route("api/admin/users")]
public sealed class UsersController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<UserListItem>>>> List([FromQuery] ListQuery q) => Ok(await svc.ListUsersAsync(q));
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<UserDetail>>> Get(long id) => Ok(await svc.GetUserAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<UserDetail>>> Create(CreateUserInput input) => Created(await svc.CreateUserAsync(input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<UserDetail>>> Update(long id, UpdateUserInput input) => Ok(await svc.UpdateUserAsync(id, input));

    [HttpPost("{id:long}/lock")]
    public async Task<ActionResult<ApiResponse<bool>>> Lock(long id) { await svc.SetUserLockAsync(id, true); return Ok(true); }

    [HttpPost("{id:long}/unlock")]
    public async Task<ActionResult<ApiResponse<bool>>> Unlock(long id) { await svc.SetUserLockAsync(id, false); return Ok(true); }

    [HttpPost("{id:long}/reset-password")]
    public async Task<ActionResult<ApiResponse<bool>>> ResetPassword(long id, ResetPasswordInput input) { await svc.ResetPasswordAsync(id, input); return Ok(true); }

    [HttpPost("{id:long}/roles")]
    public async Task<ActionResult<ApiResponse<RoleAssignmentDto>>> AssignRole(long id, RoleAssignmentInput input) => Created(await svc.AssignRoleAsync(id, input));

    [HttpDelete("role-assignments/{assignmentId:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> RevokeRole(long assignmentId) { await svc.RemoveRoleAssignmentAsync(assignmentId); return Ok(true); }
}

[Route("api/admin/roles")]
public sealed class RolesController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleDto>>>> List() => Ok(await svc.ListRolesAsync());
    [HttpGet("permissions")] public async Task<ActionResult<ApiResponse<IReadOnlyList<PermissionDto>>>> Permissions() => Ok(await svc.ListPermissionsAsync());
    [HttpGet("{id:long}")] public async Task<ActionResult<ApiResponse<RoleDetail>>> Get(long id) => Ok(await svc.GetRoleAsync(id));
    [HttpPost] public async Task<ActionResult<ApiResponse<RoleDetail>>> Create(RoleInput input) => Created(await svc.SaveRoleAsync(null, input));
    [HttpPut("{id:long}")] public async Task<ActionResult<ApiResponse<RoleDetail>>> Update(long id, RoleInput input) => Ok(await svc.SaveRoleAsync(id, input));
}

[Route("api/admin/audit-logs")]
public sealed class AuditController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<PagedResult<AuditLogDto>>>> List([FromQuery] AuditQuery q) => Ok(await svc.ListAuditAsync(q));
}

[Route("api/admin/fiscal-periods")]
public sealed class FiscalPeriodsController(AdminService svc) : ApiControllerBase
{
    [HttpGet] public async Task<ActionResult<ApiResponse<IReadOnlyList<FiscalPeriodDto>>>> List() => Ok(await svc.ListPeriodsAsync());
    [HttpPost] public async Task<ActionResult<ApiResponse<FiscalPeriodDto>>> Create(FiscalPeriodInput input) => Created(await svc.CreatePeriodAsync(input));

    [HttpPost("generate")] public async Task<ActionResult<ApiResponse<IReadOnlyList<FiscalPeriodDto>>>> Generate(GenerateYearInput input) => Ok(await svc.GenerateYearAsync(input));
    [HttpPost("{id:long}/close")] public async Task<ActionResult<ApiResponse<FiscalPeriodDto>>> Close(long id, PeriodActionInput? input) => Ok(await svc.ClosePeriodAsync(id, input ?? new(null)));
    [HttpPost("{id:long}/reopen")] public async Task<ActionResult<ApiResponse<FiscalPeriodDto>>> Reopen(long id, PeriodActionInput input) => Ok(await svc.ReopenPeriodAsync(id, input));
}

[Route("api/lookups")]
public sealed class LookupsController(AdminService svc, WorkflowService workflow) : ApiControllerBase
{
    /// <summary>Internal staff of the current company for assignee pickers (internal accounts only).</summary>
    [HttpGet("staff")] public async Task<ActionResult<ApiResponse<IReadOnlyList<UserPick>>>> Staff([FromQuery] string? search) => Ok(await workflow.StaffAsync(search));
    [HttpGet("currencies")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LookupItem>>>> Currencies() => Ok(await svc.ListCurrenciesAsync());
    [HttpGet("countries")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LookupItem>>>> Countries() => Ok(await svc.ListCountriesAsync());
    [HttpGet("{typeCode}")] public async Task<ActionResult<ApiResponse<IReadOnlyList<LookupItem>>>> Get(string typeCode) => Ok(await svc.GetLookupAsync(typeCode));
}
