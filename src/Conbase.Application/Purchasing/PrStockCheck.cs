using Conbase.Application.Abstractions;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Purchasing;

// ------------------------------------------------------------------ stock check before buying (no migration)
/// <summary>Stock of a material in one warehouse (base unit).</summary>
public sealed record StockAtWarehouse(long WarehouseId, string WarehouseCode, string WarehouseName, string WarehouseType, long? ProjectId, string? ProjectCode,
    long MaterialId, decimal Quantity);

/// <summary>
/// What already covers a material for a project before buying more (all in the material's base unit, the unit of request lines):
/// SiteStock = on hand in the project's warehouses; OtherStock = on hand in the company's other warehouses (central, branch, other projects);
/// OnOrder = still to be delivered on the project's live purchase orders (drafts included); Requested = on the project's other submitted or approved
/// requests and not yet put on an order. Warehouses lists the stock place by place (only for users who may view stock).
/// </summary>
public sealed record PrStockCheckItem(long MaterialId, string MaterialCode, string MaterialName, string UomCode, decimal SiteStock, decimal OtherStock,
    decimal OnOrder, decimal Requested)
{
    public IReadOnlyList<StockAtWarehouse>? Warehouses { get; init; }
    public decimal Covered => SiteStock + OnOrder + Requested;
}

public sealed record PrStockCheck(long ProjectId, bool CanViewWarehouses, IReadOnlyList<PrStockCheckItem> Items);

public sealed class PrStockCheckQuery
{
    public long ProjectId { get; set; }
    public long[]? MaterialIds { get; set; }
    /// <summary>The request being edited / approved: its own lines are not counted as "requested elsewhere".</summary>
    public long? ExcludePrId { get; set; }
}

public interface IPrStockCheckRepository
{
    Task<IReadOnlyList<PrStockCheckItem>> TotalsAsync(long tenantId, long companyId, long projectId, IReadOnlyList<long> materialIds, long? excludePrId);
    Task<IReadOnlyList<StockAtWarehouse>> WarehousesAsync(long tenantId, long companyId, IReadOnlyList<long> materialIds);
}

/// <summary>
/// Shows, while a material request is written and approved, what the company already has or has coming for each material. Informative only: it never
/// blocks a request (stock elsewhere may be reserved, far away or of another grade); the requester and the approver decide.
/// </summary>
public sealed class PrStockCheckService(IPrStockCheckRepository repo, IPurchaseRequestRepository requests, ICurrentUser me, IAuthorizationService authz)
{
    public const int MaxMaterials = 200;

    public async Task<PrStockCheck> CheckAsync(PrStockCheckQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestView);
        if (q.ProjectId <= 0) throw ValidationException.For("projectId", "Chọn dự án.");
        await authz.EnsureProjectAccessAsync(q.ProjectId, Permissions.Purchase.RequestView);
        var ids = (q.MaterialIds ?? []).Where(x => x > 0).Distinct().ToList();
        if (ids.Count > MaxMaterials) throw ValidationException.For("materialIds", $"Tối đa {MaxMaterials} vật tư.");
        if (q.ExcludePrId is { } prId)
        {
            var pr = await requests.GetHeadAsync(me.TenantId, me.CompanyId, prId);
            if (pr is null || pr.ProjectId != q.ProjectId) throw ValidationException.For("excludePrId", "Phiếu yêu cầu không thuộc dự án.");
        }
        var canView = await authz.HasPermissionAsync(Permissions.Inventory.StockView);
        if (ids.Count == 0) return new PrStockCheck(q.ProjectId, canView, []);
        var items = await repo.TotalsAsync(me.TenantId, me.CompanyId, q.ProjectId, ids, q.ExcludePrId);
        if (canView)
        {
            var byMaterial = (await repo.WarehousesAsync(me.TenantId, me.CompanyId, ids)).ToLookup(w => w.MaterialId);
            items = items.Select(i => i with
            {
                Warehouses = byMaterial[i.MaterialId].OrderByDescending(w => w.ProjectId == q.ProjectId).ThenByDescending(w => w.Quantity).Take(10).ToList(),
            }).ToList();
        }
        return new PrStockCheck(q.ProjectId, canView, items);
    }

    /// <summary>The check for the lines of a saved request (detail and approval screens).</summary>
    public async Task<PrStockCheck> CheckRequestAsync(long prId)
    {
        await authz.EnsurePermissionAsync(Permissions.Purchase.RequestView);
        var pr = await requests.GetHeadAsync(me.TenantId, me.CompanyId, prId) ?? throw new NotFoundException("Phiếu yêu cầu vật tư", prId);
        var detail = (await requests.GetAsync(me.TenantId, pr.Id))!;
        return await CheckAsync(new PrStockCheckQuery
        {
            ProjectId = pr.ProjectId, MaterialIds = detail.Lines.Select(l => l.MaterialId).ToArray(), ExcludePrId = pr.Id,
        });
    }
}
