import { useCallback, useMemo } from 'react';
import { useSearchParams } from 'react-router-dom';
import type { ListParams } from '../types/api';

/** Server-side list state (search/filter/sort/page) persisted in the URL so it survives reload and can be shared. */
export function useListState(defaults: { pageSize?: number; sort?: string; desc?: boolean } = {}) {
  const [sp, setSp] = useSearchParams();
  const params = useMemo<ListParams>(() => {
    const p: ListParams = {
      page: Number(sp.get('page') ?? 1) || 1,
      pageSize: Number(sp.get('pageSize') ?? defaults.pageSize ?? 20) || 20,
      sort: sp.get('sort') ?? defaults.sort,
      desc: sp.has('desc') ? sp.get('desc') === 'true' : defaults.desc,
    };
    sp.forEach((v, k) => { if (!['page', 'pageSize', 'sort', 'desc'].includes(k)) p[k] = v; });
    return p;
  }, [sp, defaults.pageSize, defaults.sort, defaults.desc]);

  const update = useCallback((patch: Record<string, string | number | boolean | undefined | null>, resetPage = true) => {
    setSp(prev => {
      const next = new URLSearchParams(prev);
      for (const [k, v] of Object.entries(patch)) {
        if (v === undefined || v === null || v === '') next.delete(k); else next.set(k, String(v));
      }
      if (resetPage && !('page' in patch)) next.delete('page');
      return next;
    }, { replace: true });
  }, [setSp]);

  const toggleSort = useCallback((key: string) => {
    if (params.sort === key) update({ sort: key, desc: !params.desc });
    else update({ sort: key, desc: false });
  }, [params.sort, params.desc, update]);

  return { params, update, toggleSort };
}
