import { useAuth } from '../stores/authStore';

export function useCan(...perms: string[]): boolean {
  const me = useAuth(s => s.me);
  return !!me && perms.some(p => me.permissions.includes(p));
}
