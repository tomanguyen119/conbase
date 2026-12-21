using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.BusinessConfig;

/// <summary>
/// Đợt 5 – enterprise business configuration (docs/conbase-audit/05_ENTERPRISE_BUSINESS_CONFIGURATION.md, decision BAD-013).
/// Everything is stored in existing tables (core.Setting, core.LookupValue, core.NumberSequence, core.Role / core.RolePermission).
/// Tenant and company always come from the authenticated identity (ICurrentUser), never from the request.
/// Applying a pack only adds what is missing; switching a module off deletes nothing.
/// </summary>
public sealed class BusinessConfigService(
    IBusinessConfigRepository repo, IModuleStateReader modules, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit, IClock clock)
{
    private Task EnsureAdminAsync() => authz.EnsurePermissionAsync(Permissions.Core.ConfigManage);

    private long CompanyOrThrow() => me.CompanyId > 0 ? me.CompanyId
        : throw new BusinessRuleException("NO_COMPANY", "Tài khoản chưa được gán công ty nào nên chưa cấu hình được.");

    // ------------------------------------------------------------------ reads

    public async Task<BusinessConfigOverview> GetAsync()
    {
        await EnsureAdminAsync();
        return new(await ModelsAsync(), await ModuleStatesAsync());
    }

    public async Task<BusinessConfigCatalog> CatalogAsync()
    {
        await EnsureAdminAsync();
        var models = BusinessModelCatalog.Models.Select(m => new BusinessModelDto(m.Code, m.Name, m.Description, m.Modules, m.RoleTemplates, m.Lookups, m.Sequences)).ToList();
        return new(models, await RoleTemplatesInternalAsync(), await ModuleStatesAsync());
    }

    public async Task<IReadOnlyList<RoleTemplateDto>> RoleTemplatesAsync()
    {
        await EnsureAdminAsync();
        return await RoleTemplatesInternalAsync();
    }

    public async Task<IReadOnlyList<ModuleStateDto>> ModulesAsync()
    {
        await EnsureAdminAsync();
        return await ModuleStatesAsync();
    }

    /// <summary>Menu state for any signed-in user: only which modules are off and which menu paths they own (no configuration detail).</summary>
    public async Task<ModuleMenuState> MenuStateAsync()
    {
        if (!me.IsAuthenticated) throw new UnauthorizedException();
        var snap = await modules.GetAsync(me.TenantId, me.CompanyId);
        return new(ModuleCatalog.All.Where(m => !snap.IsEnabled(m)).Select(m => new DisabledModuleDto(m.Key, m.Name, m.WebPaths)).ToList());
    }

    private async Task<IReadOnlyList<string>> ModelsAsync()
    {
        if (me.CompanyId <= 0) return [];
        var rows = await repo.SettingsAsync(me.TenantId, me.CompanyId, [BusinessModelCatalog.ModelsSettingKey]);
        return BusinessModelCatalog.ParseModels(rows.FirstOrDefault(r => r.CompanyId == me.CompanyId)?.SettingValue);
    }

    private async Task<IReadOnlyList<ModuleStateDto>> ModuleStatesAsync()
    {
        var snap = await modules.GetAsync(me.TenantId, me.CompanyId);
        var docTypes = ModuleCatalog.All.SelectMany(m => m.DocumentTypes).Distinct().ToList();
        var pending = me.CompanyId > 0 ? await repo.PendingApprovalsAsync(me.TenantId, me.CompanyId, docTypes) : new Dictionary<string, int>();
        return ModuleCatalog.All.Select(m => State(m, snap, pending)).ToList();
    }

    private static ModuleStateDto State(ModuleDefinition m, ModuleSettingSnapshot snap, IReadOnlyDictionary<string, int> pending) =>
        new(m.Key, m.Name, m.Group, m.IsCore, m.Description, snap.IsEnabled(m), snap.TenantValue(m.Key), snap.CompanyValue(m.Key),
            m.DocumentTypes.Sum(t => pending.GetValueOrDefault(t)), m.DependsOn, m.WebPaths);

    private async Task<IReadOnlyList<RoleTemplateDto>> RoleTemplatesInternalAsync()
    {
        var existing = await repo.RolesByCodeAsync(me.TenantId, BusinessModelCatalog.RoleTemplates.Select(r => r.Code).ToList());
        return BusinessModelCatalog.RoleTemplates
            .Select(r => new RoleTemplateDto(r.Code, r.Name, r.Description, r.SuggestedScope, r.Permissions, existing.TryGetValue(r.Code, out var id) ? id : null))
            .ToList();
    }

    // ------------------------------------------------------------------ business models / packs

    private static IReadOnlyList<BusinessModel> ResolveModels(IReadOnlyList<string>? codes)
    {
        var list = (codes ?? []).Select(c => (c ?? "").Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) throw ValidationException.For("models", "Chọn ít nhất một loại hình doanh nghiệp.");
        var unknown = list.Where(c => BusinessModelCatalog.FindModel(c) is null).ToList();
        if (unknown.Count > 0) throw ValidationException.For("models", $"Loại hình không có trong danh mục: {string.Join(", ", unknown)}.");
        return list.Select(c => BusinessModelCatalog.FindModel(c)!).ToList();
    }

    public async Task<PackPlan> PreviewAsync(PackInput input)
    {
        await EnsureAdminAsync();
        var companyId = CompanyOrThrow();
        var selected = ResolveModels(input.Models);
        return await PlanAsync(selected, companyId);
    }

    /// <summary>Same input as preview; adds exactly what the preview lists as ADD (idempotent: a second run adds nothing).</summary>
    public async Task<PackPlan> ApplyAsync(PackInput input)
    {
        await EnsureAdminAsync();
        var companyId = CompanyOrThrow();
        var selected = ResolveModels(input.Models);
        var result = await db.InTransactionAsync(async () =>
        {
            var plan = await PlanAsync(selected, companyId);
            var done = new List<PackChange>(plan.Changes.Count);
            foreach (var c in plan.Changes)
            {
                if (c.Action != PackActions.Add) { done.Add(c); continue; }
                var added = await ExecuteAsync(c, selected, companyId);
                done.Add(added ? c : c with { Action = PackActions.Keep, Detail = "Đã có (vừa được tạo đồng thời)." });
            }
            var after = new PackPlan(selected.Select(m => m.Code).ToList(), done);
            await audit.WriteAsync("APPLY_BUSINESS_PACK", "core.Setting", null, new { Models = selected.Select(m => m.Code) },
                new { after.Models, Added = done.Where(x => x.Action == PackActions.Add).Select(x => $"{x.Kind}:{x.Key}") });
            return after;
        });
        modules.Invalidate(me.TenantId);
        authz.InvalidateTenantCache(me.TenantId);
        return result;
    }

    private async Task<PackPlan> PlanAsync(IReadOnlyList<BusinessModel> selected, long companyId)
    {
        var changes = new List<PackChange>();

        // 1. business.models (company level): the chosen codes are added to those already recorded
        var current = await ModelsAsync();
        var missing = selected.Select(m => m.Code).Where(c => !current.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        changes.Add(new(PackChangeKinds.Setting, BusinessModelCatalog.ModelsSettingKey, "Loại hình doanh nghiệp",
            missing.Count > 0 ? PackActions.Add : PackActions.Keep,
            missing.Count > 0 ? $"Thêm: {string.Join(", ", missing)}" : "Đã ghi nhận đủ các loại hình đã chọn."));

        // 2. modules: an explicit "enabled" row for each recommended module without a tenant row; nothing is ever switched off
        var snap = await modules.GetAsync(me.TenantId, companyId);
        var recommended = selected.SelectMany(m => m.Modules).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var m in ModuleCatalog.All.Where(m => !m.IsCore))
        {
            if (!recommended.Contains(m.Key))
            {
                changes.Add(new(PackChangeKinds.Module, m.Key, m.Name, PackActions.Info,
                    "Không thuộc gói đã chọn – giữ nguyên; quản trị viên có thể tự tắt nếu không dùng."));
                continue;
            }
            var t = snap.TenantValue(m.Key);
            changes.Add(t switch
            {
                null => new(PackChangeKinds.Module, m.Key, m.Name, PackActions.Add, "Ghi nhận bật phân hệ."),
                true => new(PackChangeKinds.Module, m.Key, m.Name, PackActions.Keep, "Đang bật."),
                false => new(PackChangeKinds.Module, m.Key, m.Name, PackActions.Keep, "Đang tắt – giữ nguyên, bật lại thủ công nếu cần."),
            });
        }

        // 3. role templates: created when no live role has the code; existing roles are never edited
        var roleCodes = selected.SelectMany(m => m.RoleTemplates).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var existingRoles = await repo.RolesByCodeAsync(me.TenantId, roleCodes);
        foreach (var code in roleCodes)
        {
            var tpl = BusinessModelCatalog.FindRole(code)!;
            if (existingRoles.ContainsKey(tpl.Code))
                changes.Add(new(PackChangeKinds.Role, tpl.Code, tpl.Name, PackActions.Keep, "Vai trò đã có – không sửa."));
            else if (await CannotGrantAsync(tpl) is { } reason)
                changes.Add(new(PackChangeKinds.Role, tpl.Code, tpl.Name, PackActions.Blocked, reason));
            else
                changes.Add(new(PackChangeKinds.Role, tpl.Code, tpl.Name, PackActions.Add, $"{tpl.Permissions.Count} quyền; chưa gán cho ai."));
        }

        // 4. lookup values (names only)
        var lookups = selected.SelectMany(m => m.Lookups).DistinctBy(l => (l.TypeCode, l.ValueCode)).ToList();
        if (lookups.Count > 0)
        {
            var typeCodes = lookups.Select(l => l.TypeCode).Distinct().ToList();
            var types = await repo.LookupTypeIdsAsync(typeCodes);
            var existing = (await repo.ExistingLookupsAsync(me.TenantId, typeCodes))
                .Select(x => (x.TypeCode.ToUpperInvariant(), x.ValueCode.ToUpperInvariant())).ToHashSet();
            foreach (var l in lookups)
            {
                var key = $"{l.TypeCode}/{l.ValueCode}";
                if (!types.ContainsKey(l.TypeCode))
                    changes.Add(new(PackChangeKinds.Lookup, key, l.ValueName, PackActions.Blocked, $"Chưa có loại danh mục {l.TypeCode}."));
                else if (existing.Contains((l.TypeCode.ToUpperInvariant(), l.ValueCode.ToUpperInvariant())))
                    changes.Add(new(PackChangeKinds.Lookup, key, l.ValueName, PackActions.Keep, "Giá trị đã có – không sửa."));
                else
                    changes.Add(new(PackChangeKinds.Lookup, key, l.ValueName, PackActions.Add, null));
            }
        }

        // 5. number counters of the current company and year (built-in prefix; numbers already issued are untouched)
        var sequences = selected.SelectMany(m => m.Sequences).DistinctBy(s => s.SequenceCode).ToList();
        if (sequences.Count > 0)
        {
            var period = PeriodKey();
            var existing = (await repo.ExistingSequencesAsync(companyId, period, sequences.Select(s => s.SequenceCode).ToList()))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sequences)
                changes.Add(existing.Contains(s.SequenceCode)
                    ? new(PackChangeKinds.NumberSequence, s.SequenceCode, s.Name, PackActions.Keep, $"Bộ đếm năm {period} đã có – không sửa.")
                    : new(PackChangeKinds.NumberSequence, s.SequenceCode, s.Name, PackActions.Add, $"{s.Prefix}-{period}-00001 (bắt đầu từ 1)"));
        }

        return new(selected.Select(m => m.Code).ToList(), changes);
    }

    private string PeriodKey() => clock.Today.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A role may only be minted by someone who could create it by hand: role managers holding every permission of the template.</summary>
    private async Task<string?> CannotGrantAsync(RoleTemplate tpl)
    {
        if (me.IsTenantAdmin) return null;
        if (!await authz.HasPermissionAsync(Permissions.Core.RoleManage) || !(await authz.GetProjectScopeAsync(Permissions.Core.RoleManage)).All)
            return "Cần quyền quản lý vai trò toàn tenant để tạo vai trò.";
        var held = await authz.GetPermissionsAsync();
        var lacking = tpl.Permissions.Where(p => !held.Contains(p)).ToList();
        return lacking.Count > 0 ? $"Bạn chưa có các quyền: {string.Join(", ", lacking)}." : null;
    }

    private async Task<bool> ExecuteAsync(PackChange c, IReadOnlyList<BusinessModel> selected, long companyId)
    {
        switch (c.Kind)
        {
            case PackChangeKinds.Setting:
            {
                var current = await ModelsAsync();
                var value = BusinessModelCatalog.FormatModels(current.Concat(selected.Select(m => m.Code)));
                var id = await repo.UpsertSettingAsync(me.TenantId, companyId, BusinessModelCatalog.ModelsSettingKey, value, me.UserId);
                await audit.WriteAsync("UPDATE", "core.Setting", id, new { Key = BusinessModelCatalog.ModelsSettingKey, Value = BusinessModelCatalog.FormatModels(current) },
                    new { Key = BusinessModelCatalog.ModelsSettingKey, Value = value });
                return true;
            }
            case PackChangeKinds.Module:
            {
                var ok = await repo.InsertSettingIfMissingAsync(me.TenantId, null, ModuleCatalog.SettingKey(c.Key), "true", me.UserId);
                if (ok) await audit.WriteAsync("MODULE_ENABLE", "core.Setting", null, null, new { Key = ModuleCatalog.SettingKey(c.Key), Value = "true", Source = "PACK" });
                return ok;
            }
            case PackChangeKinds.Role:
                return await CreateRoleAsync(BusinessModelCatalog.FindRole(c.Key)!) is not null;
            case PackChangeKinds.Lookup:
            {
                var l = selected.SelectMany(m => m.Lookups).First(x => $"{x.TypeCode}/{x.ValueCode}" == c.Key);
                var typeId = (await repo.LookupTypeIdsAsync([l.TypeCode]))[l.TypeCode];
                var ok = await repo.InsertLookupIfMissingAsync(me.TenantId, typeId, l.ValueCode, l.ValueName);
                if (ok) await audit.WriteAsync("CREATE", "core.LookupValue", null, null, new { l.TypeCode, l.ValueCode, l.ValueName, Source = "PACK" });
                return ok;
            }
            case PackChangeKinds.NumberSequence:
            {
                var s = selected.SelectMany(m => m.Sequences).First(x => x.SequenceCode == c.Key);
                var ok = await repo.InsertSequenceIfMissingAsync(me.TenantId, companyId, s.SequenceCode, PeriodKey(), s.Prefix, me.UserId);
                if (ok) await audit.WriteAsync("CREATE", "core.NumberSequence", null, null, new { s.SequenceCode, s.Prefix, PeriodKey = PeriodKey(), Source = "PACK" });
                return ok;
            }
            default:
                return false;
        }
    }

    private async Task<long?> CreateRoleAsync(RoleTemplate tpl)
    {
        var perms = await repo.PermissionIdsAsync(tpl.Permissions);
        var id = await repo.InsertRoleIfMissingAsync(me.TenantId, tpl.Code, tpl.Name, tpl.Description, perms.Select(p => p.Id).ToList(), me.UserId);
        if (id is { } roleId)
            await audit.WriteAsync("CREATE", "core.Role", roleId, null,
                new { RoleCode = tpl.Code, RoleName = tpl.Name, Permissions = perms.Select(p => p.Code), Source = "ROLE_TEMPLATE" });
        return id;
    }

    /// <summary>Creates one role from a template (not assigned to anyone). Refused when the code is taken – the existing role is never edited.</summary>
    public async Task<RoleTemplateDto> CreateRoleFromTemplateAsync(string code)
    {
        await EnsureAdminAsync();
        var tpl = BusinessModelCatalog.FindRole(code) ?? throw new NotFoundException("Vai trò mẫu", code);
        if (await CannotGrantAsync(tpl) is { } reason) throw new ForbiddenException(reason);
        var id = await db.InTransactionAsync(async () => await CreateRoleAsync(tpl));
        if (id is null) throw new ConflictException($"Đã có vai trò mã {tpl.Code} – vai trò hiện có không bị sửa.", "ROLE_EXISTS");
        authz.InvalidateTenantCache(me.TenantId);
        return new(tpl.Code, tpl.Name, tpl.Description, tpl.SuggestedScope, tpl.Permissions, id);
    }

    /// <summary>Sets the recorded business models of the current company (a label only: nothing else changes).</summary>
    public async Task<IReadOnlyList<string>> SetModelsAsync(ModelsInput input)
    {
        await EnsureAdminAsync();
        var companyId = CompanyOrThrow();
        var codes = (input.Models ?? []).Count == 0 ? [] : ResolveModels(input.Models).Select(m => m.Code).ToList();
        var before = await ModelsAsync();
        var value = BusinessModelCatalog.FormatModels(codes);
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.UpsertSettingAsync(me.TenantId, companyId, BusinessModelCatalog.ModelsSettingKey, value, me.UserId);
            await audit.WriteAsync("UPDATE", "core.Setting", id, new { Key = BusinessModelCatalog.ModelsSettingKey, Value = BusinessModelCatalog.FormatModels(before) },
                new { Key = BusinessModelCatalog.ModelsSettingKey, Value = value });
        });
        return BusinessModelCatalog.ParseModels(value);
    }

    // ------------------------------------------------------------------ modules on / off

    private static ModuleDefinition Module(string key) => ModuleCatalog.Find(key) ?? throw new NotFoundException("Phân hệ", key);

    /// <summary>
    /// Switches a module on or off for the tenant (Scope TENANT, default) or as an override of the current company (Scope COMPANY).
    /// Core modules cannot be switched off. No data is touched; the answer carries the open documents (pending approvals) of the module.
    /// </summary>
    public async Task<ModuleStateDto> SetModuleAsync(string key, ModuleToggleInput input)
    {
        await EnsureAdminAsync();
        var m = Module(key);
        if (m.IsCore) throw new BusinessRuleException("MODULE_CORE", $"\"{m.Name}\" là phân hệ lõi, không bật / tắt được.");
        var scope = (input.Scope ?? "TENANT").Trim().ToUpperInvariant();
        if (scope is not ("TENANT" or "COMPANY")) throw ValidationException.For("scope", "Phạm vi là TENANT hoặc COMPANY.");
        long? companyId = scope == "COMPANY" ? CompanyOrThrow() : null;
        var settingKey = ModuleCatalog.SettingKey(m.Key);
        var before = await modules.GetAsync(me.TenantId, me.CompanyId);
        var value = input.Enabled ? "true" : "false";
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.UpsertSettingAsync(me.TenantId, companyId, settingKey, value, me.UserId);
            await audit.WriteAsync(input.Enabled ? "MODULE_ENABLE" : "MODULE_DISABLE", "core.Setting", id,
                new { Key = settingKey, Scope = scope, Value = scope == "COMPANY" ? before.CompanyValue(m.Key) : before.TenantValue(m.Key) },
                new { Key = settingKey, Scope = scope, Value = input.Enabled });
        });
        modules.Invalidate(me.TenantId);
        return await StateOfAsync(m);
    }

    /// <summary>Removes the company override (the company follows the tenant setting again).</summary>
    public async Task<ModuleStateDto> ClearCompanyOverrideAsync(string key)
    {
        await EnsureAdminAsync();
        var m = Module(key);
        var companyId = CompanyOrThrow();
        var settingKey = ModuleCatalog.SettingKey(m.Key);
        var before = await modules.GetAsync(me.TenantId, companyId);
        await db.InTransactionAsync(async () =>
        {
            if (await repo.SoftDeleteSettingAsync(me.TenantId, companyId, settingKey, me.UserId) > 0)
                await audit.WriteAsync("MODULE_OVERRIDE_CLEAR", "core.Setting", null, new { Key = settingKey, Scope = "COMPANY", Value = before.CompanyValue(m.Key) }, null);
        });
        modules.Invalidate(me.TenantId);
        return await StateOfAsync(m);
    }

    private async Task<ModuleStateDto> StateOfAsync(ModuleDefinition m)
    {
        var snap = await modules.GetAsync(me.TenantId, me.CompanyId);
        var pending = me.CompanyId > 0 && m.DocumentTypes.Count > 0
            ? await repo.PendingApprovalsAsync(me.TenantId, me.CompanyId, m.DocumentTypes) : new Dictionary<string, int>();
        return State(m, snap, pending);
    }
}
