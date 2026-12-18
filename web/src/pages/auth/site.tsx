import { useEffect, useState } from 'react';
import { Alert } from '../../design-system';
import { authApi } from '../../services/api';
import type { SiteInfo } from '../../types/security';

/**
 * Each enterprise signs in on its own link (V083): the server resolves the enterprise from the host name, so no screen asks for an
 * enterprise code. `undefined` while loading, `null` when the server could not be reached (the sign-in call will explain).
 */
export function useSite(): SiteInfo | null | undefined {
  const [site, setSite] = useState<SiteInfo | null>();
  useEffect(() => {
    let live = true;
    authApi.site().then(s => { if (live) setSite(s); }, () => { if (live) setSite(null); });
    return () => { live = false; };
  }, []);
  return site;
}

/** The enterprise this link belongs to, or why the link cannot be used. */
export function SiteNotice({ site }: { site: SiteInfo | null | undefined }) {
  if (!site) return null;
  if (!site.resolved) return <Alert tone="warning" className="mt-5">Đường dẫn này chưa được gán cho doanh nghiệp nào. Hãy dùng đường link đăng nhập do doanh nghiệp của bạn cung cấp.</Alert>;
  return null;
}
