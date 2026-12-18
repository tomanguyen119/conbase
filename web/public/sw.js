/* ConBase service worker – Web Push only (V095). It caches nothing and has no fetch handler: pages always come from the server. */
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));

const sameOriginPath = value => (typeof value === 'string' && value.startsWith('/') && !value.startsWith('//') ? value : '/');

self.addEventListener('push', event => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch { data = {}; }
  const title = typeof data.title === 'string' && data.title ? data.title.slice(0, 200) : 'ConBase';
  const body = typeof data.body === 'string' ? data.body.slice(0, 500) : '';
  event.waitUntil(self.registration.showNotification(title, {
    body, icon: '/favicon.svg', badge: '/favicon.svg', lang: 'vi', data: { url: sameOriginPath(data.url) },
  }));
});

self.addEventListener('notificationclick', event => {
  event.notification.close();
  const target = new URL(sameOriginPath(event.notification.data && event.notification.data.url), self.location.origin);
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    for (const client of windows) {
      if (new URL(client.url).origin !== target.origin) continue;
      await client.focus();
      if ('navigate' in client) await client.navigate(target.href);
      return;
    }
    await self.clients.openWindow(target.href);
  })());
});
