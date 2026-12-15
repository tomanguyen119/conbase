using Conbase.Application.Abstractions;
using Conbase.Application.Contracts;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class GuaranteeRepository(IDbSession db) : RepositoryBase(db), IGuaranteeRepository
{
    // A guarantee belongs to a contract, or (bid bond) to a tender package: the project and partner come from whichever it belongs to.
    private const string From = """
        FROM ctr.Guarantee g
        LEFT JOIN ctr.Contract c ON c.Id = g.ContractId
        LEFT JOIN tnd.TenderPackage tp ON tp.Id = g.TenderPackageId AND g.ContractId IS NULL
        LEFT JOIN prj.Project p ON p.Id = COALESCE(c.ProjectId, tp.ProjectId)
        LEFT JOIN core.Partner pt ON pt.Id = COALESCE(c.PartnerId, tp.InvestorPartnerId)
        """;

    private const string Select = """
        SELECT g.Id, g.ContractId, c.ContractNo, c.ContractName, c.ContractType, COALESCE(c.Direction, N'REVENUE') AS Direction, c.Status AS ContractStatus,
               p.Id AS ProjectId, p.ProjectCode, p.ProjectName, pt.Id AS PartnerId, pt.PartnerName, g.GuaranteeType, g.IssuingBank, g.GuaranteeNo, g.Amount,
               g.IssueDate, g.ExpiryDate, g.Status, DATEDIFF(day, @today, g.ExpiryDate) AS DaysToExpiry,
               (SELECT COUNT(*) FROM ctr.GuaranteeExtension x WHERE x.GuaranteeId = g.Id) AS ExtensionCount, g.StatusDate, g.StatusNote,
               tp.Id AS TenderPackageId, tp.PackageCode AS TenderPackageCode, tp.PackageName AS TenderPackageName, tp.Status AS TenderStatus
        """;

    /// <summary>Contract guarantees within the caller's project scope (@contracts = 1); bid bonds of the company's tender packages (@tenders = 1).</summary>
    private const string Base = $"""
        g.TenantId = @tenantId AND (
            (@contracts = 1 AND c.Id IS NOT NULL AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate})
            OR (@tenders = 1 AND g.ContractId IS NULL AND tp.Id IS NOT NULL AND tp.CompanyId = @companyId AND tp.IsDeleted = 0))
        """;

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["expiryDate"] = "g.ExpiryDate", ["amount"] = "g.Amount", ["issueDate"] = "g.IssueDate", ["contractNo"] = "COALESCE(c.ContractNo, tp.PackageCode)",
        ["partnerName"] = "pt.PartnerName", ["status"] = "g.Status", ["guaranteeNo"] = "g.GuaranteeNo",
    };

    private static object Params(GuaranteeAccess a, object extra) => ScopeSql.Params(a.Scope, a.UserId, extra);

    public async Task<PagedResult<GuaranteeListItem>> ListAsync(long tenantId, long companyId, GuaranteeQuery q, DateOnly today, int warnDays, GuaranteeAccess access)
    {
        var where = $"""
            {Base}
            AND (@projectId IS NULL OR p.Id = @projectId) AND (@partnerId IS NULL OR pt.Id = @partnerId)
            AND (@contractId IS NULL OR g.ContractId = @contractId) AND (@tenderId IS NULL OR g.TenderPackageId = @tenderId)
            AND (@direction IS NULL OR COALESCE(c.Direction, N'REVENUE') = @direction)
            AND (@type IS NULL OR g.GuaranteeType = @type) AND (@status IS NULL OR g.Status = @status)
            AND (@attention = 0 OR (g.Status = N'ACTIVE' AND g.ExpiryDate <= DATEADD(day, @warnDays, @today)))
            AND (@search IS NULL OR g.GuaranteeNo LIKE @search OR g.IssuingBank LIKE @search OR c.ContractNo LIKE @search OR c.ContractName LIKE @search
                 OR tp.PackageCode LIKE @search OR tp.PackageName LIKE @search OR pt.PartnerName LIKE @search OR p.ProjectCode LIKE @search)
            """;
        var prm = Params(access, new
        {
            tenantId, companyId, today, warnDays, contracts = access.Contracts, tenders = access.Tenders, projectId = q.ProjectId, partnerId = q.PartnerId,
            contractId = q.ContractId, tenderId = q.TenderPackageId, direction = q.Direction, type = q.GuaranteeType, status = q.Status,
            attention = q.Attention, search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where}", prm);
        // default: open guarantees first, nearest expiry first
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort)
            ? "CASE WHEN g.Status = N'ACTIVE' THEN 0 ELSE 1 END, g.ExpiryDate"
            : q.ResolveSort(Sorts, "g.ExpiryDate");
        var items = await QueryAsync<GuaranteeListItem>($"""
            {Select} {From} WHERE {where} ORDER BY {order}, g.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, prm);
        return new PagedResult<GuaranteeListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<GuaranteeSummary> SummaryAsync(long tenantId, long companyId, DateOnly today, int warnDays, GuaranteeAccess access) =>
        FirstAsync<GuaranteeSummary>($"""
            SELECT COUNT(*) AS ActiveCount,
                   ISNULL(SUM(CASE WHEN COALESCE(c.Direction, N'REVENUE') = N'REVENUE' THEN g.Amount END), 0) AS IssuedAmount,
                   ISNULL(SUM(CASE WHEN c.Direction = N'COST' THEN g.Amount END), 0) AS ReceivedAmount,
                   ISNULL(SUM(CASE WHEN g.ExpiryDate >= @today AND g.ExpiryDate <= DATEADD(day, @warnDays, @today) THEN 1 END), 0) AS ExpiringCount,
                   ISNULL(SUM(CASE WHEN g.ExpiryDate < @today THEN 1 END), 0) AS OverdueCount
            {From} WHERE {Base} AND g.Status = N'ACTIVE'
            """, Params(access, new { tenantId, companyId, today, warnDays, contracts = access.Contracts, tenders = access.Tenders }))!;

    public Task<GuaranteeListItem?> GetAsync(long tenantId, long id, DateOnly today) =>
        FirstAsync<GuaranteeListItem?>($"{Select} {From} WHERE g.TenantId = @tenantId AND g.Id = @id", new { tenantId, id, today });

    public async Task<IReadOnlyList<GuaranteeExtensionDto>> ExtensionsAsync(long guaranteeId) =>
        (await QueryAsync<GuaranteeExtensionDto>("""
            SELECT x.Id, x.AmendmentNo, x.AmendmentDate, x.OldExpiryDate, x.NewExpiryDate, x.OldAmount, x.NewAmount, x.Note, x.CreatedAt, u.FullName AS CreatedByName
            FROM ctr.GuaranteeExtension x LEFT JOIN core.AppUser u ON u.Id = x.CreatedBy
            WHERE x.GuaranteeId = @guaranteeId ORDER BY x.Id DESC
            """, new { guaranteeId })).ToList();

    public Task<GuaranteeHeadRow?> HeadAsync(long tenantId, long companyId, long id, bool forUpdate) =>
        FirstAsync<GuaranteeHeadRow?>($"""
            SELECT g.Id, g.TenantId, COALESCE(c.CompanyId, tp.CompanyId) AS CompanyId, g.ContractId, c.ProjectId, c.Status AS ContractStatus, g.Status,
                   g.IssueDate, g.ExpiryDate, g.Amount, tp.Id AS TenderPackageId, tp.Status AS TenderStatus
            FROM ctr.Guarantee g {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            LEFT JOIN ctr.Contract c ON c.Id = g.ContractId
            LEFT JOIN tnd.TenderPackage tp ON tp.Id = g.TenderPackageId AND g.ContractId IS NULL
            WHERE g.TenantId = @tenantId AND g.Id = @id
              AND ((c.Id IS NOT NULL AND c.CompanyId = @companyId AND c.IsDeleted = 0) OR (tp.Id IS NOT NULL AND tp.CompanyId = @companyId AND tp.IsDeleted = 0))
            """, new { tenantId, companyId, id });

    public async Task<bool> SetStatusAsync(long id, string status, DateOnly date, string? note, long userId) =>
        await ExecAsync("""
            UPDATE ctr.Guarantee SET Status = @status, StatusDate = @date, StatusNote = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE'
            """, new { id, status, date, note, userId }) == 1;

    public async Task<bool> ExtendAsync(long tenantId, long id, GuaranteeHeadRow old, DateOnly newExpiry, decimal newAmount, string? amendmentNo,
        DateOnly amendmentDate, string? note, long userId)
    {
        var changed = await ExecAsync("""
            UPDATE ctr.Guarantee SET ExpiryDate = @newExpiry, Amount = @newAmount, LastReminderStage = NULL, RemindedOn = NULL,
                   UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'ACTIVE' AND ExpiryDate = @oldExpiry AND Amount = @oldAmount
            """, new { id, newExpiry, newAmount, oldExpiry = old.ExpiryDate, oldAmount = old.Amount, userId });
        if (changed != 1) return false;
        await ExecAsync("""
            INSERT ctr.GuaranteeExtension(TenantId, GuaranteeId, AmendmentNo, AmendmentDate, OldExpiryDate, NewExpiryDate, OldAmount, NewAmount, Note, CreatedBy)
            VALUES (@tenantId, @id, @amendmentNo, @amendmentDate, @oldExpiry, @newExpiry, @oldAmount, @newAmount, @note, @userId)
            """, new { tenantId, id, amendmentNo, amendmentDate, oldExpiry = old.ExpiryDate, newExpiry, oldAmount = old.Amount, newAmount, note, userId });
        return true;
    }

    public async Task<IReadOnlyList<GuaranteeReminderRow>> DueRemindersAsync(long tenantId, long companyId, DateOnly until) =>
        (await QueryAsync<GuaranteeReminderRow>("""
            SELECT TOP 500 g.Id, g.TenantId, g.ContractId, COALESCE(c.ContractNo, tp.PackageCode) AS DocNo,
                   CAST(CASE WHEN g.ContractId IS NULL THEN 1 ELSE 0 END AS bit) AS IsTender, COALESCE(c.Direction, N'REVENUE') AS Direction, pt.PartnerName,
                   g.GuaranteeType, g.GuaranteeNo, g.IssuingBank, g.Amount, g.ExpiryDate, g.LastReminderStage, COALESCE(c.OwnerUserId, tp.OwnerUserId) AS OwnerUserId,
                   COALESCE(c.CreatedBy, tp.CreatedBy) AS ContractCreatedBy, g.CreatedBy AS GuaranteeCreatedBy
            FROM ctr.Guarantee g
            LEFT JOIN ctr.Contract c ON c.Id = g.ContractId
            LEFT JOIN tnd.TenderPackage tp ON tp.Id = g.TenderPackageId AND g.ContractId IS NULL
            LEFT JOIN core.Partner pt ON pt.Id = COALESCE(c.PartnerId, tp.InvestorPartnerId)
            WHERE g.TenantId = @tenantId AND g.Status = N'ACTIVE' AND g.ExpiryDate <= @until AND ISNULL(g.LastReminderStage, N'') <> N'EXPIRED'
              AND ((c.Id IS NOT NULL AND c.CompanyId = @companyId AND c.IsDeleted = 0) OR (tp.Id IS NOT NULL AND tp.CompanyId = @companyId AND tp.IsDeleted = 0))
            ORDER BY g.ExpiryDate, g.Id
            """, new { tenantId, companyId, until })).ToList();

    public Task MarkRemindedAsync(long id, string stage, DateOnly today) =>
        ExecAsync("UPDATE ctr.Guarantee SET LastReminderStage = @stage, RemindedOn = @today WHERE Id = @id", new { id, stage, today });

    public Task<TenderBondHead?> TenderAsync(long tenantId, long companyId, long tenderId, bool forUpdate) =>
        FirstAsync<TenderBondHead?>($"""
            SELECT Id, PackageCode, Status, BidSecurityAmount, SubmissionDeadline
            FROM tnd.TenderPackage {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE TenantId = @tenantId AND CompanyId = @companyId AND Id = @tenderId AND IsDeleted = 0
            """, new { tenantId, companyId, tenderId });

    public async Task<bool> GuaranteeNoExistsAsync(long tenantId, string issuingBank, string guaranteeNo) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM ctr.Guarantee WHERE TenantId = @tenantId AND IssuingBank = @issuingBank AND GuaranteeNo = @guaranteeNo",
            new { tenantId, issuingBank, guaranteeNo }) > 0;

    public Task<long> InsertBidBondAsync(long tenantId, long tenderId, string issuingBank, string guaranteeNo, decimal amount, DateOnly issueDate,
        DateOnly expiryDate, long userId) =>
        ScalarAsync<long>("""
            INSERT ctr.Guarantee(TenantId, ContractId, TenderPackageId, GuaranteeType, IssuingBank, GuaranteeNo, Amount, IssueDate, ExpiryDate, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, NULL, @tenderId, N'BID', @issuingBank, @guaranteeNo, @amount, @issueDate, @expiryDate, N'ACTIVE', @userId)
            """, new { tenantId, tenderId, issuingBank, guaranteeNo, amount, issueDate, expiryDate, userId });
}
