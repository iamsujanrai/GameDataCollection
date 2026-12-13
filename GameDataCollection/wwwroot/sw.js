// Service worker: shows chat push notifications and opens the right chat when one is tapped.
// Users' notifications open /Chat/Index; the admin's open /Chat/AdminChat?userId=... for that user.

self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

function absolute(url) {
    return new URL(url || '/Chat/Index', self.location.origin).href;
}

self.addEventListener('push', function (event) {
    var data = {};
    try { data = event.data ? event.data.json() : {}; }
    catch (e) { data = { body: event.data ? event.data.text() : '' }; }

    var url = absolute(data.url);

    event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
        // Already looking at this chat? The message is on screen, so don't pop a notification
        for (var i = 0; i < list.length; i++) {
            if (list[i].url === url && list[i].focused && list[i].visibilityState === 'visible') return;
        }
        return self.registration.showNotification(data.title || 'New message', {
            body: data.body || '',
            icon: '/dist/img/AdminLTELogo.png',
            badge: '/dist/img/AdminLTELogo.png',
            tag: url,              // one notification per chat; a new message replaces the old one
            renotify: true,
            data: { url: url }
        });
    }));
});

self.addEventListener('notificationclick', function (event) {
    event.notification.close();
    var url = absolute(event.notification.data && event.notification.data.url);

    event.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
        for (var i = 0; i < list.length; i++) {
            if (list[i].url === url && 'focus' in list[i]) return list[i].focus();
        }
        return self.clients.openWindow(url);
    }));
});
