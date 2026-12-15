/**
 * Module views over the shared acceptance and payment-claim data: the investor side lives under "Kinh doanh", the
 * subcontractor side under "Thi công", and "Kế toán & tài chính" keeps the full list. Same API and permissions; a view
 * only fixes list filters and the defaults of the create dialog.
 */
export interface AcceptanceView { key: 'investor' | 'subcontract'; path: string; title: string; subtitle: string; acceptanceType: 'INVESTOR' | 'SUBCONTRACTOR' }
export interface ClaimView { key: 'investor' | 'subcontract'; path: string; title: string; subtitle: string; fixed: { direction?: 'RECEIVABLE' | 'PAYABLE'; contractType?: string }; contractTypes: string[] }

export const acceptanceViews: AcceptanceView[] = [
  {
    key: 'investor', path: '/acceptances/investor', title: 'Xác nhận giá trị hoàn thành', acceptanceType: 'INVESTOR',
    subtitle: 'Bảng xác nhận khối lượng / giá trị hoàn thành với chủ đầu tư theo từng đợt (có lũy kế) – cơ sở lập đề nghị thanh toán chủ đầu tư.',
  },
  {
    key: 'subcontract', path: '/acceptances/subcontract', title: 'Nghiệm thu khối lượng thầu phụ', acceptanceType: 'SUBCONTRACTOR',
    subtitle: 'Xác nhận khối lượng hoàn thành của thầu phụ theo từng đợt (có lũy kế) theo đơn giá hợp đồng – cơ sở lập đề nghị thanh toán thầu phụ.',
  },
];

export const claimViews: ClaimView[] = [
  {
    key: 'investor', path: '/payment-claims/investor', title: 'Đề nghị thanh toán chủ đầu tư', fixed: { direction: 'RECEIVABLE' }, contractTypes: ['INVESTOR', 'MAIN_CONTRACTOR'],
    subtitle: 'Hồ sơ đề nghị thanh toán gửi chủ đầu tư từ giá trị hoàn thành đã xác nhận; được xác nhận sẽ tạo công nợ phải thu. Tạm ứng và quyết toán lập trong hợp đồng chủ đầu tư.',
  },
  {
    key: 'subcontract', path: '/payment-claims/subcontract', title: 'Đề nghị thanh toán thầu phụ', fixed: { contractType: 'SUBCONTRACT' }, contractTypes: ['SUBCONTRACT'],
    subtitle: 'Đề nghị thanh toán của thầu phụ từ khối lượng đã nghiệm thu; được duyệt sẽ tạo công nợ phải trả và vào Hồ sơ thanh toán. Tạm ứng và quyết toán lập trong hợp đồng thầu phụ.',
  },
];
