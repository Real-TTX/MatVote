/* MatVote service worker: the app as a PWA – small on purpose.
   - Static files (toolkit, styles, scripts, icons): from the cache first, refreshed in the background (their addresses carry ?v=<hash>).
   - Pages come from the network. Without one: the last copy of a ballot page (/v/<token>) or of a results page that was opened on this device (so a
     voter can still fill in the ballot offline; vote.js keeps the answers and sends them when the network is back), else the offline page with a button to try again.
   - The live update of the results, the QR codes, the APIs and every POST are never touched. */
const VERSION = 'matvote-v1';
const PAGES = 'mv-pages';
const SHELL = ['/offline.html', '/js/offline.js', '/matui/matui.css', '/css/app.css', '/favicon.svg', '/img/icon-192.png', '/img/icon-512.png', '/img/logo/matvote-logo.svg', '/img/logo/matvote-logo-dark.svg', '/manifest.webmanifest'];
const MAX_PAGES = 20;

self.addEventListener('install', event => {
  event.waitUntil(caches.open(VERSION).then(cache => cache.addAll(SHELL)).then(() => self.skipWaiting()));
});

// an older version of the shell is gone (the copies of pages stay)
self.addEventListener('activate', event => {
  event.waitUntil(caches.keys()
    .then(keys => Promise.all(keys.filter(k => k !== VERSION && k !== PAGES).map(k => caches.delete(k))))
    .then(() => self.clients.claim()));
});

// signing out clears the copies of pages kept on this device (sent by pwa.js)
self.addEventListener('message', event => {
  if (event.data === 'mv-clear') {
    event.waitUntil(caches.delete(PAGES));
  }
});

function isStatic(url) {
  return /^\/(matui|css|js|img)\//.test(url.pathname) || url.pathname === '/favicon.svg' || url.pathname === '/manifest.webmanifest' || url.pathname === '/offline.html';
}

// the page of a link and its results (not the fragment of the live update: it has a query)
function isVotePage(url) {
  return /^\/v\/[0-9a-f-]{36}(\/results)?$/i.test(url.pathname) && !url.search.includes('handler=');
}

function trim(cache) {
  return cache.keys().then(keys => { if (keys.length > MAX_PAGES) { return cache.delete(keys[0]); } });
}

self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET') { return; }
  const url = new URL(request.url);
  if (url.origin !== self.location.origin || url.pathname.startsWith('/api/') || url.pathname === '/health' || url.pathname === '/sw.js' || /\/qr\.(svg|png)$/.test(url.pathname)) { return; }

  if (request.mode === 'navigate') {
    if (isVotePage(url)) {
      // a ballot or its results: from the network (and kept), without one the copy of the last visit
      event.respondWith(fetch(request).then(response => {
        if (response.ok) {
          const copy = response.clone();
          caches.open(PAGES).then(cache => cache.put(url.pathname, copy).then(() => trim(cache)));
        }
        return response;
      }).catch(() => caches.open(PAGES).then(cache => cache.match(url.pathname)).then(hit => hit || caches.match('/offline.html'))));
      return;
    }
    event.respondWith(fetch(request).catch(() => caches.match('/offline.html')));
    return;
  }

  if (isStatic(url)) {
    event.respondWith(caches.open(VERSION).then(cache => cache.match(request).then(hit => {
      const fresh = fetch(request).then(response => { if (response.ok) { cache.put(request, response.clone()); } return response; }).catch(() => hit);
      return hit || fresh;
    })));
  }
});
