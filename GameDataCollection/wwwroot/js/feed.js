// Users' Home tab (posts & offers from the admin) and Notifications tab.
// Post text is only ever set as text (ChatLinks makes links clickable), never as HTML.
(function () {
    function ago(iso) {
        var d = new Date(iso);
        if (isNaN(d)) return "";
        var s = Math.max(0, (Date.now() - d.getTime()) / 1000);
        if (s < 60) return "Just now";
        if (s < 3600) return Math.floor(s / 60) + "m ago";
        if (s < 86400) return Math.floor(s / 3600) + "h ago";
        if (s < 7 * 86400) {
            var days = Math.floor(s / 86400);
            return days === 1 ? "Yesterday" : days + " days ago";
        }
        return d.toLocaleDateString([], { month: "short", day: "numeric", year: d.getFullYear() !== new Date().getFullYear() ? "numeric" : undefined });
    }

    function stampTimes(root) {
        (root || document).querySelectorAll(".ago[data-utc]").forEach(function (el) {
            el.textContent = ago(el.dataset.utc);
            var d = new Date(el.dataset.utc);
            if (!isNaN(d)) el.title = d.toLocaleString();
        });
    }

    function linkify(root) {
        if (!window.ChatLinks) return;
        (root || document).querySelectorAll(".linkify").forEach(function (el) {
            ChatLinks.setLinkedText(el, el.textContent);
            el.classList.remove("linkify");
        });
    }

    function el(tag, cls, text) {
        var e = document.createElement(tag);
        if (cls) e.className = cls;
        if (text != null) e.textContent = text;
        return e;
    }

    // Same markup as Views/Feed/Index.cshtml
    function renderPost(p) {
        var a = el("article", "post" + (p.kind === "Offer" ? " offer" : ""));
        a.id = "post-" + p.id;

        var head = el("div", "post-head");
        var av = head.appendChild(el("div", "avatar"));
        var logo = av.appendChild(el("img"));
        logo.src = "/icons/logo-256.png";
        logo.alt = "Aliyah Lounge";
        logo.style.cssText = "width:100%;height:100%;object-fit:cover;border-radius:inherit;display:block";
        var who = el("div", "who");
        who.appendChild(el("b", null, "Aliyah Lounge"));
        var small = el("small");
        var t = el("span", "ago");
        t.dataset.utc = p.createdAtUtc;
        small.appendChild(t);
        who.appendChild(small);
        head.appendChild(who);
        if (p.kind === "Offer") {
            var tag = el("span", "tag");
            tag.appendChild(el("i", "fas fa-gift"));
            tag.appendChild(document.createTextNode(" Offer"));
            head.appendChild(tag);
        }
        a.appendChild(head);

        if (p.title) a.appendChild(el("h2", "post-title", p.title));
        if (p.body) a.appendChild(el("div", "post-body linkify", p.body));
        if (p.imagePath) {
            var link = el("a", "post-img");
            link.href = p.imagePath; link.target = "_blank"; link.rel = "noopener";
            var img = el("img"); img.src = p.imagePath; img.alt = ""; img.loading = "lazy";
            link.appendChild(img);
            a.appendChild(link);
        }
        return a;
    }

    function flashHash() {
        var id = (location.hash || "").slice(1);
        if (!/^post-\d+$/.test(id)) return;
        var target = document.getElementById(id);
        if (!target) return;
        target.scrollIntoView({ block: "start" });
        target.classList.add("flash");
        setTimeout(function () { target.classList.remove("flash"); }, 2200);
    }

    function initHome() {
        stampTimes();
        linkify();
        flashHash();
        window.addEventListener("hashchange", flashHash);

        var older = document.getElementById("older");
        if (older) older.addEventListener("click", function () {
            if (!older.dataset.before) return;
            older.disabled = true;
            older.textContent = "Loading…";
            fetch("/Feed/Older?beforeId=" + encodeURIComponent(older.dataset.before), { credentials: "same-origin", cache: "no-store" })
                .then(function (r) { if (!r.ok) throw new Error(); return r.json(); })
                .then(function (data) {
                    var frag = document.createDocumentFragment();
                    data.posts.forEach(function (p) { frag.appendChild(renderPost(p)); });
                    older.parentNode.insertBefore(frag, older);
                    stampTimes(older.parentNode);
                    linkify(older.parentNode);
                    if (data.posts.length) older.dataset.before = data.posts[data.posts.length - 1].id;
                    older.hidden = !data.hasMore || !data.posts.length;
                })
                .catch(function () { })
                .then(function () { older.disabled = false; older.textContent = "Show older posts"; });
        });

        // The tab bar hears about new offers/posts; offer a refresh instead of jumping the page
        var pill = document.getElementById("new-pill");
        document.addEventListener("ag:notification", function () { if (pill) pill.hidden = false; });
        document.addEventListener("ag:post", function () { if (pill) pill.hidden = false; });
        if (pill) pill.addEventListener("click", function () { location.reload(); });

        setInterval(function () { stampTimes(); }, 60000);
    }

    function initNotifications() {
        stampTimes();
        // Opening this page marked everything as seen; a new one arriving now just reloads the list
        document.addEventListener("ag:notification", function () { location.reload(); });
        setInterval(function () { stampTimes(); }, 60000);
    }

    window.Feed = { initHome: initHome, initNotifications: initNotifications };
})();
