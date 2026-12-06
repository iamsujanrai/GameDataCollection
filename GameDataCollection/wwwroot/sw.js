// Service worker: shows chat push notifications and opens the messages page when one is tapped.

self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

self.addEventListener('push', function (event) {
    var data = {};
    try { data = event.data ? event.data.json() : {}; }
    catch (e) { data = { body: event.data ? event.data.text() : '' }; }

    event.waitUntil(self.registration.showNotification(data.title || 'New message', {
        body: data.body || '',
        icon: '/dist/img/AdminLTELogo.png',
        badge: '/dist/img/AdminLTELogo.png',
        tag: 'chat-message',
        renotify: true,
        data: { url: data.url || '/Chat/Index' }
    }));
});

self.addEventListener('notificationclick', function (event) {
    event.notification.close();
    var url = new URL((event.notification.data && event.notification.data.url) || '/Chat/Index', self.location.origin).href;

    event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
        for (var i = 0; i < list.length; i++) {
            if (list[i].url === url && 'focus' in list[i]) return list[i].focus();
        }
        return self.clients.openWindow(url);
    }));
});
