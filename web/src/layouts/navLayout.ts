import { Folder, type LucideIcon } from 'lucide-react';
import type { NavGroup, NavItem } from './navigation';

/**
 * A user's own menu arrangement (saved on the server under "nav.layout"). It only stores keys and paths: which functions
 * exist, what they open and whether the user may open them still comes from navigation.ts, the routes and the API.
 */
export interface NavLayoutGroup { key: string; label?: string; items: string[] }
export interface NavLayout { version: 1; groups: NavLayoutGroup[]; hidden: string[] }

/** A group as the editor and the menu see it, after applying a layout. */
export interface ResolvedGroup { key: string; label: string; defaultLabel?: string; icon: LucideIcon; custom: boolean; items: NavItem[] }

/** The editor itself can never be hidden, so a user can always undo their own changes. */
export const MENU_SETTINGS = '/settings/menu';
export const MAX_GROUPS = 20;
export const MAX_LABEL = 60;
const KEY_RX = /^[a-z0-9][a-z0-9-]{0,39}$/;
const PATH_RX = /^\/([a-z0-9][a-z0-9/-]{0,98})?$/;

const str = (v: unknown): v is string => typeof v === 'string';

/** Accepts anything (server answer, old cache) and returns a usable layout or null; never throws. */
export function parseLayout(v: unknown): NavLayout | null {
  if (!v || typeof v !== 'object') return null;
  const o = v as Record<string, unknown>;
  if (o.version !== 1 || !Array.isArray(o.groups)) return null;
  const keys = new Set<string>();
  const groups: NavLayoutGroup[] = [];
  for (const g of o.groups.slice(0, MAX_GROUPS)) {
    if (!g || typeof g !== 'object') continue;
    const r = g as Record<string, unknown>;
    if (!str(r.key) || !KEY_RX.test(r.key) || keys.has(r.key)) continue;
    keys.add(r.key);
    const label = str(r.label) && r.label.trim() ? r.label.trim().slice(0, MAX_LABEL) : undefined;
    groups.push({ key: r.key, label, items: Array.isArray(r.items) ? r.items.filter(str).filter(p => PATH_RX.test(p)) : [] });
  }
  const hidden = Array.isArray(o.hidden) ? o.hidden.filter(str).filter(p => PATH_RX.test(p)) : [];
  return { version: 1, groups, hidden };
}

/**
 * Applies a layout to the default menu. Group order, names and item placement follow the layout; anything the layout does
 * not mention (new functions or groups added in a later release) stays where the default menu puts it, so an update never
 * makes a function disappear. Unknown paths are ignored. Hidden items are returned separately so the editor can show them.
 */
export function resolveLayout(defaults: NavGroup[], layout: NavLayout | null): { groups: ResolvedGroup[]; hidden: Set<string> } {
  const byPath = new Map<string, NavItem>();
  const homeOf = new Map<string, string>();
  for (const g of defaults) for (const i of g.items) { byPath.set(i.to, i); homeOf.set(i.to, g.key); }
  const defByKey = new Map(defaults.map(g => [g.key, g]));
  const placed = new Set<string>();
  const groups: ResolvedGroup[] = [];

  for (const lg of layout?.groups ?? []) {
    const def = defByKey.get(lg.key);
    // a default group removed in a later release: its functions go back to their new default places
    if (!def && !lg.key.startsWith('custom-')) continue;
    const items: NavItem[] = [];
    for (const p of lg.items) { const it = byPath.get(p); if (it && !placed.has(p)) { placed.add(p); items.push(it); } }
    groups.push(def
      ? { key: def.key, label: lg.label || def.label, defaultLabel: def.label, icon: def.icon, custom: false, items }
      : { key: lg.key, label: lg.label || 'Nhóm mới', icon: Folder, custom: true, items });
  }
  for (const def of defaults) {
    if (!groups.some(g => g.key === def.key)) groups.push({ key: def.key, label: def.label, defaultLabel: def.label, icon: def.icon, custom: false, items: [] });
  }
  for (const def of defaults) for (const i of def.items) {
    if (placed.has(i.to)) continue;
    placed.add(i.to);
    groups.find(g => g.key === homeOf.get(i.to))!.items.push(i);
  }
  const hidden = new Set((layout?.hidden ?? []).filter(p => byPath.has(p) && p !== MENU_SETTINGS));
  return { groups, hidden };
}

/** The menu to show: the layout applied, hidden functions removed, empty groups dropped. */
export function applyLayout(defaults: NavGroup[], layout: NavLayout | null): NavGroup[] {
  if (!layout) return defaults;
  const { groups, hidden } = resolveLayout(defaults, layout);
  return groups
    .map(g => ({ key: g.key, label: g.label, icon: g.icon, items: g.items.filter(i => !hidden.has(i.to)) }))
    .filter(g => g.items.length > 0);
}

/** Back to the stored form. Unchanged names are not stored, so a renamed default group in a later release still shows the new name. */
export function toLayout(groups: ResolvedGroup[], hidden: Iterable<string>): NavLayout {
  return {
    version: 1,
    groups: groups.map(g => ({
      key: g.key,
      ...(g.label.trim() && g.label.trim() !== g.defaultLabel ? { label: g.label.trim().slice(0, MAX_LABEL) } : {}),
      items: g.items.map(i => i.to),
    })),
    hidden: [...new Set(hidden)],
  };
}

/** A key for a new group that does not clash with existing ones. */
/** New groups always get a custom-N key, which is how saved own groups are told apart from removed default groups. */
export function newGroupKey(existing: string[]): string {
  for (let n = 1; ; n++) { const k = `custom-${n}`; if (!existing.includes(k)) return k; }
}
