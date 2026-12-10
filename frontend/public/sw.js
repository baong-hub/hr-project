// Đổi version để client xóa cache cũ (v1 từng lưu file upload riêng tư; v2 có thể lưu version.json)
const CACHE_NAME = 'hr-portal-cache-v3';
const STATIC_ASSETS = [
  '/',
  '/manifest.json',
  '/hr.png'
];

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME).then((cache) => {
      return cache.addAll(STATIC_ASSETS);
    })
  );
  self.skipWaiting();
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) => {
      return Promise.all(
        keys.filter((key) => key !== CACHE_NAME).map((key) => caches.delete(key))
      );
    })
  );
  self.clients.claim();
});

self.addEventListener('fetch', (event) => {
  const url = new URL(event.request.url);

  // Skip caching API requests, POST/PUT/DELETE requests, and browser extensions
  if (
    event.request.method !== 'GET' ||
    url.pathname.startsWith('/api/') ||
    url.pathname.startsWith('/swagger') ||
    // File người dùng upload (CV, avatar, thư mời) và ghi âm: riêng tư + có thể bị thay thế -> không cache
    url.pathname.startsWith('/uploads/') ||
    url.pathname.startsWith('/recordings/') ||
    // Mã phiên bản bản build: luôn lấy từ máy chủ để phát hiện bản mới (nút "Cập nhật")
    url.pathname === '/version.json' ||
    url.pathname === '/sw.js' ||
    url.origin !== self.location.origin
  ) {
    return;
  }

  // Network-first strategy for navigation requests, cache-fallback
  if (event.request.mode === 'navigate') {
    event.respondWith(
      fetch(event.request).catch(() => {
        // caches.match trả Promise (luôn truthy) nên "||" cũ không bao giờ fallback
        return caches.match('/').then((res) => res || caches.match(event.request));
      })
    );
    return;
  }

  // Cache-first for images, fonts, static assets
  event.respondWith(
    caches.match(event.request).then((cachedResponse) => {
      if (cachedResponse) {
        return cachedResponse;
      }
      return fetch(event.request).then((networkResponse) => {
        if (!networkResponse || networkResponse.status !== 200 || networkResponse.type !== 'basic') {
          return networkResponse;
        }
        const responseToCache = networkResponse.clone();
        caches.open(CACHE_NAME).then((cache) => {
          cache.put(event.request, responseToCache);
        });
        return networkResponse;
      }).catch(() => cachedResponse);
    })
  );
});
