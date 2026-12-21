using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Projects;

// ====================================================================================================================================== closeout
/// <summary>
/// As-built / closeout documents (design 06 §2.4): the company declares its own checklist templates (nothing is pre-set – the statutory list must be
/// checked by the company); a project checklist is copied from a template or built by hand, its items are tied to WBS items and point at project
/// documents of the existing ASBUILT category. Item status: NOT_SUBMITTED → SUBMITTED → APPROVED (returned: SUBMITTED → NOT_SUBMITTED; reopened:
/// APPROVED → SUBMITTED). The status records the review of the document by the receiving party – not an internal approval (no *.approve permission).
/// </summary>
public sealed class CloseoutService(IProjectLifecycleRepository repo, ProjectLifecycleAccess access, ICurrentUser me, IAuthorizationService authz,
    IDbSession db, IAuditService audit)
{
    public const string AsBuiltCategory = "ASBUILT";

    // ---- company templates
    public async Task<IReadOnlyList<CloseoutChecklistDto>> TemplatesAsync()
    {
        await authz.EnsurePermissionAsync(Permissions.Project.View);
        return await WithItemsAsync(await repo.TemplatesAsync(me.TenantId, me.CompanyId));
    }

    private async Task<IReadOnlyList<CloseoutChecklistDto>> WithItemsAsync(IReadOnlyList<CloseoutChecklistDto> lists)
    {
        if (lists.Count == 0) return lists;
        var items = (await repo.ChecklistItemsAsync(lists.Select(l => l.Id).ToList())).ToLookup(i => i.ChecklistId);
        return lists.Select(l => l with { Items = items[l.Id].ToList() }).ToList();
    }

    private async Task<CloseoutChecklistDto> TemplateAsync(long id)
    {
        var t = await repo.ChecklistAsync(me.TenantId, id);
        if (t is null || t.ProjectId is not null || await repo.ChecklistCompanyAsync(id) != me.CompanyId) throw new NotFoundException("Mẫu checklist hoàn công", id);
        return (await WithItemsAsync([t]))[0];
    }

    private static (string Name, string? Description, List<CloseoutItemInput> Items) CleanTemplate(CloseoutTemplateInput i)
    {
        var name = AdminService.Required(i.ChecklistName, "checklistName");
        var desc = AdminService.Optional(i.Description, "description", 1000);
        var items = (i.Items ?? []).Select((x, n) => new CloseoutItemInput(AdminService.Required(x.ItemName, $"items[{n}].itemName"),
            AdminService.Optional(x.Description, $"items[{n}].description", 1000), x.IsRequired, x.SortOrder ?? (n + 1) * 10, null)).ToList();
        if (items.Count == 0) throw ValidationException.For("items", "Mẫu cần ít nhất một mục hồ sơ.");
        if (items.Count > 300) throw ValidationException.For("items", "Tối đa 300 mục mỗi mẫu.");
        return (name, desc, items);
    }

    public async Task<CloseoutChecklistDto> CreateTemplateAsync(CloseoutTemplateInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.CloseoutManage);
        var (name, desc, items) = CleanTemplate(input);
        var id = await db.InTransactionAsync(async () =>
        {
            var tid = await repo.InsertChecklistAsync(me.TenantId, me.CompanyId, null, null, name, desc, me.UserId);
            foreach (var it in items) await repo.InsertChecklistItemAsync(tid, it, it.SortOrder ?? 0, me.UserId);
            await audit.WriteAsync("CREATE", "prj.CloseoutChecklist", tid, null, new { Template = true, name, Items = items.Count });
            return tid;
        });
        return await TemplateAsync(id);
    }

    /// <summary>Replaces the name and items of a template. Project checklists already copied from it keep their items.</summary>
    public async Task<CloseoutChecklistDto> UpdateTemplateAsync(long id, CloseoutTemplateInput input, string? rowVersion)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.CloseoutManage);
        var before = await TemplateAsync(id);
        var (name, desc, items) = CleanTemplate(input);
        var rv = ProjectLifecycleAccess.Rv(rowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateChecklistAsync(id, name, desc, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Mẫu checklist");
            await repo.SoftDeleteChecklistItemsAsync(id, me.UserId);
            foreach (var it in items) await repo.InsertChecklistItemAsync(id, it, it.SortOrder ?? 0, me.UserId);
            await audit.WriteAsync("UPDATE", "prj.CloseoutChecklist", id, new { before.ChecklistName, Items = before.Items.Count }, new { name, Items = items.Count });
        });
        return await TemplateAsync(id);
    }

    public async Task DeleteTemplateAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Project.CloseoutManage);
        var t = await TemplateAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.SoftDeleteChecklistAsync(id, me.UserId);
            await audit.WriteAsync("DELETE", "prj.CloseoutChecklist", id, new { t.ChecklistName }, null);
        });
    }

    // ---- project checklists
    public async Task<IReadOnlyList<CloseoutChecklistDto>> ProjectChecklistsAsync(long projectId)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await WithItemsAsync(await repo.ProjectChecklistsAsync(projectId));
    }

    private async Task<CloseoutChecklistDto> ProjectChecklistAsync(long projectId, long id)
    {
        var c = await repo.ChecklistAsync(me.TenantId, id);
        if (c is null || c.ProjectId != projectId) throw new NotFoundException("Checklist hoàn công", id);
        return (await WithItemsAsync([c]))[0];
    }

    public async Task<CloseoutChecklistDto> CreateProjectChecklistAsync(long projectId, CloseoutChecklistInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        CloseoutChecklistDto? template = input.TemplateId is { } tid ? await TemplateAsync(tid) : null;
        var name = template is not null && string.IsNullOrWhiteSpace(input.ChecklistName) ? template.ChecklistName : AdminService.Required(input.ChecklistName, "checklistName");
        var desc = AdminService.Optional(input.Description, "description", 1000) ?? template?.Description;
        var id = await db.InTransactionAsync(async () =>
        {
            var cid = await repo.InsertChecklistAsync(me.TenantId, p.CompanyId, projectId, template?.Id, name, desc, me.UserId);
            if (template is not null) await repo.CopyChecklistItemsAsync(template.Id, cid, me.UserId);
            await audit.WriteAsync("CREATE", "prj.CloseoutChecklist", cid, null, new { projectId, name, TemplateId = template?.Id });
            return cid;
        });
        return await ProjectChecklistAsync(projectId, id);
    }

    private async Task<CloseoutItemInput> CleanItemAsync(long projectId, CloseoutItemInput i)
    {
        var clean = i with
        {
            ItemName = AdminService.Required(i.ItemName, "itemName"),
            Description = AdminService.Optional(i.Description, "description", 1000),
        };
        if (i.WbsItemId is { } w && (await repo.WbsAsync(projectId)).All(x => x.Id != w)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        return clean;
    }

    public async Task<CloseoutChecklistDto> AddItemAsync(long projectId, long checklistId, CloseoutItemInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var c = await ProjectChecklistAsync(projectId, checklistId);
        var clean = await CleanItemAsync(projectId, input);
        await db.InTransactionAsync(async () =>
        {
            var id = await repo.InsertChecklistItemAsync(checklistId, clean, clean.SortOrder ?? (c.Items.Count + 1) * 10, me.UserId);
            await audit.WriteAsync("CREATE", "prj.CloseoutChecklistItem", id, null, new { checklistId, clean.ItemName, clean.WbsItemId, clean.IsRequired });
        });
        return await ProjectChecklistAsync(projectId, checklistId);
    }

    private async Task<(CloseoutChecklistDto C, CloseoutItemDto I)> ItemAsync(long projectId, long checklistId, long itemId)
    {
        var c = await ProjectChecklistAsync(projectId, checklistId);
        var i = c.Items.FirstOrDefault(x => x.Id == itemId) ?? throw new NotFoundException("Mục hồ sơ hoàn công", itemId);
        return (c, i);
    }

    public async Task<CloseoutChecklistDto> UpdateItemAsync(long projectId, long checklistId, long itemId, CloseoutItemInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var (_, before) = await ItemAsync(projectId, checklistId, itemId);
        var clean = await CleanItemAsync(projectId, input);
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateChecklistItemAsync(itemId, clean, clean.SortOrder ?? before.SortOrder, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Mục hồ sơ");
            await audit.WriteAsync("UPDATE", "prj.CloseoutChecklistItem", itemId, new { before.ItemName, before.WbsItemId, before.IsRequired },
                new { clean.ItemName, clean.WbsItemId, clean.IsRequired });
        });
        return await ProjectChecklistAsync(projectId, checklistId);
    }

    /// <summary>Only an item never submitted can be removed (a submitted document stays on record).</summary>
    public async Task<CloseoutChecklistDto> DeleteItemAsync(long projectId, long checklistId, long itemId, string? rowVersion)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var (_, item) = await ItemAsync(projectId, checklistId, itemId);
        if (item.Status != LifecycleStatus.NotSubmitted) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xóa mục hồ sơ chưa nộp.");
        var rv = ProjectLifecycleAccess.Rv(rowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.DeleteChecklistItemAsync(itemId, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Mục hồ sơ");
            await audit.WriteAsync("DELETE", "prj.CloseoutChecklistItem", itemId, new { item.ItemName }, null);
        });
        return await ProjectChecklistAsync(projectId, checklistId);
    }

    /// <summary>Submitting needs a document of the project in the ASBUILT category; the document stays referenced once approved.</summary>
    public async Task<CloseoutChecklistDto> SetItemStatusAsync(long projectId, long checklistId, long itemId, CloseoutItemStatusInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var (_, item) = await ItemAsync(projectId, checklistId, itemId);
        if (!LifecycleStatus.ItemStatuses.Contains(input.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (!LifecycleStatus.ItemCanMove(item.Status, input.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", $"Không chuyển mục hồ sơ từ {item.Status} sang {input.Status}.");
        var note = AdminService.Optional(input.Note, "note", 500);
        var documentId = input.DocumentId ?? item.DocumentId;
        if (input.Status != LifecycleStatus.NotSubmitted)
        {
            if (documentId is not { } did) throw ValidationException.For("documentId", "Chọn tài liệu hoàn công (loại ASBUILT) của dự án.");
            var doc = await repo.DocumentAsync(me.TenantId, did);
            if (doc is null || doc.CompanyId != me.CompanyId || doc.ProjectId != projectId) throw ValidationException.For("documentId", "Tài liệu không thuộc dự án.");
            if (doc.Category != AsBuiltCategory) throw ValidationException.For("documentId", "Tài liệu phải thuộc loại Hồ sơ hoàn công (ASBUILT).");
        }
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetChecklistItemStatusAsync(itemId, item.Status, input.Status, documentId, note, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Mục hồ sơ");
            await audit.WriteAsync("STATUS", "prj.CloseoutChecklistItem", itemId, new { item.Status, item.DocumentId }, new { input.Status, DocumentId = documentId, note });
        });
        return await ProjectChecklistAsync(projectId, checklistId);
    }
}

// ====================================================================================================================================== handover
/// <summary>
/// Handover record (design 06 §2.4): scope (a WBS branch or the whole project), date, receiving party and the warranty period the company enters (no
/// statutory period is built in). It links the existing HANDOVER milestone and the client-portal approval request (cpt.Approval, type HANDOVER); a
/// linked portal request must be approved by the client before the handover is confirmed. When the warranty ends, the project manager is reminded to
/// release the warranty guarantees still active on the project's contracts (guarantee register).
/// </summary>
public sealed class HandoverService(IProjectLifecycleRepository repo, ProjectLifecycleAccess access, ICurrentUser me, IDbSession db, IAuditService audit,
    INumberingService numbering, IClock clock, INotificationService notifications, SystemActor system)
{
    public async Task<IReadOnlyList<HandoverDto>> ListAsync(long projectId)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await repo.HandoversAsync(projectId);
    }

    public async Task<HandoverDetail> GetAsync(long projectId, long id)
    {
        await access.ProjectAsync(projectId, Permissions.Project.View);
        return await DetailAsync(projectId, id);
    }

    private async Task<HandoverDto> HeadAsync(long projectId, long id)
    {
        var h = await repo.HandoverAsync(me.TenantId, id);
        if (h is null || h.ProjectId != projectId) throw new NotFoundException("Biên bản bàn giao", id);
        return h;
    }

    private async Task<HandoverDetail> DetailAsync(long projectId, long id)
    {
        var h = await HeadAsync(projectId, id);
        return new HandoverDetail(h, await repo.WarrantyGuaranteesAsync(projectId), h.WarrantyEndDate is { } e && e <= clock.Today);
    }

    public static DateOnly? WarrantyEnd(DateOnly handoverDate, int? months) => months is { } m ? handoverDate.AddMonths(m) : null;

    private async Task<HandoverInput> CleanAsync(LifecycleProject p, HandoverInput i)
    {
        var clean = i with
        {
            Title = AdminService.Required(i.Title, "title"),
            ReceiverName = AdminService.Required(i.ReceiverName, "receiverName"),
            Note = AdminService.Optional(i.Note, "note", 2000),
        };
        if (i.HandoverDate.Year < 2000 || i.HandoverDate > clock.Today.AddYears(5)) throw ValidationException.For("handoverDate", "Ngày bàn giao không hợp lệ.");
        if (i.WarrantyMonths is < 0 or > 600) throw ValidationException.For("warrantyMonths", "Thời hạn bảo hành từ 0 đến 600 tháng.");
        if (i.WbsItemId is { } w && (await repo.WbsAsync(p.Id)).All(x => x.Id != w)) throw ValidationException.For("wbsItemId", "Hạng mục WBS không thuộc dự án.");
        if (i.ReceiverPartnerId is { } rp && !await repo.PartnerExistsAsync(me.TenantId, rp)) throw ValidationException.For("receiverPartnerId", "Đối tác không tồn tại.");
        if (i.MilestoneId is { } mid)
        {
            var m = await repo.MilestoneAsync(me.TenantId, mid);
            if (m is null || m.ProjectId != p.Id) throw ValidationException.For("milestoneId", "Mốc không thuộc dự án.");
            if (m.Kind != "HANDOVER") throw ValidationException.For("milestoneId", "Chỉ liên kết mốc loại Bàn giao (HANDOVER).");
            if (m.Status == "CANCELLED") throw ValidationException.For("milestoneId", "Mốc đã hủy.");
        }
        if (i.PortalApprovalId is { } aid)
        {
            var a = await repo.PortalApprovalAsync(me.TenantId, aid);
            if (a is null || a.ProjectId != p.Id) throw ValidationException.For("portalApprovalId", "Yêu cầu phê duyệt cổng CĐT không thuộc dự án.");
            if (a.Kind != "HANDOVER") throw ValidationException.For("portalApprovalId", "Chỉ liên kết yêu cầu phê duyệt loại Hồ sơ bàn giao (HANDOVER).");
            if (a.Status == "CANCELLED") throw ValidationException.For("portalApprovalId", "Yêu cầu phê duyệt đã hủy.");
        }
        return clean;
    }

    public async Task<HandoverDetail> CreateAsync(long projectId, HandoverInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var clean = await CleanAsync(p, input);
        var id = await db.InTransactionAsync(async () =>
        {
            var no = await numbering.NextAsync("PROJECT_HANDOVER", "BBBG");
            var newId = await repo.InsertHandoverAsync(me.TenantId, p.CompanyId, projectId, no, clean, WarrantyEnd(clean.HandoverDate, clean.WarrantyMonths), me.UserId);
            await audit.WriteAsync("CREATE", "prj.Handover", newId, null, new { projectId, no, clean.Title, clean.WbsItemId, clean.HandoverDate, clean.WarrantyMonths });
            return newId;
        });
        return await DetailAsync(projectId, id);
    }

    public async Task<HandoverDetail> UpdateAsync(long projectId, long id, HandoverInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var before = await HeadAsync(projectId, id);
        if (before.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa biên bản bàn giao ở trạng thái Nháp.");
        var clean = await CleanAsync(p, input);
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.UpdateHandoverAsync(id, clean, WarrantyEnd(clean.HandoverDate, clean.WarrantyMonths), rv, me.UserId))
                throw ProjectLifecycleAccess.Changed("Biên bản bàn giao");
            await audit.WriteAsync("UPDATE", "prj.Handover", id, before, clean);
        });
        return await DetailAsync(projectId, id);
    }

    /// <summary>Records that the handover took place. A linked client-portal request must be APPROVED by the client; the date cannot be in the future.</summary>
    public async Task<HandoverDetail> ConfirmAsync(long projectId, long id, RowVersionInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var h = await HeadAsync(projectId, id);
        if (h.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ xác nhận biên bản bàn giao ở trạng thái Nháp.");
        if (h.HandoverDate > clock.Today) throw new BusinessRuleException("HANDOVER_DATE_FUTURE", "Ngày bàn giao chưa tới – chỉ xác nhận khi đã bàn giao.");
        if (h.PortalApprovalId is not null && h.PortalApprovalStatus != "APPROVED")
            throw new BusinessRuleException("HANDOVER_NOT_APPROVED_BY_CLIENT",
                $"Yêu cầu phê duyệt hồ sơ bàn giao {h.PortalApprovalNo} trên cổng CĐT chưa được chủ đầu tư duyệt.");
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetHandoverStatusAsync(id, LifecycleStatus.Draft, LifecycleStatus.Confirmed, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Biên bản bàn giao");
            await audit.WriteAsync("CONFIRM", "prj.Handover", id, new { h.Status }, new { Status = LifecycleStatus.Confirmed, h.WarrantyEndDate });
        });
        return await DetailAsync(projectId, id);
    }

    public async Task<HandoverDetail> CancelAsync(long projectId, long id, RowVersionInput input)
    {
        var p = await access.ProjectAsync(projectId, Permissions.Project.CloseoutManage);
        ProjectLifecycleAccess.RequireNotLocked(p);
        var h = await HeadAsync(projectId, id);
        if (h.Status != LifecycleStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ hủy biên bản bàn giao ở trạng thái Nháp.");
        var rv = ProjectLifecycleAccess.Rv(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            if (!await repo.SetHandoverStatusAsync(id, LifecycleStatus.Draft, LifecycleStatus.Cancelled, rv, me.UserId)) throw ProjectLifecycleAccess.Changed("Biên bản bàn giao");
            await audit.WriteAsync("CANCEL", "prj.Handover", id, new { h.Status }, new { Status = LifecycleStatus.Cancelled });
        });
        return await DetailAsync(projectId, id);
    }

    /// <summary>
    /// System job (with the contract / guarantee reminders): a confirmed handover whose warranty has ended reminds the project manager and its author once
    /// to release the WARRANTY guarantees still ACTIVE on the project's contracts. Nothing is released automatically.
    /// </summary>
    public async Task<int> RunWarrantyRemindersAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được gửi nhắc giải tỏa bảo lãnh bảo hành.");
        var today = clock.Today;
        var sent = 0;
        foreach (var h in await repo.DueWarrantyHandoversAsync(me.TenantId, me.CompanyId, today))
        {
            var guarantees = (await repo.WarrantyGuaranteesAsync(h.ProjectId)).Where(g => g.Status == "ACTIVE").ToList();
            if (guarantees.Count == 0) continue; // nothing to release yet: checked again next run
            var users = new[] { h.ProjectManagerUserId, h.CreatedBy }.OfType<long>().Distinct().ToArray();
            var title = $"Hết hạn bảo hành theo biên bản {h.HandoverNo} ({h.ProjectCode}) – xem xét giải tỏa bảo lãnh bảo hành";
            var body = $"Thời hạn bảo hành của \"{h.Title}\" kết thúc ngày {h.WarrantyEndDate:dd/MM/yyyy}. Bảo lãnh bảo hành còn hiệu lực: " +
                string.Join("; ", guarantees.Select(g => $"{g.GuaranteeNo} (HĐ {g.ContractNo}, {g.IssuingBank}, {g.Amount:#,0} đ, hết hạn {g.ExpiryDate:dd/MM/yyyy})")) +
                ". Kiểm tra nghĩa vụ bảo hành đã hoàn thành rồi giải tỏa / nhận lại bảo lãnh trong Sổ bảo lãnh.";
            if (users.Length > 0)
                await notifications.NotifyOnceAsync(h.TenantId, users, $"handover:{h.Id}:warranty-end", "PROJECT", title.Length > 255 ? title[..255] : title,
                    body.Length > 2000 ? body[..2000] : body, "prj.Handover", h.Id);
            await repo.MarkWarrantyRemindedAsync(h.Id, today);
            sent++;
        }
        return sent;
    }
}
