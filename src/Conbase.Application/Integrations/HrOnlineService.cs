using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Ai;
using Conbase.Application.Finance;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Integrations;

/// <summary>
/// HrOnline integration (HRM is not rebuilt in Conbase). HrOnline is the single source of HR data:
/// departments and employees are pulled into Conbase (department tree of the target company, read-only employee mirror),
/// Conbase accounts are linked to employees, people who left are locked out, and labour cost per project/period is pulled
/// into the existing labour-cost import (INCURRED in the project ledger).
/// Conbase never writes to HrOnline and never deletes data because it disappeared from a feed.
/// </summary>
public sealed partial class HrOnlineService(
    IHrOnlineRepository repo, IHrOnlineClient client, ISecretProtector secrets, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit, IClock clock, BudgetService budgets, IAdminRepository admin)
{
    private const int MaxErrors = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [GeneratedRegex("[^A-Z0-9_.-]")] private static partial Regex CodeChars();

    // ------------------------------------------------------------ configuration
    public async Task<HrOnlineConfigDto> ConfigAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        return ToDto(await repo.GetEndpointAsync(me.TenantId));
    }

    public async Task<HrOnlineConfigDto> SaveConfigAsync(HrOnlineConfigInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var baseUrl = ValidateBaseUrl(input.BaseUrl);
        var key = AdminService.Optional(input.ApiKey, "apiKey", 500);
        if (input.SyncIntervalMinutes is { } m && m is < 15 or > 10080)
            throw ValidationException.For("syncIntervalMinutes", "Chu kỳ đồng bộ từ 15 phút đến 7 ngày (để trống = chỉ đồng bộ thủ công).");
        if (await admin.GetCompanyAsync(me.TenantId, input.CompanyId) is null) throw ValidationException.For("companyId", "Công ty không tồn tại.");
        var clean = input with { BaseUrl = baseUrl, ApiKey = key };
        return await db.InTransactionAsync(async () =>
        {
            var existing = await repo.GetEndpointAsync(me.TenantId, forUpdate: true);
            if (existing is null)
            {
                if (key is null) throw ValidationException.For("apiKey", "Trường bắt buộc.");
                var id = await repo.InsertEndpointAsync(me.TenantId, clean, secrets.Protect(key), me.UserId);
                await audit.WriteAsync("CREATE", "core.IntegrationEndpoint", id, null, Safe(clean));
            }
            else
            {
                var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
                if (!await repo.UpdateEndpointAsync(me.TenantId, existing.Id, clean, key is null ? null : secrets.Protect(key), rv, me.UserId))
                    throw new ConflictException("Cấu hình đã được người khác thay đổi – tải lại trang.", "CONCURRENCY");
                await audit.WriteAsync("UPDATE", "core.IntegrationEndpoint", existing.Id, Safe(existing), Safe(clean) with { KeyChanged = key is not null });
            }
            return ToDto(await repo.GetEndpointAsync(me.TenantId));
        });
    }

    /// <summary>Reads both directory feeds without writing anything.</summary>
    public async Task<HrOnlineTestResult> TestAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var (_, endpoint) = await EndpointAsync();
        try
        {
            var d = await client.DepartmentsAsync(endpoint);
            var e = await client.EmployeesAsync(endpoint);
            return new HrOnlineTestResult(true, "Kết nối HrOnline thành công.", d.Count, e.Count);
        }
        catch (HrOnlineException ex) { return new HrOnlineTestResult(false, ex.Message, 0, 0); }
    }

    public async Task<PagedResult<SyncRunDto>> RunsAsync(ListQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        return await repo.ListRunsAsync(me.TenantId, q);
    }

    public async Task<PagedResult<HrEmployeeDto>> EmployeesAsync(HrEmployeeQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var row = await repo.GetEndpointAsync(me.TenantId);
        return await repo.ListEmployeesAsync(me.TenantId, row?.CompanyId, q);
    }

    /// <summary>Manual link/unlink of a Conbase account to an HrOnline employee (for accounts whose e-mail differs from HrOnline).</summary>
    public async Task<HrEmployeeDto> LinkAsync(long employeeId, LinkUserInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        await authz.EnsurePermissionAsync(Permissions.Core.UserManage);
        var emp = await repo.GetEmployeeAsync(me.TenantId, employeeId) ?? throw new NotFoundException("Nhân viên", employeeId);
        await db.InTransactionAsync(async () =>
        {
            if (emp.UserId is { } old) await repo.SetUserHrRefAsync(me.TenantId, old, null);
            if (input.UserId is { } uid)
            {
                var u = (await repo.InternalUsersAsync(me.TenantId)).FirstOrDefault(x => x.Id == uid)
                    ?? throw ValidationException.For("userId", "Chỉ liên kết với tài khoản nội bộ.");
                if (u.HrOnlineEmployeeRef is not null && u.HrOnlineEmployeeRef != emp.EmployeeRef)
                    throw new ConflictException("Tài khoản đã liên kết với nhân viên khác.", "USER_ALREADY_LINKED");
                await repo.SetUserHrRefAsync(me.TenantId, uid, emp.EmployeeRef);
            }
            await repo.SetEmployeeUserAsync(emp.Id, input.UserId);
            await audit.WriteAsync(input.UserId is null ? "HR_UNLINK" : "HR_LINK", "core.HrEmployee", emp.Id, new { emp.UserId }, new { input.UserId });
        });
        var page = await repo.ListEmployeesAsync(me.TenantId, null, new HrEmployeeQuery { Search = emp.EmployeeRef, PageSize = 50 });
        return page.Items.First(x => x.Id == emp.Id);
    }

    // ------------------------------------------------------------ directory sync
    public async Task<SyncRunDto> SyncDirectoryAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        var runId = await RunDirectoryAsync("MANUAL");
        return (await repo.ListRunsAsync(me.TenantId, new ListQuery { PageSize = 20 })).Items.First(r => r.Id == runId);
    }

    /// <summary>
    /// Runs the directory sync for the current tenant. Called by <see cref="SyncDirectoryAsync"/> (permission checked there)
    /// and by the scheduler under a system context (no user).
    /// </summary>
    public async Task<long> RunDirectoryAsync(string trigger)
    {
        var (row, endpoint) = await EndpointAsync();
        var companyId = row.CompanyId ?? throw new BusinessRuleException("HR_NO_COMPANY", "Chưa chọn công ty nhận cơ cấu tổ chức từ HrOnline.");
        var actor = me.UserId == 0 ? (long?)null : me.UserId;
        var runId = await repo.StartRunAsync(me.TenantId, row.Id, "DIRECTORY", trigger, clock.UtcNow, actor);
        try
        {
            var depts = await client.DepartmentsAsync(endpoint);
            var emps = await client.EmployeesAsync(endpoint);
            var stats = await db.InTransactionAsync(() => ApplyDirectoryAsync(companyId, row.AutoLockLeavers, depts, emps));
            var status = stats.Errors.Count == 0 ? "SUCCESS" : "PARTIAL";
            await repo.FinishRunAsync(runId, clock.UtcNow, status, JsonSerializer.Serialize(stats, Json),
                stats.UsersLocked > 0 ? $"Đã khóa {stats.UsersLocked} tài khoản của người đã nghỉ việc." : null);
            await repo.SetLastSyncAsync(row.Id, clock.UtcNow, status);
        }
        catch (Exception ex) when (ex is HrOnlineException or ValidationException or BusinessRuleException)
        {
            await repo.FinishRunAsync(runId, clock.UtcNow, "FAILED", null, ex.Message);
            await repo.SetLastSyncAsync(row.Id, clock.UtcNow, "FAILED");
        }
        return runId;
    }

    private async Task<DirectorySyncStats> ApplyDirectoryAsync(long companyId, bool autoLock, IReadOnlyList<HrDepartment> feedDepts, IReadOnlyList<HrEmployee> feedEmps)
    {
        var errors = new List<string>();
        void Err(string m) { if (errors.Count < MaxErrors) errors.Add(m); }
        int dCreated = 0, dUpdated = 0, eNew = 0, eUpdated = 0, linked = 0, moved = 0, locked = 0, notLocked = 0, pending = 0;

        // ---- departments (two passes: rows, then tree) ----
        var existing = (await repo.DepartmentsAsync(me.TenantId, companyId)).ToList();
        var byRef = existing.Where(d => d.HrOnlineRef is not null).ToDictionary(d => d.HrOnlineRef!, StringComparer.Ordinal);
        var codes = existing.ToDictionary(d => d.DepartmentCode, StringComparer.Ordinal);
        var feed = new List<(HrDepartment D, string Ref, long Id)>();
        foreach (var d in feedDepts)
        {
            var r = Clip(d.Ref, 100); var name = Clip(d.Name, 255);
            if (r is null || name is null) { Err($"Phòng ban thiếu mã tham chiếu hoặc tên ({d.Code ?? d.Ref ?? "?"})."); continue; }
            if (feed.Any(f => f.Ref == r)) { Err($"Phòng ban {r} bị lặp trong dữ liệu HrOnline."); continue; }
            var status = d.Active == false ? "INACTIVE" : "ACTIVE";
            if (byRef.TryGetValue(r, out var row))
            {
                if (row.DepartmentName != name || row.Status != status)
                {
                    await repo.UpdateDepartmentAsync(row.Id, name, r, status);
                    await audit.WriteAsync("HR_SYNC_UPDATE", "core.Department", row.Id, row, new { name, status });
                    dUpdated++;
                }
                feed.Add((d, r, row.Id));
                continue;
            }
            var code = DeptCode(d.Code ?? r);
            if (codes.TryGetValue(code, out var sameCode))
            {
                if (sameCode.HrOnlineRef is null)
                {   // an existing hand-made department with the same code is adopted (first sync after go-live)
                    await repo.UpdateDepartmentAsync(sameCode.Id, name, r, status);
                    await audit.WriteAsync("HR_SYNC_LINK", "core.Department", sameCode.Id, sameCode, new { hrRef = r, name, status });
                    feed.Add((d, r, sameCode.Id)); dUpdated++;
                    continue;
                }
                code = DeptCode($"{code}-{r}");
                if (codes.ContainsKey(code)) { Err($"Không tạo được phòng ban {r}: trùng mã {code}."); continue; }
            }
            var id = await repo.InsertDepartmentAsync(me.TenantId, companyId, code, name, r, status);
            await audit.WriteAsync("HR_SYNC_CREATE", "core.Department", id, null, new { code, name, hrRef = r, status });
            codes[code] = new HrDeptRow(id, code, name, r, null, null, status);
            feed.Add((d, r, id)); dCreated++;
        }
        var idByRef = feed.ToDictionary(f => f.Ref, f => f.Id, StringComparer.Ordinal);
        foreach (var x in existing.Where(x => x.HrOnlineRef is not null && !idByRef.ContainsKey(x.HrOnlineRef))) idByRef[x.HrOnlineRef!] = x.Id;
        var parents = (await repo.DepartmentsAsync(me.TenantId, companyId)).ToDictionary(d => d.Id, d => d.ParentDepartmentId);
        foreach (var (d, r, id) in feed)
        {
            long? parent = d.ParentRef is { } pr && idByRef.TryGetValue(pr, out var pid) ? pid : null;
            if (d.ParentRef is not null && parent is null) Err($"Phòng ban {r}: không tìm thấy phòng ban cha {d.ParentRef}.");
            if (parent is { } p && AdminService.CreatesCycle(id, p, parents)) { Err($"Phòng ban {r}: quan hệ cha–con tạo vòng lặp, giữ nguyên."); continue; }
            if (parents.GetValueOrDefault(id) != parent)
            {
                await repo.SetDepartmentParentAsync(id, parent);
                parents[id] = parent;
            }
        }

        // ---- employees (mirror) + account links ----
        var mirror = (await repo.EmployeesAsync(me.TenantId)).ToDictionary(e => e.EmployeeRef, StringComparer.Ordinal);
        var users = (await repo.InternalUsersAsync(me.TenantId)).ToList();
        var userByRef = users.Where(u => u.HrOnlineEmployeeRef is not null).ToDictionary(u => u.HrOnlineEmployeeRef!, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var deptOf = new Dictionary<string, long?>(StringComparer.Ordinal);
        foreach (var e in feedEmps)
        {
            var r = Clip(e.Ref, 100); var name = Clip(e.FullName, 150);
            if (r is null || name is null) { Err($"Nhân viên thiếu mã tham chiếu hoặc họ tên ({e.Code ?? e.Ref ?? "?"})."); continue; }
            if (!seen.Add(r)) { Err($"Nhân viên {r} bị lặp trong dữ liệu HrOnline."); continue; }
            var status = (e.Status ?? "ACTIVE").Trim().ToUpperInvariant();
            if (status is not ("ACTIVE" or "ON_LEAVE" or "TERMINATED")) { Err($"Nhân viên {r}: trạng thái '{e.Status}' không hợp lệ."); continue; }
            if (e.TerminationDate is { } td && td <= clock.Today) status = "TERMINATED";
            var email = Clip(e.Email, 255);
            var row = new HrEmployeeRow(0, r, Clip(e.Code, 50), name, email, Clip(e.Phone, 30), Clip(e.DepartmentRef, 100), Clip(e.JobTitle, 150), status,
                e.TerminationDate, null);
            long empId;
            long? userId;
            if (mirror.TryGetValue(r, out var old))
            {
                empId = old.Id; userId = old.UserId;
                if (old with { Id = 0, UserId = null } != row) { await repo.UpdateEmployeeAsync(old.Id, row, clock.UtcNow); eUpdated++; }
            }
            else { empId = await repo.InsertEmployeeAsync(me.TenantId, row, clock.UtcNow); userId = null; eNew++; }

            // link: an account already carrying this reference wins; otherwise one unambiguous internal account with the same e-mail
            if (userByRef.TryGetValue(r, out var byHr)) userId = byHr.Id;
            else if (userId is null && email is not null && status != "TERMINATED")
            {
                var candidates = await repo.UserIdsByEmailAsync(me.TenantId, email.ToUpperInvariant());
                var free = candidates.Where(id => users.Any(u => u.Id == id && u.HrOnlineEmployeeRef is null)).ToList();
                if (free.Count == 1)
                {
                    userId = free[0];
                    await repo.SetUserHrRefAsync(me.TenantId, userId.Value, r);
                    await audit.WriteAsync("HR_LINK", "core.AppUser", userId, null, new { hrOnlineEmployeeRef = r, by = "email" });
                    userByRef[r] = users.First(u => u.Id == userId) with { HrOnlineEmployeeRef = r };
                    linked++;
                }
            }
            if (old?.UserId != userId) await repo.SetEmployeeUserAsync(empId, userId);
            if (userId is not { } uid) continue;
            var user = users.First(u => u.Id == uid);

            // department follows HrOnline
            long? dept = row.DepartmentRef is { } dr && idByRef.TryGetValue(dr, out var did) ? did : null;
            deptOf[r] = dept;
            if (dept is not null && user.DepartmentId != dept)
            {
                await repo.SetUserDepartmentAsync(me.TenantId, uid, dept);
                await audit.WriteAsync("HR_SYNC_DEPARTMENT", "core.AppUser", uid, new { user.DepartmentId }, new { DepartmentId = dept });
                moved++;
            }

            // leavers lose access
            if (status == "TERMINATED" && !user.IsLocked)
            {
                pending += await repo.PendingTaskCountAsync(me.TenantId, uid);
                if (!autoLock) { notLocked++; continue; }
                if (uid == me.UserId) { Err($"Nhân viên {r} là tài khoản đang chạy đồng bộ – không tự khóa, hãy xử lý thủ công."); notLocked++; continue; }
                await repo.LockUserAsync(me.TenantId, uid);
                await audit.WriteAsync("HR_TERMINATED_LOCK", "core.AppUser", uid, new { user.IsLocked }, new { IsLocked = true, hrOnlineEmployeeRef = r, e.TerminationDate });
                locked++;
            }
        }

        // ---- heads of department (after links are known) ----
        var current = (await repo.DepartmentsAsync(me.TenantId, companyId)).ToDictionary(d => d.Id);
        foreach (var (d, r, id) in feed)
        {
            long? head = d.HeadEmployeeRef is { } h && userByRef.TryGetValue(h, out var hu) && !hu.IsLocked ? hu.Id : null;
            if (d.HeadEmployeeRef is not null && head is null) continue; // head has no Conbase account: keep what is there
            if (current.TryGetValue(id, out var cur) && cur.HeadUserId != head) await repo.SetDepartmentHeadAsync(id, head);
        }
        return new DirectorySyncStats(dCreated, dUpdated, eNew, eUpdated, linked, moved, locked, notLocked, pending, errors);
    }

    // ------------------------------------------------------------ labour cost
    /// <summary>
    /// Pulls HrOnline's labour cost of one fiscal period and imports each project line through the normal labour-cost import
    /// (period lock, one import per HrOnline batch and project, INCURRED ledger posting). Lines already imported are skipped.
    /// </summary>
    public async Task<SyncRunDto> PullLaborAsync(LaborPullInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.IntegrationManage);
        await authz.EnsurePermissionAsync(Permissions.Finance.CostImport);
        var period = (await admin.ListPeriodsAsync(me.TenantId, me.CompanyId)).FirstOrDefault(p => p.Id == input.FiscalPeriodId)
            ?? throw ValidationException.For("fiscalPeriodId", "Kỳ kế toán không tồn tại.");
        if (period.IsClosed) throw new BusinessRuleException("PERIOD_CLOSED", $"Kỳ {period.PeriodCode} đã khóa sổ.");
        var (row, endpoint) = await EndpointAsync();
        var runId = await repo.StartRunAsync(me.TenantId, row.Id, "LABOR_COST", "MANUAL", clock.UtcNow, me.UserId);
        try
        {
            var lines = await client.LaborCostsAsync(endpoint, period.StartDate.ToString("yyyy-MM"));
            int imported = 0, already = 0, skipped = 0; decimal amount = 0;
            var errors = new List<string>();
            void Err(string m) { if (errors.Count < MaxErrors) errors.Add(m); }
            foreach (var l in lines)
            {
                var batch = Clip(l.BatchRef, 100); var code = Clip(l.ProjectCode, 50);
                if (batch is null || code is null || l.EmployeeCount is not > 0 || l.Amount is not > 0)
                { Err($"Dòng chi phí không hợp lệ ({l.BatchRef ?? "?"} / {l.ProjectCode ?? "?"})."); skipped++; continue; }
                var projectId = await repo.ProjectIdByCodeAsync(me.TenantId, me.CompanyId, code);
                if (projectId is null) { Err($"Không có dự án mã {code} trong công ty hiện tại (lô {batch})."); skipped++; continue; }
                try
                {
                    await budgets.ImportLaborAsync(projectId.Value, new LaborImportInput(period.Id, batch, l.EmployeeCount.Value, l.Amount.Value));
                    imported++; amount += l.Amount.Value;
                }
                catch (ConflictException ex) when (ex.Code == "LABOR_BATCH_EXISTS") { already++; }
                catch (Exception ex) when (ex is BusinessRuleException or ValidationException or NotFoundException or ForbiddenException)
                { Err($"Dự án {code}, lô {batch}: {ex.Message}"); skipped++; }
            }
            var stats = new LaborPullStats(imported, already, skipped, amount, errors);
            await repo.FinishRunAsync(runId, clock.UtcNow, errors.Count == 0 ? "SUCCESS" : "PARTIAL", JsonSerializer.Serialize(stats, Json), null);
        }
        catch (HrOnlineException ex)
        {
            await repo.FinishRunAsync(runId, clock.UtcNow, "FAILED", null, ex.Message);
        }
        return (await repo.ListRunsAsync(me.TenantId, new ListQuery { PageSize = 20 })).Items.First(r => r.Id == runId);
    }

    // ------------------------------------------------------------ helpers
    private async Task<(HrEndpointRow Row, HrEndpoint Endpoint)> EndpointAsync()
    {
        var row = await repo.GetEndpointAsync(me.TenantId);
        if (row is null || !row.IsActive || row.BaseUrl is null || row.SecretEncrypted is null)
            throw new BusinessRuleException("HR_NOT_CONFIGURED", "Chưa cấu hình hoặc đã tắt kết nối HrOnline.");
        string key;
        try { key = secrets.Unprotect(row.SecretEncrypted); }
        catch { throw new BusinessRuleException("HR_KEY_UNREADABLE", "Không giải mã được khóa API HrOnline – hãy nhập lại khóa."); }
        return (row, new HrEndpoint(row.BaseUrl, key));
    }

    internal static string ValidateBaseUrl(string? value)
    {
        var url = AdminService.Required(value, "baseUrl", 500).TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.UserInfo)
            || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw ValidationException.For("baseUrl", "Địa chỉ phải là URL https (http chỉ cho máy cục bộ), không chứa tham số hay thông tin đăng nhập.");
        return url;
    }

    internal static string DeptCode(string raw)
    {
        var c = CodeChars().Replace(raw.Trim().ToUpperInvariant(), "_");
        if (c.Length == 0 || !char.IsLetterOrDigit(c[0])) c = "HR" + c;
        return c.Length > 50 ? c[..50] : c;
    }

    private static string? Clip(string? v, int max)
    {
        var t = v?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length > max ? t[..max] : t;
    }

    private static HrOnlineConfigDto ToDto(HrEndpointRow? r) => r is null
        ? new HrOnlineConfigDto(false, null, null, null, null, true, null, false, null, null, null)
        : new HrOnlineConfigDto(true, r.BaseUrl, r.SecretEncrypted is null ? null : "••••••••", r.CompanyId, r.CompanyName, r.AutoLockLeavers,
            r.SyncIntervalMinutes, r.IsActive, r.LastSyncAt, r.LastSyncStatus, Convert.ToBase64String(r.RowVersion));

    private sealed record SafeConfig(string? BaseUrl, long? CompanyId, bool AutoLockLeavers, int? SyncIntervalMinutes, bool IsActive, bool KeyChanged = false);
    private static SafeConfig Safe(HrOnlineConfigInput i) => new(i.BaseUrl, i.CompanyId, i.AutoLockLeavers, i.SyncIntervalMinutes, i.IsActive);
    private static SafeConfig Safe(HrEndpointRow r) => new(r.BaseUrl, r.CompanyId, r.AutoLockLeavers, r.SyncIntervalMinutes, r.IsActive);
}
