import { bucketOptions, formatDimension } from './format';
import type { DashboardPick, ModelDimension, SemanticDimensionRef, SemanticResult } from '../../types/studio';

/** "Mã chi phí", "Thời gian (quý)" … for a dimension reference. */
export function levelName(ref: SemanticDimensionRef | null | undefined, dims: ModelDimension[]): string {
  if (!ref) return '';
  const name = dims.find(d => d.dimensionCode === ref.dimension)?.displayName ?? ref.dimension;
  const b = bucketOptions.find(([k]) => k === ref.bucket)?.[1];
  return b ? `${name} (${b.toLowerCase()})` : name;
}

/**
 * The values a widget can be picked by: key exactly as the server returned it (sent back as a filter value, never as text to run) and a
 * readable label. Null keys stay null (“no value” → IS NULL on the server).
 */
export function widgetPicks(r: SemanticResult): DashboardPick[] {
  const dim = r.columns.find(c => c.kind === 'DIMENSION');
  if (!dim) return [];
  const di = r.columns.indexOf(dim);
  const li = r.columns.findIndex(c => c.kind === 'LABEL' && c.code === dim.code);
  return r.rows.map(row => {
    const k = row[di] ?? null;
    const label = li >= 0 && row[li] != null ? `${formatDimension(k, dim)} – ${row[li]}` : formatDimension(k, dim);
    return { key: k == null ? null : String(k), label };
  });
}

// ------------------------------------------------------------------ dashboard state (pure – unit tested)
export interface BoardState { selections: { widgetId: string; key: string | null; label?: string | null }[]; drill: Record<string, DashboardPick[]> }
export const emptyBoardState: BoardState = { selections: [], drill: {} };

/** One cross-filter value per source widget; picking again on the same widget replaces it. */
export function crossFilter(s: BoardState, widgetId: string, p: DashboardPick): BoardState {
  return { ...s, selections: [...s.selections.filter(x => x.widgetId !== widgetId), { widgetId, key: p.key, label: p.label }] };
}
export function clearCrossFilter(s: BoardState, widgetId: string): BoardState {
  return { ...s, selections: s.selections.filter(x => x.widgetId !== widgetId) };
}
/** Drilling changes the level the widget shows, so its own cross-filter (a value of the old level) is dropped. */
export function drillDown(s: BoardState, widgetId: string, p: DashboardPick): BoardState {
  return { selections: s.selections.filter(x => x.widgetId !== widgetId), drill: { ...s.drill, [widgetId]: [...(s.drill[widgetId] ?? []), p] } };
}
export function drillUp(s: BoardState, widgetId: string): BoardState {
  const path = (s.drill[widgetId] ?? []).slice(0, -1);
  const drill = { ...s.drill };
  if (path.length) drill[widgetId] = path; else delete drill[widgetId];
  return { selections: s.selections.filter(x => x.widgetId !== widgetId), drill };
}
