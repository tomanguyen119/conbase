// Đợt 7 – hợp nhất số liệu tập đoàn (mirror of Conbase.Application.Group DTOs)
export interface GroupCompany {
  companyId: number; companyCode: string; companyName: string; currencyCode: string; parentCompanyId: number | null;
  included: boolean; excludedReason: 'NO_PERMISSION' | 'NOT_SELECTED' | null;
}
export interface GroupFigures {
  costCommitted: number; costIncurred: number; costSettled: number; revenueCommitted: number; revenueIncurred: number; revenueSettled: number;
  receivableOpen: number; payableOpen: number; cash: number;
}
export interface GroupCompanyRow { companyId: number; companyCode: string; companyName: string; currencyCode: string; total: GroupFigures; intercompany: GroupFigures }
export interface GroupForeignCash { companyId: number; companyCode: string; currencyCode: string; balance: number }
export interface GroupSummary {
  currencyCode: string | null; companies: GroupCompanyRow[]; excluded: GroupCompany[];
  total: GroupFigures; eliminated: GroupFigures; consolidated: GroupFigures; foreignCurrencyCash: GroupForeignCash[]; note: string;
}
export interface GroupProjectRow {
  companyId: number; companyCode: string; projectId: number; projectCode: string; projectName: string; status: string;
  revenueCommitted: number; revenueIncurred: number; revenueSettled: number; costCommitted: number; costIncurred: number; costSettled: number;
  intercompanyRevenue: number; intercompanyCost: number;
}
export interface GroupProjects { currencyCode: string | null; projects: GroupProjectRow[]; excluded: GroupCompany[] }
export interface IntercompanyPartner {
  partnerId: number; partnerCode: string; partnerName: string; taxCode: string | null;
  linkedCompanyId: number | null; linkedCompanyCode: string | null; linkedCompanyName: string | null;
}
