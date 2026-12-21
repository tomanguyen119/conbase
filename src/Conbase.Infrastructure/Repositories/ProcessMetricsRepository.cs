using Conbase.Application.Abstractions;
using Conbase.Application.Finance;
using Conbase.Application.Processes;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Services;

namespace Conbase.Infrastructure.Repositories;

/// <summary>
/// Counts of the documents of each process step (Business Process Center). Every query is a fixed SQL text chosen by the step key of the static catalog –
/// nothing from the request is ever put into SQL. Each mirrors the FROM / WHERE of the step's list endpoint (same joins that can drop or repeat rows, same
/// tenant / company / soft-delete filter, same data-scope predicate), so a count equals the total of that list filtered by the same status. Tenant and
/// company always come from the signed-in identity.
/// Parameters: @tenantId, @companyId, @projectId (NULL = all projects), @includeTender, and the ScopeSql parameters of the step permission's scope.
/// </summary>
public sealed class ProcessMetricsRepository(IDbSession db) : RepositoryBase(db), IProcessMetricsRepository
{
    private const string Scope = ScopeSql.ProjectPredicate;
    /// <summary>Stock documents / counts: a company warehouse (no project) is visible to anyone with the permission, as in InventoryRepository.</summary>
    private static readonly string WarehouseScope = $"(w.ProjectId IS NULL OR {Scope})";
    /// <summary>Documents with an optional project (payables, expense requests): company-level rows need a company scope, as in FinanceRepositories.</summary>
    private static string OptionalProject(string alias) =>
        $"(({alias}.ProjectId IS NULL AND (@ScopeAll = 1 OR {alias}.CompanyId IN @ScopeCompanyIds)) OR ({alias}.ProjectId IS NOT NULL AND {Scope}))";

    private static string Count(string status, string from, string where) =>
        $"SELECT {status} AS Status, COUNT_BIG(*) AS Total {from} WHERE {where} GROUP BY {status}";

    private static string ProjectOps(string table, string extraJoin = "") => Count("x.Status", $"""
        FROM {table} x JOIN prj.Project p ON p.Id = x.ProjectId {extraJoin}
        """, $"""
        x.TenantId = @tenantId AND p.TenantId = @tenantId AND p.CompanyId = @companyId AND x.IsDeleted = 0 AND p.IsDeleted = 0
        AND (@projectId IS NULL OR x.ProjectId = @projectId) AND {Scope}
        """);

    private static string StockDocs(string docType) => Count("d.Status", """
        FROM inv.StockDocument d JOIN inv.Warehouse w ON w.Id = d.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId
        """, $"""
        d.TenantId = @tenantId AND d.CompanyId = @companyId AND d.IsDeleted = 0 AND {WarehouseScope}
        AND (@projectId IS NULL OR d.ProjectId = @projectId) AND d.DocType = N'{docType}'
        """);

    private static string Requests(string requestType) => Count("r.Status", """
        FROM pur.PurchaseRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.AppUser u ON u.Id = r.RequestedBy
        """, $"""
        r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
        AND (@projectId IS NULL OR r.ProjectId = @projectId) AND r.RequestType = N'{requestType}' AND {Scope}
        """);

    private static readonly IReadOnlyDictionary<string, string> Sql = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // ---- CRM / tender (company-wide lists, no data scope)
        ["sales.opportunity"] = Count("o.Stage", """
            FROM crm.Opportunity o JOIN core.Partner c ON c.Id = o.CustomerPartnerId JOIN core.AppUser u ON u.Id = o.OwnerUserId
            """, "o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0"),
        ["sales.tender"] = Count("t.Status", """
            FROM tnd.TenderPackage t JOIN core.Partner i ON i.Id = t.InvestorPartnerId JOIN core.AppUser u ON u.Id = t.OwnerUserId
            """, "t.TenantId = @tenantId AND t.CompanyId = @companyId AND t.IsDeleted = 0"),

        // ---- contracts
        ["contract.contract"] = Count("c.Status", """
            FROM ctr.Contract c JOIN prj.Project p ON p.Id = c.ProjectId JOIN core.Partner pt ON pt.Id = c.PartnerId JOIN core.Currency cu ON cu.Id = c.CurrencyId
            """, $"""
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR c.ProjectId = @projectId) AND {Scope}
            """),
        ["contract.variation"] = Count("v.Status", """
            FROM ctr.Variation v JOIN ctr.Contract c ON c.Id = v.ContractId JOIN prj.Project p ON p.Id = c.ProjectId
            """, $"""
            v.TenantId = @tenantId AND v.CompanyId = @companyId AND v.IsDeleted = 0 AND c.TenantId = @tenantId AND c.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR c.ProjectId = @projectId) AND {Scope}
            """),

        // ---- estimate / budget
        ["budget.boq"] = Count("b.Status", """
            FROM est.Boq b JOIN core.Currency cu ON cu.Id = b.CurrencyId LEFT JOIN prj.Project p ON p.Id = b.ProjectId
            """, $"""
            b.TenantId = @tenantId AND b.CompanyId = @companyId AND b.IsDeleted = 0 AND (@projectId IS NULL OR b.ProjectId = @projectId)
            AND ((b.ProjectId IS NOT NULL AND {Scope}) OR (b.TenderPackageId IS NOT NULL AND @includeTender = 1))
            """),
        ["budget.budget"] = Count("b.Status", "FROM fin.Budget b JOIN prj.Project p ON p.Id = b.ProjectId", $"""
            b.TenantId = @tenantId AND p.TenantId = @tenantId AND p.CompanyId = @companyId AND b.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR b.ProjectId = @projectId) AND {Scope}
            """),

        // ---- procurement
        ["proc.pr"] = Requests("PURCHASE"),
        ["inv.issue-request"] = Requests("STOCK_ISSUE"),
        ["proc.rfq"] = Count("r.Status", "FROM pur.Rfq r JOIN prj.Project p ON p.Id = r.ProjectId JOIN core.Currency cu ON cu.Id = r.CurrencyId", $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND {Scope}
            """),
        ["proc.award"] = Count("a.Status", "FROM pur.RfqAward a JOIN pur.Rfq r ON r.Id = a.RfqId JOIN prj.Project p ON p.Id = r.ProjectId", $"""
            a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0 AND r.TenantId = @tenantId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND {Scope}
            """),
        ["proc.po"] = Count("po.Status", """
            FROM pur.PurchaseOrder po JOIN prj.Project p ON p.Id = po.ProjectId JOIN core.Partner sp ON sp.Id = po.SupplierPartnerId
            JOIN core.Currency cu ON cu.Id = po.CurrencyId
            """, $"""
            po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR po.ProjectId = @projectId) AND {Scope}
            """),
        ["proc.delivery"] = Count("d.Status", "FROM pur.Delivery d JOIN pur.PurchaseOrder po ON po.Id = d.PoId JOIN prj.Project p ON p.Id = po.ProjectId", $"""
            d.TenantId = @tenantId AND po.TenantId = @tenantId AND po.CompanyId = @companyId AND po.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR po.ProjectId = @projectId) AND {Scope}
            """),
        ["proc.receipt"] = StockDocs("RECEIPT"),
        ["proc.invoice"] = Count("i.Status", """
            FROM fin.ApInvoice i JOIN core.Partner pt ON pt.Id = i.PartnerId JOIN prj.Project p ON p.Id = i.ProjectId
            LEFT JOIN fin.Payable py ON py.ApInvoiceId = i.Id AND py.IsDeleted = 0
            """, $"""
            i.TenantId = @tenantId AND i.CompanyId = @companyId AND i.IsDeleted = 0
            AND (@projectId IS NULL OR i.ProjectId = @projectId) AND {Scope}
            """),
        ["proc.payment-request"] = Count("r.Status", """
            FROM fin.SupplierPaymentRequest r JOIN prj.Project p ON p.Id = r.ProjectId JOIN pur.PurchaseOrder po ON po.Id = r.PoId
            JOIN core.Partner pt ON pt.Id = r.PartnerId
            """, $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR r.ProjectId = @projectId) AND {Scope}
            """),
        // payment orders: company-level list (permission only, no project scope), as FinanceRepositories.ListOrdersAsync
        ["proc.payment"] = Count("o.Status", """
            FROM pay.PaymentOrder o JOIN pay.PaymentPlanLine l ON l.Id = o.PlanLineId JOIN pay.PaymentPlan pl ON pl.Id = l.PlanId
            JOIN fin.Payable py ON py.Id = o.PayableId JOIN core.Partner pt ON pt.Id = o.PartnerId JOIN pay.BankAccount b ON b.Id = o.BankAccountId
            LEFT JOIN pay.PaymentVoucher v ON v.PaymentOrderId = o.Id AND v.IsDeleted = 0 AND v.Status <> N'CANCELLED'
            """, "o.TenantId = @tenantId AND o.CompanyId = @companyId AND o.IsDeleted = 0 AND (@projectId IS NULL OR py.ProjectId = @projectId)"),

        // ---- inventory
        ["inv.issue"] = StockDocs("ISSUE"),
        ["inv.transfer"] = StockDocs("TRANSFER_OUT"),
        ["inv.count"] = Count("c.Status", "FROM inv.StockCount c JOIN inv.Warehouse w ON w.Id = c.WarehouseId LEFT JOIN prj.Project p ON p.Id = w.ProjectId", $"""
            c.TenantId = @tenantId AND c.CompanyId = @companyId AND c.IsDeleted = 0 AND {WarehouseScope} AND (@projectId IS NULL OR w.ProjectId = @projectId)
            """),

        // ---- construction (lists are per project; across projects the project-view scope applies)
        ["ops.diary"] = ProjectOps("ops.SiteDiary"),
        ["ops.progress"] = ProjectOps("ops.ProgressEntry", "JOIN prj.WbsItem wi ON wi.Id = x.WbsItemId"),
        ["ops.inspection"] = ProjectOps("ops.QualityInspection"),
        ["ops.ncr"] = ProjectOps("ops.NonConformance"),

        // ---- acceptance
        ["acp.acceptance"] = Count("a.Status", "FROM acp.Acceptance a JOIN prj.Project p ON p.Id = a.ProjectId", $"""
            a.TenantId = @tenantId AND a.CompanyId = @companyId AND a.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR a.ProjectId = @projectId) AND {Scope}
            """),
        ["acp.claim"] = Count("pc.Status", """
            FROM acp.PaymentClaim pc JOIN prj.Project p ON p.Id = pc.ProjectId JOIN ctr.Contract c ON c.Id = pc.ContractId JOIN core.Partner pt ON pt.Id = c.PartnerId
            """, $"""
            pc.TenantId = @tenantId AND pc.CompanyId = @companyId AND pc.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR pc.ProjectId = @projectId) AND {Scope}
            """),
        ["acp.ar-invoice"] = Count("i.Status", ArInvoiceRepository.From, ArInvoiceRepository.Where(false)),
        ["acp.final-settlement"] = Count("s.Status", "FROM acp.FinalSettlement s JOIN ctr.Contract c ON c.Id = s.ContractId JOIN prj.Project p ON p.Id = c.ProjectId", $"""
            s.TenantId = @tenantId AND s.CompanyId = @companyId AND s.IsDeleted = 0 AND c.TenantId = @tenantId AND c.IsDeleted = 0 AND p.IsDeleted = 0
            AND (@projectId IS NULL OR c.ProjectId = @projectId) AND {Scope}
            """),

        // ---- cash
        ["cash.expense"] = Count("r.Status", "FROM fin.ExpenseRequest r JOIN core.Partner pt ON pt.Id = r.PartnerId LEFT JOIN prj.Project p ON p.Id = r.ProjectId", $"""
            r.TenantId = @tenantId AND r.CompanyId = @companyId AND r.IsDeleted = 0 AND (@projectId IS NULL OR r.ProjectId = @projectId) AND {OptionalProject("r")}
            """),
        ["cash.payable"] = Count("x.Status", "FROM fin.Payable x JOIN core.Partner pt ON pt.Id = x.PartnerId LEFT JOIN prj.Project p ON p.Id = x.ProjectId", $"""
            x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND (@projectId IS NULL OR x.ProjectId = @projectId) AND {OptionalProject("x")}
            """),
        ["cash.plan"] = Count("pl.Status", "FROM pay.PaymentPlan pl", "pl.TenantId = @tenantId AND pl.CompanyId = @companyId AND pl.IsDeleted = 0"),
        ["cash.receivable"] = Count("x.Status", "FROM fin.Receivable x JOIN core.Partner pt ON pt.Id = x.PartnerId JOIN prj.Project p ON p.Id = x.ProjectId", $"""
            x.TenantId = @tenantId AND x.CompanyId = @companyId AND x.IsDeleted = 0 AND (@projectId IS NULL OR x.ProjectId = @projectId) AND {Scope}
            """),
        ["cash.receipt-voucher"] = Count("v.Status", ReceiptVoucherRepository.From, ReceiptVoucherRepository.Where(false)),

        // ---- accounting (company-level)
        ["acc.journal"] = Count("e.Kind", "FROM gl.JournalEntry e", "e.TenantId = @tenantId AND e.CompanyId = @companyId"),
        ["acc.tax-return"] = Count("r.Status", "FROM gl.TaxReturn r", "r.TenantId = @tenantId AND r.CompanyId = @companyId"),
    };

    /// <summary>Step keys that have a count query (a test checks it equals the supported steps of the catalog).</summary>
    public static IReadOnlyCollection<string> CountedSteps => Sql.Keys.ToList();

    /// <summary>The SQL texts (for the SQL Server 2014 compatibility test).</summary>
    public static IReadOnlyCollection<string> AllSql => Sql.Values.ToList();

    public bool HasCount(string stepKey) => Sql.ContainsKey(stepKey);

    public async Task<IReadOnlyList<StatusCountRow>> CountAsync(string stepKey, long tenantId, long companyId, long? projectId, ProjectScope scope, long userId,
        bool includeTender)
    {
        if (!Sql.TryGetValue(stepKey, out var sql)) return [];
        object p = stepKey switch
        {
            "acp.ar-invoice" => ArInvoiceRepository.Params(tenantId, companyId, new ArInvoiceQuery { ProjectId = projectId }, scope, userId),
            "cash.receipt-voucher" => ReceiptVoucherRepository.Params(tenantId, companyId, new ReceiptVoucherQuery { ProjectId = projectId }, scope, userId),
            _ => ScopeSql.Params(scope, userId, new { tenantId, companyId, projectId, includeTender }),
        };
        return (await QueryAsync<StatusCountRow>(sql, p)).ToList();
    }

    public async Task<IReadOnlyList<string>> RolesWithAsync(long tenantId, IReadOnlyCollection<string> permissions) =>
        (await QueryAsync<string>("""
            SELECT r.RoleName FROM core.Role r
            WHERE r.TenantId = @tenantId AND r.IsDeleted = 0
              AND EXISTS (SELECT 1 FROM core.RolePermission rp JOIN core.Permission p ON p.Id = rp.PermissionId
                          WHERE rp.RoleId = r.Id AND p.PermissionCode IN @permissions)
            ORDER BY r.RoleName
            """, new { tenantId, permissions })).ToList();

    public async Task<bool> ProjectExistsAsync(long tenantId, long companyId, long projectId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM prj.Project WHERE Id = @projectId AND TenantId = @tenantId AND CompanyId = @companyId AND IsDeleted = 0",
            new { tenantId, companyId, projectId }) > 0;
}
