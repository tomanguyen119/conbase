import { lazy, Suspense, useEffect } from 'react';
import { createBrowserRouter, Navigate, Outlet, RouterProvider, useLocation } from 'react-router-dom';
import { QueryClientProvider } from '@tanstack/react-query';
import { queryClient } from './services/queryClient';
import { PageLoader, Toaster } from './design-system';
import { AppLayout } from './layouts/AppLayout';
import { PortalLayout } from './layouts/PortalLayout';
import { ClientLayout } from './layouts/ClientLayout';
import { useAuth } from './stores/authStore';
import { setMfaEnrollmentRequiredHandler, setPasswordChangeRequiredHandler, setSessionExpiredHandler } from './services/http';
import { GlobalStepUp } from './pages/security/stepUp';
import { GlobalExportNotice } from './pages/security/exportNotice'; // Export Security Pipeline (V091)
import LoginPage from './pages/auth/LoginPage';
import ForcePasswordChange from './pages/account/ForcePasswordChange';
import { useCan } from './hooks/usePermission';
import { P } from './types/permissions';
import { EmptyState } from './design-system';
import { Lock } from 'lucide-react';
import { contractKinds } from './modules/contracts/kinds';
import { acceptanceViews, claimViews } from './modules/finance/views';

const DashboardPage = lazy(() => import('./pages/DashboardPage'));
const CostCodePage = lazy(() => import('./pages/catalog/CostCodePage'));
const ProjectListPage = lazy(() => import('./pages/projects/ProjectListPage'));
const BimModelPage = lazy(() => import('./pages/bim/BimModelPage'));
const BenchmarkPage = lazy(() => import('./pages/benchmark/BenchmarkPage'));
const SustainabilityPage = lazy(() => import('./pages/carbon/SustainabilityPage'));
const IntelligencePage = lazy(() => import('./pages/intelligence/IntelligencePage'));
const AppLauncherPage = lazy(() => import('./pages/intelligence/AppLauncherPage'));
const ProjectDetailPage = lazy(() => import('./pages/projects/ProjectDetailPage'));
const ProjectFormPage = lazy(() => import('./pages/projects/ProjectFormPage'));
const PartnerListPage = lazy(() => import('./pages/partners/PartnerListPage'));
const PartnerDetailPage = lazy(() => import('./pages/partners/PartnerDetailPage'));
const PartnerFormPage = lazy(() => import('./pages/partners/PartnerFormPage'));
const ApprovalsPage = lazy(() => import('./pages/approvals/ApprovalsPage'));
const ProcessCenterPage = lazy(() => import('./pages/process/ProcessCenterPage'));
const DocumentTracePage = lazy(() => import('./pages/process/DocumentTracePage'));
const DocumentsPage = lazy(() => import('./pages/documents/DocumentsPage'));
const NotificationsPage = lazy(() => import('./pages/NotificationsPage'));
const MePage = lazy(() => import('./pages/account/MePage'));
const MenuSettingsPage = lazy(() => import('./pages/account/MenuSettingsPage'));
const UsersPage = lazy(() => import('./pages/admin/UsersPage'));
const RolesPage = lazy(() => import('./pages/admin/RolesPage'));
const AuditPage = lazy(() => import('./pages/admin/AuditPage'));
const OrgPage = lazy(() => import('./pages/admin/OrgPage'));
const PeriodsPage = lazy(() => import('./pages/admin/PeriodsPage'));
const WorkflowConfigPage = lazy(() => import('./pages/admin/WorkflowConfigPage'));
const WorkflowDesignerPage = lazy(() => import('./pages/admin/WorkflowDesignerPage'));
const HrOnlinePage = lazy(() => import('./pages/admin/HrOnlinePage'));
const BusinessConfigPage = lazy(() => import('./pages/admin/BusinessConfigPage'));
const CustomFieldsPage = lazy(() => import('./pages/admin/CustomFieldsPage')); // Đợt 7
const GroupConsolidationPage = lazy(() => import('./pages/group/GroupConsolidationPage')); // Đợt 7
const DelegationsPage = lazy(() => import('./pages/approvals/DelegationsPage'));
const NotFoundPage = lazy(() => import('./pages/NotFoundPage'));
const StudioHomePage = lazy(() => import('./pages/studio/StudioHomePage'));
const StudioModelPage = lazy(() => import('./pages/studio/ModelPage'));
const StudioExplorePage = lazy(() => import('./pages/studio/ExplorePage'));
const StudioReportBuilderPage = lazy(() => import('./pages/studio/StudioReportBuilderPage'));
const StudioReportListPage = lazy(() => import('./pages/studio/StudioReportPages').then(m => ({ default: m.StudioReportListPage })));
const StudioReportViewPage = lazy(() => import('./pages/studio/StudioReportPages').then(m => ({ default: m.StudioReportViewPage })));
const StudioTemplatePage = lazy(() => import('./pages/studio/StudioTemplatePage'));
const StudioSchedulesPage = lazy(() => import('./pages/studio/StudioDistributionPages').then(m => ({ default: m.StudioSchedulesPage })));
const StudioExportsPage = lazy(() => import('./pages/studio/StudioDistributionPages').then(m => ({ default: m.StudioExportsPage })));
const StudioDashboardBuilderPage = lazy(() => import('./pages/studio/StudioDashboardBuilderPage'));
const StudioDashboardListPage = lazy(() => import('./pages/studio/StudioDashboardPages').then(m => ({ default: m.StudioDashboardListPage })));
const StudioInsightsPage = lazy(() => import('./pages/studio/InsightsPage'));
const StudioDashboardViewPage = lazy(() => import('./pages/studio/StudioDashboardPages').then(m => ({ default: m.StudioDashboardViewPage })));
const ReportListPage = lazy(() => import('./pages/analytics/ReportPages').then(m => ({ default: m.ReportListPage })));
const ReportEditorPage = lazy(() => import('./pages/analytics/ReportPages').then(m => ({ default: m.ReportEditorPage })));
const ReportViewPage = lazy(() => import('./pages/analytics/ReportPages').then(m => ({ default: m.ReportViewPage })));
const DashboardListPage = lazy(() => import('./pages/analytics/DashboardPages').then(m => ({ default: m.DashboardListPage })));
const DashboardViewPage = lazy(() => import('./pages/analytics/DashboardPages').then(m => ({ default: m.DashboardViewPage })));
const AssistantPage = lazy(() => import('./pages/ai/AssistantPage'));
const ProposalsPage = lazy(() => import('./pages/ai/AssistantPage').then(m => ({ default: m.ProposalsPage })));
const AiAdminPage = lazy(() => import('./pages/ai/AiAdminPage'));
const CommandCenterPage = lazy(() => import('./pages/aios/CommandCenterPage'));
const AgentDetailPage = lazy(() => import('./pages/aios/AiOsDetailPages').then(m => ({ default: m.AgentDetailPage })));
const AiRunDetailPage = lazy(() => import('./pages/aios/AiOsDetailPages').then(m => ({ default: m.RunDetailPage })));
const MaterialListPage = lazy(() => import('./pages/materials/MaterialListPage'));
const MaterialDetailPage = lazy(() => import('./pages/materials/MaterialDetailPage'));
const VendorListPage = lazy(() => import('./pages/vendors/VendorListPage'));
const VendorDetailPage = lazy(() => import('./pages/vendors/VendorDetailPage'));
const RfqListPage = lazy(() => import('./pages/rfqs/RfqListPage'));
const RfqDetailPage = lazy(() => import('./pages/rfqs/RfqDetailPage'));
const BoqDetailPage = lazy(() => import('./pages/boqs/BoqDetailPage'));
const CostSettlementRedirect = lazy(() => import('./modules/finance/CostSettlementCards').then(m => ({ default: m.CostSettlementRedirect })));
const BoqMappingRedirect = lazy(() => import('./modules/estimates/BoqMappingCards').then(m => ({ default: m.BoqMappingRedirect })));
const BoqListPage = lazy(() => import('./pages/boqs/BoqListPage'));
const EstimateFileListPage = lazy(() => import('./pages/estimation/EstimateFileListPage'));
const EstimateFileDetailPage = lazy(() => import('./pages/estimation/EstimateFileDetailPage'));
const EstimateTypesPage = lazy(() => import('./pages/estimation/EstimateTypesPage'));
const EstimateSheetPage = lazy(() => import('./pages/estimation/EstimateSheetPage'));
const BoqComparePage = lazy(() => import('./pages/estimation/BoqComparePage'));
const CalcTemplateListPage = lazy(() => import('./pages/estimation/CalcTemplatePages').then(m => ({ default: m.CalcTemplateListPage })));
const EstimateReportPage = lazy(() => import('./pages/estimation/EstimateReportPage'));
const ContractMarginPage = lazy(() => import('./pages/estimation/ContractMarginPage'));
const CalcTemplateDetailPage = lazy(() => import('./pages/estimation/CalcTemplatePages').then(m => ({ default: m.CalcTemplateDetailPage })));
const LegalDocsPage = lazy(() => import('./pages/estimation/library/LegalDocsPage'));
const EstResourcesPage = lazy(() => import('./pages/estimation/library/ResourcesPage'));
const NormLookupPage = lazy(() => import('./pages/estimation/library/NormLookupPage'));
const NormSetListPage = lazy(() => import('./pages/estimation/library/NormSetPages').then(m => ({ default: m.NormSetListPage })));
const NormSetDetailPage = lazy(() => import('./pages/estimation/library/NormSetPages').then(m => ({ default: m.NormSetDetailPage })));
const PriceSetListPage = lazy(() => import('./pages/estimation/library/PriceSetPages').then(m => ({ default: m.PriceSetListPage })));
const PriceSetDetailPage = lazy(() => import('./pages/estimation/library/PriceSetPages').then(m => ({ default: m.PriceSetDetailPage })));
const VendorRegisterPage = lazy(() => import('./pages/public/VendorRegisterPage'));
const WorkManagementPage = lazy(() => import('./pages/work/WorkManagementPage').then(m => ({ default: m.WorkManagementPage })));
// V086 Work Management phase 3: workflow/notification links for weekly timesheets
const TimesheetRedirect = lazy(() => import('./modules/work/TimesheetRedirect'));
const OpportunityListPage = lazy(() => import('./pages/crm/CrmPages').then(m => ({ default: m.OpportunityListPage })));
const OpportunityDetailPage = lazy(() => import('./pages/crm/CrmPages').then(m => ({ default: m.OpportunityDetailPage })));
const TenderListPage = lazy(() => import('./pages/tenders/TenderPages').then(m => ({ default: m.TenderListPage })));
const TenderDetailPage = lazy(() => import('./pages/tenders/TenderPages').then(m => ({ default: m.TenderDetailPage })));
const PortalRfqListPage = lazy(() => import('./pages/portal/PortalPages').then(m => ({ default: m.PortalRfqListPage })));
const PortalRfqDetailPage = lazy(() => import('./pages/portal/PortalPages').then(m => ({ default: m.PortalRfqDetailPage })));
const PortalProfilePage = lazy(() => import('./pages/portal/PortalPages').then(m => ({ default: m.PortalProfilePage })));
const PortalAccountPage = lazy(() => import('./pages/portal/PortalPages').then(m => ({ default: m.PortalAccountPage })));
const PortalOrdersPage = lazy(() => import('./pages/portal/PortalProcurementPages').then(m => ({ default: m.PortalOrdersPage })));
const PortalOrderDetailPage = lazy(() => import('./pages/portal/PortalProcurementPages').then(m => ({ default: m.PortalOrderDetailPage })));
const PortalFilesPage = lazy(() => import('./pages/portal/PortalProcurementPages').then(m => ({ default: m.PortalFilesPage })));
const PrListPage = lazy(() => import('./pages/purchasing/PurchaseRequestPages'));
const PrDetailPage = lazy(() => import('./pages/purchasing/PurchaseRequestPages').then(m => ({ default: m.PrDetailPage })));
const PoListPage = lazy(() => import('./pages/purchasing/PurchaseOrderPages'));
const PoDetailPage = lazy(() => import('./pages/purchasing/PurchaseOrderPages').then(m => ({ default: m.PoDetailPage })));
const PurchasePlanListPage = lazy(() => import('./pages/purchasing/PurchasePlanPages'));
const PurchasePlanFormPage = lazy(() => import('./pages/purchasing/PurchasePlanPages').then(m => ({ default: m.PurchasePlanFormPage })));
const PurchasePlanDetailPage = lazy(() => import('./pages/purchasing/PurchasePlanPages').then(m => ({ default: m.PurchasePlanDetailPage })));
const MyPurchaseTasksPage = lazy(() => import('./pages/purchasing/PurchasePlanPages').then(m => ({ default: m.MyPurchaseTasksPage })));
const PendingReceiptsPage = lazy(() => import('./pages/inventory/PendingReceiptsPage'));
const DiscrepancyListPage = lazy(() => import('./pages/inventory/ReceiptDiscrepancyPages'));
const DiscrepancyFormPage = lazy(() => import('./pages/inventory/ReceiptDiscrepancyPages').then(m => ({ default: m.ReceiptDiscrepancyFormPage })));
const DiscrepancyDetailPage = lazy(() => import('./pages/inventory/ReceiptDiscrepancyPages').then(m => ({ default: m.ReceiptDiscrepancyDetailPage })));
const PoMatchingPage = lazy(() => import('./pages/purchasing/PoMatchingPages'));
const PoMatchingDetailPage = lazy(() => import('./pages/purchasing/PoMatchingPages').then(m => ({ default: m.PoMatchingDetailPage })));
const ExpenseListPage = lazy(() => import('./pages/finance/ExpensePages'));
const ExpenseFormPage = lazy(() => import('./pages/finance/ExpensePages').then(m => ({ default: m.ExpenseFormPage })));
const ExpenseDetailPage = lazy(() => import('./pages/finance/ExpensePages').then(m => ({ default: m.ExpenseDetailPage })));
const SupplierPaymentListPage = lazy(() => import('./pages/purchasing/SupplierPaymentPages'));
const SupplierPaymentFormPage = lazy(() => import('./pages/purchasing/SupplierPaymentPages').then(m => ({ default: m.SupplierPaymentFormPage })));
const SupplierPaymentDetailPage = lazy(() => import('./pages/purchasing/SupplierPaymentPages').then(m => ({ default: m.SupplierPaymentDetailPage })));
const ContractListPage = lazy(() => import('./pages/contracts/ContractPages'));
const ContractDetailPage = lazy(() => import('./pages/contracts/ContractPages').then(m => ({ default: m.ContractDetailPage })));
const ContractAppendixRedirect = lazy(() => import('./pages/contracts/ContractPages').then(m => ({ default: m.ContractAppendixRedirect })));
const GuaranteeListPage = lazy(() => import('./pages/contracts/GuaranteePages'));
const GuaranteeDetailPage = lazy(() => import('./pages/contracts/GuaranteePages').then(m => ({ default: m.GuaranteeDetailPage })));
const VariationPage = lazy(() => import('./pages/contracts/ContractPages').then(m => ({ default: m.VariationPage })));
const WorkPackageListPage = lazy(() => import('./pages/subcontracts/WorkPackagePages'));
const WorkPackageDetailPage = lazy(() => import('./pages/subcontracts/WorkPackagePages').then(m => ({ default: m.WorkPackageDetailPage })));
const WarehouseListPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.WarehouseListPage })));
const WarehouseDetailPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.WarehouseDetailPage })));
const StockDocListPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.StockDocListPage })));
const StockDocDetailPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.StockDocDetailPage })));
const StockCountListPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.StockCountListPage })));
const StockCountDetailPage = lazy(() => import('./pages/inventory/InventoryPages').then(m => ({ default: m.StockCountDetailPage })));
const EquipmentListPage = lazy(() => import('./pages/equipment/EquipmentPages').then(m => ({ default: m.EquipmentListPage })));
const EquipmentDetailPage = lazy(() => import('./pages/equipment/EquipmentPages').then(m => ({ default: m.EquipmentDetailPage })));
const AcceptanceListPage = lazy(() => import('./pages/finance/AcceptancePages').then(m => ({ default: m.AcceptanceListPage })));
const AcceptanceDetailPage = lazy(() => import('./pages/finance/AcceptancePages').then(m => ({ default: m.AcceptanceDetailPage })));
const ClaimListPage = lazy(() => import('./pages/finance/ClaimPages').then(m => ({ default: m.ClaimListPage })));
const ContractReconciliationPage = lazy(() => import('./pages/finance/ClaimDocumentPages').then(m => ({ default: m.ContractReconciliationPage })));
const ClaimDetailPage = lazy(() => import('./pages/finance/ClaimPages').then(m => ({ default: m.ClaimDetailPage })));
const CashflowPage = lazy(() => import('./pages/finance/CashflowPages').then(m => ({ default: m.CashflowPage })));
const PayableListPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.PayableListPage })));
const PayableDetailPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.PayableDetailPage })));
const ReceivableListPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.ReceivableListPage })));
const ReceivableDetailPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.ReceivableDetailPage })));
const ArInvoiceListPage = lazy(() => import('./pages/finance/ArInvoicePages'));
const ArInvoiceDetailPage = lazy(() => import('./pages/finance/ArInvoicePages').then(m => ({ default: m.ArInvoiceDetailPage })));
const ArVatRegisterPage = lazy(() => import('./pages/finance/ArVatRegisterPages'));
const ArVatRegisterPrintPage = lazy(() => import('./pages/finance/ArVatRegisterPages').then(m => ({ default: m.ArVatRegisterPrintPage })));
const ReceiptVoucherListPage = lazy(() => import('./pages/finance/ReceiptVoucherPages'));
const ReceiptVoucherDetailPage = lazy(() => import('./pages/finance/ReceiptVoucherPages').then(m => ({ default: m.ReceiptVoucherDetailPage })));
const ReceiptVoucherPrintPage = lazy(() => import('./pages/finance/ReceiptVoucherPages').then(m => ({ default: m.ReceiptVoucherPrintPage })));
const ApInvoiceListPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.ApInvoiceListPage })));
const ApInvoiceDetailPage = lazy(() => import('./pages/finance/DebtPages').then(m => ({ default: m.ApInvoiceDetailPage })));
const BankAccountListPage = lazy(() => import('./pages/finance/BankPages').then(m => ({ default: m.BankAccountListPage })));
const BankAccountDetailPage = lazy(() => import('./pages/finance/BankPages').then(m => ({ default: m.BankAccountDetailPage })));
const CashVoucherListPage = lazy(() => import('./pages/finance/CashVoucherPages'));
const CashVoucherDetailPage = lazy(() => import('./pages/finance/CashVoucherPages').then(m => ({ default: m.CashVoucherDetailPage })));
const CashVoucherPrintPage = lazy(() => import('./pages/finance/CashVoucherPages').then(m => ({ default: m.CashVoucherPrintPage })));
const CashCountListPage = lazy(() => import('./pages/finance/CashCountPages'));
const CashCountDetailPage = lazy(() => import('./pages/finance/CashCountPages').then(m => ({ default: m.CashCountDetailPage })));
const LiquidationPrintPage = lazy(() => import('./pages/finance/LiquidationPages').then(m => ({ default: m.LiquidationPrintPage })));
const AssetCountListPage = lazy(() => import('./pages/equipment/AssetCountPages'));
const AssetCountDetailPage = lazy(() => import('./pages/equipment/AssetCountPages').then(m => ({ default: m.AssetCountDetailPage })));
const AssetCountPrintPage = lazy(() => import('./pages/equipment/AssetCountPages').then(m => ({ default: m.AssetCountPrintPage })));
const DepreciationListPage = lazy(() => import('./pages/equipment/DepreciationPages'));
const GlJournalPage = lazy(() => import('./pages/accounting/GlJournalPages'));
const GlEntryDetailPage = lazy(() => import('./pages/accounting/GlJournalPages').then(m => ({ default: m.GlEntryDetailPage })));
const GlReportsPage = lazy(() => import('./pages/accounting/GlReportPages'));
const GlSetupPage = lazy(() => import('./pages/accounting/GlSetupPage'));
const GlClosingPage = lazy(() => import('./pages/accounting/GlClosingPage'));
const GlFxPage = lazy(() => import('./pages/accounting/GlFxPage'));
const GlStatementsPage = lazy(() => import('./pages/accounting/GlStatementPages'));
const GlStatementPrintPage = lazy(() => import('./pages/accounting/GlStatementPages').then(m => ({ default: m.GlStatementPrintPage })));
const TaxReturnsPage = lazy(() => import('./pages/accounting/TaxReturnPages'));
const TaxReturnDetailPage = lazy(() => import('./pages/accounting/TaxReturnPages').then(m => ({ default: m.TaxReturnDetailPage })));
const TaxReturnPrintPage = lazy(() => import('./pages/accounting/TaxReturnPages').then(m => ({ default: m.TaxReturnPrintPage })));
const DepreciationDetailPage = lazy(() => import('./pages/equipment/DepreciationPages').then(m => ({ default: m.DepreciationDetailPage })));
const DisposalPrintPage = lazy(() => import('./pages/equipment/AssetCountPages').then(m => ({ default: m.DisposalPrintPage })));
const TenderResultsPage = lazy(() => import('./pages/tenders/TenderResultsPage').then(m => ({ default: m.TenderResultsPage })));
const CashCountPrintPage = lazy(() => import('./pages/finance/CashCountPages').then(m => ({ default: m.CashCountPrintPage })));
const BankBookPage = lazy(() => import('./pages/finance/BankBookPages').then(m => ({ default: m.BankBookPage })));
const BankBookPrintPage = lazy(() => import('./pages/finance/BankBookPages').then(m => ({ default: m.BankBookPrintPage })));
const BankStatementListPage = lazy(() => import('./pages/finance/BankStatementPages').then(m => ({ default: m.BankStatementListPage })));
const BankStatementDetailPage = lazy(() => import('./pages/finance/BankStatementPages').then(m => ({ default: m.BankStatementDetailPage })));
const ClientHomePage = lazy(() => import('./pages/client/ClientPages').then(m => ({ default: m.ClientHomePage })));
const ClientProjectPage = lazy(() => import('./pages/client/ClientPages').then(m => ({ default: m.ClientProjectPage })));
const ClientAccountPage = lazy(() => import('./pages/client/ClientPages').then(m => ({ default: m.ClientAccountPage })));
const PaymentPlanListPage = lazy(() => import('./pages/finance/PaymentPages').then(m => ({ default: m.PaymentPlanListPage })));
const PaymentPlanDetailPage = lazy(() => import('./pages/finance/PaymentPages').then(m => ({ default: m.PaymentPlanDetailPage })));
const PaymentOrderListPage = lazy(() => import('./pages/finance/PaymentPages').then(m => ({ default: m.PaymentOrderListPage })));

const SecurityCenterPage = lazy(() => import('./pages/security/SecurityCenterPage'));
const SecurityPolicyPage = lazy(() => import('./pages/security/SecurityPolicyPage'));
const SecurityMonitorPage = lazy(() => import('./pages/security/SecurityMonitorPage'));
// Export Security Pipeline (V091): Bảo mật → Lịch sử xuất tài liệu / Chính sách xuất tài liệu
const ExportAuditPage = lazy(() => import('./pages/security/ExportAuditPage'));
const ExportPolicyPage = lazy(() => import('./pages/security/ExportPolicyPage'));
// Watermark (V090)
const WatermarkSettingsPage = lazy(() => import('./pages/security/WatermarkSettingsPage'));
const QrApprovePage = lazy(() => import('./pages/security/QrApprovePage'));
const QrScanPage = lazy(() => import('./pages/security/QrScanPage'));
const ForgotPasswordPage = lazy(() => import('./pages/auth/PasswordResetPages').then(m => ({ default: m.ForgotPasswordPage })));
const ResetPasswordPage = lazy(() => import('./pages/auth/PasswordResetPages').then(m => ({ default: m.ResetPasswordPage })));

const isPortalUser = (userType?: string) => userType === 'SUPPLIER' || userType === 'SUBCONTRACTOR';
const isClientUser = (userType?: string) => userType === 'CLIENT';
/** Home of an account type: internal app, supplier/subcontractor portal or investor portal. */
const homeOf = (userType?: string) => (isClientUser(userType) ? '/client' : isPortalUser(userType) ? '/portal' : '/');
/** Cài đặt → Bảo mật inside each account type's own layout. */
const securityOf = (userType?: string) => (homeOf(userType) === '/' ? '/settings/security' : `${homeOf(userType)}/security`);


function RequireAuth() {
  const { status, me } = useAuth();
  const loc = useLocation();
  if (status === 'loading') return <div className="min-h-screen"><PageLoader label="Đang khởi tạo phiên làm việc…" /></div>;
  if (status !== 'authenticated') return <Navigate to="/login" replace state={{ from: loc.pathname + loc.search + loc.hash }} />;
  if (me?.mustChangePassword) return <ForcePasswordChange />;
  // the tenant requires a second factor this account has not set up: only the Security Center (and QR scan/approval) are usable – the API enforces it too
  const sec = securityOf(me?.userType);
  if (me?.mfaEnrollRequired && loc.pathname !== sec && loc.pathname !== '/qr' && loc.pathname !== '/qr/scan') return <Navigate to={sec} replace />;
  return <Outlet />;
}

/** Supplier / subcontractor accounts only see the portal; internal accounts never see it. (UX only – the API enforces both.) */
function InternalOnly() {
  const me = useAuth(s => s.me);
  return homeOf(me?.userType) === '/' ? <AppLayout /> : <Navigate to={homeOf(me?.userType)} replace />;
}
function PortalOnly() {
  const me = useAuth(s => s.me);
  return isPortalUser(me?.userType) ? <PortalLayout /> : <Navigate to={homeOf(me?.userType)} replace />;
}
/** Investor (CLIENT) accounts see only the investor portal (the API enforces it: 403 CLIENT_PORTAL_ONLY outside /api/client-portal). */
function ClientOnly() {
  const me = useAuth(s => s.me);
  return isClientUser(me?.userType) ? <ClientLayout /> : <Navigate to={homeOf(me?.userType)} replace />;
}

/** A printable page: internal accounts only, behind the same permission gate, without the application layout. */
function PrintOnly({ perm, children }: { perm: string; children: React.ReactNode }) {
  const me = useAuth(s => s.me);
  return homeOf(me?.userType) === '/' ? <Gate perm={perm}>{children}</Gate> : <Navigate to={homeOf(me?.userType)} replace />;
}

/** Route-level permission gate (UX only — the API is the enforcement point). */
function Gate({ perm, children }: { perm: string | string[]; children: React.ReactNode }) {
  const ok = useCan(...(Array.isArray(perm) ? perm : [perm]));
  return ok ? <>{children}</> : <EmptyState icon={<Lock className="h-6 w-6" />} title="Bạn không có quyền truy cập chức năng này" description="Liên hệ quản trị viên để được cấp quyền." />;
}

const S = (el: React.ReactNode) => <Suspense fallback={<PageLoader />}>{el}</Suspense>;

const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  { path: '/vendor-registration', element: S(<VendorRegisterPage />) },
  { path: '/forgot-password', element: S(<ForgotPasswordPage />) },
  { path: '/reset-password', element: S(<ResetPasswordPage />) },
  {
    element: <RequireAuth />,
    children: [{ path: 'qr', element: S(<QrApprovePage />) }, { path: 'qr/scan', element: S(<QrScanPage />) },
      // printable documents: no application layout (internal accounts with the permission; the API enforces both)
      { path: 'print/gl/statements', element: S(<PrintOnly perm={P.fin.glView}><GlStatementPrintPage /></PrintOnly>) },
      { path: 'print/gl/tax-returns/:id', element: S(<PrintOnly perm={P.fin.glView}><TaxReturnPrintPage /></PrintOnly>) },
      { path: 'print/ar-invoices/vat-register', element: S(<PrintOnly perm={P.fin.receivableView}><ArVatRegisterPrintPage /></PrintOnly>) },
      { path: 'print/receipt-vouchers/:id', element: S(<PrintOnly perm={P.fin.receivableView}><ReceiptVoucherPrintPage /></PrintOnly>) },
      { path: 'print/cash-vouchers/:id', element: S(<PrintOnly perm={P.pay.bankView}><CashVoucherPrintPage /></PrintOnly>) },
      { path: 'print/settlements/:id/liquidation', element: S(<PrintOnly perm={P.ctr.view}><LiquidationPrintPage /></PrintOnly>) },
      { path: 'print/asset-counts/:id', element: S(<PrintOnly perm={P.eqp.view}><AssetCountPrintPage /></PrintOnly>) },
      { path: 'print/equipment/:id/disposal', element: S(<PrintOnly perm={P.eqp.view}><DisposalPrintPage /></PrintOnly>) },
      { path: 'print/cash-counts/:id', element: S(<PrintOnly perm={P.pay.bankView}><CashCountPrintPage /></PrintOnly>) },
      { path: 'print/bank-accounts/:id/book', element: S(<PrintOnly perm={P.pay.bankView}><BankBookPrintPage /></PrintOnly>) }, {
      path: 'portal',
      element: <PortalOnly />,
      children: [
        { index: true, element: S(<PortalRfqListPage />) },
        { path: 'rfqs/:id', element: S(<PortalRfqDetailPage />) },
        { path: 'profile', element: S(<PortalProfilePage />) },
        { path: 'account', element: S(<PortalAccountPage />) },
        { path: 'security', element: S(<SecurityCenterPage />) },
        { path: 'orders', element: S(<PortalOrdersPage />) },
        { path: 'orders/:id', element: S(<PortalOrderDetailPage />) },
        { path: 'files', element: S(<PortalFilesPage />) },
        { path: '*', element: S(<NotFoundPage />) },
      ],
    }, {
      path: 'client',
      element: <ClientOnly />,
      children: [
        { index: true, element: S(<ClientHomePage />) },
        { path: 'account', element: S(<ClientAccountPage />) },
        { path: 'security', element: S(<SecurityCenterPage />) },
        { path: 'projects/:pid', element: S(<ClientProjectPage />) },
        { path: 'projects/:pid/:section', element: S(<ClientProjectPage />) },
        { path: '*', element: S(<NotFoundPage />) },
      ],
    }, {
      element: <InternalOnly />,
      children: [
        { index: true, element: S(<DashboardPage />) },
        { path: 'projects', element: S(<Gate perm={P.prj.view}><ProjectListPage /></Gate>) },
        { path: 'projects/new', element: S(<Gate perm={P.prj.create}><ProjectFormPage /></Gate>) },
        { path: 'projects/:id', element: S(<Gate perm={P.prj.view}><ProjectDetailPage /></Gate>) },
        { path: 'bim/models/:id', element: S(<Gate perm={P.bim.view}><BimModelPage /></Gate>) },
        { path: 'projects/:id/edit', element: S(<Gate perm={P.prj.update}><ProjectFormPage /></Gate>) },
        { path: 'partners', element: S(<Gate perm={P.core.partnerView}><PartnerListPage /></Gate>) },
        { path: 'partners/new', element: S(<Gate perm={P.core.partnerManage}><PartnerFormPage /></Gate>) },
        { path: 'partners/:id', element: S(<Gate perm={P.core.partnerView}><PartnerDetailPage /></Gate>) },
        { path: 'partners/:id/edit', element: S(<Gate perm={P.core.partnerManage}><PartnerFormPage /></Gate>) },
        { path: 'materials', element: S(<Gate perm={P.mat.view}><MaterialListPage /></Gate>) },
        { path: 'cost-codes', element: S(<Gate perm={P.est.boqView}><CostCodePage /></Gate>) },
        { path: 'materials/:id', element: S(<Gate perm={P.mat.view}><MaterialDetailPage /></Gate>) },
        { path: 'vendors', element: S(<Gate perm={P.sup.view}><VendorListPage /></Gate>) },
        { path: 'vendors/:id', element: S(<Gate perm={P.sup.view}><VendorDetailPage /></Gate>) },
        { path: 'rfqs', element: S(<Gate perm={P.rfq.view}><RfqListPage /></Gate>) },
        { path: 'rfqs/:id', element: S(<Gate perm={P.rfq.view}><RfqDetailPage /></Gate>) },
        { path: 'work-management', element: S(<Gate perm={P.work.view}><WorkManagementPage /></Gate>) },
        // V086: /timesheets/:id → /work-management?view=timesheet&sheet=:id (server checks visibility)
        { path: 'timesheets/:id', element: S(<TimesheetRedirect />) },
        { path: 'crm', element: S(<Gate perm={P.crm.view}><OpportunityListPage /></Gate>) },
        { path: 'crm/:id', element: S(<Gate perm={P.crm.view}><OpportunityDetailPage /></Gate>) },
        { path: 'tenders', element: S(<Gate perm={P.tnd.view}><TenderListPage /></Gate>) },
        { path: 'tenders/results', element: S(<Gate perm={P.tnd.view}><TenderResultsPage /></Gate>) },
        { path: 'tenders/:id', element: S(<Gate perm={P.tnd.view}><TenderDetailPage /></Gate>) },
        { path: 'purchase-requests', element: S(<Gate perm={P.pur.requestView}><PrListPage /></Gate>) },
        { path: 'purchase-requests/:id', element: S(<Gate perm={P.pur.requestView}><PrDetailPage /></Gate>) },
        { path: 'purchase-orders', element: S(<Gate perm={P.pur.orderView}><PoListPage /></Gate>) },
        { path: 'purchase-orders/:id', element: S(<Gate perm={P.pur.orderView}><PoDetailPage /></Gate>) },
        { path: 'purchase-plans', element: S(<Gate perm={P.pur.orderView}><PurchasePlanListPage /></Gate>) },
        { path: 'purchase-plans/new', element: S(<Gate perm={P.pur.orderManage}><PurchasePlanFormPage /></Gate>) },
        { path: 'purchase-plans/my-tasks', element: S(<Gate perm={P.pur.orderView}><MyPurchaseTasksPage /></Gate>) },
        { path: 'purchase-plans/:id', element: S(<Gate perm={P.pur.orderView}><PurchasePlanDetailPage /></Gate>) },
        { path: 'purchase-plans/:id/edit', element: S(<Gate perm={P.pur.orderManage}><PurchasePlanFormPage /></Gate>) },
        { path: 'pending-receipts', element: S(<Gate perm={P.inv.stockView}><PendingReceiptsPage /></Gate>) },
        { path: 'receipt-discrepancies', element: S(<Gate perm={[P.inv.stockView, P.pur.orderView]}><DiscrepancyListPage /></Gate>) },
        { path: 'receipt-discrepancies/new', element: S(<Gate perm={P.inv.stockPost}><DiscrepancyFormPage /></Gate>) },
        { path: 'receipt-discrepancies/:id', element: S(<Gate perm={[P.inv.stockView, P.pur.orderView]}><DiscrepancyDetailPage /></Gate>) },
        { path: 'receipt-discrepancies/:id/edit', element: S(<Gate perm={P.inv.stockPost}><DiscrepancyFormPage /></Gate>) },
        { path: 'po-matching', element: S(<Gate perm={[P.pur.orderView, P.fin.payableView]}><PoMatchingPage /></Gate>) },
        { path: 'po-matching/:id', element: S(<Gate perm={[P.pur.orderView, P.fin.payableView]}><PoMatchingDetailPage /></Gate>) },
        { path: 'expense-requests', element: S(<Gate perm={[P.fin.expenseView]}><ExpenseListPage /></Gate>) },
        { path: 'expense-requests/new', element: S(<Gate perm={[P.fin.expenseCreate]}><ExpenseFormPage /></Gate>) },
        { path: 'expense-requests/:id', element: S(<Gate perm={[P.fin.expenseView]}><ExpenseDetailPage /></Gate>) },
        { path: 'expense-requests/:id/edit', element: S(<Gate perm={[P.fin.expenseCreate]}><ExpenseFormPage /></Gate>) },
        { path: 'supplier-payments', element: S(<Gate perm={[P.pur.orderView, P.fin.payableView]}><SupplierPaymentListPage /></Gate>) },
        { path: 'supplier-payments/new', element: S(<Gate perm={[P.pur.orderManage, P.fin.payableManage]}><SupplierPaymentFormPage /></Gate>) },
        { path: 'supplier-payments/:id', element: S(<Gate perm={[P.pur.orderView, P.fin.payableView]}><SupplierPaymentDetailPage /></Gate>) },
        { path: 'supplier-payments/:id/edit', element: S(<Gate perm={[P.pur.orderManage, P.fin.payableManage]}><SupplierPaymentFormPage /></Gate>) },
        { path: 'warehouses', element: S(<Gate perm={P.inv.stockView}><WarehouseListPage /></Gate>) },
        { path: 'warehouses/:id', element: S(<Gate perm={P.inv.stockView}><WarehouseDetailPage /></Gate>) },
        { path: 'stock-documents', element: S(<Gate perm={P.inv.stockView}><StockDocListPage /></Gate>) },
        { path: 'stock-documents/:id', element: S(<Gate perm={P.inv.stockView}><StockDocDetailPage /></Gate>) },
        { path: 'stock-counts', element: S(<Gate perm={P.inv.stockView}><StockCountListPage /></Gate>) },
        { path: 'stock-counts/:id', element: S(<Gate perm={P.inv.stockView}><StockCountDetailPage /></Gate>) },
        { path: 'equipment', element: S(<Gate perm={P.eqp.view}><EquipmentListPage /></Gate>) },
        { path: 'equipment/:id', element: S(<Gate perm={P.eqp.view}><EquipmentDetailPage /></Gate>) },
        { path: 'asset-counts', element: S(<Gate perm={P.eqp.view}><AssetCountListPage /></Gate>) },
        { path: 'asset-counts/:id', element: S(<Gate perm={P.eqp.view}><AssetCountDetailPage /></Gate>) },
        { path: 'gl/journal', element: S(<Gate perm={P.fin.glView}><GlJournalPage /></Gate>) },
        { path: 'gl/journal/:id', element: S(<Gate perm={P.fin.glView}><GlEntryDetailPage /></Gate>) },
        { path: 'gl/reports', element: S(<Gate perm={P.fin.glView}><GlReportsPage /></Gate>) },
        { path: 'gl/setup', element: S(<Gate perm={P.fin.glView}><GlSetupPage /></Gate>) },
        { path: 'gl/closing', element: S(<Gate perm={P.fin.glView}><GlClosingPage /></Gate>) },
        { path: 'gl/statements', element: S(<Gate perm={P.fin.glView}><GlStatementsPage /></Gate>) },
        { path: 'gl/fx', element: S(<Gate perm={P.fin.glView}><GlFxPage /></Gate>) },
        { path: 'gl/tax-returns', element: S(<Gate perm={P.fin.glView}><TaxReturnsPage /></Gate>) },
        { path: 'gl/tax-returns/:id', element: S(<Gate perm={P.fin.glView}><TaxReturnDetailPage /></Gate>) },
        { path: 'equipment-depreciation', element: S(<Gate perm={P.eqp.view}><DepreciationListPage /></Gate>) },
        { path: 'equipment-depreciation/:id', element: S(<Gate perm={P.eqp.view}><DepreciationDetailPage /></Gate>) },
        { path: 'acceptances', element: S(<Gate perm={P.acp.view}><AcceptanceListPage /></Gate>) },
        ...acceptanceViews.map(v => ({ path: v.path.slice(1), element: S(<Gate perm={P.acp.view}><AcceptanceListPage key={v.key} view={v} /></Gate>) })),
        { path: 'acceptances/:id', element: S(<Gate perm={P.acp.view}><AcceptanceDetailPage /></Gate>) },
        { path: 'payment-claims', element: S(<Gate perm={P.acp.claimView}><ClaimListPage /></Gate>) },
        ...claimViews.map(v => ({ path: v.path.slice(1), element: S(<Gate perm={P.acp.claimView}><ClaimListPage key={v.key} view={v} /></Gate>) })),
        { path: 'payment-claims/:id', element: S(<Gate perm={P.acp.claimView}><ClaimDetailPage /></Gate>) },
        { path: 'cashflow', element: S(<Gate perm={P.fin.cashflowView}><CashflowPage /></Gate>) },
        { path: 'benchmark', element: S(<Gate perm={P.bmk.view}><BenchmarkPage /></Gate>) },
        { path: 'sustainability', element: S(<Gate perm={P.esg.view}><SustainabilityPage /></Gate>) },
        { path: 'intelligence', element: S(<Gate perm={P.intel.view}><IntelligencePage /></Gate>) },
        { path: 'apps', element: S(<AppLauncherPage />) },
        { path: 'payables', element: S(<Gate perm={P.fin.payableView}><PayableListPage /></Gate>) },
        { path: 'payables/:id', element: S(<Gate perm={P.fin.payableView}><PayableDetailPage /></Gate>) },
        { path: 'receivables', element: S(<Gate perm={P.fin.receivableView}><ReceivableListPage /></Gate>) },
        { path: 'receivables/:id', element: S(<Gate perm={P.fin.receivableView}><ReceivableDetailPage /></Gate>) },
        { path: 'ar-invoices', element: S(<Gate perm={P.fin.receivableView}><ArInvoiceListPage /></Gate>) },
        { path: 'ar-invoices/vat-register', element: S(<Gate perm={P.fin.receivableView}><ArVatRegisterPage /></Gate>) },
        { path: 'ar-invoices/:id', element: S(<Gate perm={P.fin.receivableView}><ArInvoiceDetailPage /></Gate>) },
        { path: 'receipt-vouchers', element: S(<Gate perm={P.fin.receivableView}><ReceiptVoucherListPage /></Gate>) },
        { path: 'receipt-vouchers/:id', element: S(<Gate perm={P.fin.receivableView}><ReceiptVoucherDetailPage /></Gate>) },
        { path: 'ap-invoices', element: S(<Gate perm={P.fin.payableView}><ApInvoiceListPage /></Gate>) },
        { path: 'ap-invoices/:id', element: S(<Gate perm={P.fin.payableView}><ApInvoiceDetailPage /></Gate>) },
        { path: 'bank-accounts', element: S(<Gate perm={P.pay.bankView}><BankAccountListPage /></Gate>) },
        { path: 'bank-accounts/:id', element: S(<Gate perm={P.pay.bankView}><BankAccountDetailPage /></Gate>) },
        { path: 'bank-accounts/:id/book', element: S(<Gate perm={P.pay.bankView}><BankBookPage /></Gate>) },
        { path: 'cash-vouchers', element: S(<Gate perm={P.pay.bankView}><CashVoucherListPage /></Gate>) },
        { path: 'cash-vouchers/:id', element: S(<Gate perm={P.pay.bankView}><CashVoucherDetailPage /></Gate>) },
        { path: 'cash-counts', element: S(<Gate perm={P.pay.bankView}><CashCountListPage /></Gate>) },
        { path: 'cash-counts/:id', element: S(<Gate perm={P.pay.bankView}><CashCountDetailPage /></Gate>) },
        { path: 'bank-statements', element: S(<Gate perm={P.pay.bankView}><BankStatementListPage /></Gate>) },
        { path: 'bank-statements/:id', element: S(<Gate perm={P.pay.bankView}><BankStatementDetailPage /></Gate>) },
        { path: 'payment-plans', element: S(<Gate perm={P.pay.planView}><PaymentPlanListPage /></Gate>) },
        { path: 'payment-plans/:id', element: S(<Gate perm={P.pay.planView}><PaymentPlanDetailPage /></Gate>) },
        { path: 'payment-orders', element: S(<Gate perm={P.pay.planView}><PaymentOrderListPage /></Gate>) },
        { path: 'contracts', element: S(<Gate perm={P.ctr.view}><ContractListPage /></Gate>) },
        ...contractKinds.map(k => ({ path: k.path.slice(1), element: S(<Gate perm={P.ctr.view}><ContractListPage key={k.key} kind={k.key} /></Gate>) })),
        { path: 'contracts/:id', element: S(<Gate perm={P.ctr.view}><ContractDetailPage /></Gate>) },
        { path: 'contracts/:id/reconciliation', element: S(<Gate perm={P.acp.claimView}><ContractReconciliationPage /></Gate>) },
        { path: 'contract-appendices/:id', element: S(<Gate perm={P.ctr.view}><ContractAppendixRedirect /></Gate>) },
        { path: 'variations/:id', element: S(<Gate perm={P.ctr.view}><VariationPage /></Gate>) },
        { path: 'guarantees', element: S(<Gate perm={[P.ctr.view, P.tnd.view]}><GuaranteeListPage /></Gate>) },
        { path: 'guarantees/:id', element: S(<Gate perm={[P.ctr.view, P.tnd.view]}><GuaranteeDetailPage /></Gate>) },
        { path: 'work-packages', element: S(<Gate perm={P.sub.packageView}><WorkPackageListPage /></Gate>) },
        { path: 'work-packages/:id', element: S(<Gate perm={P.sub.packageView}><WorkPackageDetailPage /></Gate>) },
        { path: 'boqs', element: S(<Gate perm={P.est.boqView}><BoqListPage /></Gate>) },
        { path: 'boqs/:id', element: S(<Gate perm={P.est.boqView}><BoqDetailPage /></Gate>) },
        { path: 'boqs/:id/sheet', element: S(<Gate perm={P.est.boqView}><EstimateSheetPage /></Gate>) },
        { path: 'boqs/:id/contract-margin', element: S(<Gate perm={P.est.boqView}><ContractMarginPage /></Gate>) },
        { path: 'boqs/:id/compare/:otherId', element: S(<Gate perm={P.est.boqView}><BoqComparePage /></Gate>) },
        { path: 'estimate-files', element: S(<Gate perm={P.est.boqView}><EstimateFileListPage /></Gate>) },
        { path: 'estimate-files/settings', element: S(<Gate perm={P.est.configManage}><EstimateTypesPage /></Gate>) },
        { path: 'estimate-files/:id', element: S(<Gate perm={P.est.boqView}><EstimateFileDetailPage /></Gate>) },
        { path: 'est-calc-templates', element: S(<Gate perm={P.est.boqView}><CalcTemplateListPage /></Gate>) },
        { path: 'est-calc-templates/:id', element: S(<Gate perm={P.est.boqView}><CalcTemplateDetailPage /></Gate>) },
        { path: 'estimates/:id', element: S(<Gate perm={P.est.boqView}><EstimateReportPage /></Gate>) },
        { path: 'est-library', element: <Navigate to="/est-library/norm-lookup" replace /> },
        { path: 'est-library/norm-lookup', element: S(<Gate perm={P.est.libraryView}><NormLookupPage /></Gate>) },
        { path: 'est-library/norm-sets', element: S(<Gate perm={P.est.libraryView}><NormSetListPage /></Gate>) },
        { path: 'est-library/norm-sets/:id', element: S(<Gate perm={P.est.libraryView}><NormSetDetailPage /></Gate>) },
        { path: 'est-library/price-sets', element: S(<Gate perm={P.est.libraryView}><PriceSetListPage /></Gate>) },
        { path: 'est-library/price-sets/:id', element: S(<Gate perm={P.est.libraryView}><PriceSetDetailPage /></Gate>) },
        { path: 'est-library/resources', element: S(<Gate perm={P.est.libraryView}><EstResourcesPage /></Gate>) },
        { path: 'est-library/legal-docs', element: S(<Gate perm={P.est.libraryView}><LegalDocsPage /></Gate>) },
        { path: 'boq-mappings/:id', element: S(<Gate perm={P.est.boqView}><BoqMappingRedirect /></Gate>) },
        { path: 'cost-settlements/:id', element: S(<Gate perm={P.fin.reportView}><CostSettlementRedirect /></Gate>) },
        { path: 'studio', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage]}><StudioHomePage /></Gate>) },
        { path: 'studio/model', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage]}><StudioModelPage /></Gate>) },
        { path: 'studio/explore', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage]}><StudioExplorePage /></Gate>) },
        { path: 'studio/reports', element: S(<Gate perm={[P.rpt.view, P.rpt.manage]}><StudioReportListPage /></Gate>) },
        { path: 'studio/templates', element: S(<Gate perm={P.rpt.manage}><StudioTemplatePage /></Gate>) },
        { path: 'studio/schedules', element: S(<Gate perm={P.rpt.manage}><StudioSchedulesPage /></Gate>) },
        { path: 'studio/exports', element: S(<Gate perm={[P.rpt.view, P.rpt.manage]}><StudioExportsPage /></Gate>) },
        { path: 'studio/reports/new', element: S(<Gate perm={P.rpt.manage}><StudioReportBuilderPage /></Gate>) },
        { path: 'studio/reports/:id', element: S(<Gate perm={[P.rpt.view, P.rpt.manage]}><StudioReportViewPage /></Gate>) },
        { path: 'studio/reports/:id/edit', element: S(<Gate perm={P.rpt.manage}><StudioReportBuilderPage /></Gate>) },
        { path: 'studio/insights', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage]}><StudioInsightsPage /></Gate>) },
        { path: 'studio/dashboards', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage]}><StudioDashboardListPage /></Gate>) },
        { path: 'studio/dashboards/new', element: S(<Gate perm={P.rpt.dashboardManage}><StudioDashboardBuilderPage /></Gate>) },
        { path: 'studio/dashboards/:id', element: S(<Gate perm={[P.rpt.view, P.rpt.manage, P.rpt.dashboardManage]}><StudioDashboardViewPage /></Gate>) },
        { path: 'studio/dashboards/:id/edit', element: S(<Gate perm={P.rpt.dashboardManage}><StudioDashboardBuilderPage /></Gate>) },
        { path: 'reports', element: S(<Gate perm={[P.rpt.view, P.rpt.manage]}><ReportListPage /></Gate>) },
        { path: 'reports/new', element: S(<Gate perm={P.rpt.manage}><ReportEditorPage /></Gate>) },
        { path: 'reports/:id', element: S(<Gate perm={[P.rpt.view, P.rpt.manage]}><ReportViewPage /></Gate>) },
        { path: 'reports/:id/edit', element: S(<Gate perm={P.rpt.manage}><ReportEditorPage /></Gate>) },
        { path: 'dashboards', element: S(<Gate perm={[P.rpt.view, P.rpt.dashboardManage]}><DashboardListPage /></Gate>) },
        { path: 'dashboards/:id', element: S(<Gate perm={[P.rpt.view, P.rpt.dashboardManage]}><DashboardViewPage /></Gate>) },
        { path: 'ai', element: S(<Gate perm={P.ai.use}><AssistantPage /></Gate>) },
        { path: 'ai/proposals', element: S(<Gate perm={[P.ai.use, P.ai.actionConfirm]}><ProposalsPage /></Gate>) },
        { path: 'ai/os', element: S(<Gate perm={P.ai.agentView}><CommandCenterPage /></Gate>) },
        { path: 'ai/os/agents/:id', element: S(<Gate perm={P.ai.agentView}><AgentDetailPage /></Gate>) },
        { path: 'ai/os/runs/:id', element: S(<Gate perm={P.ai.agentView}><AiRunDetailPage /></Gate>) },
        { path: 'ai/:id', element: S(<Gate perm={P.ai.use}><AssistantPage /></Gate>) },
        { path: 'admin/ai', element: S(<Gate perm={P.ai.providerManage}><AiAdminPage /></Gate>) },
        { path: 'approvals', element: S(<ApprovalsPage />) },
        // Đợt 3 – Business Process Center: open to every internal user; the API shows only the modules / steps / documents of their permissions
        { path: 'process-center', element: S(<ProcessCenterPage />) },
        { path: 'process-center/trace/:docType/:id', element: S(<DocumentTracePage />) },
        { path: 'process-center/:module', element: S(<ProcessCenterPage />) },
        { path: 'documents', element: S(<Gate perm={P.doc.view}><DocumentsPage /></Gate>) },
        { path: 'notifications', element: S(<NotificationsPage />) },
        { path: 'me', element: S(<MePage />) },
        { path: 'settings/security', element: S(<SecurityCenterPage />) },
        { path: 'settings/security/watermark', element: S(<Gate perm={P.sec.watermarkManage}><WatermarkSettingsPage /></Gate>) }, // Watermark (V090)
        { path: 'settings/menu', element: S(<MenuSettingsPage />) },
        { path: 'admin/security-policy', element: S(<Gate perm={[P.sec.policyManage, P.sec.incidentManage]}><SecurityPolicyPage /></Gate>) },
        { path: 'admin/security-monitor', element: S(<Gate perm={[P.sec.monitorView, P.sec.incidentManage]}><SecurityMonitorPage /></Gate>) },
        // Export Security Pipeline (V091)
        { path: 'security/export-log', element: S(<Gate perm={P.sec.exportAudit}><ExportAuditPage /></Gate>) },
        { path: 'security/export-policies', element: S(<Gate perm={P.sec.exportManage}><ExportPolicyPage /></Gate>) },
        { path: 'admin/users', element: S(<Gate perm={P.core.userView}><UsersPage /></Gate>) },
        { path: 'admin/roles', element: S(<Gate perm={P.core.roleView}><RolesPage /></Gate>) },
        { path: 'admin/audit', element: S(<Gate perm={P.core.auditView}><AuditPage /></Gate>) },
        { path: 'admin/org', element: S(<Gate perm={P.core.companyView}><OrgPage /></Gate>) },
        { path: 'admin/periods', element: S(<Gate perm={P.core.periodManage}><PeriodsPage /></Gate>) },
        { path: 'admin/workflows', element: S(<Gate perm={P.wf.definitionManage}><WorkflowConfigPage /></Gate>) },
        { path: 'admin/workflows/:id', element: S(<Gate perm={P.wf.definitionManage}><WorkflowDesignerPage /></Gate>) },
        { path: 'admin/hronline', element: S(<Gate perm={P.core.integrationManage}><HrOnlinePage /></Gate>) },
        { path: 'admin/business-config', element: S(<Gate perm={P.core.configManage}><BusinessConfigPage /></Gate>) }, // Đợt 5
        { path: 'admin/custom-fields', element: S(<Gate perm={[P.core.customFieldManage, P.core.configManage]}><CustomFieldsPage /></Gate>) }, // Đợt 7
        { path: 'group', element: S(<Gate perm={[P.grp.consolidationView, P.grp.intercompanyManage]}><GroupConsolidationPage /></Gate>) }, // Đợt 7
        { path: 'delegations', element: S(<DelegationsPage />) },
        { path: '*', element: S(<NotFoundPage />) },
      ],
    }],
  },
]);

export default function App() {
  const bootstrap = useAuth(s => s.bootstrap);
  useEffect(() => {
    setSessionExpiredHandler(() => { useAuth.getState().reset(); queryClient.clear(); });
    setPasswordChangeRequiredHandler(() => { void useAuth.getState().reloadMe().catch(() => undefined); }); // me.mustChangePassword → forced change screen
    setMfaEnrollmentRequiredHandler(() => { void useAuth.getState().reloadMe().catch(() => undefined); }); // me.mfaEnrollRequired → Security Center
    bootstrap();
  }, [bootstrap]);
  return (
    <QueryClientProvider client={queryClient}>
      <RouterProvider router={router} />
      <Toaster />
      <GlobalStepUp />
      <GlobalExportNotice />
    </QueryClientProvider>
  );
}
