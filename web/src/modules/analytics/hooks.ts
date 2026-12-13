import { useQuery } from '@tanstack/react-query';
import { analyticsApi } from '../../services/analyticsApi';
import type { DataSourceDto, QuerySpec, WidgetPosition } from '../../types/analytics';

export function useSources() {
  return useQuery({ queryKey: ['rpt-sources'], queryFn: analyticsApi.sources, staleTime: 5 * 60_000 });
}

/** A sensible first query for a newly picked source: count rows by a categorical field (status/type first, else the first groupable text). */
export function starterSpec(source: DataSourceDto | undefined): QuerySpec {
  const text = source?.fields.filter(f => f.groupable && f.dataType === 'STRING') ?? [];
  const g = text.find(f => /status|type|stage|category/i.test(f.fieldCode)) ?? text.find(f => !/code|no$|name/i.test(f.fieldCode)) ?? text[0];
  return { columns: g ? [{ field: g.fieldCode }, { field: '*', aggregate: 'COUNT' }] : [{ field: '*', aggregate: 'COUNT' }], filters: [], sort: [] };
}

/** Packs widgets left-to-right in a 12-column grid in the given order (the server stores the resulting positions). */
export function pack(ws: { id: number; width: number; height: number }[]): WidgetPosition[] {
  let x = 0, y = 0, rowH = 0;
  return ws.map(w => {
    if (x + w.width > 12) { y += rowH; x = 0; rowH = 0; }
    const p = { widgetId: w.id, posX: x, posY: y, width: w.width, height: w.height };
    x += w.width; rowH = Math.max(rowH, w.height);
    return p;
  });
}
