using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Contracts;

/// <summary>
/// Register query. Direction REVENUE = guarantees the company issued to the investor (bid bonds of tender packages included); COST = guarantees
/// received from suppliers / subcontractors. Attention = still active and expiring within <see cref="GuaranteeService.WarnDays"/> days or already
/// past expiry.
/// </summary>
public sealed class GuaranteeQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public long? ContractId { get; set; }
    public long? TenderPackageId { get; set; }
    public string? Direction { get; set; }
    public string? GuaranteeType { get; set; }
    public bool Attention { get; set; }
}

/// <summary>A guarantee of a contract (Contract* set) or a bid bond of a tender package (TenderPackage* set, no contract; the project when the
/// package has one; the partner is the investor).</summary>
public sealed record GuaranteeListItem(long Id, long? ContractId, string? ContractNo, string? ContractName, string? ContractType, string Direction,
    string? ContractStatus, long? ProjectId, string? ProjectCode, string? ProjectName, long? PartnerId, string? PartnerName, string GuaranteeType,
    string IssuingBank, string GuaranteeNo, decimal Amount, DateOnly IssueDate, DateOnly ExpiryDate, string Status, int DaysToExpiry,
    int ExtensionCount, DateOnly? StatusDate, string? StatusNote, long? TenderPackageId, string? TenderPackageCode, string? TenderPackageName,
    string? TenderStatus);

public sealed record GuaranteeExtensionDto(long Id, string? AmendmentNo, DateOnly AmendmentDate, DateOnly OldExpiryDate, DateOnly NewExpiryDate,
    decimal OldAmount, decimal NewAmount, string? Note, DateTime CreatedAt, string? CreatedByName);

public sealed record GuaranteeDetail(GuaranteeListItem Guarantee, IReadOnlyList<GuaranteeExtensionDto> Extensions, bool CanManage);

/// <summary>Active guarantees in the caller's scope: amounts by direction, how many expire within 30 days, how many are past expiry but still open.</summary>
public sealed record GuaranteeSummary(int ActiveCount, decimal IssuedAmount, decimal ReceivedAmount, int ExpiringCount, int OverdueCount);

public sealed record GuaranteeStatusInput(string? Note, DateOnly? Date);
/// <summary>Bid bond of a tender package; Amount null = the package's required bid security.</summary>
public sealed record BidBondInput(string? IssuingBank, string? GuaranteeNo, decimal? Amount, DateOnly? IssueDate, DateOnly? ExpiryDate);
public sealed record GuaranteeExtendInput(string? AmendmentNo, DateOnly? AmendmentDate, DateOnly? NewExpiryDate, decimal? NewAmount, string? Note);

/// <summary>ContractId / ProjectId / ContractStatus are null for a bid bond of a tender package (TenderPackageId / TenderStatus set).</summary>
public sealed record GuaranteeHeadRow(long Id, long TenantId, long CompanyId, long? ContractId, long? ProjectId, string? ContractStatus, string Status,
    DateOnly IssueDate, DateOnly ExpiryDate, decimal Amount, long? TenderPackageId, string? TenderStatus)
{
    public bool IsTender => ContractId is null;
}

/// <summary>DocNo = contract number, or the tender package code for a bid bond (IsTender); OwnerUserId = the contract / package owner.</summary>
public sealed record GuaranteeReminderRow(long Id, long TenantId, long? ContractId, string DocNo, bool IsTender, string Direction, string? PartnerName,
    string GuaranteeType, string GuaranteeNo, string IssuingBank, decimal Amount, DateOnly ExpiryDate, string? LastReminderStage,
    long? OwnerUserId, long? ContractCreatedBy, long? GuaranteeCreatedBy);

public sealed record TenderBondHead(long Id, string PackageCode, string Status, decimal BidSecurityAmount, DateTime? SubmissionDeadline);

/// <param name="Contracts">The caller may read contract guarantees (within <c>Scope</c>).</param>
/// <param name="Tenders">The caller may read bid bonds of tender packages (tender packages are company-wide).</param>
public sealed record GuaranteeAccess(bool Contracts, bool Tenders, ProjectScope Scope, long UserId);

public interface IGuaranteeRepository
{
    Task<PagedResult<GuaranteeListItem>> ListAsync(long tenantId, long companyId, GuaranteeQuery q, DateOnly today, int warnDays, GuaranteeAccess access);
    Task<GuaranteeSummary> SummaryAsync(long tenantId, long companyId, DateOnly today, int warnDays, GuaranteeAccess access);
    Task<GuaranteeListItem?> GetAsync(long tenantId, long id, DateOnly today);
    Task<IReadOnlyList<GuaranteeExtensionDto>> ExtensionsAsync(long guaranteeId);
    Task<GuaranteeHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate);
    /// <summary>ACTIVE → status; false when it is no longer ACTIVE.</summary>
    Task<bool> SetStatusAsync(long id, string status, DateOnly date, string? note, long userId);
    Task<bool> ExtendAsync(long tenantId, long id, GuaranteeHeadRow old, DateOnly newExpiry, decimal newAmount, string? amendmentNo, DateOnly amendmentDate,
        string? note, long userId);
    Task<IReadOnlyList<GuaranteeReminderRow>> DueRemindersAsync(long tenantId, long companyId, DateOnly until);
    Task MarkRemindedAsync(long id, string stage, DateOnly today);
    Task<TenderBondHead?> TenderAsync(long tenantId, long companyId, long tenderId, bool forUpdate);
    Task<bool> GuaranteeNoExistsAsync(long tenantId, string issuingBank, string guaranteeNo);
    Task<long> InsertBidBondAsync(long tenantId, long tenderId, string issuingBank, string guaranteeNo, decimal amount, DateOnly issueDate,
        DateOnly expiryDate, long userId);
}

/// <summary>
/// Central register of bank guarantees: those of contracts (added from the contract, <see cref="ContractService.AddGuaranteeAsync"/>) and the bid
/// bonds of tender packages (<see cref="AddBidBondAsync"/>). Here they are listed, released, claimed (the bank was asked to pay), marked expired,
/// or amended by the bank (new expiry and / or amount, kept as history). Contract guarantees: ctr.contract.view / manage within the project scope;
/// bid bonds: tnd.package.view / manage (tender packages are company-wide). Nothing is deleted; every change is audited.
/// </summary>
public sealed class GuaranteeService(IGuaranteeRepository repo, ICurrentUser me, IAuthorizationService authz, IDbSession db, IAuditService audit,
    IClock clock, INotificationService notifications, SystemActor system)
{
    public const int WarnDays = 30;
    public const int UrgentDays = 7;
    internal const string Entity = "ctr.Guarantee";
    public static readonly string[] Statuses = ["ACTIVE", "RELEASED", "EXPIRED", "CLAIMED"];

    public async Task<PagedResult<GuaranteeListItem>> ListAsync(GuaranteeQuery q)
    {
        var access = await AccessAsync();
        if (q.Status is not null && !Statuses.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Direction is not null && q.Direction is not ("REVENUE" or "COST")) throw ValidationException.For("direction", "Chiều bảo lãnh không hợp lệ.");
        if (q.GuaranteeType is not null && !ContractService.GuaranteeTypes.Contains(q.GuaranteeType)) throw ValidationException.For("guaranteeType", "Loại bảo lãnh không hợp lệ.");
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, clock.Today, WarnDays, access);
    }

    public async Task<GuaranteeSummary> SummaryAsync() => await repo.SummaryAsync(me.TenantId, me.CompanyId, clock.Today, WarnDays, await AccessAsync());

    /// <summary>Contract guarantees with ctr.contract.view (in its project scope), bid bonds with tnd.package.view; 403 with neither.</summary>
    private async Task<GuaranteeAccess> AccessAsync()
    {
        var contracts = await authz.HasPermissionAsync(Permissions.Contract.View);
        var tenders = await authz.HasPermissionAsync(Permissions.Tender.View);
        if (!contracts && !tenders) await authz.EnsurePermissionAsync(Permissions.Contract.View);
        var scope = contracts ? await authz.GetProjectScopeAsync(Permissions.Contract.View) : new ProjectScope(false, [], [], [], false, false);
        return new GuaranteeAccess(contracts, tenders, scope, me.UserId);
    }

    /// <summary>
    /// Records a bid bond the company obtained for a tender package (the investor is the beneficiary). Only while the package is being prepared or
    /// evaluated (not after WON / LOST / CANCELLED); the amount must cover the bid security the package requires, and the bond must still be valid
    /// after the submission deadline. The same bank + number cannot be recorded twice.
    /// </summary>
    public async Task<GuaranteeDetail> AddBidBondAsync(long tenderId, BidBondInput input)
    {
        await authz.EnsurePermissionAsync(Permissions.Tender.Manage);
        var bank = AdminService.Required(input.IssuingBank, "issuingBank", 150);
        var no = AdminService.Required(input.GuaranteeNo, "guaranteeNo", 100);
        var issue = input.IssueDate ?? throw ValidationException.For("issueDate", "Trường bắt buộc.");
        var expiry = input.ExpiryDate ?? throw ValidationException.For("expiryDate", "Trường bắt buộc.");
        if (issue > clock.Today) throw ValidationException.For("issueDate", "Ngày phát hành không được ở tương lai.");
        if (expiry < issue) throw ValidationException.For("expiryDate", "Ngày hết hạn phải từ ngày phát hành trở đi.");
        if (input.Amount is { } a && (a <= 0 || a != decimal.Round(a, 0))) throw ValidationException.For("amount", "Giá trị phải > 0 và tính bằng đồng.");
        var id = await db.InTransactionAsync(async () =>
        {
            var t = await repo.TenderAsync(me.TenantId, me.CompanyId, tenderId, forUpdate: true) ?? throw new NotFoundException("Gói thầu", tenderId);
            if (t.Status is TenderStatus.Won or TenderStatus.Lost or TenderStatus.Cancelled)
                throw new BusinessRuleException("TENDER_CLOSED", "Gói thầu đã có kết quả hoặc đã hủy: không ghi thêm bảo lãnh dự thầu.");
            var amount = input.Amount ?? (t.BidSecurityAmount > 0 ? t.BidSecurityAmount : throw ValidationException.For("amount", "Nhập giá trị bảo lãnh (gói thầu chưa ghi mức bảo đảm dự thầu)."));
            if (t.BidSecurityAmount > 0 && amount < t.BidSecurityAmount)
                throw ValidationException.For("amount", $"Thấp hơn mức bảo đảm dự thầu gói thầu yêu cầu ({t.BidSecurityAmount:#,0} đ).");
            if (t.SubmissionDeadline is { } deadline && expiry < DateOnly.FromDateTime(deadline))
                throw ValidationException.For("expiryDate", $"Bảo lãnh phải còn hiệu lực sau thời điểm đóng thầu ({deadline:dd/MM/yyyy}).");
            if (await repo.GuaranteeNoExistsAsync(me.TenantId, bank, no))
                throw ValidationException.For("guaranteeNo", "Số bảo lãnh này của ngân hàng đã được ghi nhận.");
            var gid = await repo.InsertBidBondAsync(me.TenantId, tenderId, bank, no, amount, issue, expiry, me.UserId);
            await audit.WriteAsync("ADD_BID_BOND", Entity, gid, null, new { tenderId, t.PackageCode, bank, no, amount, issue, expiry });
            return gid;
        });
        return await DetailAsync((await repo.HeadAsync(me.TenantId, me.CompanyId, id, false))!);
    }

    public async Task<GuaranteeDetail> GetAsync(long id)
    {
        var head = await HeadAsync(id, Permissions.Contract.View, false);
        return await DetailAsync(head);
    }

    private async Task<GuaranteeDetail> DetailAsync(GuaranteeHeadRow head)
    {
        var g = (await repo.GetAsync(me.TenantId, head.Id, clock.Today))!;
        var canManage = await authz.HasPermissionAsync(head.IsTender ? Permissions.Tender.Manage : Permissions.Contract.Manage);
        if (canManage && !head.IsTender)
            try { await authz.EnsureProjectAccessAsync(head.ProjectId!.Value, Permissions.Contract.Manage); }
            catch (NotFoundException) { canManage = false; }
        return new GuaranteeDetail(g, await repo.ExtensionsAsync(head.Id), canManage);
    }

    /// <summary>Returned to the applicant / released by the beneficiary. <paramref name="contractId"/> pins it to a contract (contract screen).</summary>
    public Task<GuaranteeDetail> ReleaseAsync(long id, GuaranteeStatusInput input, long? contractId = null) =>
        ChangeStatusAsync(id, "RELEASED", "RELEASE", input, noteRequired: false, contractId);

    /// <summary>The beneficiary asked the bank to pay (supplier failed, or the investor called our guarantee). The reason is required.</summary>
    public Task<GuaranteeDetail> ClaimAsync(long id, GuaranteeStatusInput input) => ChangeStatusAsync(id, "CLAIMED", "CLAIM", input, noteRequired: true, null);

    /// <summary>Closes a guarantee whose expiry date has passed without release or claim.</summary>
    public Task<GuaranteeDetail> ExpireAsync(long id, GuaranteeStatusInput input) => ChangeStatusAsync(id, "EXPIRED", "EXPIRE", input, noteRequired: false, null);

    private async Task<GuaranteeDetail> ChangeStatusAsync(long id, string to, string action, GuaranteeStatusInput input, bool noteRequired, long? contractId)
    {
        var note = noteRequired ? AdminService.Required(input.Note, "note", 500) : Optional(input.Note, "note", 500);
        var today = clock.Today;
        var date = input.Date ?? today;
        var head = await db.InTransactionAsync(async () =>
        {
            var h = await HeadAsync(id, Permissions.Contract.Manage, true);
            if (contractId is { } cid && h.ContractId != cid) throw new NotFoundException("Bảo lãnh", id);
            if (h.Status != "ACTIVE") throw new BusinessRuleException("GUARANTEE_CLOSED", "Bảo lãnh không còn hiệu lực (đã giải tỏa, đã thực hiện hoặc đã hết hạn).");
            if (date > today) throw ValidationException.For("date", "Ngày không được ở tương lai.");
            if (date < h.IssueDate) throw ValidationException.For("date", "Ngày không được trước ngày phát hành bảo lãnh.");
            if (to == "EXPIRED" && h.ExpiryDate >= today)
                throw new BusinessRuleException("GUARANTEE_NOT_EXPIRED", $"Bảo lãnh còn hiệu lực đến {h.ExpiryDate:dd/MM/yyyy}: giải tỏa nếu đã trả lại.");
            if (to == "CLAIMED" && date > h.ExpiryDate)
                throw ValidationException.For("date", $"Bảo lãnh hết hạn ngày {h.ExpiryDate:dd/MM/yyyy}: ngân hàng chỉ thanh toán khi yêu cầu gửi trong thời hạn.");
            if (!await repo.SetStatusAsync(id, to, date, note, me.UserId)) throw new ConflictException("Bảo lãnh vừa được người khác cập nhật. Tải lại để xem.");
            await audit.WriteAsync(action, Entity, id, new { h.Status }, new { Status = to, date, note, h.ContractId });
            return h;
        });
        return await DetailAsync(head);
    }

    /// <summary>Bank amendment: a later expiry date and / or a new amount (e.g. an advance guarantee reduced as the advance is recovered).</summary>
    public async Task<GuaranteeDetail> ExtendAsync(long id, GuaranteeExtendInput input)
    {
        var today = clock.Today;
        var amendmentNo = Optional(input.AmendmentNo, "amendmentNo", 100);
        var note = Optional(input.Note, "note", 500);
        var amendmentDate = input.AmendmentDate ?? today;
        if (amendmentDate > today) throw ValidationException.For("amendmentDate", "Ngày sửa đổi không được ở tương lai.");
        if (input.NewAmount is { } a && (a <= 0 || a != decimal.Round(a, 0))) throw ValidationException.For("newAmount", "Giá trị mới phải > 0 và tính bằng đồng.");
        var head = await db.InTransactionAsync(async () =>
        {
            var h = await HeadAsync(id, Permissions.Contract.Manage, true);
            if (h.Status != "ACTIVE") throw new BusinessRuleException("GUARANTEE_CLOSED", "Bảo lãnh không còn hiệu lực (đã giải tỏa, đã thực hiện hoặc đã hết hạn).");
            if (h.ContractStatus is ContractStatus.Cancelled) throw new BusinessRuleException("INVALID_STATUS", "Hợp đồng đã hủy: chỉ giải tỏa bảo lãnh.");
            if (h.TenderStatus is TenderStatus.Cancelled or TenderStatus.Lost)
                throw new BusinessRuleException("INVALID_STATUS", "Gói thầu đã hủy hoặc không trúng: chỉ giải tỏa bảo lãnh dự thầu.");
            if (h.ExpiryDate < amendmentDate)
                throw new BusinessRuleException("GUARANTEE_EXPIRED", $"Bảo lãnh đã hết hạn ngày {h.ExpiryDate:dd/MM/yyyy} trước ngày sửa đổi: không gia hạn được, cần phát hành bảo lãnh mới.");
            if (amendmentDate < h.IssueDate) throw ValidationException.For("amendmentDate", "Ngày sửa đổi không được trước ngày phát hành.");
            var newExpiry = input.NewExpiryDate ?? h.ExpiryDate;
            var newAmount = input.NewAmount ?? h.Amount;
            if (newExpiry < h.ExpiryDate) throw ValidationException.For("newExpiryDate", $"Ngày hết hạn mới phải từ {h.ExpiryDate:dd/MM/yyyy} trở đi.");
            if (newExpiry == h.ExpiryDate && newAmount == h.Amount) throw ValidationException.For("newExpiryDate", "Nhập ngày hết hạn mới hoặc giá trị mới.");
            if (!await repo.ExtendAsync(me.TenantId, id, h, newExpiry, newAmount, amendmentNo, amendmentDate, note, me.UserId))
                throw new ConflictException("Bảo lãnh vừa được người khác cập nhật. Tải lại để xem.");
            await audit.WriteAsync("EXTEND", Entity, id, new { h.ExpiryDate, h.Amount }, new { ExpiryDate = newExpiry, Amount = newAmount, amendmentNo, amendmentDate, note });
            return h;
        });
        return await DetailAsync(head);
    }

    /// <summary><paramref name="permission"/> is the contract permission; a bid bond needs the matching tender permission instead.</summary>
    private async Task<GuaranteeHeadRow> HeadAsync(long id, string permission, bool forUpdate)
    {
        var tenderPermission = permission == Permissions.Contract.Manage ? Permissions.Tender.Manage : Permissions.Tender.View;
        if (!await authz.HasPermissionAsync(permission) && !await authz.HasPermissionAsync(tenderPermission))
            await authz.EnsurePermissionAsync(permission);
        var h = await repo.HeadAsync(me.TenantId, me.CompanyId, id, forUpdate) ?? throw new NotFoundException("Bảo lãnh", id);
        if (h.IsTender) await authz.EnsurePermissionAsync(tenderPermission);
        else
        {
            await authz.EnsurePermissionAsync(permission);
            await authz.EnsureProjectAccessAsync(h.ProjectId!.Value, permission);
        }
        return h;
    }

    private static string? Optional(string? v, string field, int max)
    {
        var t = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        if (t is not null && t.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return t;
    }

    // ---- reminders (system job) -----------------------------------------------------------------------------------------------------
    /// <summary>Stage a guarantee is in today: D30 (≤ 30 days left), D7 (≤ 7 days), EXPIRED (past expiry, still active); null when further out.</summary>
    public static string? StageOf(DateOnly expiry, DateOnly today)
    {
        var days = expiry.DayNumber - today.DayNumber;
        return days < 0 ? "EXPIRED" : days <= UrgentDays ? "D7" : days <= WarnDays ? "D30" : null;
    }

    private static int Rank(string? stage) => stage switch { "D30" => 1, "D7" => 2, "EXPIRED" => 3, _ => 0 };

    /// <summary>
    /// Notifies the contract owner (or its author) and whoever recorded the guarantee once per stage: 30 days before expiry, 7 days before,
    /// and once when it is past expiry but still open. An amendment clears the stage. Runs only under the system identity.
    /// </summary>
    public async Task<int> RunRemindersAsync()
    {
        if (!system.Active || system.UserId != 0 || system.TenantId != me.TenantId) throw new ForbiddenException("Chỉ tác vụ hệ thống được gửi nhắc hạn bảo lãnh.");
        var today = clock.Today;
        var sent = 0;
        foreach (var g in await repo.DueRemindersAsync(me.TenantId, me.CompanyId, today.AddDays(WarnDays)))
        {
            var stage = StageOf(g.ExpiryDate, today);
            if (stage is null || Rank(stage) <= Rank(g.LastReminderStage)) continue;
            var users = new[] { g.OwnerUserId ?? g.ContractCreatedBy, g.GuaranteeCreatedBy }.OfType<long>().Distinct().ToArray();
            var days = g.ExpiryDate.DayNumber - today.DayNumber;
            var of = g.IsTender ? $"gói thầu {g.DocNo}" : $"HĐ {g.DocNo}";
            var title = stage == "EXPIRED"
                ? $"Bảo lãnh {g.GuaranteeNo} ({of}) đã hết hạn {g.ExpiryDate:dd/MM/yyyy}, chưa đóng"
                : $"Bảo lãnh {g.GuaranteeNo} ({of}) còn {days} ngày hết hạn";
            var body = g.IsTender
                ? $"Bảo lãnh dự thầu của công ty tại {g.IssuingBank}, {g.Amount:#,0} đ. Nếu gói thầu đã có kết quả, nhận lại thư bảo lãnh từ bên mời thầu để giải tỏa; nếu việc đánh giá kéo dài, gia hạn bảo lãnh theo yêu cầu của bên mời thầu."
                : g.Direction == "REVENUE"
                ? $"Bảo lãnh của công ty tại {g.IssuingBank}, {g.Amount:#,0} đ. Liên hệ chủ đầu tư để giải tỏa, hoặc ngân hàng để gia hạn nếu hợp đồng yêu cầu."
                : $"Bảo lãnh của {g.PartnerName} tại {g.IssuingBank}, {g.Amount:#,0} đ. Yêu cầu đối tác gia hạn; nếu cần yêu cầu ngân hàng thanh toán thì phải gửi trước ngày hết hạn.";
            if (users.Length > 0) await notifications.NotifyAsync(g.TenantId, users, "CONTRACT", title.Length > 255 ? title[..255] : title, body, Entity, g.Id);
            await repo.MarkRemindedAsync(g.Id, stage, today);
            sent++;
        }
        return sent;
    }
}
