// Chat messages: web links (https://…, http://…, www.…) become clickable and open in a new tab.
// Builds text nodes and <a> elements only (never innerHTML), so a message can't inject HTML.
(function () {
    var linkRe = /\b(?:https?:\/\/|www\.)[^\s<>"']+/gi;
    var trailingPunct = /[.,!?;:)\]}'"]+$/;

    function setLinkedText(el, text) {
        el.textContent = "";
        text = text || "";
        var last = 0, m;
        linkRe.lastIndex = 0;
        while ((m = linkRe.exec(text)) !== null) {
            var url = m[0];
            var trail = url.match(trailingPunct);          // "see https://x.com." keeps the "." outside
            if (trail) url = url.slice(0, url.length - trail[0].length);
            if (/^(https?:\/\/|www\.)$/i.test(url)) continue; // nothing left after the prefix

            if (m.index > last) el.appendChild(document.createTextNode(text.slice(last, m.index)));
            var a = document.createElement("a");
            a.href = /^www\./i.test(url) ? "https://" + url : url;
            a.target = "_blank";
            a.rel = "noopener noreferrer nofollow";
            a.textContent = url;
            el.appendChild(a);
            last = m.index + url.length;
            linkRe.lastIndex = last;
        }
        if (last < text.length) el.appendChild(document.createTextNode(text.slice(last)));
    }

    window.ChatLinks = { setLinkedText: setLinkedText };
})();
