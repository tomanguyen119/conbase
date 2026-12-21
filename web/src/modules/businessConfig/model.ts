import type { DisabledModule, ModuleState, PackChange, PackKind, PackPlan } from '../../types/businessConfig';

/** Menu paths owned by switched-off modules (from the server's module catalogue). */
export const disabledPathsOf = (disabled: DisabledModule[]): string[] => [...new Set(disabled.flatMap(d => d.webPaths))];

/** True when a menu item belongs to a switched-off module: the path itself or any page under it (UX only – the API answers 403 MODULE_DISABLED). */
export const isPathDisabled = (to: string, disabledPaths: string[]): boolean =>
  disabledPaths.some(p => to === p || to.startsWith(p + '/'));

export const kindLabels: Record<PackKind, string> = {
  SETTING: 'Loại hình', MODULE: 'Phân hệ', ROLE: 'Vai trò mẫu', LOOKUP: 'Danh mục', NUMBER_SEQUENCE: 'Số chứng từ',
};

/** Changes grouped by kind, additions first, for the preview / result table. */
export function groupChanges(plan: PackPlan): { kind: PackKind; label: string; items: PackChange[] }[] {
  const order: PackKind[] = ['SETTING', 'MODULE', 'ROLE', 'LOOKUP', 'NUMBER_SEQUENCE'];
  const rank = { ADD: 0, BLOCKED: 1, KEEP: 2, INFO: 3 } as const;
  return order
    .map(kind => ({ kind, label: kindLabels[kind], items: plan.changes.filter(c => c.kind === kind).sort((a, b) => rank[a.action] - rank[b.action]) }))
    .filter(g => g.items.length > 0);
}

/** Warning shown before switching a module off (no data is deleted; open approvals stay where they are). */
export function disableWarning(m: ModuleState): string {
  const open = m.openDocuments > 0
    ? `Đang có ${m.openDocuments} chứng từ chờ duyệt của phân hệ này: chúng không bị hủy nhưng sẽ không mở được cho đến khi bật lại. `
    : '';
  return `${open}Khi tắt, menu ẩn và mọi API của "${m.name}" trả lỗi MODULE_DISABLED (cả xem lẫn ghi). Dữ liệu không bị xóa; bật lại là dùng tiếp như cũ.`;
}
