using System.Globalization;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Finance;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Construction;

// ---- D6-04 (V125, BAD-030 §3.3): crews, shifts, site attendance --------------------------------------------------------------------------------
// Personal data is kept to the minimum: a member is an HrOnline employee (name read live from core.HrEmployee, nothing copied) or a person outside the
// list with a name and – optional – an ID-card number. No document image is ever stored. The ID-card number is shown in full only to crew managers
// (ops.crew.manage) and never written to the audit log. Cần xác minh căn cứ: quy định bảo vệ dữ liệu cá nhân người lao động (Nghị định 13/2023/NĐ-CP
// hoặc văn bản thay thế) – thời hạn lưu giữ, căn cứ xử lý – trước khi mở rộng dữ liệu thu thập.

public static class CrewValues
{
    public const string Internal = "INTERNAL", Subcontractor = "SUBCONTRACTOR";
    public static readonly string[] Types = [Internal, Subcontractor];
    public const string Draft = "DRAFT", Pending = "PENDING_APPROVAL", Approved = "APPROVED", Rejected = "REJECTED", Cancelled = "CANCELLED";
    /// <summary>Where the piece rate of an approved attendance came from: the man-day line of the crew's piece-work contract, the crew's own rate,
    /// none (nothing to cost), or the company has piece-rate costing switched off.</summary>
    public const string RateContract = "CONTRACT", RateCrew = "CREW", RateNone = "NONE", RateDisabled = "DISABLED";
    /// <summary>Unit of measure of a man-day (mat.Uom, V004) – a contract line in this unit carries the piece rate of a piece-work contract.</summary>
    public const string ManDayUom = "CONG";
    public const string AttendanceEntity = "res.CrewAttendance";
    public const decimal MaxManDays = 3m;
    public const int MaxLines = 300;

    /// <summary>"0123456789" → "******6789" (only crew managers see the full number).</summary>
    public static string? MaskId(string? id) => string.IsNullOrEmpty(id) ? id : id.Length <= 4 ? new string('*', id.Length) : new string('*', id.Length - 4) + id[^4..];
}

public sealed record ShiftDto(long Id, string ShiftCode, string ShiftName, string? StartTime, string? EndTime, decimal Factor, bool IsActive, string RowVersion);
public sealed record ShiftInput(string ShiftCode, string ShiftName, string? StartTime, string? EndTime, decimal? Factor, bool IsActive = true, string? RowVersion = null);

public sealed record CrewListItem(long Id, string CrewCode, string CrewName, string CrewType, long? PartnerId, string? PartnerName, long? ContractId,
    string? ContractNo, string? LeaderName, decimal? DailyRate, bool IsActive, int MemberCount);
/// <summary><c>HasEmploymentContract</c>: an HrOnline employee – never costed as piece-rate labour (payroll comes from HrOnline).</summary>
public sealed record CrewMemberDto(long Id, long? HrEmployeeId, string FullName, string? EmployeeCode, string? IdNumber, string? TradeName, DateOnly? JoinedOn,
    DateOnly? LeftOn, bool IsActive, bool HasEmploymentContract, string RowVersion);
public sealed record CrewDetail(long Id, string CrewCode, string CrewName, string CrewType, long? PartnerId, string? PartnerName, long? ContractId,
    string? ContractNo, string? LeaderName, string? LeaderPhone, decimal? DailyRate, long? CostCodeId, string? CostCode, bool IsActive, string RowVersion)
{
    public IReadOnlyList<CrewMemberDto> Members { get; init; } = [];
    /// <summary>Man-day rate of the crew's piece-work contract (contract line in CONG) when it has one – informative.</summary>
    public decimal? ContractRate { get; init; }
    public bool CanManage { get; init; }
}
public sealed record CrewInput(string CrewCode, string CrewName, string CrewType, long? PartnerId, long? ContractId, string? LeaderName, string? LeaderPhone,
    decimal? DailyRate, long? CostCodeId, bool IsActive = true, string? RowVersion = null);
public sealed record CrewMemberInput(long? HrEmployeeId, string? FullName, string? IdNumber, string? TradeName, DateOnly? JoinedOn, DateOnly? LeftOn,
    bool IsActive = true, string? RowVersion = null);
public sealed record CrewRow(long Id, long TenantId, long CompanyId, string CrewCode, string CrewName, string CrewType, long? PartnerId, long? ContractId,
    decimal? DailyRate, long? CostCodeId, bool IsActive);
public sealed record CrewContractRef(long Id, string ContractNo, long ProjectId, long PartnerId, string Direction, string Status);
public sealed record CrewMemberRow(long Id, long CrewId, long? HrEmployeeId, DateOnly? JoinedOn, DateOnly? LeftOn, bool IsActive, string FullName);

public sealed class CrewAttendanceQuery : ListQuery
{
    public long? CrewId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
}
public sealed record CrewAttendanceListItem(long Id, string AttendanceNo, long ProjectId, long CrewId, string CrewCode, string CrewName, long? ShiftId,
    string? ShiftName, long? WbsItemId, string? WbsCode, DateOnly WorkDate, int HeadCount, decimal TotalManDays, string Status, decimal? CostAmount);
public sealed record CrewAttendanceLineDto(long Id, long MemberId, string FullName, bool HasEmploymentContract, decimal ManDays, string? Note);
public sealed record CrewAttendanceDetail(long Id, string AttendanceNo, long ProjectId, string ProjectCode, long CrewId, string CrewCode, string CrewName,
    long? ShiftId, string? ShiftName, decimal ShiftFactor, long? WbsItemId, string? WbsCode, DateOnly WorkDate, int HeadCount, decimal TotalManDays,
    string? Note, string Status, long? WorkflowInstanceId, DateTime? ApprovedAt, decimal? UnitRate, string? RateSource, decimal? CostedManDays,
    decimal? CostAmount, long? CreatedBy, string? CreatedByName, string RowVersion)
{
    public IReadOnlyList<CrewAttendanceLineDto> Lines { get; init; } = [];
}
public sealed record CrewAttendanceLineInput(long MemberId, decimal ManDays, string? Note);
public sealed record CrewAttendanceInput(long CrewId, long? ShiftId, long? WbsItemId, DateOnly? WorkDate, string? Note,
    IReadOnlyList<CrewAttendanceLineInput>? Lines, string? RowVersion = null);
public sealed record CrewAttendanceRow(long Id, long TenantId, long CompanyId, string AttendanceNo, long ProjectId, long CrewId, long? ShiftId, long? WbsItemId,
    DateOnly WorkDate, decimal TotalManDays, string Status, long? WorkflowInstanceId, long? CreatedBy);
/// <summary>A line with what the costing needs: the member's employment contract flag and the shift factor.</summary>
public sealed record AttendanceCostLine(long MemberId, decimal ManDays, bool HasEmploymentContract);

public interface ISiteResourceRepository
{
    Task<IReadOnlyList<ShiftDto>> ShiftsAsync(long tenantId, long companyId, bool includeInactive);
    Task<ShiftDto?> ShiftAsync(long tenantId, long companyId, long id);
    Task<bool> ShiftCodeExistsAsync(long companyId, string code, long? exceptId);
    Task<long> InsertShiftAsync(long tenantId, long companyId, ShiftInput i, TimeSpan? start, TimeSpan? end, decimal factor, long userId);
    Task<bool> UpdateShiftAsync(long id, ShiftInput i, TimeSpan? start, TimeSpan? end, decimal factor, byte[] rowVersion, long userId);

    Task<IReadOnlyList<CrewListItem>> CrewsAsync(long tenantId, long companyId, string? search, bool includeInactive);
    Task<CrewRow?> CrewRowAsync(long tenantId, long companyId, long id);
    Task<CrewDetail?> CrewAsync(long tenantId, long companyId, long id);
    Task<IReadOnlyList<CrewMemberDto>> MembersAsync(long crewId);
    Task<bool> CrewCodeExistsAsync(long companyId, string code, long? exceptId);
    Task<long> InsertCrewAsync(long tenantId, long companyId, CrewInput i, long userId);
    Task<bool> UpdateCrewAsync(long id, CrewInput i, byte[] rowVersion, long userId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    Task<bool> CostCodeActiveAsync(long tenantId, long costCodeId);
    Task<CrewContractRef?> ContractAsync(long tenantId, long companyId, long contractId);
    /// <summary>Unit price of the contract's man-day line (BOQ item in CONG), the first one; null when the contract has none.</summary>
    Task<(long LineId, decimal UnitPrice)?> ManDayLineAsync(long contractId);
    /// <summary>Approved / waiting acceptance quantity on a contract line (piece-work contract paid through acceptances already).</summary>
    Task<decimal> AcceptedOnContractLineAsync(long contractLineId);

    Task<bool> HrEmployeeExistsAsync(long tenantId, long hrEmployeeId);
    Task<bool> HrMemberExistsAsync(long crewId, long hrEmployeeId, long? exceptId);
    Task<CrewMemberRow?> MemberAsync(long crewId, long memberId);
    Task<long> InsertMemberAsync(long tenantId, long crewId, CrewMemberInput i, long userId);
    Task<bool> UpdateMemberAsync(long id, CrewMemberInput i, byte[] rowVersion, long userId);
    Task<bool> DeleteMemberAsync(long id, long userId);
    Task<IReadOnlyList<CrewMemberRow>> MembersOfAsync(long crewId, IReadOnlyCollection<long> memberIds);

    Task<PagedResult<CrewAttendanceListItem>> AttendanceListAsync(long projectId, CrewAttendanceQuery q);
    Task<CrewAttendanceRow?> AttendanceRowAsync(long tenantId, long id, bool forUpdate = false);
    Task<CrewAttendanceDetail?> AttendanceAsync(long tenantId, long id);
    /// <summary>Another live attendance (not cancelled / rejected) of the crew on the project, day and shift.</summary>
    Task<string?> DuplicateAttendanceAsync(long projectId, long crewId, DateOnly date, long? shiftId, long? exceptId);
    /// <summary>Members already on another live attendance of the same day and shift (any crew / project): name + attendance number.</summary>
    Task<IReadOnlyList<(string FullName, string AttendanceNo)>> MembersAttendedAsync(IReadOnlyCollection<long> memberIds, DateOnly date, long? shiftId, long? exceptId);
    Task<long> InsertAttendanceAsync(long tenantId, long companyId, string no, long projectId, CrewAttendanceInput i, DateOnly date, int headCount,
        decimal total, long userId);
    Task<bool> UpdateAttendanceAsync(long id, CrewAttendanceInput i, DateOnly date, int headCount, decimal total, byte[] rowVersion, long userId);
    Task ReplaceAttendanceLinesAsync(long tenantId, long attendanceId, IReadOnlyList<CrewAttendanceLineInput> lines, long userId);
    Task<bool> SetAttendanceStatusAsync(long id, string from, string to, long userId, long? workflowInstanceId = null);
    Task<IReadOnlyList<AttendanceCostLine>> CostLinesAsync(long attendanceId);
    Task<decimal> ShiftFactorAsync(long? shiftId);
    Task SetApprovedAsync(long id, DateTime approvedAt, decimal? unitRate, string rateSource, decimal? costedManDays, decimal? costAmount, long userId);
    Task<(string? Status, long? BranchId)> ProjectAsync(long tenantId, long companyId, long projectId);
    Task<int> ProjectDecimalsAsync(long tenantId, long projectId);
}

/// <summary>Crews and shifts of the company (ops.crew.manage to change; any site / project reader may list them).</summary>
public sealed class CrewService(ISiteResourceRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    private static byte[] Rv(string? rowVersion) => Partners.PartnerService.ParseRowVersion(rowVersion);

    private async Task EnsureReadAsync()
    {
        if (await authz.HasPermissionAsync(Permissions.Construction.CrewManage) || await authz.HasPermissionAsync(Permissions.Construction.AttendanceManage)
            || await authz.HasPermissionAsync(Permissions.Project.View)) return;
        throw new ForbiddenException();
    }

    // ---- shifts
    public async Task<IReadOnlyList<ShiftDto>> ShiftsAsync(bool includeInactive)
    {
        await EnsureReadAsync();
        return await repo.ShiftsAsync(me.TenantId, me.CompanyId, includeInactive);
    }

    public async Task<ShiftDto> CreateShiftAsync(ShiftInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        var (clean, start, end, factor) = ValidateShift(input);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.ShiftCodeExistsAsync(me.CompanyId, clean.ShiftCode, null))
                throw new ConflictException($"Mã ca {clean.ShiftCode} đã tồn tại.", "DUPLICATE_CODE");
            var newId = await repo.InsertShiftAsync(me.TenantId, me.CompanyId, clean, start, end, factor, me.UserId);
            await audit.WriteAsync("CREATE", "res.Shift", newId, null, clean);
            return newId;
        });
        return (await repo.ShiftAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<ShiftDto> UpdateShiftAsync(long id, ShiftInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        var before = await repo.ShiftAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Ca làm việc", id);
        var (clean, start, end, factor) = ValidateShift(input);
        var rv = Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.ShiftCodeExistsAsync(me.CompanyId, clean.ShiftCode, id))
                throw new ConflictException($"Mã ca {clean.ShiftCode} đã tồn tại.", "DUPLICATE_CODE");
            if (!await repo.UpdateShiftAsync(id, clean, start, end, factor, rv, me.UserId))
                throw new ConflictException("Ca làm việc đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "res.Shift", id, before, clean);
        });
        return (await repo.ShiftAsync(me.TenantId, me.CompanyId, id))!;
    }

    private static TimeSpan? ParseTime(string? v, string field)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        if (TimeSpan.TryParseExact(v.Trim(), [@"hh\:mm", @"h\:mm", @"hh\:mm\:ss"], CultureInfo.InvariantCulture, out var t) && t < TimeSpan.FromDays(1)) return t;
        throw ValidationException.For(field, "Giờ không hợp lệ (HH:mm).");
    }

    private static (ShiftInput, TimeSpan?, TimeSpan?, decimal) ValidateShift(ShiftInput i)
    {
        var code = AdminService.Required(i.ShiftCode, "shiftCode", 30).ToUpperInvariant();
        var name = AdminService.Required(i.ShiftName, "shiftName", 100);
        var factor = i.Factor ?? 1m;
        if (factor <= 0 || factor > 5 || Math.Round(factor, 2) != factor) throw ValidationException.For("factor", "Hệ số công phải lớn hơn 0 và không quá 5 (tối đa 2 chữ số lẻ).");
        return (i with { ShiftCode = code, ShiftName = name }, ParseTime(i.StartTime, "startTime"), ParseTime(i.EndTime, "endTime"), factor);
    }

    // ---- crews
    public async Task<IReadOnlyList<CrewListItem>> ListAsync(string? search, bool includeInactive)
    {
        await EnsureReadAsync();
        return await repo.CrewsAsync(me.TenantId, me.CompanyId, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), includeInactive);
    }

    public async Task<CrewDetail> GetAsync(long id)
    {
        await EnsureReadAsync();
        return await DetailAsync(id);
    }

    private async Task<CrewDetail> DetailAsync(long id)
    {
        var d = await repo.CrewAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tổ đội", id);
        var manage = await authz.HasPermissionAsync(Permissions.Construction.CrewManage);
        var members = await repo.MembersAsync(id);
        if (!manage) members = members.Select(m => m with { IdNumber = CrewValues.MaskId(m.IdNumber) }).ToList();
        decimal? contractRate = d.ContractId is { } cid && await repo.ManDayLineAsync(cid) is { } line ? line.UnitPrice : null;
        return d with { Members = members, CanManage = manage, ContractRate = contractRate };
    }

    public async Task<CrewDetail> CreateAsync(CrewInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        var clean = await ValidateCrewAsync(input);
        var id = await db.InTransactionAsync(async () =>
        {
            if (await repo.CrewCodeExistsAsync(me.CompanyId, clean.CrewCode, null))
                throw new ConflictException($"Mã tổ đội {clean.CrewCode} đã tồn tại.", "DUPLICATE_CODE");
            var newId = await repo.InsertCrewAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "res.Crew", newId, null, clean with { LeaderPhone = clean.LeaderPhone is null ? null : "***" });
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<CrewDetail> UpdateAsync(long id, CrewInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        var before = await repo.CrewRowAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tổ đội", id);
        var clean = await ValidateCrewAsync(input);
        var rv = Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.CrewCodeExistsAsync(me.CompanyId, clean.CrewCode, id))
                throw new ConflictException($"Mã tổ đội {clean.CrewCode} đã tồn tại.", "DUPLICATE_CODE");
            if (!await repo.UpdateCrewAsync(id, clean, rv, me.UserId))
                throw new ConflictException("Tổ đội đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "res.Crew", id, before, clean with { LeaderPhone = clean.LeaderPhone is null ? null : "***" });
        });
        return await DetailAsync(id);
    }

    private async Task<CrewInput> ValidateCrewAsync(CrewInput i)
    {
        var code = AdminService.Required(i.CrewCode, "crewCode", 30).ToUpperInvariant();
        var name = AdminService.Required(i.CrewName, "crewName", 200);
        if (!CrewValues.Types.Contains(i.CrewType)) throw ValidationException.For("crewType", "Loại tổ đội: INTERNAL (nội bộ) hoặc SUBCONTRACTOR (của thầu phụ).");
        if (i.CrewType == CrewValues.Subcontractor && i.PartnerId is null) throw ValidationException.For("partnerId", "Chọn thầu phụ của tổ đội.");
        if (i.PartnerId is { } p && !await repo.PartnerExistsAsync(me.TenantId, p)) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (i.DailyRate is { } r && (r < 0 || r > 999_999_999m || Math.Round(r, 4) != r))
            throw ValidationException.For("dailyRate", "Đơn giá công khoán phải ≥ 0 (tối đa 4 chữ số lẻ).");
        if (i.CostCodeId is { } cc && !await repo.CostCodeActiveAsync(me.TenantId, cc)) throw ValidationException.For("costCodeId", "Mã chi phí không tồn tại hoặc ngừng dùng.");
        if (i.ContractId is { } cid)
        {
            var c = await repo.ContractAsync(me.TenantId, me.CompanyId, cid) ?? throw ValidationException.For("contractId", "Hợp đồng không tồn tại.");
            if (c.Direction != "COST") throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} không phải hợp đồng chi phí (khoán / thầu phụ).");
            if (i.PartnerId is { } pid && c.PartnerId != pid)
                throw ValidationException.For("contractId", $"Hợp đồng {c.ContractNo} không ký với đối tác của tổ đội.");
        }
        return i with
        {
            CrewCode = code, CrewName = name, LeaderName = AdminService.Optional(i.LeaderName, "leaderName", 150),
            LeaderPhone = AdminService.Optional(i.LeaderPhone, "leaderPhone", 30),
            PartnerId = i.CrewType == CrewValues.Internal && i.PartnerId is null ? null : i.PartnerId,
        };
    }

    // ---- members (minimal personal data)
    public async Task<CrewDetail> AddMemberAsync(long crewId, CrewMemberInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        _ = await repo.CrewRowAsync(me.TenantId, me.CompanyId, crewId) ?? throw new NotFoundException("Tổ đội", crewId);
        var clean = await ValidateMemberAsync(crewId, input, null);
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertMemberAsync(me.TenantId, crewId, clean, me.UserId);
            await audit.WriteAsync("CREATE", "res.CrewMember", id, null, AuditView(crewId, clean));
        });
        return await DetailAsync(crewId);
    }

    public async Task<CrewDetail> UpdateMemberAsync(long crewId, long memberId, CrewMemberInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        _ = await repo.CrewRowAsync(me.TenantId, me.CompanyId, crewId) ?? throw new NotFoundException("Tổ đội", crewId);
        _ = await repo.MemberAsync(crewId, memberId) ?? throw new NotFoundException("Thành viên tổ đội", memberId);
        var clean = await ValidateMemberAsync(crewId, input, memberId);
        var rv = Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateMemberAsync(memberId, clean, rv, me.UserId))
                throw new ConflictException("Thành viên đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("UPDATE", "res.CrewMember", memberId, null, AuditView(crewId, clean));
        });
        return await DetailAsync(crewId);
    }

    /// <summary>Soft delete (attendance lines keep pointing to the member – the history of man-days stays).</summary>
    public async Task<CrewDetail> RemoveMemberAsync(long crewId, long memberId)
    {
        await authz.EnsurePermissionAsync(Permissions.Construction.CrewManage);
        _ = await repo.CrewRowAsync(me.TenantId, me.CompanyId, crewId) ?? throw new NotFoundException("Tổ đội", crewId);
        _ = await repo.MemberAsync(crewId, memberId) ?? throw new NotFoundException("Thành viên tổ đội", memberId);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteMemberAsync(memberId, me.UserId);
            await audit.WriteAsync("DELETE", "res.CrewMember", memberId, new { crewId }, null);
        });
        return await DetailAsync(crewId);
    }

    /// <summary>The audit log never receives the ID-card number (only whether one was entered).</summary>
    private static object AuditView(long crewId, CrewMemberInput m) =>
        new { crewId, m.HrEmployeeId, m.FullName, IdNumberEntered = m.IdNumber is not null, m.TradeName, m.JoinedOn, m.LeftOn, m.IsActive };

    private async Task<CrewMemberInput> ValidateMemberAsync(long crewId, CrewMemberInput i, long? memberId)
    {
        string? fullName = null, idNumber = null;
        if (i.HrEmployeeId is { } hr)
        {
            if (!await repo.HrEmployeeExistsAsync(me.TenantId, hr)) throw ValidationException.For("hrEmployeeId", "Nhân viên HrOnline không tồn tại.");
            if (await repo.HrMemberExistsAsync(crewId, hr, memberId)) throw new ConflictException("Nhân viên đã có trong tổ đội.", "DUPLICATE_MEMBER");
            // the employee's name stays in core.HrEmployee; nothing personal is copied
        }
        else
        {
            fullName = AdminService.Required(i.FullName, "fullName", 150);
            idNumber = AdminService.Optional(i.IdNumber, "idNumber", 20);
            if (idNumber is not null && !idNumber.All(char.IsLetterOrDigit)) throw ValidationException.For("idNumber", "Số giấy tờ chỉ gồm chữ và số.");
        }
        if (i.JoinedOn is { } a && i.LeftOn is { } b && a > b) throw ValidationException.For("leftOn", "Ngày rời tổ phải sau ngày vào tổ.");
        return i with { FullName = fullName, IdNumber = idNumber, TradeName = AdminService.Optional(i.TradeName, "tradeName", 100) };
    }
}

/// <summary>
/// Site attendance of a crew (one day, one shift, one project, optional WBS item) – approved through the CREW_ATTENDANCE workflow (never a separate
/// approve permission). The site diary takes its manpower from approved / waiting attendance when the diary is created without manpower lines.
/// </summary>
public sealed class CrewAttendanceService(ISiteResourceRepository repo, ICostAllocationRepository allocations, IConstructionRepository construction,
    ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, WorkflowService workflow, IClock clock)
{
    private async Task ProjectAccessAsync(long projectId, string permission, bool requireOpen)
    {
        await authz.EnsurePermissionAsync(permission);
        var (status, _) = await repo.ProjectAsync(me.TenantId, me.CompanyId, projectId);
        if (status is null) throw new NotFoundException("Dự án", projectId);
        await authz.EnsureProjectAccessAsync(projectId, permission);
        if (requireOpen && status is not (ProjectStatus.Active or ProjectStatus.OnHold))
            throw new BusinessRuleException("PROJECT_NOT_ACTIVE", "Chỉ chấm công cho dự án đang thi công.");
    }

    public async Task<PagedResult<CrewAttendanceListItem>> ListAsync(long projectId, CrewAttendanceQuery q)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View, requireOpen: false);
        return await repo.AttendanceListAsync(projectId, q);
    }

    public async Task<CrewAttendanceDetail> GetAsync(long id)
    {
        var row = await RowAsync(id);
        await ProjectAccessAsync(row.ProjectId, Permissions.Project.View, requireOpen: false);
        return (await repo.AttendanceAsync(me.TenantId, id))!;
    }

    /// <summary>Manpower of a day from attendance (APPROVED / PENDING_APPROVAL) – what a new site diary takes when no manpower is typed.</summary>
    public async Task<IReadOnlyList<ManpowerInput>> DailyManpowerAsync(long projectId, DateOnly date)
    {
        await ProjectAccessAsync(projectId, Permissions.Project.View, requireOpen: false);
        return await construction.AttendanceManpowerAsync(projectId, date);
    }

    public async Task<CrewAttendanceDetail> CreateAsync(long projectId, CrewAttendanceInput input)
    {
        await ProjectAccessAsync(projectId, Permissions.Construction.AttendanceManage, requireOpen: true);
        var (date, lines, headCount, total) = await ValidateAsync(projectId, input, null);
        var id = await db.InTransactionAsync(async () =>
        {
            await EnsureNotDuplicateAsync(projectId, input, date, lines, null);
            var no = await numbering.NextAsync("CREW_ATTENDANCE", "CC", date);
            var newId = await repo.InsertAttendanceAsync(me.TenantId, me.CompanyId, no, projectId, input, date, headCount, total, me.UserId);
            await repo.ReplaceAttendanceLinesAsync(me.TenantId, newId, lines, me.UserId);
            await audit.WriteAsync("CREATE", CrewValues.AttendanceEntity, newId, null, new { projectId, input.CrewId, input.ShiftId, input.WbsItemId, date, total, headCount });
            return newId;
        });
        return (await repo.AttendanceAsync(me.TenantId, id))!;
    }

    public async Task<CrewAttendanceDetail> UpdateAsync(long id, CrewAttendanceInput input)
    {
        var row = await EditableAsync(id);
        if (input.CrewId != row.CrewId) throw ValidationException.For("crewId", "Không đổi tổ đội của bảng chấm công – hủy và lập bảng mới.");
        var (date, lines, headCount, total) = await ValidateAsync(row.ProjectId, input, id);
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            await EnsureNotDuplicateAsync(row.ProjectId, input, date, lines, id);
            if (!await repo.UpdateAttendanceAsync(id, input, date, headCount, total, rv, me.UserId))
                throw new ConflictException("Bảng chấm công đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceAttendanceLinesAsync(me.TenantId, id, lines, me.UserId);
            await audit.WriteAsync("UPDATE", CrewValues.AttendanceEntity, id, new { row.TotalManDays }, new { input.ShiftId, input.WbsItemId, date, total, headCount });
        });
        return (await repo.AttendanceAsync(me.TenantId, id))!;
    }

    public async Task<CrewAttendanceDetail> SubmitAsync(long id)
    {
        var row = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            var locked = await repo.AttendanceRowAsync(me.TenantId, id, forUpdate: true);
            if (locked?.Status != CrewValues.Draft) throw new ConflictException("Bảng chấm công vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            if (locked.TotalManDays <= 0) throw new BusinessRuleException("ATTENDANCE_EMPTY", "Bảng chấm công chưa có công nào.");
            var (_, branchId) = await repo.ProjectAsync(me.TenantId, me.CompanyId, row.ProjectId);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.CrewAttendance, id, row.AttendanceNo,
                $"Chấm công {row.AttendanceNo} ngày {row.WorkDate:dd/MM/yyyy}", null, row.ProjectId, branchId));
            if (!await repo.SetAttendanceStatusAsync(id, CrewValues.Draft, CrewValues.Pending, me.UserId, instanceId))
                throw new ConflictException("Bảng chấm công vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("SUBMIT", CrewValues.AttendanceEntity, id, new { row.Status }, new { Status = CrewValues.Pending, instanceId });
        });
        return (await repo.AttendanceAsync(me.TenantId, id))!;
    }

    public async Task<CrewAttendanceDetail> CancelAsync(long id)
    {
        var row = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetAttendanceStatusAsync(id, CrewValues.Draft, CrewValues.Cancelled, me.UserId))
                throw new ConflictException("Bảng chấm công vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
            await audit.WriteAsync("CANCEL", CrewValues.AttendanceEntity, id, new { row.Status }, new { Status = CrewValues.Cancelled });
        });
        return (await repo.AttendanceAsync(me.TenantId, id))!;
    }

    private async Task<CrewAttendanceRow> RowAsync(long id)
    {
        var row = await repo.AttendanceRowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Bảng chấm công", id);
        return row;
    }

    private async Task<CrewAttendanceRow> EditableAsync(long id)
    {
        var row = await RowAsync(id);
        await ProjectAccessAsync(row.ProjectId, Permissions.Construction.AttendanceManage, requireOpen: true);
        if (row.Status != CrewValues.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa / trình / hủy bảng chấm công ở trạng thái Nháp.");
        return row;
    }

    private async Task EnsureNotDuplicateAsync(long projectId, CrewAttendanceInput i, DateOnly date, IReadOnlyList<CrewAttendanceLineInput> lines, long? exceptId)
    {
        if (await repo.DuplicateAttendanceAsync(projectId, i.CrewId, date, i.ShiftId, exceptId) is { } other)
            throw new ConflictException($"Tổ đội đã có bảng chấm công {other} cùng ngày, cùng ca trên dự án này.", "DUPLICATE_ATTENDANCE");
        var twice = await repo.MembersAttendedAsync(lines.Select(l => l.MemberId).ToList(), date, i.ShiftId, exceptId);
        if (twice.Count > 0)
            throw new BusinessRuleException("MEMBER_ALREADY_ATTENDED",
                "Người lao động đã được chấm công cùng ngày, cùng ca ở bảng khác: " + string.Join("; ", twice.Take(5).Select(t => $"{t.FullName} ({t.AttendanceNo})")) + ".");
    }

    private async Task<(DateOnly, IReadOnlyList<CrewAttendanceLineInput>, int, decimal)> ValidateAsync(long projectId, CrewAttendanceInput i, long? id)
    {
        var date = i.WorkDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("workDate", "Không chấm công cho ngày ở tương lai.");
        var crew = await repo.CrewRowAsync(me.TenantId, me.CompanyId, i.CrewId) ?? throw ValidationException.For("crewId", "Tổ đội không tồn tại.");
        if (!crew.IsActive && id is null) throw ValidationException.For("crewId", "Tổ đội đã ngừng hoạt động.");
        if (i.ShiftId is { } sid)
        {
            var shift = await repo.ShiftAsync(me.TenantId, me.CompanyId, sid) ?? throw ValidationException.For("shiftId", "Ca làm việc không tồn tại.");
            if (!shift.IsActive && id is null) throw ValidationException.For("shiftId", "Ca làm việc đã ngừng sử dụng.");
        }
        if (i.WbsItemId is { } w && (await allocations.ActiveWbsOfProjectAsync(projectId, [w])).Count == 0)
            throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án, đang ngừng sử dụng hoặc không nhận chi phí.");
        AdminService.Optional(i.Note, "note", 1000);
        var lines = i.Lines ?? [];
        if (lines.Count == 0) throw ValidationException.For("lines", "Chấm công ít nhất một người.");
        if (lines.Count > CrewValues.MaxLines) throw ValidationException.For("lines", $"Tối đa {CrewValues.MaxLines} người một bảng.");
        if (lines.Select(l => l.MemberId).Distinct().Count() != lines.Count) throw ValidationException.For("lines", "Một người xuất hiện hai lần.");
        var members = (await repo.MembersOfAsync(crew.Id, lines.Select(l => l.MemberId).ToList())).ToDictionary(m => m.Id);
        var clean = new List<CrewAttendanceLineInput>();
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            var m = members.GetValueOrDefault(l.MemberId) ?? throw ValidationException.For($"lines[{n}].memberId", $"Dòng {n + 1}: người lao động không thuộc tổ đội.");
            if (!m.IsActive || (m.JoinedOn is { } j && date < j) || (m.LeftOn is { } left && date > left))
                throw ValidationException.For($"lines[{n}].memberId", $"Dòng {n + 1}: {m.FullName} không còn thuộc tổ đội vào ngày {date:dd/MM/yyyy}.");
            if (l.ManDays <= 0 || l.ManDays > CrewValues.MaxManDays || Math.Round(l.ManDays, 2) != l.ManDays)
                throw ValidationException.For($"lines[{n}].manDays", $"Dòng {n + 1}: số công phải lớn hơn 0 và không quá {CrewValues.MaxManDays} (tối đa 2 chữ số lẻ).");
            clean.Add(l with { Note = AdminService.Optional(l.Note, $"lines[{n}].note", 500) });
        }
        return (date, clean, clean.Count, clean.Sum(l => l.ManDays));
    }
}

/// <summary>
/// CREW_ATTENDANCE approval. Piece-rate labour cost (company setting site.crewLaborCost.enabled, off by default) is posted INCURRED to the project
/// (source CREW_LABOR) only when the attendance is approved AND a piece rate exists – the man-day line (unit CONG) of the crew's piece-work contract on
/// this project, else the crew's own rate. Members with an employment contract (HrEmployeeId) are never costed here: their pay reaches the project
/// through the HrOnline labour import. A piece-work contract already paid through acceptances of its man-day line is not costed again. The posting goes
/// through LedgerPoster, hence the same cost gate as every source (WBS_SETTLED, PROJECT closed checks of the gate).
/// </summary>
public sealed class CrewAttendanceHandler(ISiteResourceRepository repo, SitePolicyService policy, LedgerPoster ledger, IAuditService audit, ICurrentUser me,
    IAuthorizationService authz, IClock clock, INotificationService notifications) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.CrewAttendance;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var a = await repo.AttendanceRowAsync(me.TenantId, documentId);
        if (a is null || a.CompanyId != me.CompanyId) return false;
        try { await authz.EnsureProjectAccessAsync(a.ProjectId, Permissions.Project.View); return true; }
        catch (AppException) { return false; }
    }

    private async Task<CrewAttendanceRow> PendingAsync(InstanceRow instance)
    {
        var a = await repo.AttendanceRowAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Bảng chấm công", instance.DocumentId);
        if (a.Status != CrewValues.Pending || a.WorkflowInstanceId != instance.Id)
            throw new BusinessRuleException("INVALID_STATUS", "Bảng chấm công không ở trạng thái chờ duyệt của quy trình này.");
        return a;
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var a = await PendingAsync(instance);
        var crew = (await repo.CrewRowAsync(a.TenantId, a.CompanyId, a.CrewId))!;
        var lines = await repo.CostLinesAsync(a.Id);
        var factor = await repo.ShiftFactorAsync(a.ShiftId);
        var costed = Math.Round(lines.Where(l => !l.HasEmploymentContract).Sum(l => l.ManDays) * factor, 2);
        decimal? rate = null, amount = null;
        string source;
        string? skipped = null;
        if (!await policy.CrewLaborCostEnabledAsync()) source = CrewValues.RateDisabled;
        else
        {
            (source, rate, skipped) = await RateAsync(crew, a.ProjectId);
            if (rate is { } r && costed > 0)
            {
                var (status, _) = await repo.ProjectAsync(a.TenantId, a.CompanyId, a.ProjectId);
                if (status is not (ProjectStatus.Active or ProjectStatus.OnHold or ProjectStatus.Completed or ProjectStatus.Planning))
                    throw new BusinessRuleException("PROJECT_NOT_OPEN", "Dự án đã đóng – không ghi nhận chi phí nhân công khoán mới.");
                amount = Math.Round(costed * r, await repo.ProjectDecimalsAsync(a.TenantId, a.ProjectId), MidpointRounding.AwayFromZero);
                if (amount > 0)
                    await ledger.PostAsync(a.TenantId, a.CompanyId,
                    [
                        new LedgerPosting(a.ProjectId, Ledger.Cost, Ledger.Incurred, crew.CostCodeId, crew.PartnerId, amount.Value, Ledger.SourceCrewLabor, a.Id, 0,
                            $"Nhân công khoán {a.AttendanceNo} – {crew.CrewName} ngày {a.WorkDate:dd/MM/yyyy}: {costed:0.##} công × {r:#,0.##}", WbsItemId: a.WbsItemId),
                    ]);
                else amount = null;
            }
        }
        await repo.SetApprovedAsync(a.Id, clock.UtcNow, rate, source, costed, amount, me.UserId);
        await audit.WriteAsync("APPROVE", CrewValues.AttendanceEntity, a.Id, new { a.Status },
            new { Status = CrewValues.Approved, WorkflowInstanceId = instance.Id, RateSource = source, UnitRate = rate, CostedManDays = costed, CostAmount = amount, skipped });
        if (a.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "ATTENDANCE", $"Bảng chấm công {a.AttendanceNo} đã được duyệt", null, CrewValues.AttendanceEntity, a.Id);
    }

    /// <summary>The piece rate: the crew's piece-work contract of this project (man-day line) unless it is paid through acceptances, else the crew's rate.</summary>
    private async Task<(string Source, decimal? Rate, string? Skipped)> RateAsync(CrewRow crew, long projectId)
    {
        if (crew.ContractId is { } cid && await repo.ContractAsync(crew.TenantId, crew.CompanyId, cid) is { } c && c.ProjectId == projectId
            && (c.Status is ContractStatus.Active or ContractStatus.Completed) && await repo.ManDayLineAsync(cid) is { } line)
        {
            if (await repo.AcceptedOnContractLineAsync(line.LineId) > 0)
                return (CrewValues.RateNone, null, $"HĐ khoán {c.ContractNo} đã nghiệm thu dòng công – chi phí đi qua nghiệm thu, không ghi trùng.");
            return (CrewValues.RateContract, line.UnitPrice, null);
        }
        if (crew.DailyRate is { } r && r > 0) return (CrewValues.RateCrew, r, null);
        return (CrewValues.RateNone, null, "Không có đơn giá khoán (HĐ khoán hoặc đơn giá tổ đội).");
    }

    public Task OnRejectedAsync(InstanceRow instance) => SetAsync(instance, CrewValues.Rejected, "REJECT");
    public Task OnReturnedAsync(InstanceRow instance) => SetAsync(instance, CrewValues.Draft, "WORKFLOW_RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => SetAsync(instance, CrewValues.Draft, "WORKFLOW_CANCELLED");

    private async Task SetAsync(InstanceRow instance, string status, string action)
    {
        var a = await PendingAsync(instance);
        if (!await repo.SetAttendanceStatusAsync(a.Id, CrewValues.Pending, status, me.UserId))
            throw new ConflictException("Bảng chấm công vừa thay đổi trạng thái.", "CONCURRENCY_CONFLICT");
        await audit.WriteAsync(action, CrewValues.AttendanceEntity, a.Id, new { a.Status }, new { Status = status, WorkflowInstanceId = instance.Id });
    }
}
