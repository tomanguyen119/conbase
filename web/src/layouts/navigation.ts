import { Bell, Boxes, ClipboardCheck, ArrowLeftRight, Warehouse, Tractor, Building2, CheckSquare, FileSearch, FileSignature, FileText, ClipboardList, ShoppingCart, Network, FolderKanban, Gavel, LayoutDashboard, ScrollText, Shield, Target, Truck, Users, type LucideIcon } from 'lucide-react';
import { P } from '../types/permissions';

export interface NavItem { to: string; label: string; icon: LucideIcon; perms?: string[]; end?: boolean }
export interface NavGroup { label: string; items: NavItem[] }

// Only modules that are implemented end-to-end are listed. Upcoming modules (finance, payment plan…)
// are added here when their API + UI ship (see docs/08-roadmap.md) — no placeholder screens.
export const navGroups: NavGroup[] = [
  { label: 'Tổng quan', items: [
    { to: '/', label: 'Bảng điều khiển', icon: LayoutDashboard, end: true },
    { to: '/approvals', label: 'Phê duyệt', icon: CheckSquare },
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
  { label: 'Danh mục', items: [
    { to: '/partners', label: 'Đối tác', icon: Building2, perms: [P.core.partnerView] },
    { to: '/materials', label: 'Vật tư', icon: Boxes, perms: [P.mat.view] },
  ] },
  { label: 'Quản trị', items: [
    { to: '/admin/users', label: 'Người dùng', icon: Users, perms: [P.core.userView] },
    { to: '/admin/roles', label: 'Vai trò & quyền', icon: Shield, perms: [P.core.roleView] },
    { to: '/admin/audit', label: 'Nhật ký hệ thống', icon: ScrollText, perms: [P.core.auditView] },
  ] },
];

export const routeTitles: Record<string, string> = {
  '': 'Bảng điều khiển', projects: 'Dự án', partners: 'Đối tác', approvals: 'Phê duyệt', documents: 'Tài liệu', notifications: 'Thông báo',
  materials: 'Vật tư', vendors: 'Nhà cung cấp', rfqs: 'Yêu cầu báo giá', crm: 'Cơ hội kinh doanh', tenders: 'Gói thầu', boqs: 'BOQ',
  'purchase-requests': 'Đề nghị mua hàng', 'purchase-orders': 'Đơn mua hàng', contracts: 'Hợp đồng', variations: 'Phát sinh hợp đồng', 'work-packages': 'Gói thầu phụ',
  warehouses: 'Kho', 'stock-documents': 'Chứng từ kho', 'stock-counts': 'Kiểm kê', equipment: 'Thiết bị',
  portal: 'Cổng NCC', orders: 'Đơn đặt hàng', files: 'Tài liệu', profile: 'Hồ sơ năng lực', account: 'Tài khoản',
  admin: 'Quản trị', users: 'Người dùng', roles: 'Vai trò & quyền', audit: 'Nhật ký hệ thống', me: 'Cá nhân', new: 'Tạo mới', edit: 'Chỉnh sửa',
};
