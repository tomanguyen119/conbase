using Conbase.Application.Admin;
using Conbase.Application.Auth;
using Conbase.Application.Dashboard;
using Conbase.Application.Estimates;
using Conbase.Application.Sales;
using Conbase.Application.Materials;
using Conbase.Application.Rfqs;
using Conbase.Application.Vendors;
using Conbase.Application.Documents;
using Conbase.Application.Notifications;
using Conbase.Application.Partners;
using Conbase.Application.Projects;
using Conbase.Application.Purchasing;
using Conbase.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddConbaseApplication(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<AdminService>();
        services.AddScoped<PartnerService>();
        services.AddScoped<WorkflowService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<ProjectService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<NotificationQueryService>();
        services.AddScoped<MaterialService>();
        services.AddScoped<VendorService>();
        services.AddScoped<PortalContext>();
        services.AddScoped<VendorPortalService>();
        services.AddScoped<RfqService>();
        services.AddScoped<PortalRfqService>();
        services.AddScoped<IWorkflowDocumentHandler, ProjectActivationHandler>();
        services.AddScoped<IWorkflowDocumentHandler, QuoteAwardHandler>();
        services.AddScoped<CrmService>();
        services.AddScoped<TenderService>();
        services.AddScoped<EstimateService>();
        services.AddScoped<IWorkflowDocumentHandler, TenderPriceHandler>();
        services.AddScoped<LedgerService>();
        services.AddScoped<LedgerPoster>();
        services.AddScoped<PurchaseRequestService>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<PortalPoService>();
        services.AddScoped<IWorkflowDocumentHandler, PurchaseRequestHandler>();
        services.AddScoped<IWorkflowDocumentHandler, PurchaseOrderHandler>();
        services.AddScoped<Contracts.ContractService>();
        services.AddScoped<IWorkflowDocumentHandler, Contracts.ContractHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Contracts.VariationHandler>();
        services.AddScoped<Subcontracts.WorkPackageService>();
        services.AddScoped<Inventory.InventoryService>();
        services.AddScoped<Construction.ConstructionService>();
        services.AddScoped<Equipment.EquipmentService>();
        services.AddScoped<Documents.PortalFileService>();
        services.AddScoped<Finance.FinanceAccess>();
        services.AddScoped<Finance.AcceptanceService>();
        services.AddScoped<Finance.ClaimService>();
        services.AddScoped<Finance.SettlementService>();
        services.AddScoped<Finance.DebtService>();
        services.AddScoped<Finance.BankService>();
        services.AddScoped<Finance.PaymentPlanService>();
        services.AddScoped<Finance.PaymentOrderService>();
        services.AddScoped<Finance.BudgetService>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.AcceptanceHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.ClaimHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.SettlementHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.PaymentPlanHandler>();
        services.AddScoped<IWorkflowDocumentHandler, Finance.BudgetHandler>();
        services.AddScoped<Analytics.AnalyticsService>();
        services.AddScoped<Analytics.ReportService>();
        services.AddScoped<Analytics.BoardService>();
        services.AddScoped<Ai.AiAdminService>();
        services.AddScoped<Ai.AiToolbox>();
        services.AddScoped<Ai.AiAssistantService>();
        services.AddScoped<Integrations.HrOnlineService>();
        return services;
    }
}
