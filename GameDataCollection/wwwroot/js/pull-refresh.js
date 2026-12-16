// Pull down to refresh, for phones. An app added to the home screen has no refresh button and no
// browser pull-to-refresh, so this adds one: pull down on the header (any time), or on a list that is
// scrolled to the very top, then let go. The page reloads, which also reconnects a dropped chat.
//   PullRefresh.attach(element)                  - list: only when scrolled to the top
//   PullRefresh.attach(element, { always: true }) - header: whenever it's pulled
(function () {
    var START = 8;          // px of finger movement before it counts as a pull (taps stay taps)
    var TRIGGER = 64;       // indicator distance at which letting go refreshes
    var MAX = 110;          // furthest the indicator travels
    var ind, text, busy = false;

    function ensureIndicator() {
        if (ind) return;
        var css = document.createElement("style");
        css.textContent =
            ".ptr{position:fixed;left:50%;top:0;z-index:70;display:flex;align-items:center;gap:8px;" +
            "padding:9px 15px;border-radius:20px;background:#fff;color:#050505;" +
            "font:600 13px/1 -apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;" +
            "box-shadow:0 2px 12px rgba(0,0,0,.18);transform:translate(-50%,-60px);opacity:0;pointer-events:none}" +
            ".ptr.anim{transition:transform .2s,opacity .2s}" +
            ".ptr i{color:#0084ff;font-size:14px;transition:transform .15s}" +
            ".ptr.ready i{transform:rotate(180deg)}";
        document.head.appendChild(css);

        ind = document.createElement("div");
        ind.className = "ptr";
        ind.setAttribute("role", "status");
        ind.innerHTML = '<i class="fas fa-arrow-down"></i><span></span>';
        text = ind.querySelector("span");
        document.body.appendChild(ind);
    }

    function draw(dist) {
        ensureIndicator();
        var ready = dist >= TRIGGER;
        ind.classList.remove("anim");
        ind.classList.toggle("ready", ready);
        ind.style.transform = "translate(-50%," + (dist - 44) + "px)";
        ind.style.opacity = Math.min(1, dist / 40);
        text.textContent = ready ? "Release to refresh" : "Pull to refresh";
    }

    function hide() {
        if (!ind) return;
        ind.classList.add("anim");
        ind.classList.remove("ready");
        ind.style.transform = "translate(-50%,-60px)";
        ind.style.opacity = 0;
    }

    function refresh() {
        busy = true;
        ensureIndicator();
        ind.classList.add("anim");
        ind.classList.remove("ready");
        ind.style.transform = "translate(-50%,16px)";
        ind.style.opacity = 1;
        ind.querySelector("i").className = "fas fa-sync-alt fa-spin";
        text.textContent = "Refreshing…";
        setTimeout(function () { location.reload(); }, 120);
    }

    function attach(el, opts) {
        if (!el) return;
        opts = opts || {};
        var atTop = function () { return opts.always || el.scrollTop <= 0; };
        var tracking = false, pulling = false, startX = 0, startY = 0, dist = 0;

        el.style.overscrollBehaviorY = "contain";   // no double refresh from the browser's own pull-to-refresh

        el.addEventListener("touchstart", function (e) {
            tracking = !busy && e.touches.length === 1 && atTop();
            pulling = false;
            dist = 0;
            if (tracking) { startX = e.touches[0].clientX; startY = e.touches[0].clientY; }
        }, { passive: true });

        el.addEventListener("touchmove", function (e) {
            if (!tracking) return;
            var dx = e.touches[0].clientX - startX, dy = e.touches[0].clientY - startY;
            if (!pulling) {
                if (dy > START && dy > Math.abs(dx) && atTop()) pulling = true;
                else if (dy < -4 || Math.abs(dx) > START) { tracking = false; return; }
                else return;
            }
            if (e.cancelable) e.preventDefault();   // the page itself shouldn't move while pulling
            dist = Math.min(MAX, Math.max(0, (dy - START) * 0.55));
            draw(dist);
        }, { passive: false });

        function end() {
            if (pulling) { if (dist >= TRIGGER) refresh(); else hide(); }
            tracking = pulling = false;
        }
        el.addEventListener("touchend", end);
        el.addEventListener("touchcancel", function () { if (pulling) hide(); tracking = pulling = false; });
    }

    window.PullRefresh = { attach: attach };
})();
