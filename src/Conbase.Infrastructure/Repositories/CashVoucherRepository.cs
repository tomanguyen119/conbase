using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Domain;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class CashVoucherRepository(IDbSession db) : RepositoryBase(db), ICashVoucherRepository
{
    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["voucherNo"] = "v.VoucherNo", ["voucherDate"] = "v.VoucherDate", ["amount"] = "v.Amount", ["category"] = "v.Category", ["status"] = "v.Status",
    };

    private const string From = """
        FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId LEFT JOIN pay.BankAccount tb ON tb.Id = v.TargetAccountId
        LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId
        """;

    private static string Where(bool withStatus) => $"""
        v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0
        AND (@direction IS NULL OR v.Direction = @direction) AND (@category IS NULL OR v.Category = @category)
        AND (@bankAccountId IS NULL OR v.BankAccountId = @bankAccountId OR v.TargetAccountId = @bankAccountId)
        AND (@from IS NULL OR v.VoucherDate >= @from) AND (@to IS NULL OR v.VoucherDate <= @to)
        {(withStatus ? "AND (@status IS NULL OR v.Status = @status)" : "")}
        AND (@search IS NULL OR v.VoucherNo LIKE @search OR v.Reference LIKE @search OR v.Description LIKE @search OR v.PersonName LIKE @search
             OR pt.PartnerName LIKE @search)
        """;

    private static object Params(long tenantId, long companyId, CashVoucherQuery q) => new
    {
        tenantId, companyId, direction = q.Direction, category = q.Category, bankAccountId = q.BankAccountId, from = q.From, to = q.To, status = q.Status,
        search = Like(q.Search), q.Offset, q.PageSize,
    };

    public async Task<PagedResult<CashVoucherListItem>> ListAsync(long tenantId, long companyId, CashVoucherQuery q)
    {
        var p = Params(tenantId, companyId, q);
        var where = Where(true);
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {From} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "v.VoucherDate DESC" : q.ResolveSort(Sorts, "v.Id");
        var items = await QueryAsync<CashVoucherListItem>($"""
            SELECT v.Id, v.VoucherNo, v.VoucherDate, v.Direction, v.Category, v.BankAccountId, b.AccountCode AS BankAccountCode, v.TargetAccountId,
                   tb.AccountCode AS TargetAccountCode, v.Amount, v.PartnerId, pt.PartnerName, v.PersonName, v.Reference, v.Description, v.Status,
                   v.TargetAmount
            {From} WHERE {where} ORDER BY {order}, v.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<CashVoucherListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public async Task<CashVoucherSummary> SummaryAsync(long tenantId, long companyId, CashVoucherQuery q) =>
        (await FirstAsync<CashVoucherSummary>($"""
            SELECT ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'IN' THEN 1 ELSE 0 END), 0) AS InCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'IN' THEN v.Amount ELSE 0 END), 0) AS InAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'OUT' AND v.Category <> N'TRANSFER' THEN 1 ELSE 0 END), 0) AS OutCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Direction = N'OUT' AND v.Category <> N'TRANSFER' THEN v.Amount ELSE 0 END), 0) AS OutAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Category = N'TRANSFER' THEN 1 ELSE 0 END), 0) AS TransferCount,
                   ISNULL(SUM(CASE WHEN v.Status = N'POSTED' AND v.Category = N'TRANSFER' THEN v.Amount ELSE 0 END), 0) AS TransferAmount,
                   ISNULL(SUM(CASE WHEN v.Status = N'CANCELLED' THEN 1 ELSE 0 END), 0) AS Cancelled
            {From} WHERE {Where(false)}
            """, Params(tenantId, companyId, q)))!;

    public Task<CashVoucherRow?> RowAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<CashVoucherRow?>($"""
            SELECT v.Id, v.CompanyId, v.VoucherNo, v.Direction, v.Category, v.BankAccountId, v.TargetAccountId, v.VoucherDate, v.Amount, v.Status
            FROM pay.CashVoucher v {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0
            """, new { tenantId, id });

    public async Task<CashVoucherDetail?> GetAsync(long tenantId, long id)
    {
        using var g = await MultiAsync("""
            SELECT v.Id, v.VoucherNo, v.VoucherDate, v.Direction, v.Category, v.BankAccountId, b.AccountCode AS BankAccountCode, b.BankName,
                   b.AccountNo AS BankAccountNo, b.AccountType, v.TargetAccountId, tb.AccountCode AS TargetAccountCode, tb.BankName AS TargetBankName,
                   tb.AccountType AS TargetAccountType, v.Amount, v.PartnerId, pt.PartnerName, pt.TaxCode AS PartnerTaxCode, pt.Address AS PartnerAddress,
                   v.PersonName, v.Reference, v.Description, v.OriginalDocs, v.Status, v.CancelReason, v.CancelledAt, cu.FullName AS CancelledByName,
                   v.CreatedAt, u.FullName AS CreatedByName, co.CompanyName, co.TaxCode AS CompanyTaxCode, co.Address AS CompanyAddress,
                   cur.CurrencyCode, v.TargetAmount, tcur.CurrencyCode AS TargetCurrencyCode
            FROM pay.CashVoucher v JOIN pay.BankAccount b ON b.Id = v.BankAccountId LEFT JOIN pay.BankAccount tb ON tb.Id = v.TargetAccountId
            JOIN core.Currency cur ON cur.Id = b.CurrencyId LEFT JOIN core.Currency tcur ON tcur.Id = tb.CurrencyId
            LEFT JOIN core.Partner pt ON pt.Id = v.PartnerId JOIN core.Company co ON co.Id = v.CompanyId
            LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy LEFT JOIN core.AppUser cu ON cu.Id = v.CancelledBy
            WHERE v.TenantId = @tenantId AND v.Id = @id AND v.IsDeleted = 0;

            SELECT t.Id, t.BankAccountId, b.AccountCode AS BankAccountCode, t.TxnDate, t.Direction, t.Amount, t.Status, t.IsReconciled
            FROM pay.BankTransaction t JOIN pay.BankAccount b ON b.Id = t.BankAccountId
            WHERE t.CashVoucherId = @id AND t.IsDeleted = 0 ORDER BY t.Id;
            """, new { tenantId, id });
        var d = await g.ReadFirstOrDefaultAsync<CashVoucherDetail>();
        if (d is null) return null;
        return d with { Transactions = (await g.ReadAsync<CashVoucherTxnDto>()).ToList() };
    }

    public Task<long> InsertAsync(long tenantId, long companyId, string no, CashVoucherNew v, long userId) =>
        ScalarAsync<long>("""
            INSERT pay.CashVoucher(TenantId, CompanyId, VoucherNo, Direction, Category, BankAccountId, TargetAccountId, VoucherDate, Amount, PartnerId,
                                   PersonName, Reference, Description, OriginalDocs, Status, CreatedBy, TargetAmount)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @Direction, @Category, @BankAccountId, @TargetAccountId, @VoucherDate, @Amount, @PartnerId, @PersonName,
                    @Reference, @Description, @OriginalDocs, N'POSTED', @userId, @TargetAmount)
            """, new { tenantId, companyId, no, v.Direction, v.Category, v.BankAccountId, v.TargetAccountId, v.VoucherDate, v.Amount, v.PartnerId,
                v.PersonName, v.Reference, v.Description, v.OriginalDocs, userId, v.TargetAmount });

    public async Task<IReadOnlyList<CashVoucherTxnRow>> TransactionsAsync(long voucherId) =>
        (await QueryAsync<CashVoucherTxnRow>("""
            SELECT t.Id, t.BankAccountId, t.Direction, t.Amount, t.Status FROM pay.BankTransaction t WHERE t.CashVoucherId = @voucherId AND t.IsDeleted = 0
            ORDER BY t.Id
            """, new { voucherId })).ToList();

    public async Task<bool> SetCancelledAsync(long id, string reason, long userId) =>
        await ExecAsync("""
            UPDATE pay.CashVoucher SET Status = N'CANCELLED', CancelReason = @reason, CancelledAt = sysutcdatetime(), CancelledBy = @userId,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'POSTED' AND IsDeleted = 0
            """, new { id, reason, userId }) == 1;

    public async Task<IReadOnlyList<CashVoucherAllocationDto>> AllocationsAsync(long voucherId) =>
        (await QueryAsync<CashVoucherAllocationDto>("""
            SELECT a.Id, a.ProjectId, p.ProjectCode, p.ProjectName, a.CostCodeId, c.CostCode, c.CostName, a.Amount, a.Note, a.Ratio
            FROM pay.CashVoucherAllocation a JOIN prj.Project p ON p.Id = a.ProjectId LEFT JOIN est.CostCode c ON c.Id = a.CostCodeId
            WHERE a.VoucherId = @voucherId ORDER BY a.Id
            """, new { voucherId })).ToList();

    public async Task<IReadOnlyList<long>> ReplaceAllocationsAsync(long voucherId, IReadOnlyList<CashVoucherAllocationLine> lines, long userId)
    {
        await ExecAsync("DELETE FROM pay.CashVoucherAllocation WHERE VoucherId = @voucherId", new { voucherId });
        var ids = new List<long>(lines.Count);
        foreach (var l in lines)
            ids.Add(await ScalarAsync<long>("""
                INSERT pay.CashVoucherAllocation(VoucherId, ProjectId, CostCodeId, Amount, Note, Ratio, CreatedBy) OUTPUT inserted.Id
                VALUES (@voucherId, @ProjectId, @CostCodeId, @Amount, @Note, @Ratio, @userId)
                """, new { voucherId, l.ProjectId, l.CostCodeId, l.Amount, l.Note, l.Ratio, userId }));
        return ids;
    }

    public Task SetAllocationBasisAsync(long voucherId, string? basis, DateOnly? from, DateOnly? to) =>
        ExecAsync("UPDATE pay.CashVoucher SET AllocationBasis = @basis, AllocationFrom = @from, AllocationTo = @to WHERE Id = @voucherId",
            new { voucherId, basis, from, to });

    public Task<CashVoucherAllocationBasisRow?> AllocationBasisAsync(long voucherId) =>
        FirstAsync<CashVoucherAllocationBasisRow?>("SELECT AllocationBasis, AllocationFrom, AllocationTo FROM pay.CashVoucher WHERE Id = @voucherId",
            new { voucherId });

    public async Task<IReadOnlyList<AllocationWeightRow>> AllocationWeightsAsync(long tenantId, long companyId, string basis, DateOnly? from,
        DateOnly? to, IReadOnlyList<long>? projectIds, ProjectScope scope, long userId)
    {
        var weight = basis switch
        {
            AllocationBasis.Cost or AllocationBasis.Revenue => """
                ISNULL((SELECT SUM(l.Amount) FROM fin.ProjectLedger l
                        WHERE l.TenantId = p.TenantId AND l.ProjectId = p.Id AND l.Category = @category AND l.Stage = @incurred
                          AND l.SourceType <> @cashVoucher AND l.EntryDate BETWEEN @from AND @to), 0)
                """,
            AllocationBasis.ContractValue => "p.ContractValue",
            _ => "CAST(0 AS decimal(19,4))",
        };
        var dp = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, from, to,
            category = basis == AllocationBasis.Revenue ? Ledger.Revenue : Ledger.Cost,
            incurred = Ledger.Incurred, cashVoucher = Ledger.SourceCashVoucher,
            filter = projectIds is not null, ids = projectIds is { Count: > 0 } ? projectIds : [0L],
            open = new[] { ProjectStatus.Planning, ProjectStatus.Active, ProjectStatus.OnHold, ProjectStatus.Completed },
        });
        return (await QueryAsync<AllocationWeightRow>($"""
            SELECT p.Id AS ProjectId, p.ProjectCode, p.ProjectName, CAST({weight} AS decimal(19,4)) AS Weight
            FROM prj.Project p
            WHERE p.TenantId = @tenantId AND p.CompanyId = @companyId AND p.IsDeleted = 0 AND p.Status IN @open
              AND (@filter = 0 OR p.Id IN @ids)
              AND {ScopeSql.ProjectPredicate}
            ORDER BY p.ProjectCode
            """, dp)).ToList();
    }

    public Task SetEquipmentDisposalAsync(long voucherId, long disposalId) =>
        ExecAsync("UPDATE pay.CashVoucher SET EquipmentDisposalId = @disposalId WHERE Id = @voucherId", new { voucherId, disposalId });

    public Task<long?> EquipmentDisposalIdAsync(long voucherId) =>
        FirstAsync<long?>("SELECT EquipmentDisposalId FROM pay.CashVoucher WHERE Id = @voucherId", new { voucherId });

    public async Task<int> CurrencyDecimalsAsync(string currencyCode) =>
        await FirstAsync<int?>("SELECT CAST(DecimalPlaces AS int) FROM core.Currency WHERE CurrencyCode = @currencyCode", new { currencyCode }) ?? 0;

    public Task LockProjectLaborAsync(long projectId) =>
        ExecAsync("""
            DECLARE @r int;
            EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
            IF @r < 0 THROW 50001, N'Đang ghi chi phí nhân công của dự án, vui lòng thử lại.', 1;
            """, new { res = $"fin:labor:{projectId}" });

    public async Task<IReadOnlyList<LaborOverlapRow>> LaborImportsOverlappingAsync(long tenantId, long projectId, DateOnly from, DateOnly to) =>
        (await QueryAsync<LaborOverlapRow>("""
            SELECT p.ProjectCode, l.HrOnlineBatchRef AS Document, fp.PeriodCode AS Period, l.Amount
            FROM fin.LaborCostImport l JOIN core.FiscalPeriod fp ON fp.Id = l.FiscalPeriodId JOIN prj.Project p ON p.Id = l.ProjectId
            WHERE l.TenantId = @tenantId AND l.ProjectId = @projectId AND fp.StartDate <= @to AND fp.EndDate >= @from
            ORDER BY fp.StartDate, l.Id
            """, new { tenantId, projectId, from, to })).ToList();

    public async Task<IReadOnlyList<LaborOverlapRow>> SalaryAllocationsOverlappingAsync(long tenantId, long projectId, DateOnly periodStart,
        DateOnly periodEnd, DateOnly voucherFrom, DateOnly voucherTo, long? excludeVoucherId = null) =>
        (await QueryAsync<LaborOverlapRow>("""
            SELECT p.ProjectCode, v.VoucherNo AS Document,
                   CASE WHEN v.AllocationFrom IS NOT NULL AND v.AllocationTo IS NOT NULL
                        THEN CONVERT(nvarchar(10), v.AllocationFrom, 103) + N' – ' + CONVERT(nvarchar(10), v.AllocationTo, 103)
                        ELSE CONVERT(nvarchar(10), v.VoucherDate, 103) END AS Period,
                   CAST(SUM(a.Amount) AS decimal(19,4)) AS Amount
            FROM pay.CashVoucherAllocation a JOIN pay.CashVoucher v ON v.Id = a.VoucherId JOIN prj.Project p ON p.Id = a.ProjectId
            WHERE v.TenantId = @tenantId AND a.ProjectId = @projectId AND v.Category = @salary AND v.Status = N'POSTED' AND v.IsDeleted = 0
              AND (@excludeVoucherId IS NULL OR v.Id <> @excludeVoucherId)
              AND ((v.AllocationFrom IS NOT NULL AND v.AllocationTo IS NOT NULL AND v.AllocationFrom <= @periodEnd AND v.AllocationTo >= @periodStart)
                   OR ((v.AllocationFrom IS NULL OR v.AllocationTo IS NULL) AND v.VoucherDate >= @voucherFrom AND v.VoucherDate <= @voucherTo))
            GROUP BY p.ProjectCode, v.VoucherNo, v.AllocationFrom, v.AllocationTo, v.VoucherDate
            ORDER BY v.VoucherDate, v.VoucherNo
            """, new { tenantId, projectId, periodStart, periodEnd, voucherFrom, voucherTo, excludeVoucherId, salary = CashVoucherCategory.Salary })).ToList();
}
