import { Building2, CheckSquare, FileText, FolderKanban, LayoutDashboard, ScrollText, Shield, Users, Bell, type LucideIcon } from 'lucide-react';
import { P } from '../types/permissions';

export interface NavItem { to: string; label: string; icon: LucideIcon; perms?: string[]; end?: boolean }
export interface NavGroup { label: string; items: NavItem[] }

// Only modules that are implemented end-to-end are listed. Upcoming modules (tender, procurement, warehouse, finance…)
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
  { label: 'Danh mục', items: [
    { to: '/partners', label: 'Đối tác', icon: Building2, perms: [P.core.partnerView] },
  ] },
  { label: 'Quản trị', items: [
    { to: '/admin/users', label: 'Người dùng', icon: Users, perms: [P.core.userView] },
    { to: '/admin/roles', label: 'Vai trò & quyền', icon: Shield, perms: [P.core.roleView] },
    { to: '/admin/audit', label: 'Nhật ký hệ thống', icon: ScrollText, perms: [P.core.auditView] },
  ] },
];

export const routeTitles: Record<string, string> = {
  '': 'Bảng điều khiển', projects: 'Dự án', partners: 'Đối tác', approvals: 'Phê duyệt', documents: 'Tài liệu', notifications: 'Thông báo',
  admin: 'Quản trị', users: 'Người dùng', roles: 'Vai trò & quyền', audit: 'Nhật ký hệ thống', me: 'Cá nhân', new: 'Tạo mới', edit: 'Chỉnh sửa',
};
