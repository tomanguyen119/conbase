// Đợt 5 – cấu hình doanh nghiệp (mirror of Conbase.Application.BusinessConfig DTOs)
export interface ModuleState {
  key: string; name: string; group: string; isCore: boolean; description: string; enabled: boolean;
  tenantValue: boolean | null; companyValue: boolean | null; openDocuments: number; dependsOn: string[]; webPaths: string[];
}
export interface BusinessConfigOverview { models: string[]; modules: ModuleState[] }
export interface PackLookup { typeCode: string; valueCode: string; valueName: string }
export interface PackSequence { sequenceCode: string; prefix: string; name: string }
export interface BusinessModelDto {
  code: string; name: string; description: string; modules: string[]; roleTemplates: string[]; lookups: PackLookup[]; sequences: PackSequence[];
}
export interface RoleTemplateDto { code: string; name: string; description: string; suggestedScope: string; permissions: string[]; existingRoleId: number | null }
export interface BusinessConfigCatalog { models: BusinessModelDto[]; roleTemplates: RoleTemplateDto[]; modules: ModuleState[] }
export type PackKind = 'SETTING' | 'MODULE' | 'ROLE' | 'LOOKUP' | 'NUMBER_SEQUENCE';
export type PackAction = 'ADD' | 'KEEP' | 'BLOCKED' | 'INFO';
export interface PackChange { kind: PackKind; key: string; name: string; action: PackAction; detail: string | null }
export interface PackPlan { models: string[]; changes: PackChange[]; addCount: number }
export interface DisabledModule { key: string; name: string; webPaths: string[] }
export interface ModuleMenuState { disabled: DisabledModule[] }
