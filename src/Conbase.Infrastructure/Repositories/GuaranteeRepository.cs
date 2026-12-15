using Conbase.Application.Abstractions;
using Conbase.Application.Contracts;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class GuaranteeRepository(IDbSession db) : RepositoryBase(db), IGuaranteeRepository
{
    private const string From = """
        FROM ctr.Guarantee g
        JOIN ctr.Contract c ON c.Id = g.ContractId
        JOIN prj.Project p ON p.Id = c.ProjectId
        JOIN core.Partner pt ON pt.Id = c.PartnerId
        """;

    private const string Select = """
        SELECT g.Id, g.ContractId, c.ContractNo, c.ContractName, c.ContractType, c.Direction, c.Status AS ContractStatus, c.ProjectId, p.ProjectCode,
               p.ProjectName, c.PartnerId, pt.PartnerName, g.GuaranteeType, g.IssuingBank, g.GuaranteeNo, g.Amount, g.IssueDate, g.ExpiryDate, g.Status,
               DATEDIFF(day, @today, g.ExpiryDate) AS DaysToExpiry,
               (SELECT COUNT(*) FROM ctr.GuaranteeExtension x WHERE x.GuaranteeId = g.Id) AS ExtensionCount, g.StatusDate, g.StatusNote
        """;

    private const string Base = $"""
        g.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND p.IsDeleted = 0 AND {ScopeSql.ProjectPredicate}
        """;

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["expiryDate"] = "g.ExpiryDate", ["amount"] = "g.Amount", ["issueDate"] = "g.IssueDate", ["contractNo"] = "c.ContractNo",
        ["partnerName"] = "pt.PartnerName", ["status"] = "g.Status", ["guaranteeNo"] = "g.GuaranteeNo",
    };

    public async Task<PagedResult<GuaranteeListItem>> ListAsync(long tenantId, long companyId, GuaranteeQuery q, DateOnly today, int warnDays, ProjectScope scope, long userId)
    {
        var where = $"""
            {Base}
            AND (@projectId IS NULL OR c.ProjectId = @projectId) AND (@partnerId IS NULL OR c.PartnerId = @partnerId)
            AND (@contractId IS NULL OR g.ContractId = @contractId) AND (@direction IS NULL OR c.Direction = @direction)
            AND (@type IS NULL OR g.GuaranteeType = @type) AND (@status IS NULL OR g.Status = @status)
            AND (@attention = 0 OR (g.Status = N'ACTIVE' AND g.ExpiryDate <= DATEADD(day, @warnDays, @today)))
            AND (@search IS NULL OR g.GuaranteeNo LIKE @search OR g.IssuingBank LIKE @search OR c.ContractNo LIKE @search OR c.ContractName LIKE @search
                 OR pt.PartnerName LIKE @search OR p.ProjectCode LIKE @search)
            """;
        var prm = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, today, warnDays, projectId = q.ProjectId, partnerId = q.PartnerId, contractId = q.ContractId, direction = q.Direction,
            type = q.GuaranteeType, status = q.Status, attention = q.Attention, search = Like(q.Search), q.Offset, q.PageSize,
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

    public Task<GuaranteeSummary> SummaryAsync(long tenantId, long companyId, DateOnly today, int warnDays, ProjectScope scope, long userId) =>
        FirstAsync<GuaranteeSummary>($"""
            SELECT COUNT(*) AS ActiveCount,
                   ISNULL(SUM(CASE WHEN c.Direction = N'REVENUE' THEN g.Amount END), 0) AS IssuedAmount,
                   ISNULL(SUM(CASE WHEN c.Direction = N'COST' THEN g.Amount END), 0) AS ReceivedAmount,
                   ISNULL(SUM(CASE WHEN g.ExpiryDate >= @today AND g.ExpiryDate <= DATEADD(day, @warnDays, @today) THEN 1 END), 0) AS ExpiringCount,
                   ISNULL(SUM(CASE WHEN g.ExpiryDate < @today THEN 1 END), 0) AS OverdueCount
            {From} WHERE {Base} AND g.Status = N'ACTIVE'
            """, ScopeSql.Params(scope, userId, new { tenantId, companyId, today, warnDays }))!;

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
            SELECT g.Id, g.TenantId, c.CompanyId, g.ContractId, c.ProjectId, c.Status AS ContractStatus, g.Status, g.IssueDate, g.ExpiryDate, g.Amount
            FROM ctr.Guarantee g {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} JOIN ctr.Contract c ON c.Id = g.ContractId
            WHERE g.TenantId = @tenantId AND c.CompanyId = @companyId AND g.Id = @id AND c.IsDeleted = 0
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
            SELECT TOP 500 g.Id, g.TenantId, g.ContractId, c.ContractNo, c.Direction, pt.PartnerName, g.GuaranteeType, g.GuaranteeNo, g.IssuingBank, g.Amount,
                   g.ExpiryDate, g.LastReminderStage, c.OwnerUserId, c.CreatedBy AS ContractCreatedBy, g.CreatedBy AS GuaranteeCreatedBy
            FROM ctr.Guarantee g JOIN ctr.Contract c ON c.Id = g.ContractId JOIN core.Partner pt ON pt.Id = c.PartnerId
            WHERE g.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND g.Status = N'ACTIVE' AND g.ExpiryDate <= @until
              AND ISNULL(g.LastReminderStage, N'') <> N'EXPIRED'
            ORDER BY g.ExpiryDate, g.Id
            """, new { tenantId, companyId, until })).ToList();

    public Task MarkRemindedAsync(long id, string stage, DateOnly today) =>
        ExecAsync("UPDATE ctr.Guarantee SET LastReminderStage = @stage, RemindedOn = @today WHERE Id = @id", new { id, stage, today });
}
