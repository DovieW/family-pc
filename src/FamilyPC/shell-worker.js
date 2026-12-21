// WebShell injects a digest for every static file, including the root document.
// A version is usable only after the entire shell matches it, even across a PC restart.
const assets = __ASSETS__;
const prefix = 'family-pc-shell-';
const version = prefix + '__BUILD__';

self.addEventListener('install', event => {
  event.waitUntil((async () => {
    const target = await caches.open(version);
    try {
      await Promise.all(Object.entries(assets).map(async ([url, expected]) => {
        const request = new Request(url, {cache:'no-store', credentials:'omit', redirect:'error'});
        const response = await fetch(request);
        if (!response.ok || response.type !== 'basic') throw Error('Shell unavailable');
        const digest = await crypto.subtle.digest('SHA-256', await response.clone().arrayBuffer());
        const hex = Array.from(new Uint8Array(digest), n => n.toString(16).padStart(2,'0')).join('');
        if (hex !== expected) throw Error('PC version changed');
        await target.put(url, response);
      }));
    } catch (error) {
      await caches.delete(version);
      throw error;
    }
  })());
});

self.addEventListener('message', event => {
  if (event.data === 'activate-when-ready') event.waitUntil(self.skipWaiting());
});

self.addEventListener('activate', event => {
  event.waitUntil((async () => {
    const keys = await caches.keys();
    await Promise.all(keys.filter(key => key.startsWith(prefix) && key !== version).map(key => caches.delete(key)));
    await self.clients.claim();
  })());
});

self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET') return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin || url.search) return;
  const path = url.pathname === '/index.html' ? '/' : url.pathname;
  // Family activity, phone pairing, policy actions and live media are network-only.
  if (!Object.hasOwn(assets, path)) return;
  event.respondWith((async () => {
    try {
      const hit = await (await caches.open(version)).match(path);
      if (hit) return hit;
    } catch { /* Safari can evict an inactive cache. */ }
    return fetch(request);
  })());
});

function noticeRoute(route) {
  return typeof route==='string' && (/^(?:programs|digest)\/[1-9]\d{0,18}$/.test(route) ||
    ['inbox','history','devices'].includes(route)) ? route : 'today';
}

self.addEventListener('push', event => event.waitUntil((async () => {
  let message = {};
  try { message = event.data?.json() ?? {}; } catch { /* Present an actionable generic notice. */ }
  const route = noticeRoute(message.route);
  await self.registration.showNotification(message.title || 'Family PC', {
    body: message.body || 'Open Family PC on your home network.',
    icon: '/icon-192.png', tag: message.tag || 'family-pc', data: {route}
  });
  if (Number.isSafeInteger(message.badge) && message.badge >= 0)
    await self.navigator.setAppBadge?.(message.badge).catch(()=>{});
})()));

self.addEventListener('notificationclick', event => {
  event.notification.close();
  const path = '/#' + noticeRoute(event.notification.data?.route);
  event.waitUntil((async () => {
    const windows = await self.clients.matchAll({type:'window',includeUncontrolled:true});
    for (const client of windows) {
      if (new URL(client.url).origin !== self.location.origin) continue;
      await client.focus();
      client.postMessage({action:'open',route:path.slice(2)});
      return;
    }
    await self.clients.openWindow(path);
  })());
});
