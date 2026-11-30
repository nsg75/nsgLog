// nsgLog – the service worker: the files of the app (MatUi, uPlot, scripts) come from the cache, so the app opens fast and installed;
// pages and data always come from the server (a log is never shown from an old copy).
const CACHE = 'nsglog-static-v1';
const STATIC = ['/matui/', '/lib/', '/js/', '/css/', '/icon'];

self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (event) => {
  event.waitUntil(caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k)))).then(() => self.clients.claim()));
});

self.addEventListener('fetch', (event) => {
  const url = new URL(event.request.url);
  if (event.request.method !== 'GET' || url.origin !== self.location.origin || !STATIC.some((p) => url.pathname.startsWith(p))) return;
  event.respondWith(caches.open(CACHE).then(async (cache) => {
    const hit = await cache.match(event.request);
    if (hit) return hit;
    const res = await fetch(event.request);
    if (res.ok) cache.put(event.request, res.clone());
    return res;
  }));
});
