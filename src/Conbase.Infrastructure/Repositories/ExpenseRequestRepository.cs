using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;
using Conbase.Shared;

namespace Conbase.Infrastructure.Repositories;

public sealed class ExpenseRequestRepository(IDbSession db) : RepositoryBase(db), IExpenseRequestRepository
{
    /// <summary>Company-level requests (no project) need company-wide scope; project requests follow the project scope.</summary>
    private const string Scope = $"""
        ((r.ProjectId IS NULL AND (@ScopeAll = 1 OR r.CompanyId IN @ScopeCompanyIds)) OR (r.ProjectId IS NOT NULL AND {ScopeSql.ProjectPredicate}))
        """;

    private const string InvoiceLabel = "CASE WHEN r.InvoiceNo IS NULL THEN NULL WHEN r.InvoiceSeries IS NULL THEN r.InvoiceNo ELSE r.InvoiceSeries + N'/' + r.InvoiceNo END";

    private static readonly Dictionary<string, string> Sorts = new()
    {
        ["requestNo"] = "r.RequestNo", ["requestDate"] = "r.RequestDate", ["expenseDate"] = "r.ExpenseDate", ["status"] = "r.Status",
        ["partnerName"] = "pt.PartnerName", ["totalAmount"] = "r.TotalAmount", ["category"] = "r.Category",
    };

    public async Task<PagedResult<ExpenseRequestListItem>> ListAsync(long tenantId, long companyId, ExpenseRequestQuery q, ProjectScope scope, long userId)
    {
        var where = $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND (@companyOnly = 0 OR r.ProjectId IS NULL)
            AND (@partnerId IS NULL OR r.PartnerId = @partnerId) AND (@status IS NULL OR r.Status = @status) AND (@category IS NULL OR r.Category = @category)
            AND (@search IS NULL OR r.RequestNo LIKE @search OR r.Description LIKE @search OR r.InvoiceNo LIKE @search OR pt.PartnerName LIKE @search)
            AND {Scope}
            """;
        const string from = """
            FROM fin.ExpenseRequest r JOIN core.Partner pt ON pt.Id = r.PartnerId LEFT JOIN prj.Project p ON p.Id = r.ProjectId
            LEFT JOIN core.AppUser cb ON cb.Id = r.CreatedBy
            """;
        var p = ScopeSql.Params(scope, userId, new
        {
            tenantId, companyId, projectId = q.ProjectId, companyOnly = q.CompanyOnly, partnerId = q.PartnerId, status = q.Status, category = q.Category,
            search = Like(q.Search), q.Offset, q.PageSize,
        });
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {from} WHERE {where}", p);
        var order = q.Sort is null || !Sorts.ContainsKey(q.Sort) ? "r.CreatedAt DESC" : q.ResolveSort(Sorts, "r.Id");
        var items = await QueryAsync<ExpenseRequestListItem>($"""
            SELECT r.Id, r.RequestNo, r.Category, r.ProjectId, p.ProjectCode, p.ProjectName, r.PartnerId, pt.PartnerName, r.RequestDate, r.ExpenseDate,
                   {InvoiceLabel} AS InvoiceNo, r.Description, r.SubtotalAmount, r.VatAmount, r.TotalAmount, r.Status, r.CreatedAt, cb.FullName AS CreatedByName
            {from} WHERE {where} ORDER BY {order}, r.Id DESC OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY
            """, p);
        return new PagedResult<ExpenseRequestListItem>(items.ToList(), q.Page, q.PageSize, total);
    }

    public Task<ExpenseHeadRow?> HeadAsync(long tenantId, long id, bool forUpdate = false) =>
        FirstAsync<ExpenseHeadRow?>($"""
            SELECT r.Id, r.CompanyId, r.RequestNo, r.Category, r.ProjectId, r.PartnerId, r.CostCodeId, r.ExpenseDate, r.DueDate, r.InvoiceSeries, r.InvoiceNo,
                   r.Description, r.SubtotalAmount, r.VatAmount, r.TotalAmount, r.Status, r.PayableId, r.CreatedBy
            FROM fin.ExpenseRequest r {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")}
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, id });

    public Task<ExpenseRequestDetail?> GetAsync(long tenantId, long id) =>
        FirstAsync<ExpenseRequestDetail?>($"""
            SELECT r.Id, r.RequestNo, r.Category, r.ProjectId, p.ProjectCode, p.ProjectName, r.PartnerId, pt.PartnerName, pt.TaxCode AS PartnerTaxCode,
                   r.CostCodeId, cc.CostCode, cc.CostName, r.RequestDate, r.ExpenseDate, r.PeriodFrom, r.PeriodTo, r.DueDate, r.InvoiceSeries, r.InvoiceNo,
                   r.InvoiceDate, r.Description, r.SubtotalAmount, r.VatAmount, r.TotalAmount, r.Status, r.WorkflowInstanceId, r.PayableId, py.PayableNo,
                   py.Status AS PayableStatus, py.ScheduledAmount AS PayableScheduled, py.PaidAmount AS PayablePaid, r.ApprovedAt, r.CancelReason,
                   {RowVersionB64("r.RowVersion")} AS RowVersion, r.CreatedAt, r.CreatedBy, cb.FullName AS CreatedByName
            FROM fin.ExpenseRequest r JOIN core.Partner pt ON pt.Id = r.PartnerId LEFT JOIN prj.Project p ON p.Id = r.ProjectId
            LEFT JOIN est.CostCode cc ON cc.Id = r.CostCodeId LEFT JOIN fin.Payable py ON py.Id = r.PayableId LEFT JOIN core.AppUser cb ON cb.Id = r.CreatedBy
            WHERE r.TenantId = @tenantId AND r.Id = @id AND r.IsDeleted = 0
            """, new { tenantId, id });

    public Task<string?> InvoiceInUseAsync(long tenantId, long partnerId, string? series, string no, long? excludeRequestId) =>
        FirstAsync<string?>("""
            SELECT TOP 1 x.Label FROM (
                SELECT N'hóa đơn mua vào đã nhập' AS Label, 1 AS Ord FROM fin.ApInvoice i WITH (UPDLOCK, HOLDLOCK)
                WHERE i.TenantId = @tenantId AND i.PartnerId = @partnerId AND i.InvoiceNo = @no AND ISNULL(i.InvoiceSeries, N'') = ISNULL(@series, N'')
                  AND i.IsDeleted = 0 AND i.Status <> N'CANCELLED'
                UNION ALL
                SELECT N'phiếu chi phí ' + r.RequestNo, 2 FROM fin.ExpenseRequest r WITH (UPDLOCK, HOLDLOCK)
                WHERE r.TenantId = @tenantId AND r.PartnerId = @partnerId AND r.InvoiceNo = @no AND ISNULL(r.InvoiceSeries, N'') = ISNULL(@series, N'')
                  AND r.IsDeleted = 0 AND r.Status NOT IN (N'CANCELLED', N'REJECTED') AND (@excludeRequestId IS NULL OR r.Id <> @excludeRequestId)
            ) x ORDER BY x.Ord
            """, new { tenantId, partnerId, series, no, excludeRequestId });

    public Task<long> InsertAsync(long tenantId, long companyId, string no, CleanExpenseRequest r, long userId) =>
        ScalarAsync<long>("""
            INSERT fin.ExpenseRequest(TenantId, CompanyId, RequestNo, ProjectId, PartnerId, Category, CostCodeId, RequestDate, ExpenseDate, PeriodFrom, PeriodTo,
                                      DueDate, InvoiceSeries, InvoiceNo, InvoiceDate, Description, SubtotalAmount, VatAmount, Status, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@tenantId, @companyId, @no, @ProjectId, @PartnerId, @Category, @CostCodeId, @RequestDate, @ExpenseDate, @PeriodFrom, @PeriodTo, @DueDate,
                    @InvoiceSeries, @InvoiceNo, @InvoiceDate, @Description, @SubtotalAmount, @VatAmount, N'DRAFT', @userId)
            """, new
        {
            tenantId, companyId, no, r.ProjectId, r.PartnerId, r.Category, r.CostCodeId, r.RequestDate, r.ExpenseDate, r.PeriodFrom, r.PeriodTo, r.DueDate,
            r.InvoiceSeries, r.InvoiceNo, r.InvoiceDate, r.Description, r.SubtotalAmount, r.VatAmount, userId,
        });

    public async Task<bool> UpdateAsync(long id, CleanExpenseRequest r, byte[] rowVersion, long userId) =>
        await ExecAsync("""
            UPDATE fin.ExpenseRequest SET PartnerId = @PartnerId, Category = @Category, CostCodeId = @CostCodeId, RequestDate = @RequestDate,
                   ExpenseDate = @ExpenseDate, PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo, DueDate = @DueDate, InvoiceSeries = @InvoiceSeries,
                   InvoiceNo = @InvoiceNo, InvoiceDate = @InvoiceDate, Description = @Description, SubtotalAmount = @SubtotalAmount, VatAmount = @VatAmount,
                   UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND RowVersion = @rowVersion AND Status = N'DRAFT' AND IsDeleted = 0
            """, new
        {
            id, rowVersion, userId, r.PartnerId, r.Category, r.CostCodeId, r.RequestDate, r.ExpenseDate, r.PeriodFrom, r.PeriodTo, r.DueDate, r.InvoiceSeries,
            r.InvoiceNo, r.InvoiceDate, r.Description, r.SubtotalAmount, r.VatAmount,
        }) == 1;

    public async Task<bool> SetStatusAsync(long id, string from, string to, long userId, string? reason = null) =>
        await ExecAsync("""
            UPDATE fin.ExpenseRequest SET Status = @to, CancelReason = COALESCE(@reason, CancelReason), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = @from
            """, new { id, from, to, reason, userId }) == 1;

    public Task SetWorkflowAsync(long id, long instanceId, long userId) =>
        ExecAsync("""
            UPDATE fin.ExpenseRequest SET Status = N'PENDING_APPROVAL', WorkflowInstanceId = @instanceId, UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id
            """, new { id, instanceId, userId });

    public Task SetApprovedAsync(long id, long payableId, long userId) =>
        ExecAsync("""
            UPDATE fin.ExpenseRequest SET Status = N'APPROVED', PayableId = @payableId, ApprovedAt = sysutcdatetime(), UpdatedAt = sysutcdatetime(), UpdatedBy = @userId
            WHERE Id = @id AND Status = N'PENDING_APPROVAL'
            """, new { id, payableId, userId });

    public Task LinkPayableAsync(long payableId, long requestId) =>
        ExecAsync("UPDATE fin.Payable SET ExpenseRequestId = @requestId WHERE Id = @payableId", new { payableId, requestId });

    public async Task<bool> CostCodeUsableAsync(long tenantId, long costCodeId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM est.CostCode WHERE TenantId = @tenantId AND Id = @costCodeId AND IsDeleted = 0 AND IsActive = 1",
            new { tenantId, costCodeId }) > 0;
}
