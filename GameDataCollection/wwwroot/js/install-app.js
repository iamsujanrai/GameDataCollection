// "Add to home screen" for Aliyah Lounge.
//  - Android / desktop Chrome, Edge, Samsung Internet: the browser's own install prompt (beforeinstallprompt).
//  - iPhone / iPad: there is no prompt, so a sheet shows the Share → "Add to Home Screen" steps.
// Markup hooks:
//  <div data-install="banner"></div>        dismissible card: always on phones, on computers only when the browser can install
//  <button data-install="row" hidden>…</button>  always-available entry (e.g. Profile), shown unless already installed
// Nothing shows when the page is already running as the installed app.
(function () {
    var DISMISS_KEY = "installBannerDismissedAt";
    var DISMISS_DAYS = 7;
    var ua = navigator.userAgent || "";
    var isIOS = /iPad|iPhone|iPod/.test(ua) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    var isAndroid = /Android/i.test(ua);
    var inAppBrowser = /FBAN|FBAV|FB_IAB|Instagram|Line\/|Snapchat|TikTok|musical_ly/i.test(ua);
    var iosChrome = isIOS && /CriOS/.test(ua);
    var deferred = null;
    var justInstalled = false;
    var alreadyOnPhone = false;   // Android Chrome: the app is installed (seen via getInstalledRelatedApps)

    function installed() {
        return justInstalled || alreadyOnPhone || (window.matchMedia && window.matchMedia("(display-mode: standalone)").matches) ||
            window.navigator.standalone === true;
    }

    function store(get, value) {
        try {
            if (get) return localStorage.getItem(DISMISS_KEY);
            if (value == null) localStorage.removeItem(DISMISS_KEY); else localStorage.setItem(DISMISS_KEY, value);
        } catch (e) { return null; }
    }

    function dismissedRecently() {
        var t = parseInt(store(true) || "0", 10);
        return t && Date.now() - t < DISMISS_DAYS * 864e5;
    }

    // Keep the browser's own mini-bar away; our banner / row decides when to ask.
    window.addEventListener("beforeinstallprompt", function (e) {
        e.preventDefault();
        deferred = e;
        render();
    });

    window.addEventListener("appinstalled", function () {
        deferred = null;
        justInstalled = true;
        render();
        closeSheet();
        toast("Aliyah Lounge was added to your home screen");
    });

    // Android Chrome can tell us the app is already on the home screen (manifest "related_applications"),
    // so the always-on Android card doesn't keep asking people who installed it.
    if (navigator.getInstalledRelatedApps) {
        navigator.getInstalledRelatedApps().then(function (apps) {
            if (apps && apps.length) { alreadyOnPhone = true; render(); }
        }).catch(function () { });
    }

    // A service worker makes the site installable on more browsers (and already handles push).
    if ("serviceWorker" in navigator) {
        window.addEventListener("load", function () {
            navigator.serviceWorker.getRegistration("/").then(function (r) {
                if (!r) navigator.serviceWorker.register("/sw.js").catch(function () { });
            }).catch(function () { });
        });
    }

    function css() {
        if (document.getElementById("ia-style")) return;
        var s = document.createElement("style");
        s.id = "ia-style";
        s.textContent =
            ".ia-wrap{max-width:600px;margin:0 auto;padding:10px 10px 0}" +
            ".ia-banner{display:flex;align-items:center;gap:12px;background:#fff;border-radius:14px;padding:12px;" +
            "box-shadow:0 1px 2px rgba(0,0,0,.06),0 6px 18px rgba(0,0,0,.06);font-family:inherit}" +
            ".ia-banner img{width:46px;height:46px;border-radius:12px;flex:none}" +
            ".ia-banner .ia-txt{flex:1;min-width:0;line-height:1.3}" +
            ".ia-banner .ia-txt b{display:block;font-size:15px;color:#050505}" +
            ".ia-banner .ia-txt small{display:block;font-size:13px;color:#65676b}" +
            ".ia-banner .ia-go{flex:none;height:36px;padding:0 16px;border:0;border-radius:18px;background:#0084ff;color:#fff;" +
            "font:inherit;font-size:14px;font-weight:700;cursor:pointer}" +
            ".ia-banner .ia-go:active{background:#0072db}" +
            ".ia-banner .ia-x{flex:none;width:30px;height:30px;border:0;border-radius:50%;background:#f0f2f5;color:#65676b;" +
            "font-size:18px;line-height:30px;padding:0;cursor:pointer}" +
            ".ia-back{position:fixed;inset:0;background:rgba(0,0,0,.45);z-index:2000;display:flex;align-items:flex-end;justify-content:center}" +
            ".ia-sheet{width:100%;max-width:480px;background:#fff;border-radius:18px 18px 0 0;" +
            "padding:18px 18px max(18px,env(safe-area-inset-bottom));font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#050505;" +
            "animation:ia-up .2s ease-out}" +
            "@keyframes ia-up{from{transform:translateY(100%)}to{transform:none}}" +
            ".ia-sheet .ia-head{display:flex;align-items:center;gap:12px;margin-bottom:14px}" +
            ".ia-sheet .ia-head img{width:52px;height:52px;border-radius:13px}" +
            ".ia-sheet .ia-head b{display:block;font-size:17px}" +
            ".ia-sheet .ia-head small{display:block;font-size:13px;color:#65676b}" +
            ".ia-sheet ol{list-style:none;margin:0;padding:0}" +
            ".ia-sheet li{display:flex;align-items:center;gap:12px;padding:11px 0;font-size:15px;line-height:1.35}" +
            ".ia-sheet li+li{border-top:1px solid #e4e6eb}" +
            ".ia-sheet .ia-n{flex:none;width:26px;height:26px;border-radius:50%;background:#e7f3ff;color:#0084ff;font-weight:700;" +
            "font-size:14px;display:flex;align-items:center;justify-content:center}" +
            ".ia-sheet .ia-ic{display:inline-flex;vertical-align:middle;color:#0084ff;margin:0 2px}" +
            ".ia-sheet .ia-ic svg{width:20px;height:20px}" +
            ".ia-sheet .ia-note{font-size:13px;color:#65676b;margin-top:8px}" +
            ".ia-sheet .ia-ok{display:block;width:100%;height:46px;margin-top:14px;border:0;border-radius:12px;background:#0084ff;" +
            "color:#fff;font:inherit;font-size:16px;font-weight:700;cursor:pointer}" +
            ".ia-toast{position:fixed;left:50%;bottom:calc(84px + env(safe-area-inset-bottom));transform:translateX(-50%);" +
            "background:#323232;color:#fff;padding:10px 16px;border-radius:20px;font-size:14px;z-index:2100;max-width:90%;text-align:center}";
        document.head.appendChild(s);
    }

    var SHARE_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">' +
        '<path d="M12 3v12"/><path d="M8 7l4-4 4 4"/><path d="M6 11H5a1 1 0 0 0-1 1v8a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-8a1 1 0 0 0-1-1h-1"/></svg>';
    var ADD_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round">' +
        '<rect x="4" y="4" width="16" height="16" rx="3"/><path d="M12 8v8M8 12h8"/></svg>';
    var DOTS_SVG = '<svg viewBox="0 0 24 24" fill="currentColor"><circle cx="12" cy="5" r="2"/><circle cx="12" cy="12" r="2"/><circle cx="12" cy="19" r="2"/></svg>';

    function ic(svg) { return '<span class="ia-ic">' + svg + "</span>"; }

    function steps() {
        if (isIOS && inAppBrowser) {
            return ['Tap the <b>⋯</b> menu and choose <b>Open in Safari</b> (or <b>Open in browser</b>)',
                'In Safari, tap ' + ic(SHARE_SVG) + ' <b>Share</b>',
                'Tap ' + ic(ADD_SVG) + ' <b>Add to Home Screen</b>, then <b>Add</b>'];
        }
        if (isIOS) {
            return ['Tap ' + ic(SHARE_SVG) + ' <b>Share</b> ' + (iosChrome ? "at the top right, next to the address" : "in the bar at the bottom of Safari"),
                'Scroll down and tap ' + ic(ADD_SVG) + ' <b>Add to Home Screen</b>',
                'Tap <b>Add</b> at the top right'];
        }
        if (isAndroid && inAppBrowser) {
            return ['Tap the menu ' + ic(DOTS_SVG) + ' and choose <b>Open in Chrome</b> (or <b>Open in browser</b>)',
                'In Chrome, tap the menu ' + ic(DOTS_SVG) + ' (top right)',
                'Tap <b>Install app</b> or <b>Add to Home screen</b>, then <b>Install</b>'];
        }
        return ['Open the browser menu ' + ic(DOTS_SVG) + ' (top right)',
            'Tap <b>Install app</b> or <b>Add to Home screen</b>',
            'Tap <b>Install</b> / <b>Add</b> to confirm'];
    }

    var back = null;
    function closeSheet() { if (back) { back.remove(); back = null; } }

    function showSheet() {
        css();
        closeSheet();
        back = document.createElement("div");
        back.className = "ia-back";
        back.innerHTML =
            '<div class="ia-sheet" role="dialog" aria-modal="true" aria-label="Add Aliyah Lounge to your home screen">' +
            '<div class="ia-head"><img src="/icons/icon-192.png" alt="" /><div><b>Add Aliyah Lounge to your home screen</b>' +
            "<small>It opens full screen, like an app.</small></div></div>" +
            "<ol>" + steps().map(function (s, i) { return '<li><span class="ia-n">' + (i + 1) + "</span><span>" + s + "</span></li>"; }).join("") + "</ol>" +
            (isIOS ? "" : '<div class="ia-note">Already installed? Open Aliyah Lounge from your home screen.</div>') +
            '<button type="button" class="ia-ok">Got it</button></div>';
        back.addEventListener("click", function (e) {
            if (e.target === back || e.target.classList.contains("ia-ok")) closeSheet();
        });
        document.body.appendChild(back);
    }

    function toast(text) {
        css();
        var t = document.createElement("div");
        t.className = "ia-toast";
        t.textContent = text;
        document.body.appendChild(t);
        setTimeout(function () { t.remove(); }, 3500);
    }

    function install() {
        if (deferred && !isIOS) {
            var e = deferred;
            deferred = null;           // a prompt can only be used once
            e.prompt();
            (e.userChoice || Promise.resolve({})).then(function (c) {
                if (c && c.outcome === "dismissed") store(false, String(Date.now()));
                render();
            });
            return;
        }
        showSheet();
    }

    function render() {
        var done = installed();
        document.querySelectorAll('[data-install="row"]').forEach(function (el) {
            el.hidden = done;
            if (!el.dataset.iaBound) {
                el.dataset.iaBound = "1";
                el.addEventListener("click", function (e) { e.preventDefault(); install(); });
            }
        });

        // Phones always get the card (Android: Chrome's prompt when it's ready, else the menu steps);
        // computers only when the browser itself offers installing.
        var offer = !done && !dismissedRecently() && (deferred || isIOS || isAndroid);
        document.querySelectorAll('[data-install="banner"]').forEach(function (el) {
            if (!offer) { el.innerHTML = ""; el.hidden = true; return; }
            if (el.firstChild) { el.hidden = false; return; }
            css();
            el.hidden = false;
            el.innerHTML =
                '<div class="ia-wrap"><div class="ia-banner">' +
                '<img src="/icons/icon-192.png" alt="" />' +
                '<div class="ia-txt"><b>Get the Aliyah Lounge app</b><small>Add it to your home screen for one-tap access</small></div>' +
                '<button type="button" class="ia-go">' + (isIOS ? "Add" : "Install") + "</button>" +
                '<button type="button" class="ia-x" aria-label="Not now">&times;</button>' +
                "</div></div>";
            el.querySelector(".ia-go").addEventListener("click", install);
            el.querySelector(".ia-x").addEventListener("click", function () {
                store(false, String(Date.now()));
                el.innerHTML = "";
                el.hidden = true;
            });
        });
    }

    window.InstallApp = { install: install, isInstalled: installed, isAndroid: isAndroid, isIOS: isIOS };

    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", render);
    else render();
})();
