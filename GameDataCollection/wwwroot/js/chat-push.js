// Phone/desktop push notifications for chat messages.
// Usage: ChatPush.mount(element) shows a "turn on notifications" bar in that element
// when it's useful, and keeps an already-allowed browser subscribed.
// Needs an antiforgery token (input[name="__RequestVerificationToken"]) on the page.
(function () {
    var isIos = /iPad|iPhone|iPod/.test(navigator.userAgent) ||
        (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
    var isStandalone = window.navigator.standalone === true ||
        (window.matchMedia && window.matchMedia('(display-mode: standalone)').matches);
    var supported = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;

    function token() {
        var el = document.querySelector('input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }

    function post(url, body) {
        return fetch(url, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token() },
            body: JSON.stringify(body)
        }).then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); });
    }

    function urlBase64ToUint8Array(base64) {
        var padding = '='.repeat((4 - base64.length % 4) % 4);
        var raw = atob((base64 + padding).replace(/-/g, '+').replace(/_/g, '/'));
        var out = new Uint8Array(raw.length);
        for (var i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
        return out;
    }

    function sameKey(sub, key) {
        var current = sub.options && sub.options.applicationServerKey;
        if (!current) return true;   // browser doesn't tell us; assume it's fine
        var a = new Uint8Array(current);
        if (a.length !== key.length) return false;
        for (var i = 0; i < a.length; i++) if (a[i] !== key[i]) return false;
        return true;
    }

    // Service worker + server key, loaded up front so a tap can subscribe straight away
    var swReg = null, appKey = null, preparing = null;
    function prepare() {
        if (!preparing) preparing = Promise.all([
            navigator.serviceWorker.register('/sw.js').then(function () { return navigator.serviceWorker.ready; }),
            fetch('/Chat/PushKey').then(function (r) { if (!r.ok) throw new Error(); return r.json(); })
        ]).then(function (res) {
            swReg = res[0];
            appKey = urlBase64ToUint8Array(res[1].publicKey);
            // Drop a subscription made with old keys; it can't receive anything
            return swReg.pushManager.getSubscription().then(function (sub) {
                if (sub && !sameKey(sub, appKey)) return sub.unsubscribe();
            });
        });
        return preparing;
    }

    function save(sub) { return post('/Chat/PushSubscribe', sub.toJSON()); }

    // Called straight from the tap: subscribe() asks for permission itself,
    // which is what iPhone needs to show the prompt
    function subscribeFromTap() {
        if (!swReg || !appKey) return prepare().then(subscribeFromTap);
        return swReg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: appKey }).then(save);
    }

    // Permission already granted: make sure this browser is registered for the signed-in user
    function resync() {
        return prepare().then(function () {
            return swReg.pushManager.getSubscription();
        }).then(function (sub) {
            return sub ? save(sub) : swReg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: appKey }).then(save);
        });
    }

    function state() {
        if (isIos && !isStandalone) return 'ios-install';
        if (!supported) return 'unsupported';
        return Notification.permission;   // 'default' | 'granted' | 'denied'
    }

    var barStyle = 'display:flex;align-items:center;gap:8px;padding:8px 10px;margin:0 0 8px;' +
        'background:#fff8e1;border:1px solid #ffe08a;border-radius:8px;font-size:13px;color:#5c4400;';
    var btnStyle = 'margin-left:auto;flex-shrink:0;background:#007bff;color:#fff;border:0;border-radius:6px;' +
        'padding:6px 10px;font-size:13px;cursor:pointer;';

    function render(el) {
        var s = state();
        if (s === 'granted' || s === 'unsupported') { el.innerHTML = ''; el.style.display = 'none'; return; }
        el.style.display = '';

        if (s === 'ios-install') {
            el.innerHTML = '<div style="' + barStyle + '"><i class="fas fa-bell"></i>' +
                '<span>To get notifications on iPhone: tap <b>Share</b>, then <b>Add to Home Screen</b>, ' +
                'and open the app from your home screen.</span></div>';
            return;
        }
        if (s === 'denied') {
            el.innerHTML = '<div style="' + barStyle + '"><i class="fas fa-bell-slash"></i>' +
                '<span>Notifications are blocked. Allow them for this site in your browser settings.</span></div>';
            return;
        }

        el.innerHTML = '<div style="' + barStyle + '"><i class="fas fa-bell"></i>' +
            '<span>' + (el._pushText || 'Get a notification on your phone when we reply.') + '</span>' +
            '<button type="button" style="' + btnStyle + '">Turn on</button></div>';
        el.querySelector('button').addEventListener('click', function () {
            var btn = this;
            btn.disabled = true;
            btn.textContent = 'Turning on…';
            subscribeFromTap().then(function () { render(el); }).catch(function () {
                if (Notification.permission !== 'default') { render(el); return; }
                btn.disabled = false;
                btn.textContent = 'Try again';
            });
        });
    }

    window.ChatPush = {
        // opts.text: the message on the "Turn on" bar
        mount: function (el, opts) {
            if (!el) return;
            if (opts && opts.text) el._pushText = opts.text;
            render(el);
            var s = state();
            if (s === 'granted') resync().catch(function () { });
            else if (s === 'default') prepare().catch(function () { });
        }
    };
})();
