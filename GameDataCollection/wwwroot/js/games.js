// Mini games: shared helpers (balance pill, posting to the server, toasts, confetti, live balance)
(function () {
    "use strict";

    var shown = 0;          // what the pill shows right now
    var pending = null;     // a balance that arrived while a result was still animating
    var holding = false;
    var countTimer = null;

    function pills() { return document.querySelectorAll("[data-balance]"); }

    function render(n) {
        var text = Number(n).toLocaleString();
        pills().forEach(function (p) {
            var num = p.querySelector(".num");
            if (num) num.textContent = text;
        });
    }

    var Games = {
        get balance() { return shown; },

        /** Show a new balance; counts up/down and flashes green or red. force = show it even while held. */
        setBalance: function (n, force) {
            n = Number(n);
            if (isNaN(n)) return;
            if (holding && !force) { pending = n; return; }
            if (force) pending = null;
            var from = shown, to = n;
            shown = n;
            document.dispatchEvent(new CustomEvent("games:balance", { detail: n }));
            if (from === to) { render(to); return; }
            pills().forEach(function (p) {
                p.classList.remove("bump", "up", "down");
                void p.offsetWidth;
                p.classList.add("bump", to > from ? "up" : "down");
                setTimeout(function () { p.classList.remove("up", "down"); }, 1200);
            });
            clearInterval(countTimer);
            var start = performance.now(), dur = 600;
            countTimer = setInterval(function () {
                var t = Math.min(1, (performance.now() - start) / dur);
                render(Math.round(from + (to - from) * (1 - Math.pow(1 - t, 3))));
                if (t >= 1) clearInterval(countTimer);
            }, 30);
        },

        /** While true, balance updates wait (so a win isn't spoiled before the reveal). */
        hold: function (on) {
            holding = on;
            if (!on && pending !== null) { var p = pending; pending = null; Games.setBalance(p); }
        },

        post: function (url, body) {
            var tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
            return fetch(url, {
                method: "POST",
                credentials: "same-origin",
                headers: { "Content-Type": "application/json", "RequestVerificationToken": tokenEl ? tokenEl.value : "" },
                body: JSON.stringify(body || {})
            }).then(function (r) {
                return r.json().catch(function () { return null; }).then(function (data) {
                    if (r.status === 401) { location.href = "/Account/Login"; throw new Error("Please log in again."); }
                    if (!r.ok) throw new Error((data && data.error) || "Something went wrong. Please try again.");
                    return data;
                });
            }, function () { throw new Error("No connection. Check your internet and try again."); });
        },

        refresh: function () {
            return fetch("/Games/Balance", { credentials: "same-origin", cache: "no-store" })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (d) { if (d) Games.setBalance(d.balance); })
                .catch(function () { });
        },

        toast: function (text, isError) {
            var el = document.getElementById("g-toast");
            if (!el) { el = document.createElement("div"); el.id = "g-toast"; el.className = "g-toast"; document.body.appendChild(el); }
            el.textContent = text;
            el.classList.toggle("error", !!isError);
            el.classList.add("show");
            clearTimeout(el._t);
            el._t = setTimeout(function () { el.classList.remove("show"); }, 2600);
        },

        confetti: function (count) {
            var box = document.createElement("div");
            box.className = "g-confetti";
            var colors = ["#ffd54a", "#ff9f1c", "#2ee08a", "#4da3ff", "#ff5470", "#a46bff"];
            for (var i = 0; i < (count || 70); i++) {
                var b = document.createElement("i");
                b.style.left = Math.random() * 100 + "%";
                b.style.background = colors[i % colors.length];
                b.style.setProperty("--dx", (Math.random() * 160 - 80) + "px");
                b.style.setProperty("--rot", (Math.random() * 720 - 360) + "deg");
                b.style.animationDuration = (1.4 + Math.random() * 1.4) + "s";
                b.style.animationDelay = (Math.random() * .3) + "s";
                box.appendChild(b);
            }
            document.body.appendChild(box);
            setTimeout(function () { box.remove(); }, 3400);
        },

        /** Short tap feedback on phones that support it. */
        buzz: function (ms) { try { if (navigator.vibrate) navigator.vibrate(ms || 15); } catch (e) { } },

        fmt: function (n) { return Number(n).toLocaleString(); }
    };
    window.Games = Games;

    // Starting balance comes from the page
    var first = document.querySelector("[data-balance]");
    if (first) { shown = Number(first.getAttribute("data-balance")) || 0; render(shown); }

    // Live updates: an admin grant, a wheel prize, a buy in another tab
    function listen() {
        if (!window.signalR) return;
        var conn = new signalR.HubConnectionBuilder().withUrl("/chatHub").withAutomaticReconnect().build();
        conn.on("PointsUpdated", function (balance) { Games.setBalance(balance); });
        conn.onreconnected(Games.refresh);
        conn.start().catch(function () { });
    }
    window.addEventListener("load", listen);
    document.addEventListener("visibilitychange", function () { if (document.visibilityState === "visible") Games.refresh(); });
})();
