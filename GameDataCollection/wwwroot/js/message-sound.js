// A short two-note "new message" chime, made with Web Audio, so there is no sound file to load.
// Usage: MessageSound.play() when a message arrives from the other side.
// Browsers only allow sound after the person has tapped, clicked or typed on the page once,
// so the first interaction unlocks it; before that, play() stays silent.
(function () {
    if (window.MessageSound) return;

    var ctx = null, lastAt = 0;

    function audio() {
        if (!ctx) {
            var AC = window.AudioContext || window.webkitAudioContext;
            if (!AC) return null;
            ctx = new AC();
        }
        if (ctx.state === 'suspended') ctx.resume();
        return ctx;
    }

    function unlock() { audio(); }
    ['pointerdown', 'touchstart', 'keydown'].forEach(function (type) {
        window.addEventListener(type, unlock, { once: true, passive: true, capture: true });
    });

    function note(c, freq, t, dur, vol) {
        var o = c.createOscillator(), o2 = c.createOscillator(), g = c.createGain();
        o.type = 'sine'; o.frequency.value = freq;
        o2.type = 'triangle'; o2.frequency.value = freq * 2;     // a little shimmer on top
        var g2 = c.createGain(); g2.gain.value = 0.15;
        g.gain.setValueAtTime(0.0001, t);
        g.gain.exponentialRampToValueAtTime(vol, t + 0.012);
        g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
        o.connect(g); o2.connect(g2); g2.connect(g); g.connect(c.destination);
        o.start(t); o2.start(t); o.stop(t + dur + 0.02); o2.stop(t + dur + 0.02);
    }

    window.MessageSound = {
        play: function () {
            var c = audio();
            if (!c || c.state !== 'running') return;    // not unlocked yet
            var now = c.currentTime;
            if (now - lastAt < 1) return;                // a burst of messages chimes once
            lastAt = now;
            note(c, 880, now, 0.22, 0.2);                // A5
            note(c, 1318.5, now + 0.1, 0.32, 0.17);      // E6
        }
    };
})();
