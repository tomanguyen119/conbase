// Đợt 7 – trường tùy biến và nhãn trạng thái (mirror of Conbase.Application.CustomFields / BusinessConfig.StatusLabels DTOs)
export type CustomFieldDataType = 'TEXT' | 'NUMBER' | 'DATE' | 'BOOL' | 'LOOKUP';
export interface CustomFieldEntity { code: string; name: string; viewPermission: string; writePermission: string }
export interface CustomFieldDefinition {
  id: number; entityType: string; fieldCode: string; label: string; dataType: CustomFieldDataType; isRequired: boolean; requiredSince: string | null;
  lookupTypeId: number | null; lookupTypeCode: string | null; maxLength: number | null; sortOrder: number; isActive: boolean; valueCount: number;
}
export interface CustomFieldDefinitionInput {
  entityType: string; fieldCode: string; label: string; dataType: CustomFieldDataType; isRequired: boolean; lookupTypeCode: string | null; maxLength: number | null; sortOrder: number;
}
export interface CustomFieldDefinitionUpdate { label: string; isRequired: boolean; maxLength: number | null; sortOrder: number; isActive: boolean }
export interface CustomFieldLookupType { id: number; typeCode: string; typeName: string }
export interface StatusLabel { docType: string; code: string; label: string }
export interface StatusLabelCatalog { codes: Record<string, string[]>; labels: StatusLabel[] }
