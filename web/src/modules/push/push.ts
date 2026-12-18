import { pushApi } from '../../services/api';

/**
 * Web Push on this browser (V095). The service worker (public/sw.js) only shows notifications and opens same-origin pages – it caches
 * nothing. Turning push on asks the browser for permission, subscribes with the server's VAPID public key and registers the subscription
 * for the signed-in user; turning it off (or signing out) removes it on both sides.
 */
export const pushSupported = () =>
  typeof window !== 'undefined' && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window && window.isSecureContext;

const keyBytes = (base64Url: string) => {
  const b64 = (base64Url + '='.repeat((4 - (base64Url.length % 4)) % 4)).replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(b64), c => c.charCodeAt(0));
};

export async function currentSubscription(): Promise<PushSubscription | null> {
  if (!pushSupported()) return null;
  const reg = await navigator.serviceWorker.getRegistration('/');
  return reg ? reg.pushManager.getSubscription() : null;
}

export async function enablePush(publicKey: string): Promise<void> {
  if (!pushSupported()) throw new Error('Trình duyệt này không hỗ trợ thông báo đẩy.');
  const permission = await Notification.requestPermission();
  if (permission !== 'granted') throw new Error('Trình duyệt chưa cho phép hiển thị thông báo. Hãy cho phép trong cài đặt trang web rồi thử lại.');
  const reg = await navigator.serviceWorker.register('/sw.js', { scope: '/' });
  await navigator.serviceWorker.ready;
  const key = keyBytes(publicKey);
  let sub = await reg.pushManager.getSubscription();
  const sameKey = (s: PushSubscription) => {
    const k = s.options.applicationServerKey;
    return k != null && new Uint8Array(k).every((b, i) => b === key[i]) && k.byteLength === key.length;
  };
  if (sub && !sameKey(sub)) { await sub.unsubscribe(); sub = null; } // the server's key changed
  sub ??= await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key });
  const json = sub.toJSON();
  if (!json.keys?.p256dh || !json.keys.auth) throw new Error('Trình duyệt không cấp khóa thông báo đẩy.');
  await pushApi.subscribe({ endpoint: sub.endpoint, p256dh: json.keys.p256dh, auth: json.keys.auth, userAgent: navigator.userAgent.slice(0, 300) });
}

/** Removes this browser's subscription (server first, while still signed in). Never throws. */
export async function disablePush(): Promise<void> {
  try {
    const sub = await currentSubscription();
    if (!sub) return;
    try { await pushApi.unsubscribe(sub.endpoint); } catch { /* signed out or offline: the browser side is removed anyway */ }
    await sub.unsubscribe();
  } catch { /* unsupported or blocked: nothing to remove */ }
}
