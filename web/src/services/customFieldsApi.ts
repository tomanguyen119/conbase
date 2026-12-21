import { http } from './http';
import type {
  CustomFieldDefinition, CustomFieldDefinitionInput, CustomFieldDefinitionUpdate, CustomFieldEntity, CustomFieldLookupType, StatusLabel, StatusLabelCatalog,
} from '../types/customFields';

/** Đợt 7 – /api/custom-fields (definitions: core.customfield.manage; values: the source document's permission) and /api/status-labels. */
export const customFieldsApi = {
  entityTypes: () => http.get<CustomFieldEntity[]>('/api/custom-fields/entity-types'),
  lookupTypes: () => http.get<CustomFieldLookupType[]>('/api/custom-fields/lookup-types'),
  definitions: (entityType?: string) => http.get<CustomFieldDefinition[]>('/api/custom-fields/definitions', { entityType, includeInactive: true }),
  create: (i: CustomFieldDefinitionInput) => http.post<CustomFieldDefinition>('/api/custom-fields/definitions', i),
  update: (id: number, i: CustomFieldDefinitionUpdate) => http.put<CustomFieldDefinition>(`/api/custom-fields/definitions/${id}`, i),
  remove: (id: number) => http.del<boolean>(`/api/custom-fields/definitions/${id}`),
};

export const statusLabelsApi = {
  labels: () => http.get<StatusLabel[]>('/api/status-labels'),
  catalog: () => http.get<StatusLabelCatalog>('/api/status-labels/catalog'),
  set: (docType: string, code: string, label: string | null) => http.put<StatusLabel[]>('/api/status-labels', { docType, code, label }),
};
