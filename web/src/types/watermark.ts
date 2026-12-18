/** Watermark (V090) – mirrors Conbase.Application.Security watermark DTOs. Server-side resolution is the source of truth. */

export interface WatermarkTemplate {
  templateKey: string; templateName: string; contentText: string; headerText: string | null; footerText: string | null;
  fontFamily: string; fontSize: number; colorHex: string; opacity: number; rotationDegrees: number; position: string;
  spacingX: number; spacingY: number; logoAssetId: number | null; layer: string;
}

export interface WatermarkRule {
  sortOrder: number; scopeType: string; scopeValue: string | null; format: string | null; purpose: string | null;
  enableWatermark: boolean | null; enableUi: boolean | null; enableDocument: boolean | null; enableExport: boolean | null;
  enablePrint: boolean | null; enableDynamic: boolean | null; enableInvisible: boolean | null; enableConfidential: boolean | null;
  enableAudit: boolean | null; templateKey: string | null; note: string | null;
}

export type WatermarkToggle = 'enableWatermark' | 'enableUi' | 'enableDocument' | 'enableExport' | 'enablePrint' | 'enableDynamic'
  | 'enableInvisible' | 'enableConfidential' | 'enableAudit';

export interface WatermarkSettings {
  copyrightText: string | null; allowUserEmail: boolean; allowIpAddress: boolean; allowSessionId: boolean;
  uiScreens: string[]; uiTemplateKey: string | null;
}

export interface WatermarkPolicySnapshot {
  policyId: number | null; versionId: number | null; versionNo: number; settings: WatermarkSettings;
  templates: WatermarkTemplate[]; rules: WatermarkRule[];
}

export interface WatermarkOption { code: string; label: string }

export interface WatermarkCatalog {
  scopeTypes: string[]; positions: string[]; layers: string[]; fonts: string[]; variables: string[]; formats: string[];
  purposes: string[]; classifications: string[]; screens: WatermarkOption[]; roles: WatermarkOption[];
}

export interface WatermarkAsset {
  id: number; assetName: string; assetKind: string; contentType: string; fileSize: number; width: number; height: number;
  isArchived: boolean; createdAt: string; createdByName: string | null;
}

export interface WatermarkSettingsView {
  policy: WatermarkPolicySnapshot; isSystemDefault: boolean; rowVersion: string | null; updatedAt: string | null;
  updatedByName: string | null; systemDefaults: WatermarkPolicySnapshot; catalog: WatermarkCatalog; assets: WatermarkAsset[];
  operatorEnabled: boolean;
}

export interface WatermarkPolicyInput {
  settings: WatermarkSettings; templates: WatermarkTemplate[]; rules: WatermarkRule[]; changeNote: string | null; rowVersion: string | null;
}

export interface WatermarkVersionItem {
  versionNo: number; createdAt: string; createdByName: string | null; changeNote: string | null; templateCount: number; ruleCount: number; isCurrent: boolean;
}

export interface WatermarkDecisionView {
  apply: boolean; text: string; headerText: string | null; footerText: string | null; fontFamily: string; fontSize: number; colorHex: string;
  opacity: number; rotationDegrees: number; position: string; spacingX: number; spacingY: number; hasLogo: boolean; policyVersion: number | null;
  classification: string; invisible: boolean; auditTracking: boolean; notes: string[];
}

export interface WatermarkPreviewInput {
  draft: WatermarkPolicyInput | null; module: string | null; documentType: string | null; format: string | null;
  classification: string | null; purpose: string | null; documentCode: string | null;
  /** Draw this draft template (the one open in the designer) whatever the rules pick. */
  templateKey?: string | null;
}

export interface WatermarkPreviewResult { decision: WatermarkDecisionView; pngBase64: string | null; pdfBase64: string | null; notes: string[] }

/** The signed-in user's screen watermark (null when off for them). */
export interface WatermarkUi {
  enabled: boolean; text: string; fontFamily: string; fontSize: number; colorHex: string; opacity: number; rotationDegrees: number;
  position: string; spacingX: number; spacingY: number; screens: string[];
}
