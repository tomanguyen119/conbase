import type { CustomFieldDataType, CustomFieldDefinitionInput, StatusLabel } from '../../types/customFields';
import { acceptanceStatus, claimStatus, contractStatus, poStatus, projectStatus } from '../../utils/labels';
import type { Tone } from '../../design-system/Badge';

export const dataTypeLabel: Record<CustomFieldDataType, string> = {
  TEXT: 'Văn bản', NUMBER: 'Số', DATE: 'Ngày', BOOL: 'Có / không', LOOKUP: 'Danh mục',
};

export const statusDocTypeLabel: Record<string, string> = {
  PROJECT: 'Dự án', CONTRACT: 'Hợp đồng', PURCHASE_ORDER: 'Đơn mua hàng', ACCEPTANCE: 'Nghiệm thu', PAYMENT_CLAIM: 'Hồ sơ thanh toán',
};

/** Same rule as the server (CustomFieldService): letters, digits, underscore; starts with a letter; at most 50. The server checks again. */
export const fieldCodeError = (code: string) =>
  /^[A-Z][A-Z0-9_]{0,49}$/.test(code.trim().toUpperCase()) ? null : 'Mã gồm chữ cái không dấu, chữ số, dấu gạch dưới; bắt đầu bằng chữ cái.';

/** Form → API input: the lookup type only for LOOKUP, the maximum length only for TEXT. */
export function toDefinitionInput(f: { entityType: string; fieldCode: string; label: string; dataType: CustomFieldDataType; isRequired: boolean;
  lookupTypeCode: string; maxLength: string; sortOrder: string }): CustomFieldDefinitionInput {
  return {
    entityType: f.entityType, fieldCode: f.fieldCode.trim().toUpperCase(), label: f.label.trim(), dataType: f.dataType, isRequired: f.isRequired,
    lookupTypeCode: f.dataType === 'LOOKUP' && f.lookupTypeCode ? f.lookupTypeCode : null,
    maxLength: f.dataType === 'TEXT' && f.maxLength.trim() ? Number(f.maxLength) : null,
    sortOrder: Number(f.sortOrder) || 0,
  };
}

type L = Record<string, { label: string; tone: Tone }>;
const maps: Record<string, L> = { PROJECT: projectStatus, CONTRACT: contractStatus, PURCHASE_ORDER: poStatus, ACCEPTANCE: acceptanceStatus, PAYMENT_CLAIM: claimStatus };
const defaults: Record<string, Record<string, string>> = Object.fromEntries(
  Object.entries(maps).map(([k, m]) => [k, Object.fromEntries(Object.entries(m).map(([code, v]) => [code, v.label]))]));

/** Default (product) text of a status, before any tenant label. */
export const defaultStatusLabel = (docType: string, code: string) => defaults[docType]?.[code] ?? code;

/**
 * BAD-014: puts the tenant's display labels into the label maps the screens read (only the text; codes and tones never change).
 * Called after sign-in; a label removed by the tenant falls back to the product text.
 */
export function applyStatusLabels(labels: StatusLabel[]) {
  for (const [docType, m] of Object.entries(maps))
    for (const code of Object.keys(m)) {
      const own = labels.find(l => l.docType === docType && l.code === code)?.label;
      m[code] = { ...m[code], label: own ?? defaults[docType][code] };
    }
}
