// Reply and edit for chat bubbles, shared by the user chat and the admin chat.
//  - quote(): the little "replied to" quote above a reply (tap it to jump to the original)
//  - edited(): the "Edited 3:15 PM" line under an edited message
//  - attach(): hover buttons on a computer; press and hold on a phone opens a menu
//  - composerBar(): the "Replying to … / Editing message" bar above the message box
window.ChatActions = (function () {
    "use strict";
    const canHover = window.matchMedia("(hover: hover)").matches;

    function el(tag, cls, text) {
        const e = document.createElement(tag);
        if (cls) e.className = cls;
        if (text != null) e.textContent = text;
        return e;
    }

    function timeText(iso) {
        const d = new Date(iso), now = new Date();
        const t = d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
        if (d.toDateString() === now.toDateString()) return t;
        const y = new Date(now); y.setDate(now.getDate() - 1);
        if (d.toDateString() === y.toDateString()) return "yesterday " + t;
        return d.toLocaleDateString([], { month: "short", day: "numeric", year: d.getFullYear() === now.getFullYear() ? undefined : "numeric" }) + ", " + t;
    }

    function snippet(r) { return r && r.message ? r.message : (r && r.isPhoto ? "📷 Photo" : "Message"); }

    function quote(r, label) {
        const wrap = el("div", "rq-wrap");
        const top = el("div", "rq-label");
        top.innerHTML = '<i class="fas fa-reply"></i>';
        top.append(" " + label);
        const q = el("div", "rq", snippet(r));
        q.dataset.replyId = r.id;
        q.title = "Show the original message";
        q.addEventListener("click", e => { e.stopPropagation(); jumpTo(wrap.closest(".messages"), r.id); });
        wrap.append(top, q);
        return wrap;
    }

    // Scroll to a message and flash it (if it's loaded)
    function jumpTo(container, id) {
        const row = container && container.querySelector('.row[data-id="' + id + '"]');
        if (!row) return false;
        row.scrollIntoView({ block: "center", behavior: "smooth" });
        row.classList.remove("ca-flash");
        void row.offsetWidth;
        row.classList.add("ca-flash");
        setTimeout(() => row.classList.remove("ca-flash"), 1600);
        return true;
    }

    function edited(iso, onClick) {
        const e = el(onClick ? "button" : "div", "edited" + (onClick ? " link" : ""), "Edited " + timeText(iso));
        e.dataset.utc = iso;
        if (onClick) {
            e.type = "button";
            e.title = "See what it said before";
            e.addEventListener("click", ev => { ev.stopPropagation(); onClick(); });
        }
        return e;
    }

    function setEdited(row, iso, onClick) {
        const old = row.querySelector(".edited");
        const fresh = edited(iso, onClick);
        if (old) old.replaceWith(fresh); else row.querySelector(".stack").appendChild(fresh);
    }

    // Quotes of this message in other people's replies follow the edit
    function updateQuotes(container, id, text) {
        container.querySelectorAll('.rq[data-reply-id="' + id + '"]').forEach(q => { q.textContent = text || "Message"; });
    }

    async function copy(text) {
        try { await navigator.clipboard.writeText(text); return true; }
        catch (_) {
            const t = el("textarea"); t.value = text; t.style.position = "fixed"; t.style.opacity = "0";
            document.body.appendChild(t); t.select();
            let ok = false; try { ok = document.execCommand("copy"); } catch (__) { }
            t.remove(); return ok;
        }
    }

    // ── Download a photo (button in the photo viewer) ───────────────────────
    // iPhone/iPad: the share sheet, whose "Save Image" puts it in Photos (a plain download
    // would only land in the Files app). Everywhere else: a normal file download.
    const isIos = /iPhone|iPad|iPod/.test(navigator.userAgent) ||
        (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    function photoName(src, type) {
        const n = new Date(), p = v => String(v).padStart(2, "0");
        const m = /\.(jpe?g|png|gif|webp)(?:\?|$)/i.exec(src);
        const ext = m ? m[1].toLowerCase().replace("jpeg", "jpg") : ((type || "").split("/")[1] || "jpg").replace("jpeg", "jpg");
        return "aliyah-lounge-photo-" + n.getFullYear() + p(n.getMonth() + 1) + p(n.getDate()) + "-" + p(n.getHours()) + p(n.getMinutes()) + "." + ext;
    }
    async function downloadImage(src) {
        if (!src) return false;
        let blob = null;
        try {
            const r = await fetch(src, { cache: "force-cache" });
            if (r.ok) blob = await r.blob();
        } catch (_) { }

        if (blob && isIos && navigator.canShare) {
            const file = new File([blob], photoName(src, blob.type), { type: blob.type || "image/jpeg" });
            if (navigator.canShare({ files: [file] })) {
                try { await navigator.share({ files: [file] }); return true; }
                catch (e) { if (e && e.name === "AbortError") return false; }   // closed the share sheet
            }
        }

        const a = document.createElement("a");
        const url = blob ? URL.createObjectURL(blob) : src;
        a.href = url;
        a.download = photoName(src, blob && blob.type);
        a.rel = "noopener";
        document.body.appendChild(a);
        a.click();
        a.remove();
        if (blob) setTimeout(() => URL.revokeObjectURL(url), 10000);
        return true;
    }

    // ── Press-and-hold menu (phones) ───────────────────────────────────────
    let menuBg = null;
    function closeMenu() { if (menuBg) menuBg.classList.remove("open"); }
    function openMenu(actions, preview) {
        if (!menuBg) {
            menuBg = el("div", "ca-menu-bg");
            menuBg.addEventListener("click", e => { if (e.target === menuBg) closeMenu(); });
            document.body.appendChild(menuBg);
            document.addEventListener("keydown", e => { if (e.key === "Escape") closeMenu(); });
        }
        menuBg.innerHTML = "";
        const menu = el("div", "ca-menu");
        if (preview) menu.appendChild(el("div", "ca-preview", preview));
        actions.forEach(a => {
            const b = el("button");
            b.type = "button";
            b.innerHTML = '<i class="fas ' + a.icon + '"></i>';
            b.append(a.label);
            b.addEventListener("click", () => { closeMenu(); a.run(); });
            menu.appendChild(b);
        });
        const cancel = el("button", "ca-cancel", "Cancel");
        cancel.type = "button";
        cancel.addEventListener("click", closeMenu);
        menu.appendChild(cancel);
        menuBg.appendChild(menu);
        menuBg.classList.add("open");
        if (navigator.vibrate) { try { navigator.vibrate(15); } catch (_) { } }
    }

    // ── Tap a message to see when it was sent ─────────────────────────────
    function sentText(d) {
        const now = new Date(), t = d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
        if (d.toDateString() === now.toDateString()) return "Today " + t;
        const y = new Date(now); y.setDate(now.getDate() - 1);
        if (d.toDateString() === y.toDateString()) return "Yesterday " + t;
        if (now - d < 6 * 864e5) return d.toLocaleDateString([], { weekday: "long" }) + " " + t;
        return d.toLocaleDateString([], { weekday: "short", month: "short", day: "numeric", year: d.getFullYear() === now.getFullYear() ? undefined : "numeric" }) + ", " + t;
    }
    function toggleTime(row) {
        const stack = row.querySelector(".stack");
        const open = stack.querySelector(".msg-time");
        const container = row.closest(".messages") || document;
        container.querySelectorAll(".msg-time").forEach(e => e.remove());   // one at a time
        if (open || !row.dataset.t) return;
        const line = el("div", "msg-time", (row.dataset.mine === "1" ? "Sent " : "") + sentText(new Date(Number(row.dataset.t))));
        stack.appendChild(line);
        if (line.getBoundingClientRect().bottom > window.innerHeight - 80) line.scrollIntoView({ block: "nearest", behavior: "smooth" });
    }

    // getActions() is asked each time, so it reflects the row's current state
    // (e.g. a message that just got its id from the server). Items: { icon, label, run, touchOnly }
    function attach(row, getActions, getPreview) {
        const stack = row.querySelector(".stack");
        if (!stack) return;

        // Tap/click a message (not a link, photo, quote or "Edited") to show its time
        let heldMenu = false;
        stack.addEventListener("click", e => {
            if (heldMenu) { heldMenu = false; return; }   // that tap opened the press-and-hold menu
            if (e.target.closest("a, img, .rq, .edited, button")) return;
            if (window.getSelection && String(window.getSelection()).length) return;   // selecting text
            toggleTime(row);
        });

        if (canHover) {
            const bar = el("div", "msg-acts");
            row.appendChild(bar);
            row.addEventListener("mouseenter", () => {
                bar.innerHTML = "";
                getActions().filter(a => !a.touchOnly).forEach(a => {
                    const b = el("button", "msg-act");
                    b.type = "button";
                    b.title = a.label;
                    b.setAttribute("aria-label", a.label);
                    b.innerHTML = '<i class="fas ' + a.icon + '"></i>';
                    b.addEventListener("click", e => { e.stopPropagation(); a.run(); });
                    bar.appendChild(b);
                });
            });
            return;
        }

        let timer = null, sx = 0, sy = 0;
        const cancel = () => { if (timer) { clearTimeout(timer); timer = null; } };
        stack.addEventListener("touchstart", e => {
            if (e.target.closest(".rq, .edited, a, .ph-dl")) return;
            const t = e.touches[0]; sx = t.clientX; sy = t.clientY;
            cancel();
            timer = setTimeout(() => {
                timer = null;
                heldMenu = true;
                setTimeout(() => { heldMenu = false; }, 800);
                const actions = getActions();
                if (actions.length) openMenu(actions, getPreview ? getPreview() : "");
            }, 450);
        }, { passive: true });
        stack.addEventListener("touchmove", e => {
            const t = e.touches[0];
            if (Math.abs(t.clientX - sx) > 10 || Math.abs(t.clientY - sy) > 10) cancel();
        }, { passive: true });
        stack.addEventListener("touchend", cancel);
        stack.addEventListener("touchcancel", cancel);
        stack.addEventListener("contextmenu", e => e.preventDefault());   // no browser menu on long press
    }

    // ── Bar above the message box ────────────────────────────────────────────
    function composerBar(before) {
        const bar = el("div", "ca-bar");
        bar.style.display = "none";
        before.parentNode.insertBefore(bar, before);
        let onClose = null;
        return {
            show(icon, title, text, close) {
                bar.innerHTML = "";
                const lead = el("i", "fas " + icon + " lead");
                const t = el("div", "t");
                t.append(el("b", null, title), el("span", null, text || ""));
                const x = el("button");
                x.type = "button";
                x.setAttribute("aria-label", "Cancel");
                x.title = "Cancel";
                x.innerHTML = '<i class="fas fa-times"></i>';
                x.addEventListener("mousedown", e => e.preventDefault());   // keep the keyboard up
                x.addEventListener("click", () => { const f = onClose; onClose = null; bar.style.display = "none"; if (f) f(); });
                bar.append(lead, t, x);
                onClose = close;
                bar.style.display = "";
            },
            hide() { onClose = null; bar.style.display = "none"; },
            get open() { return bar.style.display !== "none"; }
        };
    }

    // Small download button on a photo bubble in the chat itself (no need to open the photo first)
    function addPhotoDownload(bubble, src) {
        if (!bubble || !src || bubble.querySelector(".ph-dl")) return;
        const b = el("button", "ph-dl");
        b.type = "button";
        b.title = isIos ? "Save photo" : "Download photo";
        b.setAttribute("aria-label", b.title);
        b.innerHTML = '<i class="fas fa-download"></i>';
        b.addEventListener("click", async e => {
            e.stopPropagation();   // don't open the photo viewer or show the time
            if (b.disabled) return;
            b.disabled = true;
            b.innerHTML = '<i class="fas fa-spinner fa-spin"></i>';
            const ok = await downloadImage(src);
            b.innerHTML = ok ? '<i class="fas fa-check"></i>' : '<i class="fas fa-download"></i>';
            setTimeout(() => { b.innerHTML = '<i class="fas fa-download"></i>'; b.disabled = false; }, ok ? 1500 : 0);
        });
        bubble.appendChild(b);
    }

    // Adds the download button to a photo viewer (top right; the × stays top left)
    function addDownloadButton(viewer) {
        if (!viewer || viewer.querySelector(".lb-download")) return;
        const b = el("button", "lb-download");
        b.type = "button";
        b.title = isIos ? "Save photo" : "Download photo";
        b.setAttribute("aria-label", b.title);
        b.innerHTML = '<i class="fas fa-download"></i>';
        b.addEventListener("click", async e => {
            e.stopPropagation();   // tapping the viewer elsewhere closes it; this button doesn't
            const img = viewer.querySelector("img");
            if (!img || !img.src || b.disabled) return;
            b.disabled = true;
            b.innerHTML = '<i class="fas fa-spinner fa-spin"></i>';
            const ok = await downloadImage(img.getAttribute("src"));
            b.innerHTML = ok ? '<i class="fas fa-check"></i>' : '<i class="fas fa-download"></i>';
            setTimeout(() => { b.innerHTML = '<i class="fas fa-download"></i>'; b.disabled = false; }, ok ? 1500 : 0);
        });
        viewer.appendChild(b);
    }

    return { quote, jumpTo, edited, setEdited, updateQuotes, attach, composerBar, copy, timeText, snippet, canHover, downloadImage, addDownloadButton, addPhotoDownload };
})();
