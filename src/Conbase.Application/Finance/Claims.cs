using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Contracts;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

public sealed class ClaimQuery : ListQuery
{
    public long? ProjectId { get; set; }
    public long? ContractId { get; set; }
    public string? Direction { get; set; }
    /// <summary>INVESTOR, MAIN_CONTRACTOR, SUBCONTRACT, SUPPLY, SERVICE or EQUIPMENT_RENTAL: one module's claims (e.g. subcontractors only).</summary>
    public string? ContractType { get; set; }
    /// <summary>Claims of one partner's contracts (e.g. the certified claims a supplier invoice can be attached to).</summary>
    public long? PartnerId { get; set; }
}

public sealed record ClaimListItem(long Id, string ClaimNo, long ContractId, string ContractNo, long ProjectId, string ProjectCode, string PartnerName,
    string Direction, int PeriodNo, DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery, decimal RetentionAmount, decimal Deductions,
    decimal VatAmount, decimal NetAmount, decimal? CertifiedAmount, DateOnly? CertifiedDate, string Status);
public sealed record ClaimAcceptanceDto(long AcceptanceId, string AcceptanceNo, DateOnly AcceptanceDate, decimal Amount);
public sealed record ClaimDetail(long Id, string ClaimNo, long ContractId, string ContractNo, string ContractName, long ProjectId, string ProjectCode,
    string ProjectName, long PartnerId, string PartnerName, string Direction, int PeriodNo, DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery,
    decimal RetentionAmount, decimal Deductions, decimal VatAmount, decimal NetAmount, decimal? CertifiedAmount, DateOnly? CertifiedDate,
    long? WorkflowInstanceId, string Status, string RowVersion, DateTime CreatedAt, long? CreatedBy, string? CreatedByName,
    decimal ContractValue, decimal AdvancePercent, decimal RetentionPercent, decimal VatRate,
    long? PayableId, string? PayableNo, long? ReceivableId, string? ReceivableNo, decimal? DebtAmount, decimal? DebtSettled, string? DebtStatus,
    IReadOnlyList<ClaimAcceptanceDto> Acceptances)
{
    /// <summary>Document checklist (V045); empty for a claim made before V045 until its checklist is created.</summary>
    public IReadOnlyList<ClaimDocumentDto> Documents { get; init; } = [];
    public int DocumentsMissing => Documents.Count(d => d.IsRequired && !d.Satisfied);
}
public sealed record ClaimInput(long ContractId, DateOnly? ClaimDate, IReadOnlyList<long> AcceptanceIds, decimal? AdvanceRecovery, decimal? Deductions,
    string? RowVersion = null);
public sealed record CertifyInput(decimal CertifiedAmount, DateOnly? CertifiedDate);
/// <summary>Preview of a claim's figures before it is saved (same rules as saving).</summary>
public sealed record ClaimPreview(decimal GrossAmount, decimal AdvanceRecovery, decimal AdvanceOutstanding, decimal RetentionAmount, decimal Deductions,
    decimal VatAmount, decimal NetAmount);

public sealed record ClaimRow(long Id, long TenantId, long CompanyId, string ClaimNo, long ContractId, long ProjectId, string Direction, int PeriodNo,
    DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery, decimal RetentionAmount, decimal Deductions, decimal VatAmount, decimal NetAmount,
    decimal? CertifiedAmount, string Status, long? CreatedBy);
public sealed record ClaimValues(DateOnly ClaimDate, decimal GrossAmount, decimal AdvanceRecovery, decimal RetentionAmount, decimal Deductions, decimal VatAmount)
{
    public decimal Net => GrossAmount - AdvanceRecovery - RetentionAmount - Deductions + VatAmount;
}
public sealed record AcceptanceForClaim(long Id, long? ContractId, string AcceptanceNo, string Status, decimal TotalAmount, long? ClaimId);

// ------------------------------------------------------------------ final settlement
public sealed record SettlementFigures(decimal AcceptedValue, decimal RetentionHeld, decimal Settled, int UnclaimedAcceptances, int OpenAcceptances,
    int OpenClaims, int PendingVariations, int UnpaidClaims);
public sealed record SettlementDetail(long Id, long ContractId, string ContractNo, string ContractName, string Direction, long ProjectId, string ProjectCode,
    string PartnerName, DateOnly SettlementDate, decimal ContractValue, decimal VariationValue, decimal AcceptedValue, decimal PaidValue, decimal RetentionValue,
    decimal FinalValue, long? WorkflowInstanceId, string Status, DateTime CreatedAt, string? Note, long? RetentionDebtId, string? RetentionDebtNo);
public sealed record SettlementInput(DateOnly? SettlementDate, string? Note);
public sealed record SettlementRow(long Id, long TenantId, long CompanyId, long ContractId, DateOnly SettlementDate, decimal ContractValue, decimal VariationValue,
    decimal AcceptedValue, decimal PaidValue, decimal RetentionValue, decimal FinalValue, string Status, long? CreatedBy);

public interface IClaimRepository
{
    Task<PagedResult<ClaimListItem>> ListAsync(long tenantId, long companyId, ClaimQuery q, ProjectScope scope, long userId);
    Task<ClaimRow?> RowAsync(long tenantId, long id, bool forUpdate = false);
    Task<ClaimDetail?> GetAsync(long tenantId, long id);
    Task<IReadOnlyList<AcceptanceForClaim>> AcceptancesAsync(IReadOnlyList<long> ids, bool forUpdate = false);
    Task<int> NextPeriodNoAsync(long contractId);
    /// <summary>Gross (accepted value) of the contract's claims that are not cancelled / rejected, the given claim excluded.</summary>
    Task<decimal> ClaimedGrossAsync(long contractId, long? excludeClaimId);
    Task<long> InsertAsync(long tenantId, long companyId, string no, ContractRef c, string direction, int periodNo, ClaimValues v, long userId);
    Task<bool> UpdateAsync(long id, ClaimValues v, byte[] rowVersion, long userId);
    Task ReplaceAcceptancesAsync(long tenantId, long claimId, IReadOnlyList<AcceptanceForClaim> acceptances, long userId);
    /// <summary>Releases the acceptances of a cancelled / rejected claim so they can be claimed again (the claim keeps its figures).</summary>
    Task ClearAcceptancesAsync(long claimId);
    Task SetStatusAsync(long id, string status, long userId);
    Task SetWorkflowAsync(long id, long instanceId, long userId);
    Task CertifyAsync(long id, decimal amount, DateOnly date, long userId);

    Task<SettlementFigures> SettlementFiguresAsync(long contractId, string direction);
    Task<SettlementRow?> SettlementAsync(long tenantId, long id, bool forUpdate = false);
    Task<long?> SettlementIdOfContractAsync(long contractId);
    Task<SettlementDetail?> GetSettlementAsync(long tenantId, long id);
    Task<long> InsertSettlementAsync(long tenantId, long companyId, ContractRef c, DateOnly date, SettlementFigures f, long userId);
    Task<bool> RefreshSettlementAsync(long id, DateOnly date, ContractRef c, SettlementFigures f, long userId);
    Task SetSettlementStatusAsync(long id, string status, long userId);
    Task SetSettlementWorkflowAsync(long id, long instanceId, long userId);
    Task UpsertLiquidationAsync(long tenantId, long contractId, DateOnly date, decimal finalValue, decimal paid, decimal retention, string? note, string status, long userId);
    Task<string?> LiquidationNoteAsync(long contractId);
}

/// <summary>
/// Payment claims (hồ sơ thanh toán) built from approved acceptances of one contract; each acceptance can be claimed only once (unique index).
/// Gross = accepted value; advance recovery is capped by the advance actually paid and not yet recovered; retention and VAT follow the contract.
/// A PAYABLE claim is certified by our approval (creates the payable); a RECEIVABLE claim is submitted to the investor after approval and becomes a
/// receivable only when the investor's certified amount is recorded.
/// </summary>
public sealed class ClaimService(IClaimRepository repo, IAcceptanceRepository contracts, IFinanceRepository finance, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, INumberingService numbering, WorkflowService workflow, IClock clock,
    ClaimDocumentService checklist)
{
    public async Task<PagedResult<ClaimListItem>> ListAsync(ClaimQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.ClaimView);
        if (q.Status is not null && !ClaimStatus.All.Contains(q.Status)) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        if (q.Direction is not null and not ("PAYABLE" or "RECEIVABLE")) throw ValidationException.For("direction", "Chiều thanh toán không hợp lệ.");
        if (q.ContractType is not null and not ("INVESTOR" or "MAIN_CONTRACTOR" or "SUBCONTRACT" or "SUPPLY" or "SERVICE" or "EQUIPMENT_RENTAL"))
            throw ValidationException.For("contractType", "Loại hợp đồng không hợp lệ.");
        var scope = await authz.GetProjectScopeAsync(Permissions.Acceptance.ClaimView);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId);
    }

    public async Task<ClaimDetail> GetAsync(long id)
    {
        await RowAsync(id, Permissions.Acceptance.ClaimView);
        return await DetailAsync(id);
    }

    private async Task<ClaimDetail> DetailAsync(long id)
    {
        var d = (await repo.GetAsync(me.TenantId, id))!;
        return d with { Documents = await checklist.ChecklistAsync(id, d.Direction) };
    }

    public async Task<ClaimPreview> PreviewAsync(ClaimInput input)
    {
        var c = await ContractAsync(input.ContractId, Permissions.Acceptance.ClaimManage);
        var (values, _, outstanding) = await ComputeAsync(c, input, null);
        return new ClaimPreview(values.GrossAmount, values.AdvanceRecovery, outstanding, values.RetentionAmount, values.Deductions, values.VatAmount, values.Net);
    }

    public async Task<ClaimDetail> CreateAsync(ClaimInput input)
    {
        var c = await ContractAsync(input.ContractId, Permissions.Acceptance.ClaimManage);
        var id = await db.InTransactionAsync(async () =>
        {
            var locked = (await contracts.ContractAsync(me.TenantId, c.Id, forUpdate: true))!;
            var (values, acceptances, _) = await ComputeAsync(locked, input, null);
            var no = await numbering.NextAsync("PAYMENT_CLAIM", "HSTT");
            var period = await repo.NextPeriodNoAsync(c.Id);
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, no, locked, DirectionOf(locked), period, values, me.UserId);
            await repo.ReplaceAcceptancesAsync(me.TenantId, newId, acceptances, me.UserId);
            await checklist.SeedAsync(newId, DirectionOf(locked));
            await audit.WriteAsync("CREATE", "acp.PaymentClaim", newId, null, new { c.Id, period, values, acceptances = acceptances.Select(a => a.Id) });
            return newId;
        });
        return await DetailAsync(id);
    }

    public async Task<ClaimDetail> UpdateAsync(long id, ClaimInput input)
    {
        var row = await EditableAsync(id);
        if (input.ContractId != row.ContractId) throw ValidationException.For("contractId", "Không đổi hợp đồng của hồ sơ thanh toán.");
        var rv = Partners.PartnerService.ParseRowVersion(input.RowVersion);
        await db.InTransactionAsync(async () =>
        {
            var c = (await contracts.ContractAsync(me.TenantId, row.ContractId, forUpdate: true))!;
            var (values, acceptances, _) = await ComputeAsync(c, input, id);
            if (!await repo.UpdateAsync(id, values, rv, me.UserId))
                throw new ConflictException("Hồ sơ đã được người khác cập nhật. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ReplaceAcceptancesAsync(me.TenantId, id, acceptances, me.UserId);
            await audit.WriteAsync("UPDATE", "acp.PaymentClaim", id, null, new { values, acceptances = acceptances.Select(a => a.Id) });
        });
        return await DetailAsync(id);
    }

    public async Task<ClaimDetail> SubmitAsync(long id)
    {
        var row = await EditableAsync(id);
        if (row.NetAmount <= 0) throw new BusinessRuleException("CLAIM_NOT_POSITIVE", "Giá trị thanh toán của hồ sơ phải > 0.");
        var missing = await checklist.MissingAsync(id, row.Direction);
        if (missing.Count > 0)
            throw new BusinessRuleException("CLAIM_DOCS_MISSING", $"Thiếu chứng từ bắt buộc: {string.Join("; ", missing)}.");
        await db.InTransactionAsync(async () =>
        {
            var c = (await contracts.ContractAsync(me.TenantId, row.ContractId, forUpdate: true))!;
            if (c.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực.");
            var direction = row.Direction == "PAYABLE" ? "Đề nghị thanh toán" : "Hồ sơ thanh toán chủ đầu tư";
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.PaymentClaim, id, row.ClaimNo,
                $"{direction} {row.ClaimNo} – HĐ {c.ContractNo} đợt {row.PeriodNo}", row.NetAmount, row.ProjectId, null));
            await repo.SetWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "acp.PaymentClaim", id, new { row.Status }, new { Status = ClaimStatus.PendingApproval, instanceId });
        });
        return await DetailAsync(id);
    }

    public async Task<ClaimDetail> CancelAsync(long id)
    {
        var row = await EditableAsync(id);
        await db.InTransactionAsync(async () =>
        {
            await repo.ClearAcceptancesAsync(id);
            await repo.SetStatusAsync(id, ClaimStatus.Cancelled, me.UserId);
            await audit.WriteAsync("CANCEL", "acp.PaymentClaim", id, new { row.Status }, new { Status = ClaimStatus.Cancelled });
        });
        return await DetailAsync(id);
    }

    /// <summary>Records the investor's certification of a submitted RECEIVABLE claim and creates the receivable for the certified amount.</summary>
    public async Task<ClaimDetail> CertifyAsync(long id, CertifyInput input)
    {
        var row = await RowAsync(id, Permissions.Acceptance.ClaimCertify);
        if (row.Direction != "RECEIVABLE" || row.Status != ClaimStatus.Submitted)
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi nhận xác nhận của chủ đầu tư cho hồ sơ đã gửi.");
        var date = input.CertifiedDate ?? clock.Today;
        if (date > clock.Today || date < row.ClaimDate) throw ValidationException.For("certifiedDate", "Ngày xác nhận phải từ ngày lập hồ sơ đến hôm nay.");
        if (input.CertifiedAmount <= 0 || input.CertifiedAmount > row.NetAmount)
            throw ValidationException.For("certifiedAmount", $"Giá trị xác nhận phải > 0 và không vượt giá trị đề nghị ({row.NetAmount:N0}).");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != ClaimStatus.Submitted) throw new ConflictException("Hồ sơ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            var c = (await contracts.ContractAsync(me.TenantId, row.ContractId))!;
            await repo.CertifyAsync(id, input.CertifiedAmount, date, me.UserId);
            var dueDays = (await finance.ContractTermAsync(c.Id, "PROGRESS"))?.DueDays ?? 30;
            var no = await numbering.NextAsync("RECEIVABLE", "CNPTH");
            var rid = await finance.InsertReceivableAsync(me.TenantId, me.CompanyId, no, new ReceivableNew(c.PartnerId, c.ProjectId, c.Id, "PAYMENT_CLAIM", id,
                $"Thanh toán đợt {row.PeriodNo} – HĐ {c.ContractNo} ({row.ClaimNo})", input.CertifiedAmount, date.AddDays(dueDays)), me.UserId);
            await audit.WriteAsync("CERTIFY", "acp.PaymentClaim", id, new { locked.Status },
                new { Status = ClaimStatus.Certified, input.CertifiedAmount, date, receivableId = rid, no });
        });
        return await DetailAsync(id);
    }

    /// <summary>The investor refused a submitted claim: acceptances are released for a new claim.</summary>
    public async Task<ClaimDetail> InvestorRejectAsync(long id, string? reason)
    {
        var row = await RowAsync(id, Permissions.Acceptance.ClaimCertify);
        var why = AdminService.Required(reason, "reason", 1000);
        if (row.Direction != "RECEIVABLE" || row.Status != ClaimStatus.Submitted)
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ ghi nhận từ chối cho hồ sơ đã gửi chủ đầu tư.");
        await db.InTransactionAsync(async () =>
        {
            var locked = (await repo.RowAsync(me.TenantId, id, forUpdate: true))!;
            if (locked.Status != ClaimStatus.Submitted) throw new ConflictException("Hồ sơ vừa thay đổi trạng thái. Vui lòng tải lại.", "CONCURRENCY_CONFLICT");
            await repo.ClearAcceptancesAsync(id);
            await repo.SetStatusAsync(id, ClaimStatus.Rejected, me.UserId);
            await audit.WriteAsync("INVESTOR_REJECT", "acp.PaymentClaim", id, new { locked.Status }, new { Status = ClaimStatus.Rejected, reason = why });
        });
        return await DetailAsync(id);
    }

    public static string DirectionOf(ContractRef c) => c.Direction == "REVENUE" ? "RECEIVABLE" : "PAYABLE";

    // ------------------------------------------------------------ helpers
    private async Task<ContractRef> ContractAsync(long contractId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var c = await contracts.ContractAsync(me.TenantId, contractId);
        if (c is null || c.CompanyId != me.CompanyId) throw new NotFoundException("Hợp đồng", contractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, permission);
        if (c.Status is not (ContractStatus.Active or ContractStatus.Completed))
            throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Chỉ lập hồ sơ thanh toán cho hợp đồng đang hiệu lực / đã hoàn thành.");
        if (c.IsFramework)
            throw new BusinessRuleException("FRAMEWORK_CONTRACT", "Hợp đồng nguyên tắc không có giá trị riêng – thanh toán theo hóa đơn của từng đơn hàng.");
        return c;
    }

    private async Task<ClaimRow> RowAsync(long id, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var row = await repo.RowAsync(me.TenantId, id);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Hồ sơ thanh toán", id);
        await authz.EnsureProjectAccessAsync(row.ProjectId, permission);
        return row;
    }

    private async Task<ClaimRow> EditableAsync(long id)
    {
        var row = await RowAsync(id, Permissions.Acceptance.ClaimManage);
        if (row.Status != ClaimStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ sửa/trình/hủy hồ sơ ở trạng thái Nháp.");
        return row;
    }

    private async Task<(ClaimValues, IReadOnlyList<AcceptanceForClaim>, decimal)> ComputeAsync(ContractRef c, ClaimInput i, long? claimId)
    {
        var date = i.ClaimDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("claimDate", "Ngày lập hồ sơ không được ở tương lai.");
        var ids = (i.AcceptanceIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw ValidationException.For("acceptanceIds", "Chọn ít nhất một biên bản nghiệm thu đã duyệt.");
        var acceptances = await repo.AcceptancesAsync(ids, forUpdate: db.Transaction is not null);
        if (acceptances.Count != ids.Count) throw ValidationException.For("acceptanceIds", "Biên bản nghiệm thu không tồn tại.");
        foreach (var a in acceptances)
        {
            if (a.ContractId != c.Id) throw ValidationException.For("acceptanceIds", $"Biên bản {a.AcceptanceNo} không thuộc hợp đồng.");
            if (a.Status != AcceptanceStatus.Approved) throw new BusinessRuleException("ACCEPTANCE_NOT_APPROVED", $"Biên bản {a.AcceptanceNo} chưa được duyệt.");
            if (a.ClaimId is { } other && other != claimId)
                throw new BusinessRuleException("ACCEPTANCE_ALREADY_CLAIMED", $"Biên bản {a.AcceptanceNo} đã nằm trong hồ sơ thanh toán khác – không thể thanh toán trùng.");
        }
        var gross = acceptances.Sum(a => a.TotalAmount);
        if (gross <= 0) throw new BusinessRuleException("CLAIM_NOT_POSITIVE", "Giá trị nghiệm thu bằng 0.");
        var (paid, recovered) = await finance.AdvancePositionAsync(c.Id, c.Direction, claimId);
        var outstanding = Math.Max(0, paid - recovered);
        // BUG-KT-02 (contract side): a paid advance is recovered only through claims, so what stays unrecovered after this claim must fit in the
        // contract value not yet claimed – otherwise the subcontractor / supplier would be paid more than the value of the work.
        var minRecovery = 0m;
        if (c.Direction == "COST" && outstanding > 0)
        {
            var unclaimedAfter = Math.Max(c.CurrentValue - await repo.ClaimedGrossAsync(c.Id, claimId) - gross, 0);
            minRecovery = Math.Min(Math.Max(outstanding - unclaimedAfter, 0), Math.Min(outstanding, gross));
        }
        var advance = i.AdvanceRecovery ?? Math.Max(Math.Min(Math.Round(gross * c.AdvancePercent / 100m, 0), outstanding), minRecovery);
        if (advance < 0 || advance > outstanding || advance > gross)
            throw ValidationException.For("advanceRecovery", $"Thu hồi tạm ứng từ 0 đến {Math.Min(outstanding, gross):N0} (tạm ứng đã chi còn lại {outstanding:N0}).");
        if (advance < minRecovery)
            throw new BusinessRuleException("ADVANCE_NOT_RECOVERED",
                $"Tạm ứng đã chi chưa thu hồi {outstanding:N0} lớn hơn giá trị hợp đồng còn lại sau hồ sơ này: phải thu hồi tối thiểu {minRecovery:N0} " +
                "trong hồ sơ thanh toán này để tổng tiền chi không vượt giá trị khối lượng.");
        var deductions = i.Deductions ?? 0;
        if (deductions < 0) throw ValidationException.For("deductions", "Khấu trừ không được âm.");
        var values = new ClaimValues(date, gross, advance, Math.Round(gross * c.RetentionPercent / 100m, 0), deductions, Math.Round(gross * c.VatRate / 100m, 0));
        if (values.Net <= 0) throw new BusinessRuleException("CLAIM_NOT_POSITIVE", "Giá trị thanh toán sau khấu trừ phải > 0.");
        return (values, acceptances, outstanding);
    }
}

/// <summary>
/// PAYMENT_CLAIM approval. PAYABLE: certified at the net amount and a payable is created (due by the contract's progress payment term).
/// RECEIVABLE: marked SUBMITTED to the investor (the receivable comes with the investor's certification).
/// </summary>
public sealed class ClaimHandler(IClaimRepository repo, IAcceptanceRepository contracts, IFinanceRepository finance, IAuditService audit, ICurrentUser me,
    IAuthorizationService authz, INumberingService numbering, INotificationService notifications, IClock clock) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.PaymentClaim;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var c = await repo.RowAsync(me.TenantId, documentId);
        if (c is null) return false;
        try { await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Acceptance.ClaimView); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var claim = await repo.RowAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Hồ sơ thanh toán", instance.DocumentId);
        if (claim.Status != ClaimStatus.PendingApproval) throw new BusinessRuleException("INVALID_STATUS", "Hồ sơ không ở trạng thái chờ duyệt.");
        var c = await contracts.ContractAsync(claim.TenantId, claim.ContractId) ?? throw new NotFoundException("Hợp đồng", claim.ContractId);
        if (claim.Direction == "PAYABLE")
        {
            var today = clock.Today;
            await repo.CertifyAsync(claim.Id, claim.NetAmount, today, me.UserId);
            var dueDays = (await finance.ContractTermAsync(c.Id, "PROGRESS"))?.DueDays ?? 30;
            var no = await numbering.NextAsync("PAYABLE", "CNPT");
            var pid = await finance.InsertPayableAsync(claim.TenantId, claim.CompanyId, no, new PayableNew(c.PartnerId, c.ProjectId, c.Id, "PAYMENT_CLAIM", null,
                claim.Id, null, $"Thanh toán đợt {claim.PeriodNo} – HĐ {c.ContractNo} ({claim.ClaimNo})", claim.NetAmount, today.AddDays(dueDays)), me.UserId);
            await audit.WriteAsync("APPROVE", "acp.PaymentClaim", claim.Id, new { claim.Status },
                new { Status = ClaimStatus.Certified, claim.NetAmount, payableId = pid, no, WorkflowInstanceId = instance.Id });
        }
        else
        {
            await repo.SetStatusAsync(claim.Id, ClaimStatus.Submitted, me.UserId);
            await audit.WriteAsync("APPROVE", "acp.PaymentClaim", claim.Id, new { claim.Status }, new { Status = ClaimStatus.Submitted, WorkflowInstanceId = instance.Id });
        }
        if (claim.CreatedBy is { } creator)
            await notifications.NotifyAsync(me.TenantId, [creator], "PAYMENT_CLAIM", $"Hồ sơ thanh toán {claim.ClaimNo} đã được duyệt", null, "acp.PaymentClaim", claim.Id);
    }

    public async Task OnRejectedAsync(InstanceRow instance)
    {
        var claim = await repo.RowAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Hồ sơ thanh toán", instance.DocumentId);
        await repo.ClearAcceptancesAsync(claim.Id);
        await repo.SetStatusAsync(claim.Id, ClaimStatus.Rejected, me.UserId);
        await audit.WriteAsync("WORKFLOW_REJECTED", "acp.PaymentClaim", claim.Id, new { claim.Status }, new { Status = ClaimStatus.Rejected, WorkflowInstanceId = instance.Id });
    }

    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var claim = await repo.RowAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Hồ sơ thanh toán", instance.DocumentId);
        await repo.SetStatusAsync(claim.Id, ClaimStatus.Draft, me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "acp.PaymentClaim", claim.Id, new { claim.Status }, new { Status = ClaimStatus.Draft, WorkflowInstanceId = instance.Id });
    }
}

/// <summary>
/// Final settlement and liquidation (quyết toán – thanh lý hợp đồng). Allowed only when every acceptance is approved and claimed, every claim is certified
/// and paid/received, no variation is pending and the advance is fully recovered. Approval brings the ledger commitment down (or up) to the settled value,
/// creates the retention release payable / receivable (due after the warranty period), records the liquidation and closes the contract (LIQUIDATED).
/// </summary>
public sealed class SettlementService(IClaimRepository repo, IAcceptanceRepository contracts, IFinanceRepository finance, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit, WorkflowService workflow, IClock clock)
{
    public async Task<SettlementDetail?> GetByContractAsync(long contractId)
    {
        await ContractAsync(contractId, Permissions.Contract.View);
        var id = await repo.SettlementIdOfContractAsync(contractId);
        return id is null ? null : await repo.GetSettlementAsync(me.TenantId, id.Value);
    }

    public async Task<SettlementDetail> GetAsync(long id)
    {
        var s = await repo.SettlementAsync(me.TenantId, id);
        if (s is null || s.CompanyId != me.CompanyId) throw new NotFoundException("Quyết toán hợp đồng", id);
        await ContractAsync(s.ContractId, Permissions.Contract.View);
        return (await repo.GetSettlementAsync(me.TenantId, id))!;
    }

    /// <summary>Creates the settlement draft, or refreshes the figures of an existing draft.</summary>
    public async Task<SettlementDetail> PrepareAsync(long contractId, SettlementInput input)
    {
        var c = await ContractAsync(contractId, Permissions.Contract.Manage);
        var date = input.SettlementDate ?? clock.Today;
        if (date > clock.Today) throw ValidationException.For("settlementDate", "Ngày quyết toán không được ở tương lai.");
        var note = AdminService.Optional(input.Note, "note", 4000);
        var id = await db.InTransactionAsync(async () =>
        {
            var locked = (await contracts.ContractAsync(me.TenantId, contractId, forUpdate: true))!;
            if (locked.Status is not (ContractStatus.Active or ContractStatus.Completed))
                throw new BusinessRuleException("CONTRACT_NOT_ACTIVE", "Chỉ quyết toán hợp đồng đang hiệu lực / đã hoàn thành.");
            var figures = await repo.SettlementFiguresAsync(contractId, c.Direction);
            var existing = await repo.SettlementIdOfContractAsync(contractId);
            long sid;
            if (existing is { } eid)
            {
                var s = (await repo.SettlementAsync(me.TenantId, eid, forUpdate: true))!;
                if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Quyết toán đang chờ duyệt hoặc đã duyệt.");
                await repo.RefreshSettlementAsync(eid, date, locked, figures, me.UserId);
                sid = eid;
            }
            else sid = await repo.InsertSettlementAsync(me.TenantId, me.CompanyId, locked, date, figures, me.UserId);
            await repo.UpsertLiquidationAsync(me.TenantId, contractId, date, figures.AcceptedValue, figures.Settled, figures.RetentionHeld, note, "DRAFT", me.UserId);
            await audit.WriteAsync(existing is null ? "CREATE" : "REFRESH", "acp.FinalSettlement", sid, null, new { contractId, date, figures });
            return sid;
        });
        return (await repo.GetSettlementAsync(me.TenantId, id))!;
    }

    public async Task<SettlementDetail> SubmitAsync(long id)
    {
        var s = await repo.SettlementAsync(me.TenantId, id);
        if (s is null || s.CompanyId != me.CompanyId) throw new NotFoundException("Quyết toán hợp đồng", id);
        var c = await ContractAsync(s.ContractId, Permissions.Contract.Manage);
        if (s.Status != "DRAFT") throw new BusinessRuleException("INVALID_STATUS", "Chỉ trình quyết toán ở trạng thái Nháp.");
        await db.InTransactionAsync(async () =>
        {
            await contracts.ContractAsync(me.TenantId, c.Id, forUpdate: true);
            var figures = await repo.SettlementFiguresAsync(c.Id, c.Direction);
            await EnsureSettleableAsync(c, figures);
            await repo.RefreshSettlementAsync(id, s.SettlementDate, c, figures, me.UserId);
            var instanceId = await workflow.SubmitAsync(new SubmitRequest(DocumentTypes.FinalSettlement, id, c.ContractNo,
                $"Quyết toán – thanh lý HĐ {c.ContractNo} – {c.PartnerName}", figures.AcceptedValue, c.ProjectId, null));
            await repo.SetSettlementWorkflowAsync(id, instanceId, me.UserId);
            await audit.WriteAsync("SUBMIT", "acp.FinalSettlement", id, new { s.Status }, new { Status = "PENDING_APPROVAL", instanceId, figures });
        });
        return (await repo.GetSettlementAsync(me.TenantId, id))!;
    }

    internal static async Task EnsureSettleableAsync(ContractRef c, SettlementFigures f, IFinanceRepository finance)
    {
        if (f.OpenAcceptances > 0) throw new BusinessRuleException("ACCEPTANCE_OPEN", "Còn biên bản nghiệm thu nháp / chờ duyệt – xử lý trước khi quyết toán.");
        if (f.UnclaimedAcceptances > 0) throw new BusinessRuleException("ACCEPTANCE_UNCLAIMED", "Còn biên bản nghiệm thu đã duyệt chưa đưa vào hồ sơ thanh toán.");
        if (f.OpenClaims > 0) throw new BusinessRuleException("CLAIM_OPEN", "Còn hồ sơ thanh toán chưa được xác nhận.");
        if (f.UnpaidClaims > 0) throw new BusinessRuleException("CLAIM_UNPAID", "Còn hồ sơ thanh toán chưa thanh toán / thu tiền đủ.");
        if (f.PendingVariations > 0) throw new BusinessRuleException("VARIATION_PENDING", "Còn phát sinh chờ duyệt.");
        var (paid, recovered) = await finance.AdvancePositionAsync(c.Id, c.Direction, null);
        if (paid - recovered > 0) throw new BusinessRuleException("ADVANCE_NOT_RECOVERED", $"Tạm ứng chưa thu hồi hết ({paid - recovered:N0}).");
        if (f.AcceptedValue <= 0) throw new BusinessRuleException("NOTHING_ACCEPTED", "Hợp đồng chưa có khối lượng nghiệm thu.");
    }

    private Task EnsureSettleableAsync(ContractRef c, SettlementFigures f) => EnsureSettleableAsync(c, f, finance);

    private async Task<ContractRef> ContractAsync(long contractId, string permission)
    {
        await authz.EnsurePermissionAsync(permission);
        var c = await contracts.ContractAsync(me.TenantId, contractId);
        if (c is null || c.CompanyId != me.CompanyId) throw new NotFoundException("Hợp đồng", contractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, permission);
        return c;
    }
}

public sealed class SettlementHandler(IClaimRepository repo, IAcceptanceRepository contracts, IContractRepository contractRepo, IFinanceRepository finance,
    LedgerPoster ledger, IAuditService audit, ICurrentUser me, IAuthorizationService authz, INumberingService numbering, ILiquidationRepository liquidations,
    ContractCostCodes costCodes) : IWorkflowDocumentHandler
{
    public string DocumentType => DocumentTypes.FinalSettlement;

    public async Task<bool> CanViewDocumentAsync(long documentId)
    {
        var s = await repo.SettlementAsync(me.TenantId, documentId);
        var c = s is null ? null : await contracts.ContractAsync(me.TenantId, s.ContractId);
        if (c is null) return false;
        try { await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Contract.View); return true; }
        catch (AppException) { return false; }
    }

    public async Task OnApprovedAsync(InstanceRow instance)
    {
        var s = await repo.SettlementAsync(me.TenantId, instance.DocumentId, forUpdate: true) ?? throw new NotFoundException("Quyết toán", instance.DocumentId);
        var c = await contracts.ContractAsync(s.TenantId, s.ContractId, forUpdate: true) ?? throw new NotFoundException("Hợp đồng", s.ContractId);
        var f = await repo.SettlementFiguresAsync(c.Id, c.Direction);
        await SettlementService.EnsureSettleableAsync(c, f, finance);
        await repo.RefreshSettlementAsync(s.Id, s.SettlementDate, c, f, me.UserId);
        var category = c.Direction == "REVENUE" ? Ledger.Revenue : Ledger.Cost;
        var adjustment = f.AcceptedValue - c.CurrentValue;
        if (adjustment != 0)
            // BAD-027: the code shared by the contract's BOQ lines
            await ledger.PostAsync(s.TenantId, s.CompanyId, [new LedgerPosting(c.ProjectId, category, Ledger.Committed, (await costCodes.ForContractAsync(c.Id)).Shared,
                c.PartnerId, adjustment, Ledger.SourceSettlement, s.Id, 0, $"Quyết toán HĐ {c.ContractNo}: giá trị quyết toán {f.AcceptedValue:N0}")]);
        if (f.RetentionHeld > 0)
        {
            var due = s.SettlementDate.AddMonths(Math.Max(c.WarrantyMonths, 0));
            var description = $"Hoàn trả giữ lại bảo hành – HĐ {c.ContractNo}";
            if (c.Direction == "COST")
                await finance.InsertPayableAsync(s.TenantId, s.CompanyId, await numbering.NextAsync("PAYABLE", "CNPT"),
                    new PayableNew(c.PartnerId, c.ProjectId, c.Id, "RETENTION_RELEASE", null, null, null, description, f.RetentionHeld, due), me.UserId);
            else
                await finance.InsertReceivableAsync(s.TenantId, s.CompanyId, await numbering.NextAsync("RECEIVABLE", "CNPTH"),
                    new ReceivableNew(c.PartnerId, c.ProjectId, c.Id, "RETENTION_RELEASE", null, description, f.RetentionHeld, due), me.UserId);
        }
        await repo.UpsertLiquidationAsync(s.TenantId, c.Id, s.SettlementDate, f.AcceptedValue, f.Settled, f.RetentionHeld,
            await repo.LiquidationNoteAsync(c.Id), "APPROVED", me.UserId);
        if (await liquidations.RowAsync(c.Id) is { LiquidationNo: null } liq)
            await liquidations.SetNumberIfMissingAsync(liq.Id, await numbering.NextAsync("LIQUIDATION", "BBTL"), me.UserId);
        await repo.SetSettlementStatusAsync(s.Id, "APPROVED", me.UserId);
        await contractRepo.SetStatusAsync(c.Id, ContractStatus.Liquidated, me.UserId);
        await audit.WriteAsync("APPROVE", "acp.FinalSettlement", s.Id, new { s.Status },
            new { Status = "APPROVED", f.AcceptedValue, adjustment, f.RetentionHeld, WorkflowInstanceId = instance.Id });
    }

    public Task OnRejectedAsync(InstanceRow instance) => BackToDraftAsync(instance, "REJECTED");
    public Task OnReturnedAsync(InstanceRow instance) => BackToDraftAsync(instance, "RETURNED");
    public Task OnCancelledAsync(InstanceRow instance) => BackToDraftAsync(instance, "CANCELLED");

    private async Task BackToDraftAsync(InstanceRow instance, string outcome)
    {
        var s = await repo.SettlementAsync(me.TenantId, instance.DocumentId) ?? throw new NotFoundException("Quyết toán", instance.DocumentId);
        await repo.SetSettlementStatusAsync(s.Id, "DRAFT", me.UserId);
        await audit.WriteAsync("WORKFLOW_" + outcome, "acp.FinalSettlement", s.Id, new { s.Status }, new { Status = "DRAFT", WorkflowInstanceId = instance.Id });
    }
}
