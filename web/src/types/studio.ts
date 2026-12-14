import type { QueryFilter } from './analytics';

export type Cell = string | number | boolean | null;

export interface ModelField {
  id: number; fieldCode: string; displayName: string; dataType: string; role: 'DIMENSION' | 'MEASURE' | 'ATTRIBUTE'; description: string | null;
  filterable: boolean; groupable: boolean; aggregates: string[]; sensitive: boolean; sensitiveDefault: boolean; hasTenantPolicy: boolean;
}
export interface ModelSource {
  id: number; sourceCode: string; displayName: string; moduleCode: string; description: string | null; entityName: string | null; grain: string | null;
  accessible: boolean; fields: ModelField[]; viewName: string | null; requiredPermission: string | null; maxRows: number;
}
export interface ModelRelationship { id: number; fromSource: string; fromField: string; toSource: string; toField: string; cardinality: string; joinType: string; description: string | null; isActive: boolean }
export interface ModelBinding { sourceCode: string; sourceName: string; keyField: string; labelField: string | null; note: string | null }
export interface ModelDimension {
  id: number; dimensionCode: string; displayName: string; description: string | null; dimensionType: 'ATTRIBUTE' | 'TIME'; homeSource: string | null;
  hierarchy: string | null; isSystem: boolean; isActive: boolean; bindings: ModelBinding[];
}
export interface ModelMeasure {
  id: number; measureCode: string; displayName: string; description: string; kind: 'BASE' | 'FORMULA'; sourceCode: string | null; sourceName: string | null;
  fieldCode: string | null; fieldName: string | null; aggregate: string | null; filters: QueryFilter[]; expression: string | null; references: string[];
  unit: string; decimalPlaces: number; nullRule: 'ZERO' | 'NULL'; scopeNote: string | null; ownerName: string | null; version: number;
  status: 'ACTIVE' | 'RETIRED'; isSystem: boolean; accessible: boolean; sensitive: boolean; dimensions: string[]; rowVersion: string; updatedAt: string | null;
}
export interface ModelCapabilities { manageModel: boolean; manageFields: boolean; viewSensitive: boolean; technical: boolean }
export interface SemanticModelDto {
  sources: ModelSource[]; relationships: ModelRelationship[]; dimensions: ModelDimension[]; measures: ModelMeasure[]; capabilities: ModelCapabilities; functions: string[];
}
export interface MeasureInput {
  measureCode: string; displayName: string; description: string; kind: 'BASE' | 'FORMULA'; sourceCode?: string | null; fieldCode?: string | null;
  aggregate?: string | null; filters?: QueryFilter[] | null; expression?: string | null; unit: string; decimalPlaces: number; nullRule: string;
  scopeNote?: string | null; changeNote?: string | null; rowVersion?: string | null;
}
export interface FormulaCheck { valid: boolean; error: string | null; position: number | null; canonical: string | null; references: string[]; baseMeasures: string[]; sources: string[] }
export interface MeasureVersion { version: number; definition: Record<string, unknown>; changeNote: string | null; changedAt: string; changedBy: string | null }
export interface QueryLogRow {
  id: number; userName: string; origin: string; measures: string | null; dimensions: string | null; sources: string | null; subQueries: number;
  resultRows: number; durationMs: number; outcome: string; errorMessage: string | null; createdAt: string;
}

export interface SemanticDimensionRef { dimension: string; bucket?: string | null }
export interface SemanticFilter { dimension: string; op: string; value?: string | null; value2?: string | null; values?: string[] | null }
export interface SemanticSort { key: string; desc?: boolean }
export interface SemanticQuery {
  measures: string[]; dimensions?: SemanticDimensionRef[]; filters?: SemanticFilter[]; sort?: SemanticSort[]; limit?: number | null; includeTotals?: boolean;
}
export interface SemanticColumn { key: string; kind: 'DIMENSION' | 'LABEL' | 'MEASURE'; code: string; label: string; dataType: string; unit: string | null; decimals: number | null; bucket: string | null }
export interface LineageItem {
  measureCode: string; name: string; kind: string; version: number; isSystem: boolean; description: string | null; unit: string; nullRule: string;
  sourceCode: string | null; sourceName: string | null; field: string | null; aggregate: string | null; filters: string[]; expression: string | null;
  canonical: string | null; baseMeasures: string[]; timeFields: string[]; scopeNote: string | null;
}
export interface SemanticResult {
  columns: SemanticColumn[]; rows: Cell[][]; totals: Cell[] | null; truncated: boolean; limit: number; totalRows: number; lineage: LineageItem[];
  warnings: string[]; subQueries: number; durationMs: number;
}
