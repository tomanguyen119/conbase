export interface TabItem { key: string; label: string; count?: number }
export interface TabGroup { key: string; label: string; items: TabItem[] }

/** Next index for arrow / Home / End keys in a horizontal tab list; null for other keys. */
export function tabKeyTarget(key: string, i: number, n: number): number | null {
  if (n === 0) return null;
  if (key === 'ArrowRight') return (i + 1) % n;
  if (key === 'ArrowLeft') return (i - 1 + n) % n;
  if (key === 'Home') return 0;
  if (key === 'End') return n - 1;
  return null;
}

/** The group that holds a tab key (the first non-empty group when the key is unknown). */
export function groupOf(groups: TabGroup[], key: string): TabGroup | undefined {
  const visible = groups.filter(g => g.items.length > 0);
  return visible.find(g => g.items.some(t => t.key === key)) ?? visible[0];
}

/** Id of the tab that labels the panel of `value` (the group tab when its group has a single section). */
export function groupedTabLabelId(groups: TabGroup[], value: string, idPrefix = 'tab'): string {
  const g = groupOf(groups, value);
  return g && g.items.length === 1 ? `${idPrefix}-grp-${g.key}` : `${idPrefix}-${value}`;
}
