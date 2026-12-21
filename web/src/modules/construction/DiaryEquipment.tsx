import { useQuery } from '@tanstack/react-query';
import { Plus, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { Alert, Badge, Button, Field, IconButton, Input, Select } from '../../design-system';
import { constructionApi } from '../../services/operationsApi';
import type { DiaryEquipmentDto, DiaryEquipmentInput } from '../../types/operations';
import { fmtNumber, parseNumber } from '../../utils/format';

/**
 * W2-08 (D8): structured equipment of a site diary, picked from the equipment assigned to the project on the diary date. Equipment of an older diary
 * line that has no assignment that day stays listed with a warning (the server also warns). Machine hours are not stored on the diary: the option
 * "Ghi giờ máy" creates the day's equipment usage log (once per equipment and day) – the same log as in the equipment module.
 */
export interface DiaryEquipmentLine {
  key: number; equipmentId: number; code: string; name: string; note: string; assigned: boolean; usageHours: number | null;
  logUsage: boolean; hours: string; fuel: string; operator: string;
}
let seq = 0;

export const linesFromDiary = (list: DiaryEquipmentDto[] | null | undefined): DiaryEquipmentLine[] =>
  (list ?? []).map(e => ({ key: ++seq, equipmentId: e.equipmentId, code: e.equipmentCode, name: e.equipmentName, note: e.note ?? '', assigned: e.assigned,
    usageHours: e.usageHours, logUsage: false, hours: '', fuel: '', operator: '' }));

export const equipmentBody = (lines: DiaryEquipmentLine[]): DiaryEquipmentInput[] => lines.map(l => ({
  equipmentId: l.equipmentId, note: l.note.trim() || null, createUsageLog: l.logUsage,
  hours: l.logUsage ? parseNumber(l.hours) : null, fuelLiters: l.logUsage ? parseNumber(l.fuel) : null, operatorName: l.logUsage ? l.operator.trim() || null : null,
}));

export function DiaryEquipmentEditor({ projectId, date, lines, onChange, errors }: {
  projectId: number; date: string; lines: DiaryEquipmentLine[]; onChange: (lines: DiaryEquipmentLine[]) => void; errors: Record<string, string>;
}) {
  const site = useQuery({ queryKey: ['diary-equipment', projectId, date], queryFn: () => constructionApi.siteEquipment(projectId, date), enabled: !!date });
  const [pick, setPick] = useState('');
  const onSite = site.data ?? [];
  // a line is "assigned" when the project's assignments of the diary day include it (re-evaluated when the date changes)
  const assignedIds = new Set(onSite.map(s => s.equipmentId));
  const shown = lines.map(l => site.data ? { ...l, assigned: assignedIds.has(l.equipmentId), usageHours: onSite.find(s => s.equipmentId === l.equipmentId)?.usageHours ?? l.usageHours } : l);
  const free = onSite.filter(s => !lines.some(l => l.equipmentId === s.equipmentId));
  const set = (key: number, patch: Partial<DiaryEquipmentLine>) => onChange(lines.map(l => l.key === key ? { ...l, ...patch } : l));
  const add = () => {
    const s = onSite.find(x => String(x.equipmentId) === pick);
    if (!s) return;
    onChange([...lines, { key: ++seq, equipmentId: s.equipmentId, code: s.equipmentCode, name: s.equipmentName, note: '', assigned: true, usageHours: s.usageHours,
      logUsage: false, hours: '', fuel: '', operator: '' }]);
    setPick('');
  };
  const unassigned = shown.filter(l => !l.assigned);
  return (
    <section aria-label="Thiết bị tại công trường">
      <div className="mb-2 mt-5 flex flex-wrap items-end justify-between gap-2">
        <h3 className="text-sm font-semibold">Thiết bị theo điều động ({lines.length})</h3>
        <div className="flex items-end gap-2">
          <Field label="Thiết bị đang điều động vào dự án ngày này">
            <Select value={pick} onChange={e => setPick(e.target.value)} disabled={free.length === 0}>
              <option value="">{site.isLoading ? 'Đang tải…' : free.length === 0 ? 'Không còn thiết bị điều động' : 'Chọn thiết bị'}</option>
              {free.map(s => <option key={s.equipmentId} value={s.equipmentId}>{s.equipmentCode} – {s.equipmentName}</option>)}
            </Select>
          </Field>
          <Button size="sm" variant="secondary" icon={<Plus className="h-4 w-4" />} onClick={add} disabled={!pick}>Thêm thiết bị</Button>
        </div>
      </div>
      {errors.equipment && <Alert tone="danger" className="mb-2">{errors.equipment}</Alert>}
      {unassigned.length > 0 && (
        <Alert tone="warning" className="mb-2">
          {unassigned.map(l => `${l.code} – ${l.name}`).join('; ')}: không có điều động vào dự án ngày này. Vẫn lưu được nhưng không ghi được giờ máy – kiểm tra lại điều động thiết bị.
        </Alert>)}
      <ul className="space-y-2">{shown.map((l, n) => (
        <li key={l.key} className="grid gap-2 rounded-lg border border-line p-2 sm:grid-cols-12">
          <div className="text-sm sm:col-span-4">
            <p className="font-medium">{l.code} – {l.name}</p>
            <p className="mt-1 flex flex-wrap gap-1">
              {l.assigned ? <Badge tone="success">Có điều động</Badge> : <Badge tone="warning">Không có điều động</Badge>}
              {l.usageHours != null && <Badge tone="info">Đã có giờ máy: {fmtNumber(l.usageHours)} giờ</Badge>}
            </p>
          </div>
          <Field label="Ghi chú" className="sm:col-span-7" error={errors[`equipment[${n}].note`] ?? errors[`equipment[${n}].equipmentId`]}>
            <Input value={l.note} maxLength={500} onChange={e => set(l.key, { note: e.target.value })} />
          </Field>
          <div className="flex items-end sm:col-span-1"><IconButton label={`Bỏ thiết bị ${l.code}`} onClick={() => onChange(lines.filter(x => x.key !== l.key))}><Trash2 className="h-4 w-4" /></IconButton></div>
          {l.assigned && l.usageHours == null && (
            <div className="grid gap-2 sm:col-span-12 sm:grid-cols-12">
              <label className="flex items-center gap-2 text-sm sm:col-span-3">
                <input type="checkbox" className="h-4 w-4" checked={l.logUsage} onChange={e => set(l.key, { logUsage: e.target.checked })} />Ghi giờ máy ngày này
              </label>
              {l.logUsage && <>
                <Field label="Giờ máy" required className="sm:col-span-2" error={errors[`equipment[${n}].hours`] ?? errors[`equipment[${n}].createUsageLog`]}>
                  <Input inputMode="decimal" value={l.hours} onChange={e => set(l.key, { hours: e.target.value })} />
                </Field>
                <Field label="Nhiên liệu (lít)" className="sm:col-span-3" error={errors[`equipment[${n}].fuelLiters`]}>
                  <Input inputMode="decimal" value={l.fuel} onChange={e => set(l.key, { fuel: e.target.value })} />
                </Field>
                <Field label="Người vận hành" className="sm:col-span-4" error={errors[`equipment[${n}].operatorName`]}>
                  <Input value={l.operator} maxLength={150} onChange={e => set(l.key, { operator: e.target.value })} />
                </Field>
              </>}
            </div>)}
        </li>))}</ul>
    </section>
  );
}

/** Read-only list of a diary's equipment with the server warnings. */
export function DiaryEquipmentList({ equipment, warnings }: { equipment: DiaryEquipmentDto[] | null | undefined; warnings: string[] | null | undefined }) {
  if (!equipment?.length) return null;
  return (
    <div>
      <p className="mb-1 text-ink-muted">Thiết bị theo điều động</p>
      {!!warnings?.length && <Alert tone="warning" className="mb-2">{warnings.join(' ')}</Alert>}
      <ul className="divide-y divide-line rounded-lg border border-line">{equipment.map(e => (
        <li key={e.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
          <span>{e.equipmentCode} – {e.equipmentName}{e.note ? ` · ${e.note}` : ''}</span>
          <span className="flex gap-1">
            {!e.assigned && <Badge tone="warning">Không có điều động</Badge>}
            {e.usageHours != null && <Badge tone="info">{fmtNumber(e.usageHours)} giờ máy</Badge>}
          </span>
        </li>))}</ul>
    </div>
  );
}
