/*
 * Frame rotation. Must run on Safari 12 (iPad Air 1, iOS 12.5.7), so this is written as
 * ES5 on purpose: no let/const, arrow functions, ?., ??, fetch, or template literals.
 */
(function () {
    var root = document.getElementById('frame');
    if (!root) { return; }

    var interval = parseInt(root.getAttribute('data-interval'), 10) || 30;
    var imgs = root.getElementsByTagName('img');
    var front = 0;
    var failures = 0;
    var maxFailures = 5;

    function schedule() {
        setTimeout(next, interval * 1000);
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

    function show(src) {
        var back = imgs[1 - front];
        back.onload = function () {
            back.onload = back.onerror = null;
            back.className = 'frame-img visible';
            imgs[front].className = 'frame-img';
            front = 1 - front;
            failures = 0;

            var status = document.getElementById('frame-status');
            if (status) { status.parentNode.removeChild(status); }

            schedule();
        };
        back.onerror = function () {
            back.onload = back.onerror = null;
            fail();
        };
        back.src = src;
    }

    function next() {
        var xhr = new XMLHttpRequest();
        xhr.open('GET', 'frame/next', true);
        xhr.timeout = 15000;
        xhr.onreadystatechange = function () {
            if (xhr.readyState !== 4) { return; }
            if (xhr.status !== 200) { fail(); return; }

            var data;
            try { data = JSON.parse(xhr.responseText); } catch (e) { fail(); return; }
            if (!data || !data.src) { fail(); return; }

            show(data.src);
        };
        xhr.send();
    }

    // First image was rendered server-side; if it wasn't, try straight away.
    if (imgs[0].getAttribute('src')) {
        schedule();
    } else {
        next();
    }
})();
