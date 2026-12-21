import { http } from './http';
import type { GroupCompany, GroupProjects, GroupSummary, IntercompanyPartner } from '../types/group';

/** companyIds=1&companyIds=2 – only narrows the companies the server already allows (never widens them). */
export const companyQuery = (ids: number[]) => (ids.length ? '?' + ids.map(id => `companyIds=${encodeURIComponent(String(id))}`).join('&') : '');

/** Đợt 7 – /api/group (grp.consolidation.view per company; intercompany partners: grp.intercompany.manage). Tenant / user from the session. */
export const groupApi = {
  companies: () => http.get<GroupCompany[]>('/api/group/companies'),
  summary: (ids: number[]) => http.get<GroupSummary>('/api/group/summary' + companyQuery(ids)),
  projects: (ids: number[]) => http.get<GroupProjects>('/api/group/projects' + companyQuery(ids)),
  intercompanyPartners: () => http.get<IntercompanyPartner[]>('/api/group/intercompany-partners'),
  link: (partnerId: number, linkedCompanyId: number | null) =>
    http.put<IntercompanyPartner>(`/api/group/intercompany-partners/${partnerId}`, { linkedCompanyId }),
};
