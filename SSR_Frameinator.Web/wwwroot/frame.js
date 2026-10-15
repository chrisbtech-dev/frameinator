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

    // Opened as /?key=... (access key): send it with every request too. Inside another page (an iCUE widget, an
    // iframe) the browser often won't send the access-key cookie, and without the key the photos would fail.
    var keyMatch = /[?&]key=([^&#]*)/.exec(window.location.search);
    var keyParam = keyMatch ? keyMatch[1] : '';

    function withKey(url) {
        if (!keyParam || /[?&]key=/.test(url)) { return url; }
        return url + (url.indexOf('?') < 0 ? '?' : '&') + 'key=' + keyParam;
    }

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

    // A fresh start once a night (around 3 a.m. on the tablet's clock): long-running Safari on an old iPad slowly
    // gathers memory from decoding photos. Checked with the clock (not one long timer), so it still happens if
    // the tablet was asleep at 3:00.
    var reloadAt = (function () {
        var at = new Date();
        at.setHours(3, Math.floor(Math.random() * 15), 0, 0);
        if (at.getTime() <= Date.now()) { at.setDate(at.getDate() + 1); }
        return at.getTime();
    })();

    function reloadIfDue() {
        if (Date.now() >= reloadAt) { window.location.reload(); }
    }

    function updateClock() {
        reloadIfDue();
        if (!clockBox) { return; }
        // The tablet's own time zone and language; Intl options are supported back to Safari 10.
        var now = new Date();
        // "8:32 PM" -> big "8:32" + small "PM" (some languages put it first: "午後 8:32"). Same split as FrameWidgets.
        var time = now.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
        var match = /^([^\d]*?)\s*(\d[\d:.\s]*\d)\s*(.*)$/.exec(time);
        var digits = match ? match[2] : time;
        var suffix = match ? (match[1] || match[3]) : '';
        clockBox.querySelector('.frame-clock-digits').textContent = digits;
        clockBox.querySelector('.frame-clock-ampm').textContent = suffix;
        clockBox.querySelector('.frame-clock-date').textContent =
            now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
    }

    // ---- Overlay: calendar --------------------------------------------------------------------

    // The server lays the agenda out (it knows the calendars); it just needs the tablet's time zone.
    function calendarUrl() {
        var tz = '';
        try { tz = Intl.DateTimeFormat().resolvedOptions().timeZone || ''; } catch (e) { tz = ''; }
        return withKey('frame/calendar?tz=' + encodeURIComponent(tz) + '&off=' + new Date().getTimezoneOffset());
    }

    function el(tag, className, text) {
        var node = document.createElement(tag);
        node.className = className;
        if (text) { node.textContent = text; } // textContent, never innerHTML: event titles are user text
        return node;
    }

    // Same markup as FrameWidgets.razor renders for the setup preview: one card per event, the calendar's colour
    // as the card's left stripe, and page dots when there's more than one page.
    function renderCalendar(agenda) {
        while (calendarBox.firstChild) { calendarBox.removeChild(calendarBox.firstChild); }
        var days = agenda && agenda.days ? agenda.days : [];
        for (var d = 0; d < days.length; d++) {
            var day = el('div', 'cal-day');
            day.appendChild(el('div', 'cal-day-label', days[d].label));
            for (var i = 0; i < days[d].items.length; i++) {
                var item = days[d].items[i];
                var row = el('div', 'cal-item');
                if (item.color) { row.style.borderLeftColor = item.color; }
                var line = el('div', 'cal-line');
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
        if (agenda && agenda.pageCount > 1) {
            var dots = el('div', 'cal-pages');
            for (var p = 1; p <= agenda.pageCount; p++) {
                dots.appendChild(el('span', p === agenda.page ? 'cal-page current' : 'cal-page'));
            }
            calendarBox.appendChild(dots);
        }
        if (days.length) { calendarBox.classList.remove('empty'); } else { calendarBox.classList.add('empty'); }
    }

    // More events than fit: the server sends them as pages, and the frame takes turns through them.
    var calendarPages = [];
    var calendarPage = 0;
    var calendarSeconds = 10;
    var calendarTurnTimer = null;

    function showCalendarPage(fade) {
        var agenda = calendarPages.length ? calendarPages[calendarPage] : null;
        if (!fade) { renderCalendar(agenda); return; }
        calendarBox.classList.add('hiding');
        setTimeout(function () {
            renderCalendar(agenda);
            calendarBox.classList.remove('hiding');
        }, infoFadeMs);
    }

    function scheduleCalendarTurn() {
        clearTimeout(calendarTurnTimer);
        calendarTurnTimer = setTimeout(function () {
            // Paused (middle tap): the page stays put too.
            if (calendarPages.length > 1 && !paused) {
                calendarPage = (calendarPage + 1) % calendarPages.length;
                showCalendarPage(true);
            }
            scheduleCalendarTurn();
        }, calendarSeconds * 1000);
    }

    function updateCalendar() {
        if (!calendarBox) { return; }
        var xhr = new XMLHttpRequest();
        xhr.open('GET', calendarUrl(), true);
        xhr.timeout = 30000;
        xhr.onreadystatechange = function () {
            if (xhr.readyState !== 4) { return; }
            if (xhr.status === 204) { calendarPages = []; renderCalendar(null); return; }
            if (xhr.status !== 200) { return; } // keep showing what we had
            var data = null;
            try { data = JSON.parse(xhr.responseText); } catch (e) { return; }
            if (!data) { return; }

            var first = !calendarTurnTimer;
            calendarPages = data.pages || [];
            calendarSeconds = data.seconds || 10;
            if (calendarPage >= calendarPages.length) { calendarPage = 0; }
            showCalendarPage(false); // the same page, refreshed (finished events drop off)
            if (first) { scheduleCalendarTurn(); }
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
        xhr.open('GET', withKey('frame/next'), true);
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

            remember({ src: withKey(data.src), info: data.info || null });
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
