import { Calculator, Forklift, Package, Wrench, Compass, Radar, AppWindow, Activity, Scale, Leaf, Building, CalendarCheck, GitBranch, UserCheck, UsersRound, BarChart3, Bot, BotMessageSquare, Cpu, LayoutGrid, Sparkles, Banknote, CalendarRange, ClipboardSignature, HandCoins, Landmark, Receipt, Wallet, Bell, Boxes, ClipboardCheck, ArrowLeftRight, Warehouse, Tractor, Building2, CheckSquare, FileSearch, FileSignature, FileText, ClipboardList, ShoppingCart, Network, FolderKanban, Gavel, LayoutDashboard, ScrollText, Shield, ShieldCheck, Target, Truck, Users, type LucideIcon , ShieldAlert } from 'lucide-react';
import { P } from '../types/permissions';

export interface NavItem { to: string; label: string; icon: LucideIcon; perms?: string[]; end?: boolean; keywords?: string }
export interface NavGroup { key: string; label: string; icon: LucideIcon; items: NavItem[] }

/**
 * Main menu, grouped by the company's workflow: own work → sales → project delivery → procurement → site stock → money →
 * analysis → AI → administration. Only modules that are implemented end-to-end are listed – no placeholder screens (see docs/08-roadmap.md).
 * Visibility here is UX only: every route is gated again and every API checks the permission on the server.
 */
export const navGroups: NavGroup[] = [
  { key: 'home', label: 'Tổng quan', icon: LayoutDashboard, items: [
    { to: '/', label: 'Bảng điều khiển', icon: LayoutDashboard, end: true, keywords: 'trang chu dashboard' },
    { to: '/approvals', label: 'Phê duyệt', icon: CheckSquare, keywords: 'duyet cho duyet' },
    { to: '/delegations', label: 'Ủy quyền phê duyệt', icon: UserCheck },
    { to: '/notifications', label: 'Thông báo', icon: Bell, keywords: 'cong viec' },
    { to: '/apps', label: 'Ứng dụng', icon: AppWindow },
  ] },
  { key: 'sales', label: 'Kinh doanh & đấu thầu', icon: Target, items: [
    { to: '/crm', label: 'Cơ hội kinh doanh', icon: Target, perms: [P.crm.view], keywords: 'crm khach hang' },
    { to: '/tenders', label: 'Gói thầu', icon: Gavel, perms: [P.tnd.view], keywords: 'dau thau ho so moi thau' },
    { to: '/contracts/revenue', label: 'Hợp đồng chủ đầu tư', icon: HandCoins, perms: [P.ctr.view], keywords: 'hop dong doanh thu dau ra tong thau' },
    { to: '/partners', label: 'Đối tác', icon: Building2, perms: [P.core.partnerView], keywords: 'khach hang chu dau tu nha thau' },
  ] },
  { key: 'estimate', label: 'Dự toán công trình', icon: Calculator, items: [
    { to: '/boqs', label: 'Dự toán & BOQ', icon: Calculator, perms: [P.est.boqView], keywords: 'du toan boq khoi luong don gia tien luong cong trinh' },
  ] },
  { key: 'projects', label: 'Dự án & thi công', icon: FolderKanban, items: [
    { to: '/projects', label: 'Dự án', icon: FolderKanban, perms: [P.prj.view], keywords: 'thi cong hien truong tien do bim' },
    { to: '/work-packages', label: 'Gói thầu phụ', icon: Network, perms: [P.sub.packageView], keywords: 'thau phu' },
    { to: '/contracts/subcontract', label: 'Hợp đồng thầu phụ', icon: FileSignature, perms: [P.ctr.view], keywords: 'giao khoan' },
    { to: '/acceptances', label: 'Nghiệm thu', icon: ClipboardSignature, perms: [P.acp.view], keywords: 'khoi luong' },
    { to: '/documents', label: 'Tài liệu', icon: FileText, perms: [P.doc.view], keywords: 'ho so van ban' },
  ] },
  { key: 'supply', label: 'Mua hàng', icon: ShoppingCart, items: [
    { to: '/purchase-requests', label: 'Đề nghị mua hàng', icon: ClipboardList, perms: [P.pur.requestView], keywords: 'pr' },
    { to: '/rfqs', label: 'Yêu cầu báo giá', icon: FileSearch, perms: [P.rfq.view], keywords: 'rfq bao gia' },
    { to: '/purchase-orders', label: 'Đơn mua hàng', icon: ShoppingCart, perms: [P.pur.orderView], keywords: 'po dat hang' },
    { to: '/contracts/supply', label: 'Hợp đồng cung cấp vật tư', icon: Package, perms: [P.ctr.view], keywords: 'hop dong mua hang nguyen tac' },
    { to: '/contracts/service', label: 'Hợp đồng dịch vụ', icon: Wrench, perms: [P.ctr.view], keywords: 'tu van thiet ke giam sat thi nghiem van chuyen' },
    { to: '/vendors', label: 'Nhà cung cấp', icon: Truck, perms: [P.sup.view], keywords: 'ncc' },
    { to: '/materials', label: 'Vật tư', icon: Boxes, perms: [P.mat.view], keywords: 'danh muc vat lieu' },
  ] },
  { key: 'stock', label: 'Kho & thiết bị', icon: Warehouse, items: [
    { to: '/warehouses', label: 'Kho', icon: Warehouse, perms: [P.inv.stockView], keywords: 'ton kho' },
    { to: '/stock-documents', label: 'Chứng từ kho', icon: ArrowLeftRight, perms: [P.inv.stockView], keywords: 'nhap xuat chuyen kho' },
    { to: '/stock-counts', label: 'Kiểm kê', icon: ClipboardCheck, perms: [P.inv.stockView] },
    { to: '/equipment', label: 'Thiết bị', icon: Tractor, perms: [P.eqp.view], keywords: 'may moc xe' },
    { to: '/contracts/equipment-rental', label: 'Hợp đồng thuê thiết bị', icon: Forklift, perms: [P.ctr.view], keywords: 'thue may' },
  ] },
  { key: 'finance', label: 'Tài chính', icon: Wallet, items: [
    { to: '/payment-claims', label: 'Hồ sơ thanh toán', icon: Receipt, perms: [P.acp.claimView] },
    { to: '/receivables', label: 'Công nợ phải thu', icon: HandCoins, perms: [P.fin.receivableView], keywords: 'thu tien' },
    { to: '/payables', label: 'Công nợ phải trả', icon: Wallet, perms: [P.fin.payableView], keywords: 'tra tien' },
    { to: '/ap-invoices', label: 'Hóa đơn mua vào', icon: Receipt, perms: [P.fin.payableView], keywords: 'vat' },
    { to: '/payment-plans', label: 'Kế hoạch chi tuần', icon: CalendarRange, perms: [P.pay.planView] },
    { to: '/payment-orders', label: 'Lệnh chi', icon: Banknote, perms: [P.pay.planView], keywords: 'uy nhiem chi' },
    { to: '/bank-accounts', label: 'Tài khoản ngân hàng', icon: Landmark, perms: [P.pay.bankView] },
    { to: '/cashflow', label: 'Dòng tiền', icon: Activity, perms: [P.fin.cashflowView], keywords: 'von luu dong' },
  ] },
  { key: 'insight', label: 'Báo cáo & phân tích', icon: BarChart3, items: [
    { to: '/intelligence', label: 'Điều hành tổng hợp', icon: Radar, perms: [P.intel.view], keywords: 'ceo cfo 360' },
    { to: '/contracts', label: 'Tất cả hợp đồng', icon: FileSignature, perms: [P.ctr.view], end: true, keywords: 'hop dong tong hop phat sinh' },
    { to: '/reports', label: 'Báo cáo', icon: BarChart3, perms: [P.rpt.view, P.rpt.manage] },
    { to: '/dashboards', label: 'Bảng điều khiển động', icon: LayoutGrid, perms: [P.rpt.view, P.rpt.dashboardManage] },
    { to: '/studio', label: 'Report Studio', icon: Compass, perms: [P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage] },
    { to: '/benchmark', label: 'Benchmark dự án', icon: Scale, perms: [P.bmk.view], keywords: 'so sanh' },
    { to: '/sustainability', label: 'Phát triển bền vững', icon: Leaf, perms: [P.esg.view], keywords: 'esg carbon phat thai' },
  ] },
  { key: 'ai', label: 'Trợ lý AI', icon: Sparkles, items: [
    { to: '/ai', label: 'Trợ lý AI', icon: Sparkles, perms: [P.ai.use], end: true, keywords: 'chat hoi dap' },
    { to: '/ai/proposals', label: 'Đề xuất của AI', icon: BotMessageSquare, perms: [P.ai.use, P.ai.actionConfirm] },
    { to: '/ai/os', label: 'Điều hành AI', icon: Cpu, perms: [P.ai.agentView], keywords: 'agent' },
  ] },
  { key: 'admin', label: 'Quản trị hệ thống', icon: Shield, items: [
    { to: '/admin/users', label: 'Người dùng', icon: Users, perms: [P.core.userView], keywords: 'tai khoan nhan vien' },
    { to: '/admin/roles', label: 'Vai trò & quyền', icon: Shield, perms: [P.core.roleView], keywords: 'phan quyen' },
    { to: '/admin/org', label: 'Cơ cấu tổ chức', icon: Building, perms: [P.core.companyView], keywords: 'cong ty phong ban' },
    { to: '/admin/workflows', label: 'Quy trình phê duyệt', icon: GitBranch, perms: [P.wf.definitionManage] },
    { to: '/admin/periods', label: 'Kỳ kế toán', icon: CalendarCheck, perms: [P.core.periodManage], keywords: 'khoa so' },
    { to: '/admin/security-policy', label: 'Chính sách bảo mật', icon: ShieldCheck, perms: [P.sec.policyManage, P.sec.incidentManage] },
    { to: '/admin/security-monitor', label: 'Giám sát bảo mật', icon: ShieldAlert, perms: [P.sec.monitorView, P.sec.incidentManage] },
    { to: '/admin/audit', label: 'Nhật ký hệ thống', icon: ScrollText, perms: [P.core.auditView], keywords: 'audit log' },
    { to: '/admin/hronline', label: 'Tích hợp HrOnline', icon: UsersRound, perms: [P.core.integrationManage], keywords: 'nhan su' },
    { to: '/admin/ai', label: 'Cấu hình AI', icon: Bot, perms: [P.ai.providerManage] },
  ] },
];

/** Lower-case, accent-free text so "ke toan", "kế toán" and "KE TOAN" all match. */
export const fold = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase();

export const allNavItems = (): NavItem[] => navGroups.flatMap(g => g.items);

/** The group whose item owns the current path (longest matching prefix), so it opens by itself. */
export function groupOfPath(pathname: string): string | undefined {
  let best: { key: string; len: number } | undefined;
  for (const g of navGroups) for (const i of g.items) {
    const hit = i.to === '/' ? pathname === '/' : pathname === i.to || pathname.startsWith(i.to + '/');
    if (hit && (!best || i.to.length > best.len)) best = { key: g.key, len: i.to.length };
  }
  return best?.key;
}

export const routeTitles: Record<string, string> = {
  '': 'Bảng điều khiển', intelligence: 'Điều hành tổng hợp', apps: 'Ứng dụng', benchmark: 'Benchmark', sustainability: 'Phát triển bền vững', projects: 'Dự án', bim: 'BIM', models: 'Mô hình', partners: 'Đối tác', approvals: 'Phê duyệt', documents: 'Tài liệu', notifications: 'Thông báo',
  materials: 'Vật tư', vendors: 'Nhà cung cấp', rfqs: 'Yêu cầu báo giá', crm: 'Cơ hội kinh doanh', tenders: 'Gói thầu', boqs: 'Dự toán công trình',
  'purchase-requests': 'Đề nghị mua hàng', 'purchase-orders': 'Đơn mua hàng', contracts: 'Hợp đồng', revenue: 'HĐ chủ đầu tư', subcontract: 'HĐ thầu phụ', supply: 'HĐ cung cấp vật tư', service: 'HĐ dịch vụ', 'equipment-rental': 'HĐ thuê thiết bị', variations: 'Phát sinh hợp đồng', 'work-packages': 'Gói thầu phụ',
  warehouses: 'Kho', 'stock-documents': 'Chứng từ kho', 'stock-counts': 'Kiểm kê', equipment: 'Thiết bị',
  acceptances: 'Nghiệm thu', 'payment-claims': 'Hồ sơ thanh toán', payables: 'Công nợ phải trả', cashflow: 'Dòng tiền', receivables: 'Công nợ phải thu', 'ap-invoices': 'Hóa đơn mua vào',
  'payment-plans': 'Kế hoạch chi tuần', 'payment-orders': 'Lệnh chi', 'bank-accounts': 'Tài khoản ngân hàng',
  portal: 'Cổng NCC', orders: 'Đơn đặt hàng', files: 'Tài liệu', profile: 'Hồ sơ năng lực', account: 'Tài khoản',
  studio: 'Report Studio', model: 'Mô hình dữ liệu', explore: 'Khám phá số liệu', reports: 'Báo cáo', dashboards: 'Bảng điều khiển động', ai: 'Trợ lý AI', proposals: 'Đề xuất của AI', os: 'Điều hành AI', runs: 'Lượt chạy', agents: 'Agent',
  admin: 'Quản trị', users: 'Người dùng', roles: 'Vai trò & quyền', audit: 'Nhật ký hệ thống', org: 'Cơ cấu tổ chức', periods: 'Kỳ kế toán', workflows: 'Quy trình phê duyệt', hronline: 'Tích hợp HrOnline',
  delegations: 'Ủy quyền phê duyệt', me: 'Cá nhân', settings: 'Cài đặt', security: 'Bảo mật', 'security-policy': 'Chính sách bảo mật', 'security-monitor': 'Giám sát bảo mật', new: 'Tạo mới', edit: 'Chỉnh sửa', qr: 'Đăng nhập QR', scan: 'Quét mã QR',
};
