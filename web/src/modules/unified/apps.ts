import { type LucideIcon } from 'lucide-react';
import * as BI from '../../components/brand/brandIcons';
import { P } from '../../types/permissions';

export interface LauncherApp { to: string; name: string; description: string; icon: LucideIcon; perms: string[] }

/** The strategic applications; each tile appears only with a permission that opens it (the server checks again on every call). */
export const launcherApps: LauncherApp[] = [
  { to: '/intelligence', name: 'Trung tâm điều hành tổng hợp', description: 'CEO 360, rủi ro danh mục, khuyến nghị liên phân hệ.', icon: BI.Radar, perms: [P.intel.view] },
  { to: '/projects', name: 'Hiện trường thông minh', description: 'Vấn đề hiện trường, ảnh, NCR theo dự án (tab Hiện trường).', icon: BI.HardHat, perms: [P.prj.view] },
  { to: '/intelligence?tab=cfo', name: 'Bảo vệ lợi nhuận', description: 'Dự báo lợi nhuận, xói mòn biên, cảnh báo bất thường chi phí.', icon: BI.LineChart, perms: [P.fin.profitView] },
  { to: '/contracts', name: 'Hợp đồng thông minh', description: 'Điều khoản trích dẫn nguyên văn, nghĩa vụ, sự kiện, khiếu nại.', icon: BI.FileSignature, perms: [P.ctr.view] },
  { to: '/cashflow', name: 'Dòng tiền & vốn lưu động', description: 'Dự báo thu chi, kịch bản, thiếu hụt vốn.', icon: BI.Activity, perms: [P.fin.cashflowView] },
  { to: '/tenders', name: 'Đấu thầu thông minh', description: 'Hồ sơ mời thầu, rủi ro, quyết định tham gia.', icon: BI.Gavel, perms: [P.tnd.view] },
  { to: '/projects', name: 'Digital Twin / BIM', description: 'Mô hình IFC, gắn WBS, tiến độ 4D, chi phí 5D (tab BIM của dự án).', icon: BI.Box, perms: [P.bim.view] },
  { to: '/benchmark', name: 'Benchmark dự án', description: 'So sánh với dự án tương tự theo mẫu đủ lớn.', icon: BI.Scale, perms: [P.bmk.view] },
  { to: '/sustainability', name: 'Phát triển bền vững', description: 'Phát thải carbon theo hệ số có nguồn, báo cáo ESG nháp.', icon: BI.Leaf, perms: [P.esg.view] },
  { to: '/projects', name: 'Cổng chủ đầu tư', description: 'Nội dung đã duyệt công bố, phê duyệt của CĐT (tab Cổng CĐT).', icon: BI.Users, perms: [P.cpt.view] },
  { to: '/ai/os', name: 'Điều hành AI', description: 'Agent, quy trình tự động, ma trận mức tự chủ, chi phí AI.', icon: BI.Cpu, perms: [P.ai.agentView] },
];

export function visibleApps(permissions: string[]): LauncherApp[] {
  return launcherApps.filter(a => a.perms.some(p => permissions.includes(p)));
}

