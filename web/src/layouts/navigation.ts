import { Compass, Radar, AppWindow, Activity, Scale, Leaf, Building, CalendarCheck, GitBranch, UserCheck, UsersRound, BarChart3, Bot, BotMessageSquare, Cpu, LayoutGrid, Sparkles, Banknote, CalendarRange, ClipboardSignature, HandCoins, Landmark, Receipt, Wallet, Bell, Boxes, ClipboardCheck, ArrowLeftRight, Warehouse, Tractor, Building2, CheckSquare, FileSearch, FileSignature, FileText, ClipboardList, ShoppingCart, Network, FolderKanban, Gavel, LayoutDashboard, ScrollText, Shield, ShieldCheck, Target, Truck, Users, type LucideIcon , ShieldAlert } from 'lucide-react';
import { P } from '../types/permissions';

export interface NavItem { to: string; label: string; icon: LucideIcon; perms?: string[]; end?: boolean }
export interface NavGroup { label: string; items: NavItem[] }

// Only modules that are implemented end-to-end are listed – no placeholder screens (see docs/08-roadmap.md).
export const navGroups: NavGroup[] = [
  { label: 'Tổng quan', items: [
    { to: '/', label: 'Bảng điều khiển', icon: LayoutDashboard, end: true },
    { to: '/intelligence', label: 'Điều hành tổng hợp', icon: Radar, perms: [P.intel.view] },
    { to: '/apps', label: 'Ứng dụng', icon: AppWindow },
    { to: '/approvals', label: 'Phê duyệt', icon: CheckSquare },
    { to: '/delegations', label: 'Ủy quyền phê duyệt', icon: UserCheck },
    { to: '/notifications', label: 'Thông báo', icon: Bell },
  ] },
  { label: 'Dự án', items: [
    { to: '/projects', label: 'Dự án', icon: FolderKanban, perms: [P.prj.view] },
    { to: '/documents', label: 'Tài liệu', icon: FileText, perms: [P.doc.view] },
  ] },
  { label: 'Kinh doanh', items: [
    { to: '/crm', label: 'Cơ hội kinh doanh', icon: Target, perms: [P.crm.view] },
    { to: '/tenders', label: 'Gói thầu', icon: Gavel, perms: [P.tnd.view] },
  ] },
  { label: 'Cung ứng', items: [
    { to: '/purchase-requests', label: 'Đề nghị mua hàng', icon: ClipboardList, perms: [P.pur.requestView] },
    { to: '/rfqs', label: 'Yêu cầu báo giá', icon: FileSearch, perms: [P.rfq.view] },
    { to: '/purchase-orders', label: 'Đơn mua hàng', icon: ShoppingCart, perms: [P.pur.orderView] },
    { to: '/vendors', label: 'Nhà cung cấp', icon: Truck, perms: [P.sup.view] },
  ] },
  { label: 'Kho & thiết bị', items: [
    { to: '/warehouses', label: 'Kho', icon: Warehouse, perms: [P.inv.stockView] },
    { to: '/stock-documents', label: 'Chứng từ kho', icon: ArrowLeftRight, perms: [P.inv.stockView] },
    { to: '/stock-counts', label: 'Kiểm kê', icon: ClipboardCheck, perms: [P.inv.stockView] },
    { to: '/equipment', label: 'Thiết bị', icon: Tractor, perms: [P.eqp.view] },
  ] },
  { label: 'Hợp đồng', items: [
    { to: '/contracts', label: 'Hợp đồng', icon: FileSignature, perms: [P.ctr.view] },
    { to: '/work-packages', label: 'Gói thầu phụ', icon: Network, perms: [P.sub.packageView] },
  ] },
  { label: 'Nghiệm thu & tài chính', items: [
    { to: '/acceptances', label: 'Nghiệm thu', icon: ClipboardSignature, perms: [P.acp.view] },
    { to: '/payment-claims', label: 'Hồ sơ thanh toán', icon: Receipt, perms: [P.acp.claimView] },
    { to: '/payables', label: 'Công nợ phải trả', icon: Wallet, perms: [P.fin.payableView] },
    { to: '/receivables', label: 'Công nợ phải thu', icon: HandCoins, perms: [P.fin.receivableView] },
    { to: '/ap-invoices', label: 'Hóa đơn mua vào', icon: Receipt, perms: [P.fin.payableView] },
    { to: '/payment-plans', label: 'Kế hoạch chi tuần', icon: CalendarRange, perms: [P.pay.planView] },
    { to: '/payment-orders', label: 'Lệnh chi', icon: Banknote, perms: [P.pay.planView] },
    { to: '/bank-accounts', label: 'Tài khoản ngân hàng', icon: Landmark, perms: [P.pay.bankView] },
    { to: '/cashflow', label: 'Dòng tiền', icon: Activity, perms: [P.fin.cashflowView] },
  ] },
  { label: 'Phân tích & AI', items: [
    { to: '/studio', label: 'Report Studio', icon: Compass, perms: [P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage] },
    { to: '/dashboards', label: 'Bảng điều khiển động', icon: LayoutGrid, perms: [P.rpt.view, P.rpt.dashboardManage] },
    { to: '/reports', label: 'Báo cáo', icon: BarChart3, perms: [P.rpt.view, P.rpt.manage] },
    { to: '/benchmark', label: 'Benchmark dự án', icon: Scale, perms: [P.bmk.view] },
    { to: '/sustainability', label: 'Phát triển bền vững', icon: Leaf, perms: [P.esg.view] },
    { to: '/ai', label: 'Trợ lý AI', icon: Sparkles, perms: [P.ai.use] },
    { to: '/ai/proposals', label: 'Đề xuất của AI', icon: BotMessageSquare, perms: [P.ai.use, P.ai.actionConfirm] },
    { to: '/ai/os', label: 'Điều hành AI', icon: Cpu, perms: [P.ai.agentView] },
  ] },
  { label: 'Danh mục', items: [
    { to: '/partners', label: 'Đối tác', icon: Building2, perms: [P.core.partnerView] },
    { to: '/materials', label: 'Vật tư', icon: Boxes, perms: [P.mat.view] },
  ] },
  { label: 'Quản trị', items: [
    { to: '/admin/org', label: 'Cơ cấu tổ chức', icon: Building, perms: [P.core.companyView] },
    { to: '/admin/users', label: 'Người dùng', icon: Users, perms: [P.core.userView] },
    { to: '/admin/roles', label: 'Vai trò & quyền', icon: Shield, perms: [P.core.roleView] },
    { to: '/admin/audit', label: 'Nhật ký hệ thống', icon: ScrollText, perms: [P.core.auditView] },
    { to: '/admin/security-policy', label: 'Chính sách bảo mật', icon: ShieldCheck, perms: [P.sec.policyManage, P.sec.incidentManage] },
    { to: '/admin/security-monitor', label: 'Giám sát bảo mật', icon: ShieldAlert, perms: [P.sec.monitorView, P.sec.incidentManage] },
    { to: '/admin/periods', label: 'Kỳ kế toán', icon: CalendarCheck, perms: [P.core.periodManage] },
    { to: '/admin/workflows', label: 'Quy trình phê duyệt', icon: GitBranch, perms: [P.wf.definitionManage] },
    { to: '/admin/hronline', label: 'Tích hợp HrOnline', icon: UsersRound, perms: [P.core.integrationManage] },
    { to: '/admin/ai', label: 'Cấu hình AI', icon: Bot, perms: [P.ai.providerManage] },
  ] },
];

export const routeTitles: Record<string, string> = {
  '': 'Bảng điều khiển', intelligence: 'Điều hành tổng hợp', apps: 'Ứng dụng', benchmark: 'Benchmark', sustainability: 'Phát triển bền vững', projects: 'Dự án', bim: 'BIM', models: 'Mô hình', partners: 'Đối tác', approvals: 'Phê duyệt', documents: 'Tài liệu', notifications: 'Thông báo',
  materials: 'Vật tư', vendors: 'Nhà cung cấp', rfqs: 'Yêu cầu báo giá', crm: 'Cơ hội kinh doanh', tenders: 'Gói thầu', boqs: 'BOQ',
  'purchase-requests': 'Đề nghị mua hàng', 'purchase-orders': 'Đơn mua hàng', contracts: 'Hợp đồng', variations: 'Phát sinh hợp đồng', 'work-packages': 'Gói thầu phụ',
  warehouses: 'Kho', 'stock-documents': 'Chứng từ kho', 'stock-counts': 'Kiểm kê', equipment: 'Thiết bị',
  acceptances: 'Nghiệm thu', 'payment-claims': 'Hồ sơ thanh toán', payables: 'Công nợ phải trả', cashflow: 'Dòng tiền', receivables: 'Công nợ phải thu', 'ap-invoices': 'Hóa đơn mua vào',
  'payment-plans': 'Kế hoạch chi tuần', 'payment-orders': 'Lệnh chi', 'bank-accounts': 'Tài khoản ngân hàng',
  portal: 'Cổng NCC', orders: 'Đơn đặt hàng', files: 'Tài liệu', profile: 'Hồ sơ năng lực', account: 'Tài khoản',
  studio: 'Report Studio', model: 'Mô hình dữ liệu', explore: 'Khám phá số liệu', reports: 'Báo cáo', dashboards: 'Bảng điều khiển động', ai: 'Trợ lý AI', proposals: 'Đề xuất của AI', os: 'Điều hành AI', runs: 'Lượt chạy', agents: 'Agent',
  admin: 'Quản trị', users: 'Người dùng', roles: 'Vai trò & quyền', audit: 'Nhật ký hệ thống', org: 'Cơ cấu tổ chức', periods: 'Kỳ kế toán', workflows: 'Quy trình phê duyệt', hronline: 'Tích hợp HrOnline',
  delegations: 'Ủy quyền phê duyệt', me: 'Cá nhân', settings: 'Cài đặt', security: 'Bảo mật', 'security-policy': 'Chính sách bảo mật', 'security-monitor': 'Giám sát bảo mật', new: 'Tạo mới', edit: 'Chỉnh sửa',
};
