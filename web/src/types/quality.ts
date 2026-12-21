// D6-05 (V127): ITP / hold points. Mirrors of Conbase.Application.Quality records – keep in sync.

export type ItpPointType = 'HOLD' | 'WITNESS' | 'REVIEW';
export type ItpEnforcement = 'NONE' | 'WARN' | 'BLOCK';
export type ItpStepState = 'PASSED' | 'FAILED' | 'PENDING' | 'NOT_INSPECTED';

export interface ItpItemDto { id: number; seqNo: number; stepName: string; acceptanceCriteria: string | null; pointType: ItpPointType; parties: string | null; progressGate: number }
export interface ItpPlanListItem {
  id: number; projectId: number | null; projectCode: string | null; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; workType: string | null;
  planCode: string; planName: string; status: string; activatedAt: string | null; itemCount: number; holdCount: number; updatedAt: string;
}
export interface ItpPlanDto {
  id: number; projectId: number | null; projectCode: string | null; wbsItemId: number | null; wbsCode: string | null; wbsName: string | null; workType: string | null;
  planCode: string; planName: string; description: string | null; status: string; activatedAt: string | null; rowVersion: string; items: ItpItemDto[]; canManage: boolean;
}
export interface ItpItemInput { id: number | null; seqNo: number; stepName: string; acceptanceCriteria: string | null; pointType: ItpPointType; parties: string | null; progressGate: number | null }
export interface ItpPlanInput {
  projectId: number | null; wbsItemId: number | null; workType: string | null; planCode: string; planName: string; description: string | null; items: ItpItemInput[]; rowVersion?: string | null;
}
/** One ITP step on one (leaf) WBS item, with the latest inspection recorded for it. */
export interface HoldPointStatus {
  itpItemId: number; planId: number; planCode: string; planName: string; seqNo: number; stepName: string; pointType: ItpPointType; parties: string | null; progressGate: number;
  wbsItemId: number; wbsCode: string; wbsName: string; state: ItpStepState; inspectionId: number | null; inspectionNo: string | null; inspectionDate: string | null; result: string | null;
}
export interface HoldPointCheck { enforcement: ItpEnforcement; blocked: boolean; open: HoldPointStatus[] }
export interface NcrSuggestion {
  suggested: boolean; reason: string | null; inspectionId: number; inspectionNo: string; projectId: number; wbsItemId: number | null; wbsCode: string | null;
  itpItemId: number | null; stepName: string | null; pointType: ItpPointType | null; description: string; severity: string; openNcrNos: string[];
}
export interface ItpSettingsDto { itpEnforcement: ItpEnforcement; source: 'COMPANY' | 'TENANT' | 'DEFAULT'; canManage: boolean }
