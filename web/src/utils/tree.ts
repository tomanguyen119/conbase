/** Depth-first order with depth, so a flat list renders as a tree. Orphans (parent filtered out) are shown as roots. */
export function treeOrder<T extends { id: number }>(items: T[], parentOf: (x: T) => number | null): { item: T; depth: number }[] {
  const ids = new Set(items.map(i => i.id));
  const children = new Map<number | null, T[]>();
  for (const i of items) {
    const p = parentOf(i);
    const key = p != null && ids.has(p) ? p : null;
    children.set(key, [...(children.get(key) ?? []), i]);
  }
  const out: { item: T; depth: number }[] = [];
  const seen = new Set<number>();
  const walk = (parent: number | null, depth: number) => {
    for (const c of children.get(parent) ?? []) {
      if (seen.has(c.id)) continue;
      seen.add(c.id); out.push({ item: c, depth }); walk(c.id, depth + 1);
    }
  };
  walk(null, 0);
  return out;
}
