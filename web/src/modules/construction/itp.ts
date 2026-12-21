// D6-05 (V127): ITP / hold points – pure helpers for the ITP card, the progress dialog, the inspection dialog and the acceptance page.
// The server decides (quality.itpEnforcement NONE / WARN / BLOCK); these helpers only shape what it returns and validate the form before sending.
import type { HoldPointCheck, HoldPointStatus, ItpEnforcement, ItpItemInput, ItpPlanDto, ItpPlanInput, ItpPointType, ItpStepState, NcrSuggestion } from '../../types/quality';

export const itpPointType: Record<ItpPointType, { label: string; hint: string; tone: 'danger' | 'warning' | 'neutral' }> = {
  HOLD: { label: 'Điểm dừng (H)', hint: 'Không làm tiếp khi chưa kiểm tra đạt', tone: 'danger' },
  WITNESS: { label: 'Điểm chứng kiến (W)', hint: 'Các bên được mời chứng kiến', tone: 'warning' },
  REVIEW: { label: 'Xem xét hồ sơ (R)', hint: 'Xem xét tài liệu, biên bản', tone: 'neutral' },
};
export const itpStepState: Record<ItpStepState, { label: string; tone: 'success' | 'danger' | 'warning' | 'neutral' }> = {
  PASSED: { label: 'Đạt', tone: 'success' }, FAILED: { label: 'Không đạt', tone: 'danger' }, PENDING: { label: 'Đang kiểm tra', tone: 'warning' },
  NOT_INSPECTED: { label: 'Chưa kiểm tra', tone: 'neutral' },
};
export const itpPlanStatus: Record<string, { label: string; tone: 'success' | 'neutral' | 'warning' }> = {
  DRAFT: { label: 'Nháp', tone: 'neutral' }, ACTIVE: { label: 'Đang áp dụng', tone: 'success' }, INACTIVE: { label: 'Ngừng áp dụng', tone: 'warning' },
};
export const itpEnforcement: Record<ItpEnforcement, string> = {
  NONE: 'Không kiểm', WARN: 'Cảnh báo (mặc định)', BLOCK: 'Chặn khi còn điểm dừng chưa đạt',
};

/** One line describing an open step, e.g. "ITP-01 bước 2 “Cốt thép” – Điểm dừng (H) – WBS 1.1 – chưa kiểm tra". */
export function describeStep(s: HoldPointStatus): string {
  return `${s.planCode} bước ${s.seqNo} “${s.stepName}” – ${itpPointType[s.pointType].label} – WBS ${s.wbsCode} – ${itpStepState[s.state].label.toLowerCase()}`;
}

/** What the progress dialog / acceptance page shows for a check: nothing, a warning, or a blocking error. */
export function holdPointNotice(check: Pick<HoldPointCheck, 'enforcement' | 'blocked' | 'open'> | null | undefined):
  { tone: 'danger' | 'warning'; title: string; lines: string[] } | null {
  const open = Array.isArray(check?.open) ? check.open : [];
  if (!check || check.enforcement === 'NONE' || open.length === 0) return null;
  const lines = [...open].sort((a, b) => (a.pointType === 'HOLD' ? 0 : 1) - (b.pointType === 'HOLD' ? 0 : 1) || a.planCode.localeCompare(b.planCode) || a.seqNo - b.seqNo)
    .map(describeStep);
  return check.blocked
    ? { tone: 'danger', title: 'Còn điểm dừng chưa đạt – công ty đặt chế độ chặn: chưa gửi / duyệt được cho đến khi có phiếu kiểm tra đạt.', lines }
    : { tone: 'warning', title: 'Còn bước kiểm ITP chưa đạt (cảnh báo – vẫn lưu được).', lines };
}

/** Steps an inspection on a WBS item can be recorded for: steps of active plans on that item, not yet passed first. */
export function inspectionStepOptions(statuses: HoldPointStatus[], wbsItemId: number | null) {
  const seen = new Set<number>();
  return (Array.isArray(statuses) ? statuses : [])
    .filter(s => wbsItemId != null && s.wbsItemId === wbsItemId)
    .sort((a, b) => Number(a.state === 'PASSED') - Number(b.state === 'PASSED') || a.planCode.localeCompare(b.planCode) || a.seqNo - b.seqNo)
    .filter(s => (seen.has(s.itpItemId) ? false : (seen.add(s.itpItemId), true)))
    .map(s => ({ value: s.itpItemId, label: `${s.planCode} · ${s.seqNo}. ${s.stepName} (${itpPointType[s.pointType].label}) – ${itpStepState[s.state].label}`, pointType: s.pointType }));
}

/** Inspection type matching a step: a hold point is recorded as a hold-point inspection. */
export const inspectionTypeForStep = (t: ItpPointType | undefined, current: string) => (t === 'HOLD' && current === 'WORK' ? 'HOLD_POINT' : current);

/** Status rows grouped by WBS item (order of first appearance), with the count of steps not passed. */
export function groupByWbs(statuses: HoldPointStatus[]) {
  const map = new Map<number, { wbsItemId: number; wbsCode: string; wbsName: string; steps: HoldPointStatus[]; open: number }>();
  for (const s of Array.isArray(statuses) ? statuses : []) {
    const g = map.get(s.wbsItemId) ?? { wbsItemId: s.wbsItemId, wbsCode: s.wbsCode, wbsName: s.wbsName, steps: [], open: 0 };
    g.steps.push(s);
    if (s.state !== 'PASSED') g.open++;
    map.set(s.wbsItemId, g);
  }
  return [...map.values()];
}

// ---- plan form ---------------------------------------------------------------------------------------------------------------

export interface ItpStepDraft { key: string; id: number | null; stepName: string; criteria: string; pointType: ItpPointType; parties: string; gate: string }
export interface ItpPlanDraft { scope: 'WBS' | 'TYPE' | 'COMPANY'; wbsId: string; workType: string; planCode: string; planName: string; description: string; steps: ItpStepDraft[] }

let seq = 0;
export const newStep = (pointType: ItpPointType = 'HOLD'): ItpStepDraft => ({ key: `n${++seq}`, id: null, stepName: '', criteria: '', pointType, parties: '', gate: '' });

export function draftFromPlan(p?: ItpPlanDto, defaults?: { wbsId?: number | null }): ItpPlanDraft {
  if (!p) return { scope: 'WBS', wbsId: defaults?.wbsId ? String(defaults.wbsId) : '', workType: '', planCode: '', planName: '', description: '', steps: [newStep()] };
  return {
    scope: p.projectId == null ? 'COMPANY' : p.wbsItemId != null ? 'WBS' : 'TYPE',
    wbsId: p.wbsItemId != null ? String(p.wbsItemId) : '', workType: p.workType ?? '', planCode: p.planCode, planName: p.planName, description: p.description ?? '',
    steps: [...p.items].sort((a, b) => a.seqNo - b.seqNo).map(i => ({
      key: `i${i.id}`, id: i.id, stepName: i.stepName, criteria: i.acceptanceCriteria ?? '', pointType: i.pointType, parties: i.parties ?? '',
      gate: i.progressGate === 100 ? '' : String(i.progressGate),
    })),
  };
}

const parseGate = (s: string) => {
  const t = s.trim().replace(',', '.');
  if (!t) return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : NaN;
};

/** Field errors (keys as the server's: planCode, planName, wbsItemId, workType, items) – empty when the draft can be sent. */
export function validatePlanDraft(d: ItpPlanDraft): Record<string, string> {
  const e: Record<string, string> = {};
  if (!d.planCode.trim()) e.planCode = 'Nhập mã ITP.';
  if (!d.planName.trim()) e.planName = 'Nhập tên ITP.';
  if (d.scope === 'WBS' && !d.wbsId) e.wbsItemId = 'Chọn hạng mục WBS.';
  if (d.scope !== 'WBS' && !d.workType.trim()) e.workType = 'Nhập loại công việc (loại nút WBS).';
  if (d.steps.length === 0) e.items = 'ITP cần ít nhất một bước kiểm.';
  else if (d.steps.some(s => !s.stepName.trim())) e.items = 'Nhập tên cho mọi bước kiểm.';
  else if (d.steps.some(s => { const g = parseGate(s.gate); return g != null && (Number.isNaN(g) || g <= 0 || g > 100); }))
    e.items = 'Ngưỡng tiến độ phải lớn hơn 0 và không quá 100%.';
  return e;
}

/** The API body: steps numbered in their order (1, 2, …); an empty gate means 100% (checked when the item is reported complete). */
export function planInput(d: ItpPlanDraft, projectId: number, rowVersion?: string): ItpPlanInput {
  const items: ItpItemInput[] = d.steps.map((s, i) => ({
    id: s.id, seqNo: i + 1, stepName: s.stepName.trim(), acceptanceCriteria: s.criteria.trim() || null, pointType: s.pointType,
    parties: s.parties.trim() || null, progressGate: parseGate(s.gate),
  }));
  return {
    projectId: d.scope === 'COMPANY' ? null : projectId,
    wbsItemId: d.scope === 'WBS' && d.wbsId ? Number(d.wbsId) : null,
    workType: d.scope === 'WBS' ? null : d.workType.trim() || null,
    planCode: d.planCode.trim(), planName: d.planName.trim(), description: d.description.trim() || null, items, rowVersion: rowVersion ?? null,
  };
}

export function moveStep(steps: ItpStepDraft[], index: number, dir: -1 | 1): ItpStepDraft[] {
  const j = index + dir;
  if (index < 0 || j < 0 || j >= steps.length) return steps;
  const next = [...steps];
  [next[index], next[j]] = [next[j], next[index]];
  return next;
}

// ---- NCR suggestion ----------------------------------------------------------------------------------------------------------

/** Prefill of the NCR form from the server's suggestion (the user still confirms – nothing is created automatically). */
export function ncrPrefill(s: NcrSuggestion | null | undefined): { description: string; severity: string; wbsId: string } | null {
  if (!s?.suggested) return null;
  return { description: s.description, severity: s.severity, wbsId: s.wbsItemId != null ? String(s.wbsItemId) : '' };
}
