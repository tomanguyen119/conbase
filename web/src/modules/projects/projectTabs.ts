import type { TabGroup } from '../../design-system';
import type { ProjectDetail } from '../../types/api';

export type ProjectTabRights = Record<'canIntel' | 'canBoq' | 'canRfq' | 'canPur' | 'canCtr' | 'canLedger' | 'canFinance' | 'canProfit' | 'canCashflow' | 'canStock' | 'canBim' | 'canBmk' | 'canEsg' | 'canCpt' | 'canTask', boolean>;
const when = <T>(ok: boolean, item: T): T[] => (ok ? [item] : []);
/** Sections of the project page in five groups (D6-04: Kho moved next to Mua hàng so Thi công keeps ≤ 6 with Tổ đội & giao việc), so the page fits on one row on desktop; only the sections the user may open. */
export function projectTabGroups(p: Pick<ProjectDetail, 'members' | 'links'>, r: ProjectTabRights): TabGroup[] {
  return [
    { key: 'general', label: 'Chung', items: [{ key: 'overview', label: 'Tổng quan' }, ...when(r.canIntel, { key: 'intel', label: 'Tổng hợp 360' }),
      ...when(r.canTask, { key: 'tasks', label: 'Công việc' }), { key: 'members', label: 'Thành viên', count: p.members.filter(m => m.isActive).length }, { key: 'documents', label: 'Tài liệu', count: p.links.documents },
      { key: 'approval', label: 'Phê duyệt' }] },
    { key: 'commercial', label: 'Thương mại', items: [...when(r.canBoq, { key: 'boq', label: 'BOQ & dự toán' }), ...when(r.canRfq, { key: 'rfq', label: 'Báo giá' }),
      ...when(r.canPur, { key: 'purchasing', label: 'Mua hàng' }), ...when(r.canStock, { key: 'warehouse', label: 'Kho' }), ...when(r.canCtr, { key: 'contracts', label: 'Hợp đồng' })] },
    { key: 'finance', label: 'Tài chính', items: [...when(r.canLedger, { key: 'cost', label: 'Chi phí' }), ...when(r.canFinance, { key: 'finance', label: 'Ngân sách & báo cáo' }),
      ...when(r.canProfit, { key: 'profit', label: 'Lợi nhuận' }), ...when(r.canCashflow, { key: 'cashflow', label: 'Dòng tiền' })] },
    { key: 'site', label: 'Thi công', items: [{ key: 'field', label: 'Hiện trường' }, { key: 'progress', label: 'Tiến độ' }, { key: 'diary', label: 'Nhật ký' },
      { key: 'crews', label: 'Tổ đội & giao việc' }, { key: 'quality', label: 'Chất lượng' }, { key: 'safety', label: 'An toàn' }] },
    { key: 'more', label: 'Mở rộng', items: [...when(r.canBim, { key: 'bim', label: 'BIM / Digital Twin' }), ...when(r.canBmk, { key: 'benchmark', label: 'Benchmark' }),
      ...when(r.canEsg, { key: 'carbon', label: 'Carbon' }), ...when(r.canCpt, { key: 'client-portal', label: 'Cổng CĐT' }),
      // D6-03: change requests, baseline approval, close conditions, closeout documents, handover – open to every project viewer
      { key: 'lifecycle', label: 'Vòng đời & bàn giao' }] },
  ];
}
