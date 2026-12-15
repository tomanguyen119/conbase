import { useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { glApi } from '../../services/accountingApi';
import type { GlAccountDto } from '../../types/accounting';

/** Postable, active accounts of the company's chart (for entry lines and filters). */
export function usePostableAccounts(enabled = true) {
  const q = useQuery({ queryKey: ['gl-accounts'], queryFn: glApi.accounts, enabled, staleTime: 60_000 });
  const postable = useMemo(() => (q.data ?? []).filter(a => a.isPostable && a.isActive), [q.data]);
  return { ...q, postable };
}

export const accountLabel = (a: Pick<GlAccountDto, 'code' | 'name'>) => `${a.code} – ${a.name}`;
