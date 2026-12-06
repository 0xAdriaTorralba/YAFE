// YAFE service worker: network first, cache as fallback.
// Online, every request goes to the network, so a new build is used at once; each answer is also stored.
// Offline, the stored answers start the last build the device has seen.
// Only same-origin GET requests are handled. Change CACHE when the caching rules change; old caches are deleted.
const CACHE = "yafe-v1";

self.addEventListener("install", function (event) {
  // Take over without waiting for old tabs to close; the cache fills during the first visit.
  event.waitUntil(self.skipWaiting());
});

self.addEventListener("activate", function (event) {
  event.waitUntil(
    caches.keys()
      .then(function (keys) {
        return Promise.all(keys.filter(function (k) { return k.startsWith("yafe-") && k !== CACHE; })
                               .map(function (k) { return caches.delete(k); }));
      })
      .then(function () { return self.clients.claim(); })
  );
});

self.addEventListener("fetch", function (event) {
  const request = event.request;
  if (request.method !== "GET") return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  if (request.headers.has("range")) return;

  // Pages are stored under the URL without query and hash, so a shared link opens offline too.
  const key = request.mode === "navigate" ? url.origin + url.pathname : request;
  event.respondWith(
    fetch(request)
      .then(function (response) {
        if (response.ok && response.type === "basic") {
          const copy = response.clone();
          event.waitUntil(caches.open(CACHE).then(function (cache) { return cache.put(key, copy); }));
        }
        return response;
      })
      .catch(function () {
        return caches.open(CACHE).then(function (cache) {
          return cache.match(key, { ignoreSearch: true }).then(function (hit) {
            return hit || Response.error();
          });
        });
      })
  );
});
