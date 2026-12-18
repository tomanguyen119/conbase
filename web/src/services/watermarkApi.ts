import { http } from './http';
import type {
  WatermarkAsset, WatermarkDecisionView, WatermarkPolicyInput, WatermarkPolicySnapshot, WatermarkPreviewInput, WatermarkPreviewResult,
  WatermarkSettingsView, WatermarkUi, WatermarkVersionItem,
} from '../types/watermark';

const base = '/api/security/watermark';

/** Cài đặt → Bảo mật → Watermark (sec.watermark.manage) and the signed-in user's own screen watermark. */
export const watermarkApi = {
  get: () => http.get<WatermarkSettingsView>(base),
  save: (b: WatermarkPolicyInput) => http.put<WatermarkSettingsView>(base, b),
  versions: () => http.get<WatermarkVersionItem[]>(`${base}/versions`),
  version: (n: number) => http.get<WatermarkPolicySnapshot>(`${base}/versions/${n}`),
  restore: (n: number, rowVersion: string | null) => http.post<WatermarkSettingsView>(`${base}/versions/${n}/restore`, { rowVersion }),
  preview: (b: WatermarkPreviewInput) => http.post<WatermarkPreviewResult>(`${base}/preview`, b),
  effective: (q: { module?: string; documentType?: string; format?: string; classification?: string; purpose?: string }) =>
    http.get<WatermarkDecisionView>(`${base}/effective`, q),
  ui: () => http.get<WatermarkUi | null>(`${base}/ui`),
  assets: () => http.get<WatermarkAsset[]>(`${base}/assets`),
  uploadAsset: (file: File, name: string, kind: string) => {
    const fd = new FormData();
    fd.append('file', file); fd.append('name', name); fd.append('kind', kind);
    return http.post<WatermarkAsset>(`${base}/assets`, fd);
  },
  assetContent: (id: number) => http.blob(`${base}/assets/${id}/content`),
  archiveAsset: (id: number, archived: boolean) => http.post<WatermarkAsset>(`${base}/assets/${id}/archive?archived=${archived}`),
};
