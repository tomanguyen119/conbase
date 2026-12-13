import type { ReactNode } from 'react';
import { useAuth } from '../stores/authStore';

/** Hides UI the user has no permission for. Purely cosmetic: every API endpoint re-checks permission and data scope. */
export function Can({ perm, children, fallback = null }: { perm: string | string[]; children: ReactNode; fallback?: ReactNode }) {
  const can = useAuth(s => s.can);
  useAuth(s => s.me); // re-render when permissions reload
  return <>{can(...(Array.isArray(perm) ? perm : [perm])) ? children : fallback}</>;
}
