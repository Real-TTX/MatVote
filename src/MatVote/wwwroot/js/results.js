/* MatVote: the results, live.
   - Every 5 s (while the page is visible and online) the partial of the results is asked for again with the revision it shows: 204 = nothing changed,
     else the new partial replaces the old one (the toolkit fills its meters again). A dialog that is open or the focus inside the results waits for the next turn.
   - Without a network the last results stay, marked "Offline", and the update starts again by itself.
   - A draw that was just made is revealed: names from the pot run through the winner rows for a moment (not with reduced motion).
   - The presentation: a full-screen button where the browser can do it. */
(function () {
  'use strict';

  var TEXTS = (function () { try { return JSON.parse(document.getElementById('mv-texts').textContent); } catch (e) { return {}; } })();
  function t(key) { var a = arguments; return (TEXTS[key] || key).replace(/\{(\d)\}/g, function (m, i) { return a[+i + 1] !== undefined ? a[+i + 1] : m; }); }
  function clock(d) { return d.toLocaleTimeString(document.documentElement.lang || undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' }); }

  var state = document.querySelector('[data-live-state]');
  var lastOk = new Date();
  var stopped = false;
  var busy = false;

  function current() { return document.querySelector('[data-live-results]'); }

  function show(text, offline) {
    if (!state) { return; }
    state.hidden = false;
    state.textContent = text;
    state.classList.toggle('is-offline', !!offline);
  }

  function shown() { show(t('Js.Live.Updated', clock(lastOk))); }

  function openDetails(el) {
    return Array.prototype.map.call(el.querySelectorAll('details'), function (d) { return d.open; });
  }

  function poll() {
    var box = current();
    if (stopped || busy || !box || document.hidden) { return; }
    if (navigator.onLine === false) { show(t('Js.Live.Offline', clock(lastOk)), true); return; }
    if (document.querySelector('dialog[open]') || box.contains(document.activeElement)) { return; }
    var url = box.getAttribute('data-live-results');
    if (!url) { return; }
    busy = true;
    fetch(url + (url.indexOf('?') === -1 ? '?' : '&') + 'rev=' + encodeURIComponent(box.getAttribute('data-revision') || ''), {
      credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/html' },
    }).then(function (r) {
      if (r.status === 204) { lastOk = new Date(); shown(); return null; }
      if (r.status === 401 || r.status === 403 || r.status === 404) { stopped = true; return null; }
      if (!r.ok) { throw new Error(String(r.status)); }
      return r.text();
    }).then(function (html) {
      if (html === null || html === undefined) { return; }
      var holder = document.createElement('div');
      holder.innerHTML = html;
      var fresh = holder.querySelector('[data-live-results]');
      var old = current();
      if (!fresh || !old) { return; }
      var open = openDetails(old);
      old.replaceWith(fresh);
      Array.prototype.forEach.call(fresh.querySelectorAll('details'), function (d, i) { if (open[i]) { d.open = true; } });
      if (window.MatUi && MatUi.refresh) { MatUi.refresh(fresh); }
      lastOk = new Date();
      shown();
    }).catch(function () {
      show(navigator.onLine === false ? t('Js.Live.Offline', clock(lastOk)) : t('Js.Live.Failed'), true);
    }).finally(function () { busy = false; });
  }

  if (current() && current().getAttribute('data-live-results')) {
    shown();
    setInterval(poll, 5000);
    document.addEventListener('visibilitychange', function () { if (!document.hidden) { poll(); } });
    window.addEventListener('online', poll);
    window.addEventListener('offline', function () { show(t('Js.Live.Offline', clock(lastOk)), true); });
  }

  // ---- the reveal of a draw that was just made
  var reveal = document.querySelector('[data-draw-reveal]');
  var still = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  if (reveal && !still) {
    var pool = [];
    try { pool = JSON.parse(reveal.getAttribute('data-pool') || '[]'); } catch (e) { pool = []; }
    var spans = Array.prototype.map.call(reveal.querySelectorAll('[data-winner] span'), function (s) { return { el: s, name: s.textContent }; });
    if (pool.length > 1 && spans.length > 0) {
      reveal.classList.add('is-spinning');
      var step = 0;
      var delay = 50;
      var spin = function () {
        spans.forEach(function (s) { s.el.textContent = pool[Math.floor(Math.random() * pool.length)]; });
        step++;
        delay = Math.min(180, delay * 1.12);
        if (step < 20) { setTimeout(spin, delay); return; }
        spans.forEach(function (s) { s.el.textContent = s.name; });
        reveal.classList.remove('is-spinning');
        reveal.classList.add('is-landed');
      };
      spin();
    }
  }

  // ---- full screen (the presentation)
  Array.prototype.forEach.call(document.querySelectorAll('[data-fullscreen]'), function (button) {
    if (!document.fullscreenEnabled) { return; }
    button.hidden = false;
    button.addEventListener('click', function () {
      if (document.fullscreenElement) { document.exitFullscreen(); } else { document.documentElement.requestFullscreen().catch(function () { /* refused */ }); }
    });
  });
})();
