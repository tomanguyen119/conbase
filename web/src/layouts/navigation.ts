import { BookOpenCheck, Coins, FileBarChart, Library, Repeat, Settings2, ClipboardX, Zap, BookOpen, SlidersHorizontal, Calculator, Forklift, Package, Wrench, Compass, Radar, AppWindow, Activity, Scale, Leaf, Building, CalendarCheck, GitBranch, UserCheck, UsersRound, Bot, BotMessageSquare, Cpu, LayoutGrid, Sparkles, Banknote, CalendarRange, ClipboardSignature, HandCoins, Landmark, Receipt, Wallet, Bell, Boxes, ClipboardCheck, ArrowLeftRight, Tractor, Building2, CheckSquare, FileSearch, FileText, ClipboardList, LayoutDashboard, ScrollText, Shield, ShieldCheck, Target, Truck, Users, type LucideIcon, ShieldAlert, FolderOpen, Sigma, ListTodo } from 'lucide-react';
import { P } from '../types/permissions';
import { ModuleBudget, ModuleConstruction, ModuleContract, ModuleCost, ModuleEstimate, ModuleProject, ModulePurchasing, ModuleReport, ModuleStock, ModuleSubcontract } from '../components/brand/moduleIcons';

export interface NavItem { to: string; label: string; icon: LucideIcon; perms?: string[]; end?: boolean; keywords?: string }
export interface NavGroup { key: string; label: string; icon: LucideIcon; items: NavItem[] }

/**
 * Main menu, grouped by the company's workflow (docs/17-data-flows.md): own work → sales (investor) → construction → site requests →
 * purchasing → assets → site stock → accounting & finance → analysis & AI → catalogues → system. Each user can rearrange it (Tùy chỉnh menu). Only modules that are implemented end-to-end are listed – no placeholder screens (see docs/08-roadmap.md).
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
  // investor side: who we build for → opportunity / tender → investor contract → completed value → payment requests
  { key: 'sales', label: 'Kinh doanh', icon: Target, items: [
    { to: '/partners', label: 'Chủ đầu tư & đối tác', icon: Building2, perms: [P.core.partnerView], keywords: 'danh sach chu dau tu khach hang doi tac' },
    { to: '/crm', label: 'Cơ hội kinh doanh', icon: Target, perms: [P.crm.view], keywords: 'crm khach hang' },
    { to: '/tenders', label: 'Gói thầu', icon: ModuleEstimate, perms: [P.tnd.view], keywords: 'dau thau ho so moi thau bid no-bid' },
    { to: '/contracts/revenue', label: 'Hợp đồng chủ đầu tư', icon: HandCoins, perms: [P.ctr.view], keywords: 'hop dong doanh thu dau ra tong thau' },
    { to: '/guarantees', label: 'Chứng thư bảo lãnh', icon: ShieldCheck, perms: [P.ctr.view, P.tnd.view], keywords: 'bao lanh du thau thuc hien hop dong tam ung bao hanh ngan hang het han gia han giai toa' },
    { to: '/acceptances/investor', label: 'Xác nhận giá trị hoàn thành', icon: ClipboardSignature, perms: [P.acp.view], keywords: 'nghiem thu chu dau tu khoi luong luy ke' },
    { to: '/payment-claims/investor', label: 'Đề nghị thanh toán chủ đầu tư', icon: Receipt, perms: [P.acp.claimView], keywords: 'tam ung thanh toan quyet toan thu tien' },
    { to: '/ar-invoices', label: 'Hóa đơn bán ra', icon: FileText, perms: [P.fin.receivableView], keywords: 'hoa don gtgt vat dau ra xuat hoa don khach hang chu dau tu' },
    { to: '/receipt-vouchers', label: 'Phiếu thu', icon: Banknote, perms: [P.fin.receivableView], keywords: 'thu tien khach hang chu dau tu phan bo cong no sao ke giay bao co' },
  ] },
  // delivery: project → estimate → work packages → subcontracts → subcontractor volumes → their payment requests
  { key: 'projects', label: 'Thi công', icon: ModuleConstruction, items: [
    { to: '/projects', label: 'Dự án', icon: ModuleProject, perms: [P.prj.view], keywords: 'danh sach du an thi cong hien truong tien do bim' },
    { to: '/boqs', label: 'Dự toán thi công & BOQ', icon: ModuleEstimate, perms: [P.est.boqView], keywords: 'du toan boq khoi luong don gia tien luong cong trinh' },
    { to: '/estimate-files', label: 'Hồ sơ dự toán', icon: FolderOpen, perms: [P.est.boqView], end: true, keywords: 'du toan thiet ke du thau hop dong thi cong noi bo dieu chinh quyet toan tong muc dau tu phuong an phien ban dien giai khoi luong' },
    { to: '/estimate-files/settings', label: 'Loại hồ sơ dự toán', icon: Settings2, perms: [P.est.configManage], keywords: 'cau hinh bat tat tong muc dau tu' },
    { to: '/work-packages', label: 'Gói thầu phụ', icon: ModuleSubcontract, perms: [P.sub.packageView], keywords: 'goi thau thau phu tim nha thau' },
    { to: '/contracts/subcontract', label: 'Hợp đồng thầu phụ', icon: ModuleContract, perms: [P.ctr.view], keywords: 'giao khoan' },
    { to: '/acceptances/subcontract', label: 'Nghiệm thu khối lượng thầu phụ', icon: ClipboardCheck, perms: [P.acp.view], keywords: 'xac nhan khoi luong hoan thanh luy ke dot' },
    { to: '/payment-claims/subcontract', label: 'Đề nghị thanh toán thầu phụ', icon: Receipt, perms: [P.acp.claimView], keywords: 'tam ung thanh toan quyet toan' },
    { to: '/work-management', label: 'Quản lý công việc', icon: ListTodo, perms: [P.work.view], keywords: 'cong viec giao viec viec cua toi kanban nhac viec duyet hoan thanh checklist' },
    { to: '/documents', label: 'Tài liệu', icon: FileText, perms: [P.doc.view], keywords: 'ho so van ban' },
  ] },
  // estimating library: legal basis → resources → norm books → price books → lookup (decisions 2 and 4: official data imported from files, validity from the legal document)
  { key: 'estimation', label: 'Thư viện dự toán', icon: ModuleEstimate, items: [
    { to: '/est-library/norm-lookup', label: 'Tra cứu định mức', icon: FileSearch, perms: [P.est.libraryView], keywords: 'tim dinh muc ma hieu cong tac gan dung so sanh' },
    { to: '/est-library/norm-sets', label: 'Bộ định mức', icon: BookOpen, perms: [P.est.libraryView], keywords: 'dinh muc nha nuoc dia phuong doanh nghiep du an hao phi vat lieu nhan cong may' },
    { to: '/est-library/price-sets', label: 'Bộ giá tài nguyên', icon: Coins, perms: [P.est.libraryView], keywords: 'don gia cong bo gia vat lieu ca may nhan cong bao gia thi truong' },
    { to: '/est-library/resources', label: 'Tài nguyên dự toán', icon: Boxes, perms: [P.est.libraryView], keywords: 'vat lieu nhan cong bac tho may thi cong nhien lieu' },
    { to: '/est-library/legal-docs', label: 'Văn bản pháp lý', icon: Scale, perms: [P.est.libraryView], keywords: 'thong tu nghi dinh quyet dinh cong bo hieu luc thay the' },
    { to: '/est-calc-templates', label: 'Mẫu tổng hợp kinh phí', icon: Sigma, perms: [P.est.boqView], keywords: 'tong hop chi phi chung loi nhuan thu nhap chiu thue tinh truoc gtgt vat ty le cong thuc' },
  ] },
  // site requests are the start of purchasing
  { key: 'requests', label: 'Phiếu yêu cầu', icon: ClipboardList, items: [
    { to: '/purchase-requests', label: 'Phiếu yêu cầu vật tư', icon: ClipboardList, perms: [P.pur.requestView], keywords: 'de nghi mua hang pr yeu cau vat tu' },
    { to: '/expense-requests', label: 'Phiếu yêu cầu thanh toán chi phí', icon: Zap, perms: [P.fin.expenseView], keywords: 'dien nuoc thue nha nhien lieu xang dau chi phi nho le van phong pham' },
  ] },
  { key: 'supply', label: 'Mua hàng', icon: ModulePurchasing, items: [
    { to: '/purchase-plans', label: 'Kế hoạch mua hàng', icon: CalendarRange, perms: [P.pur.orderView], end: true, keywords: 'phan bo phan cong nhan vien mua hang' },
    { to: '/purchase-plans/my-tasks', label: 'Việc mua hàng của tôi', icon: CheckSquare, perms: [P.pur.orderView], keywords: 'viec duoc giao mua' },
    { to: '/rfqs', label: 'Yêu cầu báo giá', icon: FileSearch, perms: [P.rfq.view], keywords: 'rfq bao gia so sanh' },
    { to: '/contracts/supply', label: 'Hợp đồng nhà cung cấp', icon: Package, perms: [P.ctr.view], keywords: 'hop dong mua hang nguyen tac cung cap vat tu' },
    { to: '/contracts/service', label: 'Hợp đồng dịch vụ', icon: Wrench, perms: [P.ctr.view], keywords: 'tu van thiet ke giam sat thi nghiem van chuyen' },
    { to: '/purchase-orders', label: 'Đơn hàng nhà cung cấp', icon: ModulePurchasing, perms: [P.pur.orderView], keywords: 'po don mua hang dat hang' },
    { to: '/po-matching', label: 'Đối chiếu đơn hàng – hóa đơn', icon: Scale, perms: [P.pur.orderView, P.fin.payableView], keywords: 'doi chieu 3 ben nhap kho hoa don hang ve chua co hoa don' },
    { to: '/supplier-payments', label: 'Đề nghị thanh toán NCC', icon: HandCoins, perms: [P.pur.orderView, P.fin.payableView], keywords: 'tam ung thanh toan quyet toan nha cung cap thu hoi' },
  ] },
  { key: 'assets', label: 'Tài sản', icon: Tractor, items: [
    { to: '/equipment', label: 'Danh sách tài sản', icon: Tractor, perms: [P.eqp.view], keywords: 'thiet bi may moc xe sua chua bao duong kiem tra thanh ly' },
    { to: '/contracts/equipment-rental', label: 'Hợp đồng thuê thiết bị', icon: Forklift, perms: [P.ctr.view], keywords: 'thue may' },
    { to: '/asset-counts', label: 'Kiểm kê tài sản', icon: ClipboardCheck, perms: [P.eqp.view], keywords: 'kiem ke tscd tai san co dinh 05-tscd doi chieu' },
    { to: '/equipment-depreciation', label: 'Trích khấu hao', icon: Calculator, perms: [P.eqp.view], keywords: 'khau hao tscd tai san co dinh phan bo chi phi du an ky' },
  ] },
  { key: 'stock', label: 'Kho công trình', icon: ModuleStock, items: [
    { to: '/warehouses', label: 'Danh sách kho', icon: ModuleStock, perms: [P.inv.stockView], keywords: 'ton kho bao cao ton' },
    { to: '/pending-receipts', label: 'Đơn hàng chờ nhận', icon: Truck, perms: [P.inv.stockView], keywords: 'thong bao nhap kho thu kho don da duyet' },
    { to: '/receipt-discrepancies', label: 'Biên bản sai lệch giao nhận', icon: ClipboardX, perms: [P.inv.stockView, P.pur.orderView], keywords: 'thieu thua hong sai chung loai giao hang' },
    { to: '/stock-documents', label: 'Chứng từ kho', icon: ArrowLeftRight, perms: [P.inv.stockView], keywords: 'phieu nhap xuat chuyen kho' },
    { to: '/stock-counts', label: 'Kiểm kê', icon: ClipboardCheck, perms: [P.inv.stockView] },
  ] },
  // every payment request ends here: dossier → payment plan → payment order → debts → bank
  { key: 'finance', label: 'Kế toán & tài chính', icon: ModuleBudget, items: [
    { to: '/payment-claims', label: 'Hồ sơ thanh toán', icon: Receipt, perms: [P.acp.claimView], end: true, keywords: 'tap trung de nghi thanh toan' },
    { to: '/payment-plans', label: 'Kế hoạch chi', icon: ModuleBudget, perms: [P.pay.planView], keywords: 'ke hoach chi tuan' },
    { to: '/payment-orders', label: 'Lệnh chi', icon: Banknote, perms: [P.pay.planView], keywords: 'uy nhiem chi' },
    { to: '/payables', label: 'Công nợ phải trả', icon: Wallet, perms: [P.fin.payableView], keywords: 'tra tien' },
    { to: '/receivables', label: 'Công nợ phải thu', icon: HandCoins, perms: [P.fin.receivableView], keywords: 'thu tien' },
    { to: '/ap-invoices', label: 'Hóa đơn mua vào', icon: Receipt, perms: [P.fin.payableView], keywords: 'vat' },
    { to: '/bank-accounts', label: 'Ngân hàng & quỹ tiền mặt', icon: Landmark, perms: [P.pay.bankView], keywords: 'tai khoan ngan hang quy tien mat so du' },
    { to: '/cashflow', label: 'Dòng tiền', icon: Activity, perms: [P.fin.cashflowView], keywords: 'von luu dong' },
    { to: '/admin/periods', label: 'Kỳ kế toán', icon: CalendarCheck, perms: [P.core.periodManage], keywords: 'khoa so' },
    { to: '/contracts', label: 'Tất cả hợp đồng', icon: ModuleContract, perms: [P.ctr.view], end: true, keywords: 'hop dong tong hop phat sinh bao lanh' },
  ] },
  { key: 'accounting', label: 'Sổ sách kế toán', icon: BookOpenCheck, items: [
    { to: '/gl/journal', label: 'Sổ nhật ký chung', icon: BookOpenCheck, perms: [P.fin.glView], keywords: 'but toan dinh khoan so nhat ky ke toan tt99 thu cong so du dau ky' },
    { to: '/gl/reports', label: 'Sổ cái & cân đối phát sinh', icon: Library, perms: [P.fin.glView], keywords: 'so cai bang can doi so phat sinh tai khoan so chi tiet' },
    { to: '/gl/closing', label: 'Kết chuyển cuối kỳ', icon: Repeat, perms: [P.fin.glView], keywords: 'ket chuyen gia von 632 911 421 thue tndn khau tru gtgt lai lo' },
    { to: '/gl/statements', label: 'Báo cáo tài chính', icon: FileBarChart, perms: [P.fin.glView], keywords: 'bctc b01 b02 b03 bang can doi ke toan tinh hinh tai chinh ket qua kinh doanh luu chuyen tien te' },
    { to: '/gl/tax-returns', label: 'Tờ khai thuế', icon: FileText, perms: [P.fin.glView], keywords: 'to khai thue gtgt 01/gtgt tndn tam nop quyet toan 03/tndn htkk ke khai' },
    { to: '/gl/fx', label: 'Tỷ giá & ngoại tệ', icon: Coins, perms: [P.fin.glView], keywords: 'ty gia ngoai te usd eur danh gia lai chenh lech ty gia 413 515 635 1122' },
    { to: '/gl/setup', label: 'Thiết lập kế toán', icon: Settings2, perms: [P.fin.glView], keywords: 'he thong tai khoan tt99 dinh khoan tu dong doi chieu so cai' },
  ] },
  { key: 'insight', label: 'Phân tích & AI', icon: ModuleReport, items: [
    { to: '/intelligence', label: 'Điều hành tổng hợp', icon: Radar, perms: [P.intel.view], keywords: 'ceo cfo 360' },
    { to: '/studio', label: 'Report Studio', icon: Compass, perms: [P.rpt.view, P.rpt.manage, P.rpt.dashboardManage, P.rpt.modelManage, P.rpt.dataSourceManage] },
    { to: '/dashboards', label: 'Bảng điều khiển động', icon: LayoutGrid, perms: [P.rpt.view, P.rpt.dashboardManage] },
    { to: '/reports', label: 'Báo cáo', icon: ModuleReport, perms: [P.rpt.view, P.rpt.manage] },
    { to: '/benchmark', label: 'Benchmark dự án', icon: Scale, perms: [P.bmk.view], keywords: 'so sanh' },
    { to: '/sustainability', label: 'Phát triển bền vững', icon: Leaf, perms: [P.esg.view], keywords: 'esg carbon phat thai' },
    { to: '/ai', label: 'Trợ lý AI', icon: Sparkles, perms: [P.ai.use], end: true, keywords: 'chat hoi dap' },
    { to: '/ai/proposals', label: 'Đề xuất AI', icon: BotMessageSquare, perms: [P.ai.use, P.ai.actionConfirm] },
    { to: '/ai/os', label: 'Điều hành AI', icon: Cpu, perms: [P.ai.agentView], keywords: 'agent' },
  ] },
  { key: 'catalog', label: 'Danh mục', icon: BookOpen, items: [
    { to: '/vendors', label: 'Nhà cung cấp & thầu phụ', icon: ModuleSubcontract, perms: [P.sup.view], keywords: 'ncc thau phu nang luc' },
    { to: '/materials', label: 'Danh mục vật tư', icon: ModuleStock, perms: [P.mat.view], keywords: 'vat lieu' },
    { to: '/cost-codes', label: 'Mã chi phí (CBS)', icon: ModuleCost, perms: [P.est.boqView], keywords: 'cbs ma chi phi khoan muc phan bo truc tiep gian tiep' },
  ] },
  // Export Security Pipeline (V091) – the "Hệ thống" group is full (10 items), security screens get their own group
  { key: 'security', label: 'Bảo mật', icon: ShieldCheck, items: [
    { to: '/security/export-log', label: 'Lịch sử xuất tài liệu', icon: FileSearch, perms: [P.sec.exportAudit], keywords: 'nhat ky xuat file tai xuong in watermark ro ri du lieu dlp' },
    { to: '/security/export-policies', label: 'Chính sách xuất tài liệu', icon: ShieldAlert, perms: [P.sec.exportManage], keywords: 'chan xuat phe duyet xac thuc 2 lop gioi han dong phan loai mat dlp' },
    { to: '/settings/security/watermark', label: 'Watermark', icon: ShieldCheck, perms: [P.sec.watermarkManage], keywords: 'dau chim hinh mo ban quyen tai lieu noi bo' },
  ] },
  { key: 'admin', label: 'Hệ thống', icon: Shield, items: [
    { to: '/admin/org', label: 'Cơ cấu tổ chức', icon: Building, perms: [P.core.companyView], keywords: 'cong ty phong ban' },
    { to: '/admin/users', label: 'Người dùng', icon: Users, perms: [P.core.userView], keywords: 'tai khoan nhan vien' },
    { to: '/admin/roles', label: 'Vai trò & quyền', icon: Shield, perms: [P.core.roleView], keywords: 'phan quyen' },
    { to: '/admin/audit', label: 'Nhật ký hệ thống', icon: ScrollText, perms: [P.core.auditView], keywords: 'audit log' },
    { to: '/admin/security-policy', label: 'Chính sách bảo mật', icon: ShieldCheck, perms: [P.sec.policyManage, P.sec.incidentManage] },
    { to: '/admin/security-monitor', label: 'Giám sát bảo mật', icon: ShieldAlert, perms: [P.sec.monitorView, P.sec.incidentManage] },
    { to: '/admin/workflows', label: 'Quy trình duyệt', icon: GitBranch, perms: [P.wf.definitionManage], keywords: 'phe duyet' },
    { to: '/admin/hronline', label: 'Tích hợp HrOnline', icon: UsersRound, perms: [P.core.integrationManage], keywords: 'nhan su' },
    { to: '/admin/ai', label: 'Cấu hình AI', icon: Bot, perms: [P.ai.providerManage] },
    { to: '/settings/menu', label: 'Tùy chỉnh menu', icon: SlidersHorizontal, keywords: 'sap xep menu an hien' },
  ] },
];

/** Titles for paths whose last segment alone is ambiguous (e.g. "subcontract" is a contract kind and a view of acceptances). */
export const pathTitles: Record<string, string> = Object.fromEntries(
  navGroups.flatMap(g => g.items).filter(i => i.to.split('/').length > 2 && !i.to.startsWith('/admin') && !i.to.startsWith('/ai') && !i.to.startsWith('/settings')).map(i => [i.to, i.label]),
);

/** Lower-case, accent-free text so "ke toan", "kế toán" and "KE TOAN" all match. */
export const fold = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase();

export const allNavItems = (): NavItem[] => navGroups.flatMap(g => g.items);

/** The group whose item owns the current path (longest matching prefix), so it opens by itself. */
export function groupOfPath(pathname: string, groups: NavGroup[] = navGroups): string | undefined {
  let best: { key: string; len: number } | undefined;
  for (const g of groups) for (const i of g.items) {
    const hit = i.to === '/' ? pathname === '/' : pathname === i.to || pathname.startsWith(i.to + '/');
    if (hit && (!best || i.to.length > best.len)) best = { key: g.key, len: i.to.length };
  }
  return best?.key;
}

export const routeTitles: Record<string, string> = {
  '': 'Bảng điều khiển', 'work-management': 'Quản lý công việc', intelligence: 'Điều hành tổng hợp', apps: 'Ứng dụng', benchmark: 'Benchmark', sustainability: 'Phát triển bền vững', projects: 'Dự án', bim: 'BIM', models: 'Mô hình', partners: 'Chủ đầu tư & đối tác', approvals: 'Phê duyệt', documents: 'Tài liệu', notifications: 'Thông báo',
  materials: 'Vật tư', vendors: 'Nhà cung cấp', rfqs: 'Yêu cầu báo giá', crm: 'Cơ hội kinh doanh', tenders: 'Gói thầu', boqs: 'Dự toán công trình', 'estimate-files': 'Hồ sơ dự toán', 'est-library': 'Thư viện dự toán', 'norm-lookup': 'Tra cứu định mức', 'norm-sets': 'Bộ định mức', 'price-sets': 'Bộ giá tài nguyên', resources: 'Tài nguyên dự toán', 'legal-docs': 'Văn bản pháp lý', 'est-calc-templates': 'Mẫu tổng hợp kinh phí', estimates: 'Dự toán', sheet: 'Bảng dự toán', compare: 'So sánh', 'contract-margin': 'Lãi kế hoạch',
  'purchase-requests': 'Phiếu yêu cầu vật tư', 'expense-requests': 'Phiếu chi phí', guarantees: 'Chứng thư bảo lãnh', 'ar-invoices': 'Hóa đơn bán ra', 'vat-register': 'Bảng kê thuế GTGT đầu ra', 'receipt-vouchers': 'Phiếu thu', 'purchase-orders': 'Đơn hàng NCC', 'purchase-plans': 'Kế hoạch mua hàng', 'my-tasks': 'Việc của tôi', 'pending-receipts': 'Đơn hàng chờ nhận', 'receipt-discrepancies': 'Biên bản sai lệch', 'supplier-payments': 'Đề nghị thanh toán NCC', 'po-matching': 'Đối chiếu đơn hàng – hóa đơn', contracts: 'Hợp đồng', revenue: 'HĐ chủ đầu tư', subcontract: 'HĐ thầu phụ', supply: 'HĐ nhà cung cấp', service: 'HĐ dịch vụ', 'equipment-rental': 'HĐ thuê thiết bị', variations: 'Phát sinh hợp đồng', 'work-packages': 'Gói thầu phụ',
  warehouses: 'Danh sách kho', 'stock-documents': 'Chứng từ kho', 'stock-counts': 'Kiểm kê', equipment: 'Tài sản', 'asset-counts': 'Kiểm kê tài sản', 'equipment-depreciation': 'Trích khấu hao',
  acceptances: 'Nghiệm thu', 'payment-claims': 'Hồ sơ thanh toán', payables: 'Công nợ phải trả', cashflow: 'Dòng tiền', receivables: 'Công nợ phải thu', 'ap-invoices': 'Hóa đơn mua vào',
  gl: 'Sổ sách kế toán', journal: 'Sổ nhật ký chung', setup: 'Thiết lập kế toán', 'payment-plans': 'Kế hoạch chi', 'payment-orders': 'Lệnh chi', 'bank-accounts': 'Ngân hàng & quỹ tiền mặt', 'cash-vouchers': 'Phiếu thu / chi khác', 'bank-statements': 'Sao kê ngân hàng', 'cash-counts': 'Kiểm kê quỹ', reconciliation: 'Đối chiếu', results: 'Lịch sử kết quả',
  portal: 'Cổng NCC', orders: 'Đơn đặt hàng', files: 'Tài liệu', profile: 'Hồ sơ năng lực', account: 'Tài khoản',
  studio: 'Report Studio', model: 'Mô hình dữ liệu', explore: 'Khám phá số liệu', reports: 'Báo cáo', dashboards: 'Bảng điều khiển động', ai: 'Trợ lý AI', proposals: 'Đề xuất AI', os: 'Điều hành AI', runs: 'Lượt chạy', agents: 'Agent',
  admin: 'Quản trị', users: 'Người dùng', roles: 'Vai trò & quyền', audit: 'Nhật ký hệ thống', org: 'Cơ cấu tổ chức', periods: 'Kỳ kế toán', workflows: 'Quy trình duyệt', hronline: 'Tích hợp HrOnline',
  delegations: 'Ủy quyền phê duyệt', me: 'Cá nhân', settings: 'Cài đặt', security: 'Bảo mật', menu: 'Tùy chỉnh menu', 'security-policy': 'Chính sách bảo mật', 'security-monitor': 'Giám sát bảo mật', 'export-log': 'Lịch sử xuất tài liệu', 'export-policies': 'Chính sách xuất tài liệu', watermark: 'Watermark' /* Watermark (V090) */, new: 'Tạo mới', edit: 'Chỉnh sửa', qr: 'Đăng nhập QR', scan: 'Quét mã QR',
};
