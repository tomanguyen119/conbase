using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Application.Documents;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Finance;

// ------------------------------------------------------------------ checklist of a payment claim (V045)

public static class ClaimDocType
{
    public const string RequestLetter = "REQUEST_LETTER";
    public const string Acceptance = "ACCEPTANCE";
    public const string ValueStatement = "VALUE_STATEMENT";
    public const string Variation = "VARIATION";
    public const string Invoice = "INVOICE";
    public const string AdvanceGuarantee = "ADVANCE_GUARANTEE";
    public const string PerformanceGuarantee = "PERFORMANCE_GUARANTEE";
    public const string Quality = "QUALITY";
    public const string Custom = "CUSTOM";

    /// <summary>Default checklist by claim direction: (type, title, required). Acceptance minutes are required and come from the claim itself.</summary>
    public static IReadOnlyList<(string Type, string Title, bool Required)> Template(string direction) => direction == "RECEIVABLE"
        ? [
            (RequestLetter, "Văn bản đề nghị thanh toán gửi chủ đầu tư", false),
            (Acceptance, "Biên bản nghiệm thu khối lượng hoàn thành", true),
            (ValueStatement, "Bảng xác định giá trị khối lượng hoàn thành (Phụ lục 03.a)", false),
            (Variation, "Bảng tính giá trị khối lượng phát sinh (nếu có)", false),
            (Quality, "Hồ sơ quản lý chất lượng, nhật ký thi công", false),
            (PerformanceGuarantee, "Bảo lãnh thực hiện hợp đồng còn hiệu lực", false),
            (Invoice, "Hóa đơn GTGT xuất cho chủ đầu tư", false),
        ]
        : [
            (RequestLetter, "Giấy đề nghị thanh toán của nhà thầu / nhà cung cấp", false),
            (Acceptance, "Biên bản nghiệm thu khối lượng hoàn thành", true),
            (ValueStatement, "Bảng xác định giá trị khối lượng hoàn thành", false),
            (Variation, "Bảng tính giá trị khối lượng phát sinh (nếu có)", false),
            (Invoice, "Hóa đơn GTGT của nhà thầu / nhà cung cấp", false),
            (AdvanceGuarantee, "Bảo lãnh tạm ứng còn hiệu lực", false),
            (Quality, "Hồ sơ quản lý chất lượng, nhật ký thi công", false),
        ];
}

/// <summary>
/// One checklist item. <c>Satisfied</c> = received by hand or found in Conbase (<c>AutoSource</c>: acceptance minutes in the claim, VAT invoice posted
/// against the claim). <c>CanEdit</c> = the claim's status still allows ticking.
/// </summary>
public sealed record ClaimDocumentDto(long Id, int SortOrder, string DocType, string Title, bool IsRequired, bool IsReceived, DateTime? ReceivedAt,
    string? ReceivedByName, long? DocumentId, string? DocumentNo, string? DocumentTitle, string? Note)
{
    public string? AutoSource { get; init; }
    public bool Satisfied => IsReceived || AutoSource is not null;
}

public sealed record ClaimDocumentRow(long Id, long ClaimId, string DocType, string Title, bool IsRequired, bool IsReceived);
public sealed record ClaimDocumentUpdate(bool? IsRequired, bool? IsReceived, long? DocumentId, string? Note);
public sealed record ClaimDocumentNew(string? Title, bool IsRequired);
/// <summary>What Conbase already holds for a claim: acceptances in it, posted invoices linked to it (count, numbers).</summary>
public sealed record ClaimEvidence(int Acceptances, int Invoices, string? InvoiceNos);

public interface IClaimDocumentRepository
{
    Task<IReadOnlyList<ClaimDocumentDto>> ListAsync(long claimId);
    Task<ClaimDocumentRow?> RowAsync(long claimId, long itemId);
    Task<int> CountAsync(long claimId);
    Task InsertAsync(long tenantId, long claimId, int sortOrder, string type, string title, bool required, long userId);
    Task<bool> TitleExistsAsync(long claimId, string title, long? exceptId = null);
    Task UpdateAsync(long itemId, bool required, bool received, long? documentId, string? note, long userId);
    Task DeleteAsync(long itemId);
    Task<ClaimEvidence> EvidenceAsync(long claimId, string direction);
}

/// <summary>
/// Document checklist of a payment claim (chứng từ kèm hồ sơ thanh toán). Created with the claim from a template by direction; claims made before
/// V045 get it on request. The list (required / optional, custom items) is edited while the claim is a draft; items are ticked received (optionally
/// linked to a stored document the user can read) until the claim is cancelled or rejected. A required item not satisfied blocks submission.
/// </summary>
public sealed class ClaimDocumentService(IClaimDocumentRepository repo, IClaimRepository claims, DocumentService documents, ICurrentUser me,
    IAuthorizationService authz, IDbSession db, IAuditService audit)
{
    public const int MaxItems = 30;
    private static readonly string[] Tickable = [ClaimStatus.Draft, ClaimStatus.PendingApproval, ClaimStatus.Submitted, ClaimStatus.Certified];

    /// <summary>The checklist with the automatic evidence applied (used by the claim detail and by submission).</summary>
    public async Task<IReadOnlyList<ClaimDocumentDto>> ChecklistAsync(long claimId, string direction)
    {
        var items = await repo.ListAsync(claimId);
        if (items.Count == 0) return items;
        var ev = await repo.EvidenceAsync(claimId, direction);
        return items.Select(i => i with
        {
            AutoSource = i.DocType switch
            {
                ClaimDocType.Acceptance when ev.Acceptances > 0 => $"{ev.Acceptances} biên bản nghiệm thu trong hồ sơ",
                ClaimDocType.Invoice when ev.Invoices > 0 => $"Hóa đơn {ev.InvoiceNos} đã ghi sổ, gắn hồ sơ",
                _ => null,
            },
        }).ToList();
    }

    /// <summary>Inserts the template checklist (inside the caller's transaction).</summary>
    public async Task SeedAsync(long claimId, string direction)
    {
        var order = 0;
        foreach (var (type, title, required) in ClaimDocType.Template(direction))
            await repo.InsertAsync(me.TenantId, claimId, ++order * 10, type, title, required, me.UserId);
    }

    /// <summary>Creates the template checklist of a claim made before V045.</summary>
    public async Task InitAsync(long claimId)
    {
        var claim = await ClaimAsync(claimId);
        if (claim.Status is ClaimStatus.Cancelled or ClaimStatus.Rejected) throw new BusinessRuleException("INVALID_STATUS", "Hồ sơ đã hủy / bị từ chối.");
        await db.InTransactionAsync(async () =>
        {
            await claims.RowAsync(me.TenantId, claimId, forUpdate: true);
            if (await repo.CountAsync(claimId) > 0) throw new ConflictException("Hồ sơ đã có danh mục chứng từ.", "CHECKLIST_EXISTS");
            await SeedAsync(claimId, claim.Direction);
            await audit.WriteAsync("CHECKLIST_INIT", "acp.PaymentClaim", claimId, null, new { claim.Direction });
        });
    }

    public async Task AddAsync(long claimId, ClaimDocumentNew input)
    {
        var claim = await ClaimAsync(claimId);
        if (claim.Status != ClaimStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ thêm chứng từ vào danh mục khi hồ sơ còn Nháp.");
        var title = AdminService.Required(input.Title, "title", 255);
        await db.InTransactionAsync(async () =>
        {
            await claims.RowAsync(me.TenantId, claimId, forUpdate: true);
            var count = await repo.CountAsync(claimId);
            if (count >= MaxItems) throw ValidationException.For("title", $"Tối đa {MaxItems} chứng từ.");
            if (await repo.TitleExistsAsync(claimId, title)) throw ValidationException.For("title", "Danh mục đã có chứng từ này.");
            await repo.InsertAsync(me.TenantId, claimId, (count + 1) * 10, ClaimDocType.Custom, title, input.IsRequired, me.UserId);
            await audit.WriteAsync("CHECKLIST_ADD", "acp.PaymentClaim", claimId, null, new { title, input.IsRequired });
        });
    }

    public async Task UpdateAsync(long claimId, long itemId, ClaimDocumentUpdate input)
    {
        var claim = await ClaimAsync(claimId);
        if (!Tickable.Contains(claim.Status)) throw new BusinessRuleException("INVALID_STATUS", "Hồ sơ đã hủy / bị từ chối – không cập nhật chứng từ.");
        var item = await repo.RowAsync(claimId, itemId) ?? throw new NotFoundException("Chứng từ", itemId);
        if (input.IsRequired is { } r && r != item.IsRequired && claim.Status != ClaimStatus.Draft)
            throw new BusinessRuleException("INVALID_STATUS", "Chỉ đổi bắt buộc / không bắt buộc khi hồ sơ còn Nháp.");
        var note = AdminService.Optional(input.Note, "note", 500);
        if (input.DocumentId is { } did) await documents.GetAsync(did); // exists in this company and the user may read it (403 / 404 otherwise)
        var received = input.IsReceived ?? item.IsReceived;
        await db.InTransactionAsync(async () =>
        {
            await claims.RowAsync(me.TenantId, claimId, forUpdate: true);
            await repo.UpdateAsync(itemId, input.IsRequired ?? item.IsRequired, received, input.DocumentId, note, me.UserId);
            await audit.WriteAsync("CHECKLIST_UPDATE", "acp.PaymentClaim", claimId, new { item.Title, item.IsRequired, item.IsReceived },
                new { item.Title, IsRequired = input.IsRequired ?? item.IsRequired, IsReceived = received, input.DocumentId });
        });
    }

    public async Task DeleteAsync(long claimId, long itemId)
    {
        var claim = await ClaimAsync(claimId);
        if (claim.Status != ClaimStatus.Draft) throw new BusinessRuleException("INVALID_STATUS", "Chỉ bỏ chứng từ khỏi danh mục khi hồ sơ còn Nháp.");
        var item = await repo.RowAsync(claimId, itemId) ?? throw new NotFoundException("Chứng từ", itemId);
        if (item.DocType == ClaimDocType.Acceptance) throw new BusinessRuleException("CHECKLIST_LOCKED", "Biên bản nghiệm thu là chứng từ bắt buộc của mọi hồ sơ.");
        await db.InTransactionAsync(async () =>
        {
            await claims.RowAsync(me.TenantId, claimId, forUpdate: true);
            await repo.DeleteAsync(itemId);
            await audit.WriteAsync("CHECKLIST_REMOVE", "acp.PaymentClaim", claimId, new { item.Title }, null);
        });
    }

    /// <summary>Titles of the required items not satisfied (empty = the claim can be submitted).</summary>
    public async Task<IReadOnlyList<string>> MissingAsync(long claimId, string direction) =>
        (await ChecklistAsync(claimId, direction)).Where(i => i.IsRequired && !i.Satisfied).Select(i => i.Title).ToList();

    private async Task<ClaimRow> ClaimAsync(long claimId)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.ClaimManage);
        var row = await claims.RowAsync(me.TenantId, claimId);
        if (row is null || row.CompanyId != me.CompanyId) throw new NotFoundException("Hồ sơ thanh toán", claimId);
        await authz.EnsureProjectAccessAsync(row.ProjectId, Permissions.Acceptance.ClaimManage);
        return row;
    }
}

// ------------------------------------------------------------------ contract – acceptance – invoice reconciliation (V045)

public sealed record ReconClaim(long ClaimId, string ClaimNo, int PeriodNo, DateOnly ClaimDate, string Status, decimal GrossAmount, decimal VatAmount,
    decimal NetAmount, decimal? CertifiedAmount, string? AcceptanceNos, int InvoiceCount, string? InvoiceNos, decimal InvoiceSubtotal, decimal InvoiceVat,
    decimal? DebtAmount, decimal? DebtSettled);
public sealed record ReconAcceptance(long Id, string AcceptanceNo, DateOnly AcceptanceDate, decimal TotalAmount, string Status);
public sealed record ReconInvoice(long Id, string InvoiceNo, DateOnly InvoiceDate, decimal SubtotalAmount, decimal VatAmount, long? ClaimId, string? ClaimNo,
    string? ClaimStatus);
public sealed record ReconIssue(string Code, string Severity, string Message, long? ClaimId = null);

public sealed record ContractReconciliation(long ContractId, string ContractNo, string ContractName, string Direction, long ProjectId, string ProjectCode,
    string PartnerName, string Status, decimal OriginalValue, decimal VariationValue, decimal VatRate)
{
    public decimal CurrentValue => OriginalValue + VariationValue;
    public IReadOnlyList<ReconAcceptance> Acceptances { get; init; } = [];
    public IReadOnlyList<ReconClaim> Claims { get; init; } = [];
    public IReadOnlyList<ReconInvoice> Invoices { get; init; } = [];
    public IReadOnlyList<ReconIssue> Issues { get; init; } = [];
    public decimal AcceptedApproved => Acceptances.Where(a => a.Status == AcceptanceStatus.Approved).Sum(a => a.TotalAmount);
    public decimal AcceptedPending => Acceptances.Where(a => a.Status is AcceptanceStatus.Draft or AcceptanceStatus.PendingApproval).Sum(a => a.TotalAmount);
    public decimal Claimed => Active.Sum(c => c.GrossAmount);
    public decimal Certified => Active.Sum(c => c.CertifiedAmount ?? 0);
    public decimal InvoicedSubtotal => Invoices.Sum(i => i.SubtotalAmount);
    public decimal InvoicedVat => Invoices.Sum(i => i.VatAmount);
    public decimal Settled => Active.Sum(c => c.DebtSettled ?? 0);
    private IEnumerable<ReconClaim> Active => Claims.Where(c => c.Status is not (ClaimStatus.Cancelled or ClaimStatus.Rejected));
}

public interface IReconciliationRepository
{
    Task<ContractReconciliation?> HeaderAsync(long tenantId, long contractId);
    Task<IReadOnlyList<ReconAcceptance>> AcceptancesAsync(long contractId);
    Task<IReadOnlyList<ReconClaim>> ClaimsAsync(long contractId, string direction);
    Task<IReadOnlyList<ReconInvoice>> InvoicesAsync(long contractId, string direction);
    /// <summary>Approved acceptances of the contract not in an active claim.</summary>
    Task<IReadOnlyList<long>> UnclaimedAsync(long contractId);
}

/// <summary>
/// One screen to check a contract against its acceptances, payment claims and VAT invoices: value of the contract (with approved variations), work
/// accepted, claimed, certified, invoiced and paid; per claim, the invoices posted against it; and the differences to act on. Reads only.
/// </summary>
public sealed class ReconciliationService(IReconciliationRepository repo, IAcceptanceRepository contracts, ICurrentUser me, IAuthorizationService authz)
{
    public async Task<ContractReconciliation> GetAsync(long contractId)
    {
        await authz.EnsurePermissionAsync(Permissions.Acceptance.ClaimView);
        var c = await contracts.ContractAsync(me.TenantId, contractId);
        if (c is null || c.CompanyId != me.CompanyId) throw new NotFoundException("Hợp đồng", contractId);
        await authz.EnsureProjectAccessAsync(c.ProjectId, Permissions.Acceptance.ClaimView);
        // invoices are finance documents: the matching debt permission is needed too
        await authz.EnsurePermissionAsync(c.Direction == "REVENUE" ? Permissions.Finance.ReceivableView : Permissions.Finance.PayableView);
        var head = (await repo.HeaderAsync(me.TenantId, contractId))!;
        var acceptances = await repo.AcceptancesAsync(contractId);
        var claims = await repo.ClaimsAsync(contractId, c.Direction);
        var invoices = await repo.InvoicesAsync(contractId, c.Direction);
        var unclaimed = await repo.UnclaimedAsync(contractId);
        var r = head with { Acceptances = acceptances, Claims = claims, Invoices = invoices };
        return r with { Issues = Issues(r, unclaimed) };
    }

    /// <summary>Differences between the documents, most serious first.</summary>
    public static IReadOnlyList<ReconIssue> Issues(ContractReconciliation r, IReadOnlyList<long> unclaimed)
    {
        var list = new List<ReconIssue>();
        static string N(decimal v) => v.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));
        if (r.AcceptedApproved > r.CurrentValue)
            list.Add(new("OVER_CONTRACT", "danger", $"Giá trị nghiệm thu đã duyệt ({N(r.AcceptedApproved)}) vượt giá trị hợp đồng sau phát sinh ({N(r.CurrentValue)})."));
        if (r.InvoicedSubtotal > Math.Max(r.AcceptedApproved, 0) && r.Invoices.Count > 0)
            list.Add(new("OVER_INVOICED", "danger", $"Tổng hóa đơn trước thuế ({N(r.InvoicedSubtotal)}) vượt giá trị nghiệm thu đã duyệt ({N(r.AcceptedApproved)})."));
        foreach (var i in r.Invoices.Where(i => i.ClaimStatus is ClaimStatus.Cancelled or ClaimStatus.Rejected))
            list.Add(new("INVOICE_ON_VOID_CLAIM", "danger", $"Hóa đơn {i.InvoiceNo} gắn hồ sơ {i.ClaimNo} đã hủy / bị từ chối.", i.ClaimId));
        foreach (var c in r.Claims.Where(c => c.Status is not (ClaimStatus.Cancelled or ClaimStatus.Rejected)))
        {
            if (c.InvoiceCount > 0 && c.InvoiceSubtotal != c.GrossAmount)
                list.Add(new("INVOICE_AMOUNT", "warning",
                    $"Đợt {c.PeriodNo} ({c.ClaimNo}): hóa đơn trước thuế {N(c.InvoiceSubtotal)} khác giá trị nghiệm thu {N(c.GrossAmount)}.", c.ClaimId));
            if (c.InvoiceCount > 0 && c.InvoiceVat != c.VatAmount)
                list.Add(new("INVOICE_VAT", "warning", $"Đợt {c.PeriodNo} ({c.ClaimNo}): thuế GTGT trên hóa đơn {N(c.InvoiceVat)} khác hồ sơ {N(c.VatAmount)}.", c.ClaimId));
            if (c.InvoiceCount == 0 && c.Status == ClaimStatus.Certified)
                list.Add(new("NO_INVOICE", "warning", $"Đợt {c.PeriodNo} ({c.ClaimNo}) đã xác nhận nhưng chưa có hóa đơn gắn hồ sơ.", c.ClaimId));
        }
        if (unclaimed.Count > 0)
            list.Add(new("UNCLAIMED", "warning", $"{unclaimed.Count} biên bản nghiệm thu đã duyệt chưa đưa vào hồ sơ thanh toán."));
        var loose = r.Invoices.Count(i => i.ClaimId is null);
        if (loose > 0) list.Add(new("INVOICE_NOT_LINKED", "info", $"{loose} hóa đơn của hợp đồng chưa gắn hồ sơ thanh toán nào."));
        if (r.AcceptedPending > 0) list.Add(new("ACCEPTANCE_PENDING", "info", $"Còn {N(r.AcceptedPending)} nghiệm thu nháp / chờ duyệt."));
        return list;
    }
}
