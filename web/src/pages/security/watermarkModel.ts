import type { WatermarkPolicyInput, WatermarkRule, WatermarkSettingsView, WatermarkTemplate, WatermarkToggle } from '../../types/watermark';

/** Labels and pure helpers of Cài đặt → Bảo mật → Watermark (kept out of the page so they can be unit-tested). */

export const scopeLabels: Record<string, string> = {
  SYSTEM: 'Hệ thống', TENANT: 'Doanh nghiệp', ROLE: 'Vai trò', USER: 'Người dùng', MODULE: 'Phân hệ', DOCUMENT_TYPE: 'Loại tài liệu', CLASSIFICATION: 'Mức bảo mật',
};
export const positionLabels: Record<string, string> = {
  CENTER: 'Giữa trang', TOP_LEFT: 'Trên – trái', TOP_RIGHT: 'Trên – phải', BOTTOM_LEFT: 'Dưới – trái', BOTTOM_RIGHT: 'Dưới – phải',
  DIAGONAL_REPEAT: 'Lặp chéo', FULL_PAGE_PATTERN: 'Lưới toàn trang',
};
export const layerLabels: Record<string, string> = { OVERLAY: 'Phủ trên nội dung', BACKGROUND: 'Nền (dưới nội dung, nếu định dạng hỗ trợ)' };
export const purposeLabels: Record<string, string> = { UI: 'Giao diện', PREVIEW: 'Xem trực tuyến', EXPORT: 'Xuất file', PRINT: 'In', DOWNLOAD: 'Tải tệp' };
export const classificationLabels: Record<string, string> = { PUBLIC: 'Công khai', INTERNAL: 'Nội bộ', CONFIDENTIAL: 'Mật', HIGHLY_CONFIDENTIAL: 'Tối mật' };
export const formatLabel = (f: string) => (f === 'OTHER' ? 'Khác' : f);

export const toggles: { key: WatermarkToggle; label: string; hint: string }[] = [
  { key: 'enableWatermark', label: 'Bật Watermark', hint: 'Công tắc chính. Tắt thì mọi watermark khác đều tắt.' },
  { key: 'enableUi', label: 'Watermark trên giao diện', hint: 'Lớp chữ mờ trên các màn hình đã chọn.' },
  { key: 'enableDocument', label: 'Watermark tài liệu xem trực tuyến', hint: 'Bản xem trước (PREVIEW).' },
  { key: 'enableExport', label: 'Watermark file xuất', hint: 'File xuất và file tải về.' },
  { key: 'enablePrint', label: 'Watermark khi in', hint: 'Bản in, nếu định dạng hỗ trợ.' },
  { key: 'enableDynamic', label: 'Watermark động', hint: 'Cho phép ghi tên, mã người dùng (và e-mail/IP/phiên nếu được cho phép).' },
  { key: 'enableInvisible', label: 'Watermark ẩn', hint: 'Dấu ẩn trong siêu dữ liệu tệp (PDF, Office, PNG/JPG). Có thể bị xóa – chỉ hỗ trợ truy vết.' },
  { key: 'enableConfidential', label: 'Tự động đánh dấu tài liệu mật', hint: 'Tài liệu Mật/Tối mật luôn có watermark và nhãn ở đầu trang.' },
  { key: 'enableAudit', label: 'Ghi nhận lịch sử', hint: 'Ghi lịch sử xem, tải, xuất tài liệu.' },
];

/** What each format really supports (shown next to the designer – no format is assumed to support everything). */
export const capabilities: { format: string; text: string }[] = [
  { format: 'PDF', text: 'Chữ lặp chéo / lưới / một vị trí, logo, đầu trang – chân trang, dấu ẩn. PDF có mật khẩu hoặc có ô nhập liệu (form) được giữ nguyên.' },
  { format: 'XLSX', text: 'Đầu trang – chân trang (hiện khi in) và ảnh nền (chỉ hiện trên màn hình Excel, Excel không in ảnh nền). Công thức, biểu đồ, pivot, định dạng có điều kiện, ô gộp được giữ nguyên.' },
  { format: 'DOCX', text: 'Một dấu chữ chéo mỗi trang (kiểu watermark của Word), logo mờ, chân trang. Nội dung, header/footer có sẵn được giữ.' },
  { format: 'PPTX', text: 'Hộp chữ khóa trên slide master. Hiện chưa có chức năng xuất PPTX – áp dụng cho tệp PPTX tải về.' },
  { format: 'PNG/JPG', text: 'Vẽ trực tiếp vào ảnh. JPG được nén lại và bỏ EXIF (đã xoay đúng chiều).' },
  { format: 'CSV', text: 'Không sửa nội dung (để không hỏng việc nhập lại). Kèm tệp README ghi người xuất, thời điểm, phiên bản chính sách.' },
  { format: 'IFC', text: 'Không sửa mô hình. Kèm tệp manifest JSON (mã băm SHA-256, người xuất, phiên bản chính sách).' },
];

const SAMPLE: Record<string, string> = {
  COMPANY_NAME: 'CÔNG TY MẪU', USER_NAME: 'Nguyễn Văn A', USER_EMAIL: 'user@example.com', USER_ID: '1024', TENANT_NAME: 'DOANH NGHIỆP MẪU',
  DOCUMENT_CODE: 'MAU-001', DOCUMENT_CLASSIFICATION: 'INTERNAL', IP_ADDRESS: '203.0.113.10', SESSION_ID: '3f9a1c2b',
};

export function nowVn(d = new Date()): string {
  const p = new Intl.DateTimeFormat('en-GB', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
    .formatToParts(d).reduce<Record<string, string>>((a, x) => ({ ...a, [x.type]: x.value }), {});
  return `${p.day}/${p.month}/${p.year} ${p.hour}:${p.minute}`;
}

/**
 * Live (client) preview text: variables replaced by SAMPLE values – the real values are only ever filled in on the server.
 * Same clean-up as the server: dangling separators of empty variables are dropped.
 */
export function sampleRender(text: string, copyright: string | null, allow: { email: boolean; ip: boolean; session: boolean }, now = new Date()): string {
  const values: Record<string, string> = { ...SAMPLE, CURRENT_DATETIME: nowVn(now), EXPORT_DATETIME: nowVn(now), COPYRIGHT_TEXT: copyright ?? '' };
  if (!allow.email) values.USER_EMAIL = '';
  if (!allow.ip) values.IP_ADDRESS = '';
  if (!allow.session) values.SESSION_ID = '';
  const raw = text.replace(/\{([A-Z_]{2,40})\}/g, (_, k: string) => values[k] ?? '');
  const sep = (t: string) => ['–', '—', '-', '|', '·', '•'].includes(t);
  const kept: string[] = [];
  for (const t of raw.split(/\s+/).filter(Boolean)) {
    if (sep(t) && (kept.length === 0 || sep(kept[kept.length - 1]))) continue;
    kept.push(t);
  }
  while (kept.length && sep(kept[kept.length - 1])) kept.pop();
  return kept.join(' ').slice(0, 300);
}

/** Variables used in a text that the policy does not allow (mirrors the server check, which is authoritative). */
export function blockedVariables(text: string | null, allow: { email: boolean; ip: boolean; session: boolean }, known: readonly string[]): string[] {
  const out: string[] = [];
  for (const m of (text ?? '').matchAll(/\{([A-Z_]{2,40})\}/g)) {
    const v = m[1];
    if (!known.includes(v) || (v === 'USER_EMAIL' && !allow.email) || (v === 'IP_ADDRESS' && !allow.ip) || (v === 'SESSION_ID' && !allow.session)) out.push(v);
  }
  return [...new Set(out)];
}

export function newTemplate(existing: WatermarkTemplate[]): WatermarkTemplate {
  let n = existing.length + 1;
  while (existing.some(t => t.templateKey === `MAU_${n}`)) n++;
  return {
    templateKey: `MAU_${n}`, templateName: `Mẫu ${n}`, contentText: 'CONFIDENTIAL – {USER_NAME} – {COMPANY_NAME} – {EXPORT_DATETIME}',
    headerText: null, footerText: '{COPYRIGHT_TEXT}', fontFamily: 'DejaVu Sans', fontSize: 28, colorHex: '#64748B', opacity: 0.15, rotationDegrees: -35,
    position: 'DIAGONAL_REPEAT', spacingX: 300, spacingY: 200, logoAssetId: null, layer: 'OVERLAY',
  };
}

export function newRule(scopeType = 'ROLE'): WatermarkRule {
  return {
    sortOrder: 0, scopeType, scopeValue: null, format: null, purpose: null, enableWatermark: null, enableUi: null, enableDocument: null,
    enableExport: null, enablePrint: null, enableDynamic: null, enableInvisible: null, enableConfidential: null, enableAudit: null, templateKey: null, note: null,
  };
}

/** Index of the tenant-wide rule (scope TENANT, every format and purpose) – the "Bật/tắt" tab edits it. */
export const tenantRuleIndex = (rules: WatermarkRule[]) => rules.findIndex(r => r.scopeType === 'TENANT' && !r.format && !r.purpose);

/** The editable draft of a settings view (a deep copy, so edits never touch the query cache). */
export function draftOf(v: WatermarkSettingsView): WatermarkPolicyInput {
  const p = structuredClone(v.policy);
  const rules = v.isSystemDefault ? [] : p.rules;
  return { settings: p.settings, templates: v.isSystemDefault ? [] : p.templates, rules, changeNote: null, rowVersion: v.rowVersion };
}

/** Effective value of a toggle for the tenant-wide rule: its own value, else the system default. */
export function effectiveToggle(own: boolean | null, systemRules: WatermarkRule[], key: WatermarkToggle): boolean {
  if (own !== null) return own;
  let v = false;
  for (const r of systemRules) if (!r.format && !r.purpose && r[key] !== null) v = r[key] as boolean;
  return v;
}

/** Tri-state select value ⇄ rule value (null = inherit). */
export const triValue = (v: boolean | null) => (v === null ? '' : v ? 'on' : 'off');
export const triParse = (s: string): boolean | null => (s === '' ? null : s === 'on');

/** Human summary of a rule's scope ("Vai trò: Kế toán · PDF · Xuất file"). */
export function ruleScope(r: WatermarkRule, roleName: (v: string) => string): string {
  const scope = scopeLabels[r.scopeType] ?? r.scopeType;
  const value = !r.scopeValue ? '' : r.scopeType === 'ROLE' ? roleName(r.scopeValue)
    : r.scopeType === 'CLASSIFICATION' ? classificationLabels[r.scopeValue] ?? r.scopeValue
    : r.scopeType === 'USER' ? `#${r.scopeValue}` : r.scopeValue;
  return [value ? `${scope}: ${value}` : scope, r.format ? formatLabel(r.format) : 'Mọi định dạng', r.purpose ? purposeLabels[r.purpose] ?? r.purpose : 'Mọi mục đích'].join(' · ');
}

/** Field error keys from the server ("templates[0].contentText") → a readable location. */
export function errorLocation(key: string): string {
  const m = /^(templates|rules)\[(\d+)\]\.?(.*)$/.exec(key);
  if (m) return `${m[1] === 'templates' ? 'Mẫu' : 'Quy tắc'} ${Number(m[2]) + 1}`;
  return key.startsWith('settings') ? 'Cấu hình chung' : '';
}
