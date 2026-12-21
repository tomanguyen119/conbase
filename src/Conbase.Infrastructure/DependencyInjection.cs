using Conbase.Application.Abstractions;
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
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Bootstrap;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Jobs;
using Conbase.Infrastructure.Repositories;
using Conbase.Infrastructure.Security;
using Conbase.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddConbaseInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        DapperSetup.Configure();
        T Bind<T>(string section) where T : new()
        {
            var o = new T();
            config.GetSection(section).Bind(o);
            services.AddSingleton(typeof(T), o!);
            return o;
        }

        var dbOptions = Bind<DatabaseOptions>("Database");
        if (string.IsNullOrWhiteSpace(dbOptions.ConnectionString)) throw new InvalidOperationException("Database:ConnectionString is required.");
        // D4-02: Database:CommandTimeoutSeconds was bound but never applied (every Dapper command used the 30 s default). Apply it to all
        // commands that do not set their own timeout; the default value stays 30 s, so nothing changes unless it is configured.
        if (dbOptions.CommandTimeoutSeconds > 0) Dapper.SqlMapper.Settings.CommandTimeout = dbOptions.CommandTimeoutSeconds;
        Bind<JwtOptions>("Jwt");
        Bind<AuthOptions>("Auth");
        Bind<TenancyOptions>("Tenancy");
        Bind<FileStorageOptions>("Storage");
        Bind<SeedOptions>("Seed");
        Bind<SmtpOptions>("Smtp");
        Bind<Conbase.Application.Notifications.PushOptions>("Push"); // Web Push (V095): VAPID keys from configuration only
        Bind<JobOptions>("Jobs");
        Bind<Ai.SecretOptions>("Security");
        Bind<Conbase.Application.Identity.IdentityOptions>("Security:Identity");
        Bind<Conbase.Application.Identity.WebAuthnOptions>("Security:WebAuthn");
        Bind<Conbase.Application.Identity.SecurityDetectionOptions>("Security:Detection");
        var outbound = Bind<Conbase.Application.Security.OutboundOptions>("Security:Outbound");
        Bind<Conbase.Application.AiOs.AiOsOptions>("AiOs");
        Bind<Conbase.Application.Bim.BimOptions>("Bim");
        Bind<Conbase.Application.Analytics.Semantic.StudioDistributionOptions>("Studio");
        Bind<Conbase.Application.Benchmark.BenchmarkOptions>("Benchmark");
        Bind<Integrations.SePayOptions>("Integrations:SePay");
        Bind<Conbase.Application.Security.WatermarkOptions>("Security:Watermark"); // Watermark Service (V090): operator kill switch
        // Export Security Pipeline (V091): signed download links use their own key, derived from the JWT key when not configured
        var exportOptions = Bind<Conbase.Application.Security.ExportSecurityOptions>("Security:Export");
        if (string.IsNullOrWhiteSpace(exportOptions.DownloadTokenKey) && config["Jwt:SigningKey"] is { Length: > 0 } jwtKey)
            exportOptions.DownloadTokenKey = Convert.ToBase64String(System.Security.Cryptography.HMACSHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(jwtKey), System.Text.Encoding.UTF8.GetBytes("conbase:signed-download:v1")));

        services.AddMemoryCache();
        services.AddHttpClient(Ai.LlmClient.HttpClientName, c => { c.Timeout = TimeSpan.FromSeconds(120); c.MaxResponseContentBufferSize = outbound.MaxResponseBytes; })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.Handler(outbound));
        services.AddHttpClient(PushDispatcher.HttpClientName, c => { c.Timeout = TimeSpan.FromSeconds(20); c.MaxResponseContentBufferSize = 64 * 1024; })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.Handler(outbound));
        services.AddSingleton<Conbase.Application.Ai.ISecretProtector, Ai.AesGcmSecretProtector>();
        services.AddScoped<Conbase.Application.Ai.ILlmClient, Ai.LlmClient>();
        services.AddScoped<Conbase.Application.Ai.IAiRepository, AiRepository>();
        services.AddHttpClient(Integrations.HrOnlineClient.HttpClientName, c => { c.Timeout = TimeSpan.FromSeconds(60); c.MaxResponseContentBufferSize = outbound.MaxResponseBytes; })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.Handler(outbound));
        services.AddScoped<Conbase.Application.Integrations.IHrOnlineClient, Integrations.HrOnlineClient>();
        services.AddHttpClient(Integrations.BankApiJsonConnector.HttpClientName, c => { c.Timeout = TimeSpan.FromSeconds(60); c.MaxResponseContentBufferSize = outbound.MaxResponseBytes; })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundGuard.Handler(outbound));
        services.AddScoped<Conbase.Application.Integrations.IHrOnlineRepository, HrOnlineRepository>();
        services.AddScoped<SystemActor>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // Watermark Service (V090): policy repository + format appliers (PDF, XLSX, DOCX, PPTX, PNG/JPG, CSV/IFC sidecars)
        services.AddScoped<Conbase.Application.Security.IWatermarkRepository, WatermarkRepository>();
        services.AddSingleton<Conbase.Application.Security.IWatermarkApplier, Watermarks.WatermarkApplier>();
        services.AddSingleton<MigrationRunner>();
        services.AddSingleton<Security.SecretRotation>();
        services.AddSingleton<Bootstrapper>();

        services.AddScoped<DbSession>();
        services.AddScoped<IDbSession>(sp => sp.GetRequiredService<DbSession>());
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<INumberingService, NumberingService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAuthorizationService, AuthorizationService>();

        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<ITenantSiteRepository, TenantSiteRepository>();
        services.AddScoped<Conbase.Application.Identity.ISecurityRepository, SecurityRepository>();
        services.AddScoped<Conbase.Application.Identity.ISecurityMonitorRepository, SecurityMonitorRepository>();
        services.AddSingleton<Conbase.Application.Identity.ISessionStateCache, MemorySessionStateCache>();
        services.AddSingleton<Conbase.Application.Identity.ISecurityMailer, SmtpSecurityMailer>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        // Đợt 5 – business configuration (core.Setting / core.LookupValue / core.NumberSequence / core.Role) + cached module state
        services.AddScoped<Conbase.Application.BusinessConfig.IBusinessConfigRepository, BusinessConfigRepository>();
        services.AddScoped<Conbase.Application.BusinessConfig.IModuleStateReader, ModuleStateReader>();
        // Đợt 7 – group consolidation (read only) and custom fields
        services.AddScoped<Conbase.Application.Group.IGroupRepository, GroupRepository>();
        services.AddScoped<Conbase.Application.CustomFields.ICustomFieldRepository, CustomFieldRepository>();
        services.AddScoped<Conbase.Application.BusinessConfig.IStatusLabelRepository, StatusLabelRepository>();
        services.AddScoped<IPartnerRepository, PartnerRepository>();
        services.AddScoped<IWorkflowRepository, WorkflowRepository>();
        services.AddScoped<Conbase.Application.Work.IWorkTaskRepository, WorkTaskRepository>();
        services.AddScoped<Conbase.Application.Work.IGanttRepository, GanttRepository>();
        // Work Management phase 5 – AI drafts
        services.AddScoped<Conbase.Application.Work.IWorkAiRepository, WorkAiRepository>();
        // Work Management phase 6 (V089): task ↔ construction record links
        services.AddScoped<Conbase.Application.Work.IWorkLinkRepository, WorkLinkRepository>();
        // Work Management phase 3 (V086): calendar, workload, timesheet
        services.AddScoped<Conbase.Application.Work.IWorkPlanRepository, WorkPlanRepository>();
        services.AddScoped<Conbase.Application.Work.ITimesheetRepository, TimesheetRepository>();
        // Work Management phase 4: task templates + recurring tasks (V087)
        services.AddScoped<Conbase.Application.Work.ITaskTemplateRepository, TaskTemplateRepository>();
        services.AddScoped<Conbase.Application.Work.IWorkCalendarRepository, WorkCalendarRepository>(); // tenant working calendar (V092)
        services.AddScoped<Conbase.Application.Quality.IItpRepository, ItpRepository>(); // D6-05: ITP / hold points (V127)
        services.AddScoped<Conbase.Application.Security.IExportSecurityRepository, ExportSecurityRepository>(); // Export Security Pipeline (V091)
        services.AddScoped<IDocumentRepository, DocumentRepository>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IDashboardRepository, DashboardRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<Conbase.Application.Preferences.IUserPreferenceRepository, UserPreferenceRepository>();
        services.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
        services.AddScoped<PushSubscriptionService>();
        services.AddScoped<IMaterialRepository, MaterialRepository>();
        services.AddScoped<IUomConversionReader, MaterialRepository>();
        services.AddScoped<IVendorRepository, VendorRepository>();
        services.AddScoped<IRfqRepository, RfqRepository>();
        services.AddScoped<ICrmRepository, CrmRepository>();
        services.AddScoped<ITenderRepository, TenderRepository>();
        services.AddScoped<ITenderResultRepository, TenderResultRepository>();
        services.AddScoped<Conbase.Application.Finance.ILiquidationRepository, LiquidationRepository>();
        services.AddScoped<IEstimateRepository, EstimateRepository>();
        services.AddScoped<IBoqSheetRepository, BoqSheetRepository>();
        services.AddScoped<IAnalysisRepository, AnalysisRepository>();
        services.AddScoped<ICalcTemplateRepository, CalcTemplateRepository>();
        services.AddScoped<IEstimateSnapshotRepository, EstimateSnapshotRepository>();
        services.AddScoped<IEstimateFileRepository, EstimateFileRepository>();
        services.AddScoped<ILibraryRepository, LibraryRepository>();
        services.AddScoped<IPriceBuildUpRepository, PriceBuildUpRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IPurchaseRequestRepository, PurchaseRequestRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IPurchaseOrderRepository, PurchaseOrderRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IPurchasePlanRepository, PurchasePlanRepository>();
        services.AddScoped<Conbase.Application.Inventory.IReceiptDiscrepancyRepository, ReceiptDiscrepancyRepository>();
        services.AddScoped<Conbase.Application.Finance.ISupplierPaymentRepository, SupplierPaymentRepository>();
        services.AddScoped<Conbase.Application.Finance.IExpenseRequestRepository, ExpenseRequestRepository>();
        services.AddScoped<Conbase.Application.Finance.IArInvoiceRepository, ArInvoiceRepository>();
        services.AddScoped<Conbase.Application.Finance.IReceiptVoucherRepository, ReceiptVoucherRepository>();
        services.AddScoped<Conbase.Application.Processes.IProcessMetricsRepository, ProcessMetricsRepository>();
        services.AddScoped<Conbase.Application.Processes.IDocumentTraceRepository, DocumentTraceRepository>();
        services.AddScoped<Conbase.Application.Finance.ICashVoucherRepository, CashVoucherRepository>();
        services.AddScoped<Conbase.Application.Abstractions.IIdempotencyRepository, IdempotencyRepository>();
        services.AddScoped<Conbase.Application.Finance.IBankBookRepository, BankBookRepository>();
        services.AddScoped<Conbase.Application.Finance.ICashCountRepository, CashCountRepository>();
        services.AddScoped<Conbase.Application.Finance.ICashCountScheduleRepository, CashCountScheduleRepository>();
        services.AddScoped<Conbase.Application.Finance.IClaimDocumentRepository, ClaimDocumentRepository>();
        services.AddScoped<Conbase.Application.Finance.IReconciliationRepository, ReconciliationRepository>();
        services.AddScoped<Conbase.Application.Finance.IBankStatementRepository, BankStatementRepository>();
        services.AddScoped<Conbase.Application.Finance.IBankConnectionRepository, BankConnectionRepository>();
        services.AddScoped<Conbase.Application.Accounting.IGlRepository, GlRepository>();
        services.AddScoped<Conbase.Application.Accounting.IExchangeRates, ExchangeRates>();
        services.AddScoped<Conbase.Application.Accounting.ITaxReturnRepository, TaxReturnRepository>();
        services.AddScoped<Conbase.Application.Finance.IBankApiConnector, Integrations.BankApiJsonConnector>();
        services.AddScoped<Conbase.Application.Finance.IBankApiConnector, Integrations.SePayConnector>();
        services.AddScoped<Conbase.Application.Purchasing.ILedgerRepository, LedgerRepository>();
        services.AddScoped<Conbase.Application.Contracts.IContractRepository, ContractRepository>();
        services.AddScoped<Conbase.Application.Contracts.IGuaranteeRepository, GuaranteeRepository>();
        services.AddScoped<Conbase.Application.Contracts.IPriceAppendixRepository, PriceAppendixRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IDeliveryRepository, DeliveryRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IPoMatchRepository, PoMatchRepository>();
        services.AddScoped<Conbase.Application.Purchasing.IPrStockCheckRepository, PrStockCheckRepository>();
        services.AddScoped<Conbase.Application.Finance.IApInvoiceLineRepository, ApInvoiceLineRepository>();
        services.AddScoped<Conbase.Application.Subcontracts.IWorkPackageRepository, WorkPackageRepository>();
        services.AddScoped<Conbase.Application.Inventory.IInventoryRepository, InventoryRepository>();
        services.AddScoped<Conbase.Application.Construction.IConstructionRepository, ConstructionRepository>();
        services.AddScoped<Conbase.Application.Construction.ISiteResourceRepository, SiteResourceRepository>();
        services.AddScoped<Conbase.Application.Finance.IContractSiteRepository, ContractSiteRepository>();
        services.AddScoped<Conbase.Application.Work.IWorkOrderRepository, WorkOrderRepository>();
        services.AddScoped<Conbase.Application.Construction.IWbsBuilderRepository, WbsBuilderRepository>();
        services.AddScoped<Conbase.Application.Projects.IProjectLifecycleRepository, ProjectLifecycleRepository>();
        services.AddScoped<Conbase.Application.Finance.ICostAllocationRepository, CostAllocationRepository>();
        services.AddScoped<Conbase.Application.Finance.ICostControlRepository, CostControlRepository>();
        services.AddScoped<Conbase.Application.Finance.ICostSettlementRepository, CostSettlementRepository>();
        services.AddScoped<Conbase.Application.Estimates.IBoqMappingRepository, BoqMappingRepository>();
        services.AddScoped<Conbase.Application.Equipment.IEquipmentRepository, EquipmentRepository>();
        services.AddScoped<Conbase.Application.Equipment.IAssetCountRepository, AssetCountRepository>();
        services.AddScoped<Conbase.Application.Equipment.IDepreciationRepository, DepreciationRepository>();
        services.AddScoped<Conbase.Application.Finance.IAcceptanceRepository, AcceptanceRepository>();
        services.AddScoped<Conbase.Application.Finance.IClaimRepository, ClaimRepository>();
        services.AddScoped<Conbase.Application.Finance.IFinanceRepository, FinanceRepository>();
        services.AddScoped<Conbase.Application.Finance.IPaymentRepository, PaymentRepository>();
        services.AddScoped<Conbase.Application.Finance.IBudgetRepository, BudgetRepository>();
        services.AddScoped<Conbase.Application.Finance.ICostIntelligenceRepository, CostIntelligenceRepository>();
        services.AddScoped<Conbase.Application.Finance.ICashflowRepository, CashflowRepository>();
        services.AddScoped<Conbase.Application.Construction.IFieldIssueRepository, FieldIssueRepository>();
        services.AddScoped<Conbase.Application.Contracts.IContractIntelRepository, ContractIntelRepository>();
        services.AddScoped<Conbase.Application.Tenders.ITenderIntelRepository, TenderIntelRepository>();
        services.AddScoped<Conbase.Application.Tenders.IBidFloorRepository, BidFloorRepository>();
        services.AddScoped<Conbase.Application.Estimates.IInternalEstimateRepository, InternalEstimateRepository>();
        services.AddScoped<Conbase.Application.Estimates.IEstimateReviewRepository, EstimateReviewRepository>();
        services.AddScoped<Conbase.Application.Estimates.IEstimateQsRepository, EstimateQsRepository>();
        services.AddScoped<Conbase.Application.Bim.IBimRepository, BimRepository>();
        services.AddScoped<Conbase.Application.Benchmark.IBenchmarkRepository, BenchmarkRepository>();
        services.AddScoped<Conbase.Application.Carbon.ICarbonRepository, CarbonRepository>();
        services.AddScoped<Conbase.Application.ClientPortal.IClientPortalRepository, ClientPortalRepository>();
        services.AddScoped<Conbase.Application.Intelligence.IIntelligenceRepository, IntelligenceRepository>();
        services.AddScoped<Conbase.Application.AiOs.IAutonomyRepository, AutonomyRepository>();
        services.AddSingleton<Conbase.Application.Bim.IBimBulkWriter, BimBulkWriter>();
        services.AddSingleton<Conbase.Application.Contracts.IContractTextExtractor, Contracts.ContractTextExtractor>();
        services.AddSingleton<Conbase.Application.Documents.ISpreadsheetReader, Contracts.SpreadsheetReader>();
        services.AddSingleton<Conbase.Application.Analytics.Semantic.ITemplateWorkbookReader, Contracts.ExcelTemplateReader>();

        services.AddScoped<Conbase.Application.Analytics.IReportEngine, Reporting.ReportEngine>();
        services.AddScoped<Conbase.Application.Analytics.IReportRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioReportRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioDashboardRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioAiRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioTemplateRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioInsightRepository, ReportRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.ISemanticModelRepository, SemanticModelRepository>();
        services.AddScoped<Conbase.Application.Analytics.Semantic.IStudioDistributionRepository, StudioDistributionRepository>();
        services.AddSingleton<Conbase.Application.Analytics.Semantic.IReportExporter, Exports.ReportExporter>();

        services.AddHostedService<OutboxDispatcher>();
        services.AddHostedService<PushDispatcher>(); // Web Push (V095); idle unless Push:Vapid* is configured
        services.AddHostedService<WorkflowSlaMonitor>();
        services.AddHostedService<HrOnlineSyncScheduler>();
        services.AddHostedService<BankConnectionScheduler>();
        services.AddHostedService<GlPostingScheduler>();
        services.AddHostedService<CostIntelligenceScheduler>();
        services.AddHostedService<ContractReminderScheduler>();
        services.AddHostedService<TaskReminderScheduler>();
        services.AddHostedService<TaskLinkWatchScheduler>(); // Work Management phase 6 (V089)
        services.AddHostedService<TaskRecurrenceScheduler>(); // Work Management phase 4 (V087)
        services.AddHostedService<CashCountReminderScheduler>();
        services.AddHostedService<CashflowWatchScheduler>();
        services.AddHostedService<TenderDeadlineScheduler>();
        services.AddSingleton<BenchmarkScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<BenchmarkScheduler>());
        services.AddSingleton<IntelligenceScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<IntelligenceScheduler>());
        services.AddSingleton<CarbonScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<CarbonScheduler>());
        services.AddSingleton<EquipmentCostScheduler>(); // W2-01: planned assignments due, daily rate to the previous month end
        services.AddHostedService(sp => sp.GetRequiredService<EquipmentCostScheduler>());
        services.AddSingleton<BimProcessingWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<BimProcessingWorker>());
        services.AddSingleton<ReportDistributionWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<ReportDistributionWorker>());

        // AI OS
        services.AddScoped<Conbase.Application.AiOs.IAiOsRepository, AiOsRepository>();
        services.AddScoped<IBusinessEvents, BusinessEventPublisher>();
        services.AddSingleton<AiOsWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<AiOsWorker>());
        services.AddHostedService<AiEventScanner>();
        return services;
    }
}
