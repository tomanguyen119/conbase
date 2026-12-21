using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Application.Auth;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Admin;

public sealed partial class AdminService(
    IAdminRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IPasswordHasher hasher,
    Identity.SecurityDetector detector)
{
    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.-]{0,49}$")] private static partial Regex CodeRegex();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRegex();
    [GeneratedRegex("^[a-zA-Z0-9_.@-]{3,100}$")] private static partial Regex UserNameRegex();

    internal static string NormalizeCode(string? code, string field)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!CodeRegex().IsMatch(c)) throw ValidationException.For(field, "Mã chỉ gồm chữ in hoa, số, '_', '-', '.' (tối đa 50 ký tự).");
        return c;
    }

    internal static string Required(string? value, string field, int max = 255)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) throw ValidationException.For(field, "Trường bắt buộc.");
        if (v.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return v;
    }

    internal static string? Optional(string? value, string field, int max)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) return null;
        if (v.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return v;
    }

    internal static string? Email(string? value, string field, bool required)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v))
        {
            if (required) throw ValidationException.For(field, "Trường bắt buộc.");
            return null;
        }
        if (v.Length > 255 || !EmailRegex().IsMatch(v)) throw ValidationException.For(field, "Email không hợp lệ.");
        return v;
    }

    /// <summary>True when making <paramref name="parent"/> the parent of <paramref name="self"/> would close a loop in the tree.</summary>
    internal static bool CreatesCycle(long self, long parent, IReadOnlyDictionary<long, long?> parents)
    {
        var seen = new HashSet<long>();
        for (long? cur = parent; cur is { } c; cur = parents.GetValueOrDefault(c))
        {
            if (c == self || !seen.Add(c)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------ companies
    public async Task<IReadOnlyList<CompanyDto>> ListCompaniesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyView);
        return await repo.ListCompaniesAsync(me.TenantId);
    }

    public async Task<CompanyDto> CreateCompanyAsync(CompanyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyManage);
        var (clean, currencyId) = await ValidateCompanyAsync(input, null);
        return await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertCompanyAsync(me.TenantId, clean, currencyId, me.UserId);
            await repo.GrantCompanyToUserAsync(me.TenantId, me.UserId, id, false);
            var created = (await repo.GetCompanyAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "core.Company", id, null, created);
            authz.InvalidateTenantCache(me.TenantId);
            return created;
        });
    }

    public async Task<CompanyDto> UpdateCompanyAsync(long id, CompanyInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyManage);
        var before = await repo.GetCompanyAsync(me.TenantId, id) ?? throw new NotFoundException("Công ty", id);
        var (clean, currencyId) = await ValidateCompanyAsync(input, id);
        if (clean.ParentCompanyId == id) throw ValidationException.For("parentCompanyId", "Công ty không thể là công ty mẹ của chính nó.");
        if (clean.ParentCompanyId is { } parent
            && CreatesCycle(id, parent, (await repo.ListCompaniesAsync(me.TenantId)).ToDictionary(c => c.Id, c => c.ParentCompanyId)))
            throw ValidationException.For("parentCompanyId", "Không thể chọn công ty con làm công ty mẹ.");
        return await db.InTransactionAsync(async () =>
        {
            await repo.UpdateCompanyAsync(me.TenantId, id, clean, currencyId, me.UserId);
            var after = (await repo.GetCompanyAsync(me.TenantId, id))!;
            await audit.WriteAsync("UPDATE", "core.Company", id, before, after);
            return after;
        });
    }

    private async Task<(CompanyInput, long)> ValidateCompanyAsync(CompanyInput i, long? id)
    {
        var clean = i with
        {
            CompanyCode = NormalizeCode(i.CompanyCode, "companyCode"),
            CompanyName = Required(i.CompanyName, "companyName"),
            ShortName = Optional(i.ShortName, "shortName", 100),
            TaxCode = Optional(i.TaxCode, "taxCode", 20),
            Address = Optional(i.Address, "address", 500),
            Phone = Optional(i.Phone, "phone", 30),
            Email = Email(i.Email, "email", false),
        };
        if (await repo.CompanyCodeExistsAsync(me.TenantId, clean.CompanyCode, id))
            throw ValidationException.For("companyCode", "Mã công ty đã tồn tại.");
        var currencyId = await repo.FindCurrencyIdAsync((i.BaseCurrencyCode ?? "").Trim().ToUpperInvariant())
            ?? throw ValidationException.For("baseCurrencyCode", "Mã tiền tệ không hợp lệ.");
        if (clean.ParentCompanyId is { } p && await repo.GetCompanyAsync(me.TenantId, p) is null)
            throw ValidationException.For("parentCompanyId", "Công ty mẹ không tồn tại.");
        return (clean, currencyId);
    }

    // ------------------------------------------------------------ branches & departments (current company)
    public async Task<IReadOnlyList<BranchDto>> ListBranchesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyView);
        return await repo.ListBranchesAsync(me.TenantId, me.CompanyId);
    }

    public async Task<BranchDto> SaveBranchAsync(long? id, BranchInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyManage);
        var clean = input with
        {
            BranchCode = NormalizeCode(input.BranchCode, "branchCode"),
            BranchName = Required(input.BranchName, "branchName"),
            Address = Optional(input.Address, "address", 500),
            Status = input.Status is "ACTIVE" or "INACTIVE" ? input.Status : throw ValidationException.For("status", "Trạng thái không hợp lệ."),
        };
        if (await repo.BranchCodeExistsAsync(me.CompanyId, clean.BranchCode, id)) throw ValidationException.For("branchCode", "Mã chi nhánh đã tồn tại.");
        return await db.InTransactionAsync(async () =>
        {
            BranchDto? before = null;
            if (id is { } existing)
            {
                before = await repo.GetBranchAsync(me.TenantId, me.CompanyId, existing) ?? throw new NotFoundException("Chi nhánh", existing);
                await repo.UpdateBranchAsync(me.TenantId, me.CompanyId, existing, clean, me.UserId);
            }
            var newId = id ?? await repo.InsertBranchAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            var after = (await repo.GetBranchAsync(me.TenantId, me.CompanyId, newId))!;
            await audit.WriteAsync(id is null ? "CREATE" : "UPDATE", "core.Branch", newId, before, after);
            return after;
        });
    }

    public async Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyView);
        return await repo.ListDepartmentsAsync(me.TenantId, me.CompanyId);
    }

    public async Task<DepartmentDto> SaveDepartmentAsync(long? id, DepartmentInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.CompanyManage);
        var clean = input with
        {
            DepartmentCode = NormalizeCode(input.DepartmentCode, "departmentCode"),
            DepartmentName = Required(input.DepartmentName, "departmentName"),
            Status = input.Status is "ACTIVE" or "INACTIVE" ? input.Status : throw ValidationException.For("status", "Trạng thái không hợp lệ."),
        };
        if (await repo.DepartmentCodeExistsAsync(me.CompanyId, clean.DepartmentCode, id)) throw ValidationException.For("departmentCode", "Mã phòng ban đã tồn tại.");
        if (clean.ParentDepartmentId is { } parent)
        {
            if (parent == id) throw ValidationException.For("parentDepartmentId", "Phòng ban cha không hợp lệ.");
            if (await repo.GetDepartmentAsync(me.TenantId, me.CompanyId, parent) is null) throw ValidationException.For("parentDepartmentId", "Phòng ban cha không tồn tại.");
            if (id is { } self)
            {
                var all = (await repo.ListDepartmentsAsync(me.TenantId, me.CompanyId)).ToDictionary(d => d.Id, d => d.ParentDepartmentId);
                if (CreatesCycle(self, parent, all)) throw ValidationException.For("parentDepartmentId", "Không thể chọn phòng ban cấp dưới làm phòng ban cha.");
            }
        }
        if (clean.BranchId is { } b && await repo.GetBranchAsync(me.TenantId, me.CompanyId, b) is null)
            throw ValidationException.For("branchId", "Chi nhánh không tồn tại.");
        if (clean.HeadUserId is { } h && await repo.GetUserAsync(me.TenantId, h) is null)
            throw ValidationException.For("headUserId", "Người dùng không tồn tại.");
        return await db.InTransactionAsync(async () =>
        {
            DepartmentDto? before = null;
            if (id is { } existing)
            {
                before = await repo.GetDepartmentAsync(me.TenantId, me.CompanyId, existing) ?? throw new NotFoundException("Phòng ban", existing);
                await repo.UpdateDepartmentAsync(me.TenantId, me.CompanyId, existing, clean, me.UserId);
            }
            var newId = id ?? await repo.InsertDepartmentAsync(me.TenantId, me.CompanyId, clean, me.UserId);
            var after = (await repo.GetDepartmentAsync(me.TenantId, me.CompanyId, newId))!;
            await audit.WriteAsync(id is null ? "CREATE" : "UPDATE", "core.Department", newId, before, after);
            return after;
        });
    }

    // ------------------------------------------------------------ users
    public async Task<PagedResult<UserListItem>> ListUsersAsync(ListQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserView);
        return await repo.ListUsersAsync(me.TenantId, q);
    }

    public async Task<UserDetail> GetUserAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserView);
        return await repo.GetUserAsync(me.TenantId, id) ?? throw new NotFoundException("Người dùng", id);
    }

    public async Task<UserDetail> CreateUserAsync(CreateUserInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserManage);
        var userName = (input.UserName ?? "").Trim();
        if (!UserNameRegex().IsMatch(userName)) throw ValidationException.For("userName", "Tên đăng nhập 3–100 ký tự (chữ, số, _ . @ -).");
        var email = Email(input.Email, "email", true)!;
        if (input.UserType is not ("INTERNAL" or "SUPPLIER" or "SUBCONTRACTOR")) throw ValidationException.For("userType", "Loại người dùng không hợp lệ.");
        if (input.UserType != "INTERNAL")
        {
            if (input.PartnerId is not { } pid || !await repo.PartnerExistsAsync(me.TenantId, pid))
                throw ValidationException.For("partnerId", "Tài khoản NCC/thầu phụ phải gắn với một đối tác hợp lệ.");
        }
        PasswordPolicy.Validate(input.Password);
        var clean = input with
        {
            UserName = userName, Email = email, FullName = Required(input.FullName, "fullName", 150), Phone = Optional(input.Phone, "phone", 30),
            CompanyIds = input.CompanyIds?.Distinct().ToList() ?? [],
        };
        if (clean.CompanyIds.Count == 0) throw ValidationException.For("companyIds", "Chọn ít nhất một công ty.");
        if (await repo.CountValidCompaniesAsync(me.TenantId, clean.CompanyIds) != clean.CompanyIds.Count)
            throw ValidationException.For("companyIds", "Công ty không hợp lệ.");
        await EnsureDepartmentAsync(input.DepartmentId, clean.CompanyIds);
        if (await repo.UserNameOrEmailExistsAsync(me.TenantId, userName, email.ToUpperInvariant(), null))
            throw new ConflictException("Tên đăng nhập hoặc email đã tồn tại.", "DUPLICATE_USER");

        return await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertUserAsync(me.TenantId, clean, hasher.Hash(input.Password), me.UserId);
            await repo.SetUserCompaniesAsync(me.TenantId, id, clean.CompanyIds);
            var created = (await repo.GetUserAsync(me.TenantId, id))!;
            await audit.WriteAsync("CREATE", "core.AppUser", id, null, created);
            return created;
        });
    }

    public async Task<UserDetail> UpdateUserAsync(long id, UpdateUserInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserManage);
        var before = await repo.GetUserAsync(me.TenantId, id) ?? throw new NotFoundException("Người dùng", id);
        EnsureMayManage(before);
        var email = Email(input.Email, "email", true)!;
        if (input.Status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (id == me.UserId && input.Status != "ACTIVE") throw new BusinessRuleException("SELF_DEACTIVATE", "Không thể tự vô hiệu hóa tài khoản của mình.");
        var companies = input.CompanyIds?.Distinct().ToList() ?? [];
        if (companies.Count == 0 || await repo.CountValidCompaniesAsync(me.TenantId, companies) != companies.Count)
            throw ValidationException.For("companyIds", "Danh sách công ty không hợp lệ.");
        await EnsureDepartmentAsync(input.DepartmentId, companies);
        if (id == me.UserId && !me.IsTenantAdmin && !companies.ToHashSet().SetEquals(before.CompanyIds))
            throw new ForbiddenException("Không thể tự thay đổi danh sách công ty của chính mình.");
        if (await repo.UserNameOrEmailExistsAsync(me.TenantId, before.UserName, email.ToUpperInvariant(), id))
            throw new ConflictException("Email đã được sử dụng.", "DUPLICATE_USER");
        var clean = input with { Email = email, FullName = Required(input.FullName, "fullName", 150), Phone = Optional(input.Phone, "phone", 30), CompanyIds = companies };
        return await db.InTransactionAsync(async () =>
        {
            await repo.UpdateUserAsync(me.TenantId, id, clean, me.UserId);
            await repo.SetUserCompaniesAsync(me.TenantId, id, companies);
            var after = (await repo.GetUserAsync(me.TenantId, id))!;
            await audit.WriteAsync("UPDATE", "core.AppUser", id, before, after);
            authz.InvalidateTenantCache(me.TenantId);
            return after;
        });
    }

    public async Task SetUserLockAsync(long id, bool locked)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserManage);
        if (id == me.UserId) throw new BusinessRuleException("SELF_LOCK", "Không thể tự khóa tài khoản của mình.");
        EnsureMayManage(await repo.GetUserAsync(me.TenantId, id) ?? throw new NotFoundException("Người dùng", id));
        await db.InTransactionAsync(async () =>
        {
            await repo.SetLockAsync(me.TenantId, id, locked, me.UserId);
            await audit.WriteAsync(locked ? "LOCK" : "UNLOCK", "core.AppUser", id, null, new { locked });
        });
        await detector.PrivilegeChangedAsync(locked ? "ADMIN_ACCOUNT_LOCKED" : "ADMIN_ACCOUNT_UNLOCKED", id, $"user:{id}", [],
            locked ? "Quản trị viên khóa tài khoản" : "Quản trị viên mở khóa tài khoản");
    }

    public async Task ResetPasswordAsync(long id, ResetPasswordInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.UserManage);
        EnsureMayManage(await repo.GetUserAsync(me.TenantId, id) ?? throw new NotFoundException("Người dùng", id));
        PasswordPolicy.Validate(input.NewPassword, "newPassword");
        await db.InTransactionAsync(async () =>
        {
            await repo.SetPasswordAsync(me.TenantId, id, hasher.Hash(input.NewPassword), true, me.UserId);
            await audit.WriteAsync("RESET_PASSWORD", "core.AppUser", id, null, null);
        });
        await detector.PrivilegeChangedAsync("ADMIN_PASSWORD_RESET", id, $"user:{id}", [], "Quản trị viên đặt lại mật khẩu (buộc đổi ở lần đăng nhập sau)");
    }

    public async Task<RoleAssignmentDto> AssignRoleAsync(long userId, RoleAssignmentInput input)
    {
        await EnsureRoleManagerAsync();
        if (userId == me.UserId) throw new ForbiddenException("Không thể tự gán vai trò cho chính mình.");
        var target = await repo.GetUserAsync(me.TenantId, userId) ?? throw new NotFoundException("Người dùng", userId);
        EnsureMayManage(target);
        if (target.UserType != "INTERNAL")
            throw new BusinessRuleException("EXTERNAL_USER_ROLE", "Tài khoản nhà cung cấp/thầu phụ chỉ dùng cổng đối tác, không được gán vai trò nội bộ.");
        var role = await repo.GetRoleAsync(me.TenantId, input.RoleId) ?? throw ValidationException.For("roleId", "Vai trò không tồn tại.");
        await EnsureCanGrantAsync(role.Permissions);
        if (!DataScopeTypes.All.Contains(input.ScopeType)) throw ValidationException.For("scopeType", "Phạm vi dữ liệu không hợp lệ.");
        if (input.ValidFrom is { } f && input.ValidTo is { } t && t < f) throw ValidationException.For("validTo", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (!await repo.ScopeTargetValidAsync(me.TenantId, input))
            throw ValidationException.For("scopeType", "Đối tượng phạm vi (công ty/chi nhánh/phòng ban/dự án) không hợp lệ.");
        var assigned = await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertRoleAssignmentAsync(me.TenantId, userId, input, me.UserId);
            var created = (await repo.GetRoleAssignmentAsync(me.TenantId, id))!;
            await audit.WriteAsync("ASSIGN_ROLE", "core.RoleAssignment", id, null, created);
            authz.InvalidateTenantCache(me.TenantId);
            return created;
        });
        await detector.PrivilegeChangedAsync("PRIVILEGE_GRANTED", userId, $"user:{userId}", role.Permissions,
            $"Gán vai trò {role.RoleCode} cho {target.UserName} (phạm vi {input.ScopeType})");
        return assigned;
    }

    public async Task RemoveRoleAssignmentAsync(long assignmentId)
    {
        await EnsureRoleManagerAsync();
        var before = await repo.GetRoleAssignmentAsync(me.TenantId, assignmentId) ?? throw new NotFoundException("Phân quyền", assignmentId);
        var assignedRole = await repo.GetRoleAsync(me.TenantId, before.RoleId);
        if (!me.IsTenantAdmin && assignedRole is not null) await EnsureCanGrantAsync(assignedRole.Permissions);
        await db.InTransactionAsync(async () =>
        {
            await repo.DeleteRoleAssignmentAsync(me.TenantId, assignmentId, me.UserId);
            await audit.WriteAsync("REVOKE_ROLE", "core.RoleAssignment", assignmentId, before, null);
        });
        authz.InvalidateTenantCache(me.TenantId);
        await detector.PrivilegeChangedAsync("PRIVILEGE_REVOKED", before.UserId, before.UserId is { } u ? $"user:{u}" : $"group:{before.GroupId}", [],
            $"Thu hồi vai trò {before.RoleCode}");
    }

    // ------------------------------------------------------------ anti-escalation guards
    /// <summary>A department must belong to this tenant and to one of the user's companies (ids from the client are never trusted).</summary>
    private async Task EnsureDepartmentAsync(long? departmentId, IReadOnlyList<long> companyIds)
    {
        if (departmentId is not { } dep) return;
        foreach (var c in companyIds)
            if (await repo.GetDepartmentAsync(me.TenantId, c, dep) is not null) return;
        throw ValidationException.For("departmentId", "Phòng ban không thuộc công ty của người dùng.");
    }

    /// <summary>Only a tenant administrator may change, lock or reset another tenant administrator.</summary>
    private void EnsureMayManage(UserDetail target)
    {
        if (target.IsTenantAdmin && !me.IsTenantAdmin && target.Id != me.UserId)
            throw new ForbiddenException("Chỉ quản trị doanh nghiệp mới được thay đổi tài khoản quản trị doanh nghiệp.");
    }

    /// <summary>Role management is a tenant-wide function: a narrower grant (company/project) must not be able to mint tenant-wide roles.</summary>
    private async Task EnsureRoleManagerAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.RoleManage);
        if (!me.IsTenantAdmin && !(await authz.GetProjectScopeAsync(Permissions.Core.RoleManage)).All)
            throw new ForbiddenException("Quản lý vai trò cần quyền ở phạm vi toàn doanh nghiệp.");
    }

    /// <summary>No one can hand out (to others or to a role) a permission they do not hold themselves.</summary>
    private async Task EnsureCanGrantAsync(IEnumerable<string> permissions)
    {
        if (me.IsTenantAdmin) return;
        var mine = await authz.GetPermissionsAsync();
        var missing = permissions.Where(p => !mine.Contains(p)).ToList();
        if (missing.Count > 0) throw new ForbiddenException($"Không thể cấp quyền mà bạn không có: {string.Join(", ", missing.Take(5))}.");
    }

    // ------------------------------------------------------------ roles
    public async Task<IReadOnlyList<PermissionDto>> ListPermissionsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.RoleView);
        return await repo.ListPermissionsAsync();
    }

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.RoleView);
        return await repo.ListRolesAsync(me.TenantId);
    }

    public async Task<RoleDetail> GetRoleAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.RoleView);
        return await repo.GetRoleAsync(me.TenantId, id) ?? throw new NotFoundException("Vai trò", id);
    }

    public async Task<RoleDetail> SaveRoleAsync(long? id, RoleInput input)
    {
        await EnsureRoleManagerAsync();
        var clean = input with
        {
            RoleCode = NormalizeCode(input.RoleCode, "roleCode"),
            RoleName = Required(input.RoleName, "roleName"),
            Description = Optional(input.Description, "description", 500),
            Permissions = input.Permissions?.Distinct().ToList() ?? [],
        };
        var permIds = await repo.ResolvePermissionIdsAsync(clean.Permissions);
        if (permIds.Count != clean.Permissions.Count) throw ValidationException.For("permissions", "Có mã quyền không hợp lệ.");
        if (await repo.RoleCodeExistsAsync(me.TenantId, clean.RoleCode, id)) throw ValidationException.For("roleCode", "Mã vai trò đã tồn tại.");
        RoleDetail? before = null;
        if (id is { } existing)
        {
            before = await repo.GetRoleAsync(me.TenantId, existing) ?? throw new NotFoundException("Vai trò", existing);
            if (before.IsSystem && before.RoleCode != clean.RoleCode) throw new BusinessRuleException("SYSTEM_ROLE", "Không thể đổi mã vai trò hệ thống.");
        }
        // only permissions the caller holds may be added (removing is always allowed)
        await EnsureCanGrantAsync(clean.Permissions.Except(before?.Permissions ?? [], StringComparer.OrdinalIgnoreCase).ToList());
        var result = await db.InTransactionAsync(async () =>
        {
            var roleId = id ?? await repo.InsertRoleAsync(me.TenantId, clean, me.UserId);
            if (id is not null) await repo.UpdateRoleAsync(me.TenantId, roleId, clean, me.UserId);
            await repo.SetRolePermissionsAsync(me.TenantId, roleId, permIds, me.UserId);
            var after = (await repo.GetRoleAsync(me.TenantId, roleId))!;
            await audit.WriteAsync(id is null ? "CREATE" : "UPDATE", "core.Role", roleId, before, after);
            return after;
        });
        authz.InvalidateTenantCache(me.TenantId);
        var added = result.Permissions.Except(before?.Permissions ?? [], StringComparer.OrdinalIgnoreCase).ToList();
        var removed = (before?.Permissions ?? []).Except(result.Permissions, StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count > 0 || removed.Count > 0)
            await detector.PrivilegeChangedAsync("ROLE_PERMISSIONS_CHANGED", null, $"role:{result.Id}", added,
                $"Vai trò {result.RoleCode}: thêm {added.Count} quyền, bỏ {removed.Count} quyền");
        return result;
    }

    // ------------------------------------------------------------ lookups & audit
    public Task<IReadOnlyList<LookupItem>> GetLookupAsync(string typeCode) => repo.GetLookupAsync(me.TenantId, typeCode.ToUpperInvariant());
    public Task<IReadOnlyList<LookupItem>> ListCurrenciesAsync() => repo.ListCurrenciesAsync();
    public Task<IReadOnlyList<LookupItem>> ListCountriesAsync() => repo.ListCountriesAsync();

    public async Task<PagedResult<AuditLogDto>> ListAuditAsync(AuditQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.AuditView);
        // H-05: the log follows the data scope of the permission (company / branch / project), never the whole tenant by default
        var scope = await authz.GetProjectScopeAsync(Permissions.Core.AuditView);
        return await repo.ListAuditAsync(me.TenantId, q, scope, me.UserId);
    }

    // ------------------------------------------------------------ fiscal periods (đóng kỳ)
    public async Task<IReadOnlyList<FiscalPeriodDto>> ListPeriodsAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PeriodManage);
        return await repo.ListPeriodsAsync(me.TenantId, me.CompanyId);
    }

    public async Task<FiscalPeriodDto> CreatePeriodAsync(FiscalPeriodInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PeriodManage);
        var code = Required(input.PeriodCode, "periodCode", 10);
        if (input.EndDate < input.StartDate) throw ValidationException.For("endDate", "Ngày kết thúc phải sau ngày bắt đầu.");
        if (await repo.PeriodOverlapsAsync(me.TenantId, me.CompanyId, input.StartDate, input.EndDate))
            throw new ConflictException("Kỳ kế toán bị chồng lấn với kỳ đã có.", "PERIOD_OVERLAP");
        return await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertPeriodAsync(me.TenantId, me.CompanyId, input with { PeriodCode = code }, me.UserId);
            var created = (await repo.GetPeriodAsync(me.TenantId, me.CompanyId, id))!;
            await audit.WriteAsync("CREATE", "core.FiscalPeriod", id, null, created);
            return created;
        });
    }

    /// <summary>
    /// Creates the missing monthly periods (code yyyy-MM) of a calendar year. Months that already overlap an existing period are skipped,
    /// so running it twice is harmless.
    /// </summary>
    public async Task<IReadOnlyList<FiscalPeriodDto>> GenerateYearAsync(GenerateYearInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PeriodManage);
        if (input.Year is < 2000 or > 2100) throw ValidationException.For("year", "Năm không hợp lệ.");
        return await db.InTransactionAsync(async () =>
        {
            var created = new List<FiscalPeriodDto>();
            for (var m = 1; m <= 12; m++)
            {
                var start = new DateOnly(input.Year, m, 1);
                var end = start.AddMonths(1).AddDays(-1);
                if (await repo.PeriodOverlapsAsync(me.TenantId, me.CompanyId, start, end)) continue;
                var id = await repo.InsertPeriodAsync(me.TenantId, me.CompanyId, new FiscalPeriodInput($"{input.Year}-{m:00}", start, end), me.UserId);
                var p = (await repo.GetPeriodAsync(me.TenantId, me.CompanyId, id))!;
                await audit.WriteAsync("CREATE", "core.FiscalPeriod", id, null, p);
                created.Add(p);
            }
            return created;
        });
    }

    /// <summary>
    /// Closing locks every posting dated inside the period. Within a calendar year periods close in order
    /// (an earlier open period cannot be skipped) and reopen in reverse order (only the latest closed one).
    /// </summary>
    public async Task<FiscalPeriodDto> ClosePeriodAsync(long id, PeriodActionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PeriodManage);
        var reason = Optional(input.Reason, "reason", 500);
        return await db.InTransactionAsync(async () =>
        {
            var p = await repo.GetPeriodForUpdateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Kỳ kế toán", id);
            if (p.IsClosed) throw new ConflictException("Kỳ đã khóa sổ.", "PERIOD_ALREADY_CLOSED");
            var sameYear = (await repo.ListPeriodsAsync(me.TenantId, me.CompanyId)).Where(x => x.StartDate.Year == p.StartDate.Year);
            if (sameYear.FirstOrDefault(x => x.StartDate < p.StartDate && !x.IsClosed) is { } open)
                throw new BusinessRuleException("PERIOD_SEQUENCE", $"Phải khóa kỳ {open.PeriodCode} trước kỳ {p.PeriodCode}.");
            await repo.SetPeriodClosedAsync(me.TenantId, me.CompanyId, id, true, me.UserId);
            var after = (await repo.GetPeriodAsync(me.TenantId, me.CompanyId, id))!;
            await audit.WriteAsync("CLOSE_PERIOD", "core.FiscalPeriod", id, p, new { after.IsClosed, reason });
            return after;
        });
    }

    public async Task<FiscalPeriodDto> ReopenPeriodAsync(long id, PeriodActionInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Core.PeriodReopen);
        var reason = Optional(input.Reason, "reason", 500) ?? throw ValidationException.For("reason", "Nhập lý do mở lại kỳ.");
        return await db.InTransactionAsync(async () =>
        {
            var p = await repo.GetPeriodForUpdateAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Kỳ kế toán", id);
            if (!p.IsClosed) throw new ConflictException("Kỳ đang mở.", "PERIOD_NOT_CLOSED");
            var sameYear = (await repo.ListPeriodsAsync(me.TenantId, me.CompanyId)).Where(x => x.StartDate.Year == p.StartDate.Year);
            if (sameYear.FirstOrDefault(x => x.StartDate > p.StartDate && x.IsClosed) is { } later)
                throw new BusinessRuleException("PERIOD_SEQUENCE", $"Phải mở lại kỳ {later.PeriodCode} trước.");
            await repo.SetPeriodClosedAsync(me.TenantId, me.CompanyId, id, false, me.UserId);
            var after = (await repo.GetPeriodAsync(me.TenantId, me.CompanyId, id))!;
            await audit.WriteAsync("REOPEN_PERIOD", "core.FiscalPeriod", id, p, new { after.IsClosed, reason });
            return after;
        });
    }

    /// <summary>Guard used by every financial posting: data in a closed period is immutable.</summary>
    public async Task EnsurePeriodOpenAsync(DateOnly date)
    {
        if (await repo.IsDateInClosedPeriodAsync(me.TenantId, me.CompanyId, date))
            throw new BusinessRuleException("PERIOD_CLOSED", $"Ngày {date:dd/MM/yyyy} thuộc kỳ kế toán đã khóa sổ.");
    }
}
