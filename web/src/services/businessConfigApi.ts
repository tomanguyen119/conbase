import { http } from './http';
import type { BusinessConfigCatalog, BusinessConfigOverview, ModuleMenuState, ModuleState, PackPlan, RoleTemplateDto } from '../types/businessConfig';

/** Đợt 5 – /api/business-config (core.config.manage; menu-state: any signed-in user). Tenant and company come from the session on the server. */
export const businessConfigApi = {
  overview: () => http.get<BusinessConfigOverview>('/api/business-config'),
  catalog: () => http.get<BusinessConfigCatalog>('/api/business-config/catalog'),
  preview: (models: string[]) => http.post<PackPlan>('/api/business-config/preview', { models }),
  apply: (models: string[]) => http.post<PackPlan>('/api/business-config/apply', { models }),
  setModels: (models: string[]) => http.put<string[]>('/api/business-config/models', { models }),
  modules: () => http.get<ModuleState[]>('/api/business-config/modules'),
  setModule: (key: string, enabled: boolean, scope: 'TENANT' | 'COMPANY' = 'TENANT') =>
    http.put<ModuleState>(`/api/business-config/modules/${encodeURIComponent(key)}`, { enabled, scope }),
  clearCompanyOverride: (key: string) => http.del<ModuleState>(`/api/business-config/modules/${encodeURIComponent(key)}/company-override`),
  menuState: () => http.get<ModuleMenuState>('/api/business-config/menu-state'),
  roleTemplates: () => http.get<RoleTemplateDto[]>('/api/business-config/role-templates'),
  createRole: (code: string) => http.post<RoleTemplateDto>(`/api/business-config/role-templates/${encodeURIComponent(code)}/create-role`),
};
