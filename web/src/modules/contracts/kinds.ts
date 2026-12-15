import { Forklift, HandCoins, Package, Receipt, Tractor, Truck, Wrench, Gavel, Network, ClipboardSignature, ShoppingCart, Wallet, Warehouse, FileSearch, type LucideIcon } from 'lucide-react';

/**
 * Each kind of contract is worked on in its own module (sales, site, procurement, equipment) and has its own counterpart,
 * filters and related screens. They are views over the same ctr.Contract data and API – no second contract store, and the
 * server keeps checking ctr.contract.* permissions on every call.
 */
export type ContractKindKey = 'revenue' | 'subcontract' | 'supply' | 'service' | 'equipment-rental';

export interface ContractKindDef {
  key: ContractKindKey;
  path: string;
  /** menu label / page title */
  label: string;
  short: string;
  icon: LucideIcon;
  /** filter sent to the existing list API */
  filter: { direction?: 'REVENUE' | 'COST'; contractType?: string };
  /** contract types that may be created from this page (the first is the default) */
  types: string[];
  partnerLabel: string;
  subtitle: string;
  /** what is particular about this kind, shown on its page */
  notes: string[];
  related: { to: string; label: string; icon: LucideIcon }[];
}

export const contractKinds: ContractKindDef[] = [
  {
    key: 'revenue', path: '/contracts/revenue', label: 'Hợp đồng chủ đầu tư', short: 'Chủ đầu tư / tổng thầu', icon: HandCoins,
    filter: { direction: 'REVENUE' }, types: ['INVESTOR', 'MAIN_CONTRACTOR'], partnerLabel: 'Chủ đầu tư / tổng thầu',
    subtitle: 'Hợp đồng đầu ra (doanh thu) ký với chủ đầu tư hoặc tổng thầu – thường hình thành từ gói thầu đã trúng.',
    notes: ['Giá trị ghi vào sổ cam kết doanh thu của dự án.', 'Thu tiền qua hồ sơ thanh toán gửi chủ đầu tư → công nợ phải thu.', 'Theo dõi bảo lãnh thực hiện, tạm ứng, bảo hành và khiếu nại với chủ đầu tư.'],
    related: [{ to: '/tenders', label: 'Gói thầu', icon: Gavel }, { to: '/payment-claims', label: 'Hồ sơ thanh toán', icon: Receipt }, { to: '/receivables', label: 'Công nợ phải thu', icon: HandCoins }],
  },
  {
    key: 'subcontract', path: '/contracts/subcontract', label: 'Hợp đồng thầu phụ', short: 'Thầu phụ', icon: Network,
    filter: { contractType: 'SUBCONTRACT' }, types: ['SUBCONTRACT'], partnerLabel: 'Thầu phụ',
    subtitle: 'Giao khoán phần việc cho thầu phụ – từ gói thầu phụ, thanh toán theo khối lượng nghiệm thu.',
    notes: ['Hạng mục và đơn giá gắn với BOQ; khối lượng thanh toán không vượt khối lượng đã nghiệm thu.', 'Giữ lại bảo hành, tạm ứng và bảo lãnh của thầu phụ.', 'Giá trị ghi vào sổ cam kết chi phí của dự án.'],
    related: [{ to: '/work-packages', label: 'Gói thầu phụ', icon: Network }, { to: '/acceptances', label: 'Nghiệm thu', icon: ClipboardSignature }, { to: '/payables', label: 'Công nợ phải trả', icon: Wallet }],
  },
  {
    key: 'supply', path: '/contracts/supply', label: 'Hợp đồng nhà cung cấp', short: 'Nhà cung cấp', icon: Package,
    filter: { contractType: 'SUPPLY' }, types: ['SUPPLY'], partnerLabel: 'Nhà cung cấp',
    subtitle: 'Hợp đồng nguyên tắc/khung với nhà cung cấp – thường hình thành từ yêu cầu báo giá đã chọn.',
    notes: ['Đặt hàng từng đợt bằng đơn mua hàng; nhận hàng qua chứng từ kho.', 'Đối chiếu hóa đơn mua vào với hàng đã nhận trước khi thanh toán.', 'Giá trị ghi vào sổ cam kết chi phí của dự án.'],
    related: [{ to: '/rfqs', label: 'Yêu cầu báo giá', icon: FileSearch }, { to: '/purchase-orders', label: 'Đơn hàng nhà cung cấp', icon: ShoppingCart }, { to: '/ap-invoices', label: 'Hóa đơn mua vào', icon: Receipt }],
  },
  {
    key: 'service', path: '/contracts/service', label: 'Hợp đồng dịch vụ', short: 'Dịch vụ', icon: Wrench,
    filter: { contractType: 'SERVICE' }, types: ['SERVICE'], partnerLabel: 'Đơn vị dịch vụ',
    subtitle: 'Tư vấn, thiết kế, giám sát, thí nghiệm, vận chuyển… do đơn vị bên ngoài thực hiện.',
    notes: ['Thanh toán theo mốc hoặc theo kết quả công việc được xác nhận.', 'Đối chiếu hóa đơn trước khi lập công nợ phải trả.'],
    related: [{ to: '/vendors', label: 'Nhà cung cấp', icon: Truck }, { to: '/ap-invoices', label: 'Hóa đơn mua vào', icon: Receipt }, { to: '/payables', label: 'Công nợ phải trả', icon: Wallet }],
  },
  {
    key: 'equipment-rental', path: '/contracts/equipment-rental', label: 'Hợp đồng thuê thiết bị', short: 'Thuê thiết bị', icon: Forklift,
    filter: { contractType: 'EQUIPMENT_RENTAL' }, types: ['EQUIPMENT_RENTAL'], partnerLabel: 'Đơn vị cho thuê',
    subtitle: 'Thuê máy móc, xe, cốp pha, giàn giáo… theo ca, ngày hoặc tháng.',
    notes: ['Chú ý ngày hết hạn hợp đồng để gia hạn hoặc trả thiết bị đúng hạn.', 'Chi phí thuê ghi vào sổ cam kết chi phí của dự án; thanh toán qua công nợ phải trả.'],
    related: [{ to: '/equipment', label: 'Danh sách tài sản', icon: Tractor }, { to: '/warehouses', label: 'Danh sách kho', icon: Warehouse }, { to: '/payables', label: 'Công nợ phải trả', icon: Wallet }],
  },
];

export const kindOfContract = (contractType: string): ContractKindDef | undefined =>
  contractKinds.find(k => k.types.includes(contractType));
export const kindByKey = (key: ContractKindKey) => contractKinds.find(k => k.key === key)!;
