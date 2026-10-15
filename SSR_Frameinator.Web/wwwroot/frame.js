/*
 * Frame rotation, overlay (photo info, clock, calendar), zoom/pan, blurred background and controls.
 *
 * Must run on Safari 12 (iPad Air 1, iOS 12.5.7), so this is written as ES5 on purpose:
 * no let/const, arrow functions, ?., ??, fetch, classes or template literals.
 *
 * Controls: the left third = previous, right third = next, middle = pause/resume (tap or click;
 * with a mouse, hovering a third shows its button). On a computer: Left/Right arrows and Space.
 */
(function () {
    var root = document.getElementById('frame');
    if (!root) { return; }

    var interval = parseInt(root.getAttribute('data-interval'), 10) || 30;
    var version = root.getAttribute('data-version') || '';
    var motion = root.classList.contains('motion');

    // Each .frame-slide holds a blurred background copy (.frame-bg) and the photo inside .frame-motion.
    // The slide fades, .frame-motion zooms/pans, and the <img>s just fill their boxes (see app.css).
    var slides = root.querySelectorAll('.frame-slide');
    var movers = [slides[0].querySelector('.frame-motion'), slides[1].querySelector('.frame-motion')];
    var imgs = [slides[0].querySelector('.frame-img'), slides[1].querySelector('.frame-img')];
    var bgs = [slides[0].querySelector('.frame-bg'), slides[1].querySelector('.frame-bg')];
    var infoBox = document.getElementById('frame-info');
    var clockBox = document.getElementById('frame-clock');
    var calendarBox = document.getElementById('frame-calendar');
    var toast = document.getElementById('frame-toast');

    var fadeMs = 1500;          // matches the .frame-slide opacity transition in app.css
    var infoFadeMs = 400;       // matches .frame-info's transition
    var maxHistory = 50;        // how far "previous" can go back
    var maxFailures = 5;        // after this many failures in a row, reload the page
    var idleMs = 3000;          // hide the hover buttons and cursor after this long without mouse movement
    var calendarMs = 60000;     // re-lay out the calendar (finished events drop off; the server caches the feeds)
    // .kb-* keyframes in app.css: zoom in or out, panning in one direction.
    var motionVariants = ['in-left', 'in-right', 'in-up', 'in-down', 'out-left', 'out-right', 'out-up', 'out-down'];
    var infoFields = ['date', 'location', 'description'];

    var history = [];           // photos shown, oldest first: { src, info }
    var index = -1;             // which history entry is on screen
    var front = 0;              // which slide is currently visible
    var timer = null;
    var toastTimer = null;
    var idleTimer = null;
    var paused = false;
    var busy = false;           // a photo is loading; ignore taps until it's on screen
    var failures = 0;

    // ---- Timing -------------------------------------------------------------------------------

    function schedule() {
        clearTimeout(timer);
        timer = paused ? null : setTimeout(function () { next(false); }, interval * 1000);
    }

    function fail() {
        failures++;
        // Something is persistently wrong (server restarted, network blip...): start clean.
        if (failures >= maxFailures) {
            window.location.reload();
            return;
        }
        schedule();
    }

    // ---- Overlay: photo info ------------------------------------------------------------------

    function setInfo(info) {
        if (!infoBox) { return; }
        var any = false;
        for (var i = 0; i < infoFields.length; i++) {
            var line = infoBox.querySelector('.frame-info-' + infoFields[i]);
            var value = info && info[infoFields[i]] ? info[infoFields[i]] : '';
            line.textContent = value; // textContent, never innerHTML: captions are user text
            if (value) { any = true; }
        }
        if (any) { infoBox.classList.remove('empty'); } else { infoBox.classList.add('empty'); }
    }

    function swapInfo(info) {
        if (!infoBox) { return; }
        infoBox.classList.add('hiding');
        setTimeout(function () {
            setInfo(info);
            infoBox.classList.remove('hiding');
        }, infoFadeMs);
    }

    // ---- Overlay: clock -----------------------------------------------------------------------

    function updateClock() {
        if (!clockBox) { return; }
        // The tablet's own time zone and language; Intl options are supported back to Safari 10.
        var now = new Date();
        clockBox.querySelector('.frame-clock-time').textContent =
            now.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
        clockBox.querySelector('.frame-clock-date').textContent =
            now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
    }

    // ---- Overlay: calendar --------------------------------------------------------------------

    // The server lays the agenda out (it knows the calendars); it just needs the tablet's time zone.
    function calendarUrl() {
        var tz = '';
        try { tz = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch (e) { tz = ''; }
        return 'frame/calendar?tz=' + encodeURIComponent(tz) + '&off=' + new Date().getTimezoneOffset();
    }

    function el(tag, className, text) {
        var node = document.createElement(tag);
        node.className = className;
        if (text) { node.textContent = text; } // textContent, never innerHTML: event titles are user text
        return node;
    }

    // Same markup as FrameWidgets.razor renders for the setup preview.
    function renderCalendar(agenda) {
        while (calendarBox.firstChild) { calendarBox.removeChild(calendarBox.firstChild); }
        var days = agenda && agenda.days ? agenda.days : [];
        for (var d = 0; d < days.length; d++) {
            var day = el('div', 'cal-day');
            day.appendChild(el('div', 'cal-day-label', days[d].label));
            for (var i = 0; i < days[d].items.length; i++) {
                var item = days[d].items[i];
                var row = el('div', 'cal-item');
                var line = el('div', 'cal-line');
                if (item.color) {
                    var dot = el('span', 'cal-dot');
                    dot.style.backgroundColor = item.color;
                    line.appendChild(dot);
                }
                if (item.time) { line.appendChild(el('span', 'cal-time', item.time)); }
                line.appendChild(el('span', 'cal-title', item.title));
                row.appendChild(line);
                var meta = [];
                if (item.location) { meta.push(item.location); }
                if (item.calendar) { meta.push(item.calendar); }
                if (meta.length) { row.appendChild(el('div', 'cal-meta', meta.join(' · '))); }
                day.appendChild(row);
            }
            calendarBox.appendChild(day);
        }
        if (days.length) { calendarBox.classList.remove('empty'); } else { calendarBox.classList.add('empty'); }
    }

    function updateCalendar() {
        if (!calendarBox) { return; }
        var xhr = new XMLHttpRequest();
        xhr.open('GET', calendarUrl(), true);
        xhr.timeout = 30000;
        xhr.onreadystatechange = function () {
            if (xhr.readyState !== 4) { return; }
            if (xhr.status === 204) { renderCalendar(null); return; }
            if (xhr.status !== 200) { return; } // keep showing what we had
            var agenda = null;
            try { agenda = JSON.parse(xhr.responseText); } catch (e) { return; }
            renderCalendar(agenda);
        };
        xhr.send();
    }

    // ---- Zoom/pan (Ken Burns) -----------------------------------------------------------------

    function clearMotion(mover) {
        for (var i = 0; i < motionVariants.length; i++) { mover.classList.remove('kb-' + motionVariants[i]); }
        mover.classList.remove('leaving');
    }

    function startMotion(mover) {
        if (!motion) { return; }
        clearMotion(mover);
        void mover.offsetWidth; // force a reflow so the animation restarts on a reused element
        var duration = (interval + fadeMs / 1000) + 's'; // runs through the fade-in and the whole interval
        mover.style.webkitAnimationDuration = duration;
        mover.style.animationDuration = duration;
        mover.classList.add('kb-' + motionVariants[Math.floor(Math.random() * motionVariants.length)]);
    }

    function stopMotionAfterFade(mover) {
        // Freeze the outgoing photo where it is (no jump) so only one layer is moving during the crossfade,
        // then reset it for reuse once it's fully faded out.
        mover.classList.add('leaving');
        setTimeout(function () {
            if (!mover.parentNode.classList.contains('visible')) { clearMotion(mover); }
        }, fadeMs + 100);
    }

    // ---- Showing photos -----------------------------------------------------------------------

    function display(entry) {
        var back = 1 - front;
        var img = imgs[back];
        busy = true;

        function reveal() {
            startMotion(movers[back]);
            slides[back].classList.add('visible');
            slides[front].classList.remove('visible');
            stopMotionAfterFade(movers[front]);
            front = back;
            failures = 0;
            busy = false;
            removeStatus();
            swapInfo(entry.info);
            schedule();
        }

        img.onload = function () {
            img.onload = img.onerror = null;
            // Decode the new photo before the fade starts, so decoding a large JPEG doesn't stall the
            // animation mid-fade. img.decode() exists in Safari 11.1+; without it, just go.
            if (img.decode) {
                img.decode().then(reveal, reveal);
            } else {
                reveal();
            }
        };
        img.onerror = function () {
            img.onload = img.onerror = null;
            busy = false;
            fail();
        };

        // The blurred background is the same URL, so it comes from the browser cache: no extra download.
        if (bgs[back].getAttribute('src') !== entry.src) { bgs[back].src = entry.src; }

        // Setting the same src again doesn't fire onload in Safari, so handle an already-loaded image directly.
        if (img.getAttribute('src') === entry.src && img.complete && img.naturalWidth) {
            img.onload();
        } else {
            img.src = entry.src;
        }
    }

    function remember(entry) {
        history.push(entry);
        if (history.length > maxHistory) { history.shift(); }
        index = history.length - 1;
    }

    function fetchNext() {
        busy = true;
        var xhr = new XMLHttpRequest();
        xhr.open('GET', 'frame/next', true);
        xhr.timeout = 15000;
        xhr.onreadystatechange = function () {
            if (xhr.readyState !== 4) { return; }
            busy = false;

            var data = null;
            if (xhr.status === 200) {
                try { data = JSON.parse(xhr.responseText); } catch (e) { data = null; }
            }
            if (!data || !data.src) { fail(); return; }

            // Display settings were changed on the setup page: reload to pick them up.
            if (data.v && data.v !== version) {
                window.location.reload();
                return;
            }

            remember({ src: data.src, info: data.info || null });
            display(history[index]);
        };
        xhr.send();
    }

    function removeStatus() {
        var status = document.getElementById('frame-status');
        if (status) { status.parentNode.removeChild(status); }
    }

    // ---- Controls -----------------------------------------------------------------------------

    function showToast(kind) {
        if (!toast) { return; }
        clearTimeout(toastTimer);
        toast.className = 'frame-toast show-' + kind + ' visible';
        toastTimer = setTimeout(function () {
            toast.className = 'frame-toast show-' + kind;
        }, 700);
    }

    function next(manual) {
        if (busy) { return; }
        if (manual) { showToast('next'); }
        clearTimeout(timer);

        if (index < history.length - 1) {
            index++;                 // we'd gone back: step forward through what was already shown
            display(history[index]);
        } else {
            fetchNext();
        }
    }

    function previous() {
        if (busy) { return; }
        showToast('prev');
        if (index <= 0) { return; } // nothing earlier to go back to
        clearTimeout(timer);
        index--;
        display(history[index]);
    }

    function togglePause() {
        paused = !paused;
        if (paused) {
            root.classList.add('paused');   // also freezes the zoom/pan and swaps the hover button to play
            clearTimeout(timer);
        } else {
            root.classList.remove('paused');
            schedule();
        }
        showToast(paused ? 'pause' : 'play');
    }

    // Mouse users: show the hover buttons (and cursor) while the mouse moves, hide them when it rests.
    // (The buttons only appear on devices that can hover; on a tablet a tap just shows the toast.)
    function wake() {
        root.classList.remove('idle');
        clearTimeout(idleTimer);
        idleTimer = setTimeout(function () { root.classList.add('idle'); }, idleMs);
    }

    root.addEventListener('mousemove', wake, false);

    root.addEventListener('click', function (e) {
        // Let links (the "Set up" button) work normally.
        for (var el = e.target; el && el !== root; el = el.parentNode) {
            if (el.tagName === 'A') { return; }
        }
        if (!history.length) { return; } // nothing on screen yet

        var width = root.clientWidth || window.innerWidth;
        if (e.clientX < width / 3) {
            previous();
        } else if (e.clientX > (width * 2) / 3) {
            next(true);
        } else {
            togglePause();
        }
    }, false);

    document.addEventListener('keydown', function (e) {
        if (!history.length) { return; }
        if (e.keyCode === 37) {          // Left
            previous();
        } else if (e.keyCode === 39) {   // Right
            next(true);
        } else if (e.keyCode === 32) {   // Space
            e.preventDefault();
            togglePause();
        }
    }, false);

    // ---- Start --------------------------------------------------------------------------------

    updateClock();
    setInterval(updateClock, 5000);
    if (calendarBox) {
        updateCalendar();
        setInterval(updateCalendar, calendarMs);
    }

    var firstSrc = imgs[0].getAttribute('src');
    if (firstSrc) {
        // The first photo was rendered by the server; its info came along in data-info.
        var firstInfo = null;
        try { firstInfo = JSON.parse(root.getAttribute('data-info') || 'null'); } catch (e) { firstInfo = null; }
        remember({ src: firstSrc, info: firstInfo });
        startMotion(movers[0]);
        schedule();
    } else {
        fetchNext(); // nothing yet (not set up / no photos): keep asking
    }
})();
