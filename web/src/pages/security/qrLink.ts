/**
 * The QR shown on the computer holds only `<origin>/qr#c=<one-time code>`: no token. The code sits in the URL fragment, so it is
 * never sent to a server in a request line or kept in a referrer.
 */
export const QR_CODE_RE = /^[A-Za-z0-9_-]{20,100}$/;

export const qrLoginLink = (origin: string, code: string) => `${origin}/qr#c=${code}`;

/** Code from a fragment such as `#c=…` (or `c=…&x=…`), or null. */
export function codeFromHash(hash: string): string | null {
  const m = /(?:^|[#&])c=([A-Za-z0-9_-]{20,100})(?:&|$)/.exec(hash);
  return m ? m[1] : null;
}

/**
 * Reads a scanned QR. Only a sign-in link of THIS site is accepted: a code from another site (a look-alike domain, a link
 * someone sent) is refused, so the phone never approves a request it cannot trust.
 */
export function parseQrLoginLink(text: string, origin: string): { code: string } | { error: string } {
  let url: URL;
  try { url = new URL(text.trim()); } catch { return { error: 'Đây không phải mã QR đăng nhập CONBASE.' }; }
  if (url.pathname !== '/qr' || !url.hash) return { error: 'Đây không phải mã QR đăng nhập CONBASE.' };
  if (url.origin !== origin) return { error: `Mã QR này thuộc địa chỉ khác (${url.host}). Chỉ xác nhận mã hiển thị trên ${new URL(origin).host}.` };
  const code = codeFromHash(url.hash);
  return code ? { code } : { error: 'Mã QR đăng nhập không hợp lệ. Hãy tạo mã mới trên máy tính.' };
}
