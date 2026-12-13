/* MatVote: the results, live.
   - Every 5 s (while the page is visible and online) the partial of the results is asked for again with the revision it shows: 204 = nothing changed,
     else the new partial replaces the old one (the toolkit fills its meters again). A dialog that is open or the focus inside the results waits for the next turn.
     A closed poll (data-final="true" on the partial) is the final result: it says so and stops asking.
   - Without a network the last results stay, marked "Offline", and the update starts again by itself.
   - A draw that was just made is revealed: names from the pot run through the winner rows, which land one after the other (not with reduced motion).
     On the projector a draw that arrives with the live update is revealed the same way (the pot comes with it as data-pool).
   - The presentation: a full-screen button where the browser can do it; all questions at once or one by one (arrow keys, Page up/down; the choice is kept).
   Without the script the results are a plain page: everything is shown, nothing moves. */
(function () {
  'use strict';

  var TEXTS = (function () { try { return JSON.parse(document.getElementById('mv-texts').textContent); } catch (e) { return {}; } })();
  function t(key) { var a = arguments; return (TEXTS[key] || key).replace(/\{(\d)\}/g, function (m, i) { return a[+i + 1] !== undefined ? a[+i + 1] : m; }); }
  function clock(d) { return d.toLocaleTimeString(document.documentElement.lang || undefined, { hour: '2-digit', minute: '2-digit', second: '2-digit' }); }
  function all(sel, scope) { return Array.prototype.slice.call((scope || document).querySelectorAll(sel)); }

  var still = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  var lastOk = new Date();
  var stopped = false;
  var busy = false;

  function current() { return document.querySelector('[data-live-results]'); }
  function state() { var box = current(); return box && box.querySelector('[data-live-state]'); }
  function isFinal() { var box = current(); return !!box && box.getAttribute('data-final') === 'true'; }

  function show(text, offline) {
    var s = state();
    if (!s) { return; }
    s.hidden = false;
    s.textContent = text;
    s.classList.toggle('is-offline', !!offline);
  }

  function shown() {
    if (isFinal()) {
      stopped = true;
      var s = state();
      if (s) { s.hidden = false; s.textContent = t('Js.Live.Final'); s.classList.add('is-final'); s.classList.remove('is-offline'); }
      return;
    }
    show(t('Js.Live.Updated', clock(lastOk)));
  }

  function openDetails(el) { return all('details', el).map(function (d) { return d.open; }); }

  // the newest draw of every question, by the id of its card
  function drawIds(el) {
    var ids = {};
    all('[data-draw-id]', el).forEach(function (d) { var card = d.closest('.mv-result'); if (card) { ids[card.id] = d.getAttribute('data-draw-id'); } });
    return ids;
  }

  // the counter of the presentation stands outside the partial
  function counter(box) {
    var c = document.querySelector('[data-present-count]');
    if (!c || !box) { return; }
    var n = parseInt(box.getAttribute('data-ballots'), 10) || 0;
    var strong = c.querySelector('strong');
    var word = c.querySelector('span');
    if (strong) { strong.textContent = n.toLocaleString(document.documentElement.lang || undefined); }
    if (word) { word.textContent = c.getAttribute(n === 1 ? 'data-one' : 'data-many'); }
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
      var before = drawIds(old);
      old.replaceWith(fresh);
      all('details', fresh).forEach(function (d, i) { if (open[i]) { d.open = true; } });
      if (window.MatUi && MatUi.refresh) { MatUi.refresh(fresh); }
      counter(fresh);
      applySlides();
      // a draw that is new since the last turn (the projector): reveal it
      all('[data-draw-id][data-pool]', fresh).forEach(function (d) {
        var card = d.closest('.mv-result');
        if (card && before[card.id] !== d.getAttribute('data-draw-id')) { reveal(d); }
      });
      lastOk = new Date();
      shown();
    }).catch(function () {
      show(navigator.onLine === false ? t('Js.Live.Offline', clock(lastOk)) : t('Js.Live.Failed'), true);
    }).finally(function () { busy = false; });
  }

  if (current() && current().getAttribute('data-live-results')) {
    shown();
    if (!stopped) {
      setInterval(poll, 5000);
      document.addEventListener('visibilitychange', function () { if (!document.hidden) { poll(); } });
      window.addEventListener('online', poll);
      window.addEventListener('offline', function () { if (!stopped) { show(t('Js.Live.Offline', clock(lastOk)), true); } });
    }
  }

  // ---- the reveal of a draw: every row spins through the pot, row i lands after 1.2 s + i × 0.9 s
  function reveal(box) {
    if (still || !box) { return; }
    var pool = [];
    try { pool = JSON.parse(box.getAttribute('data-pool') || '[]'); } catch (e) { pool = []; }
    var rows = all('[data-winner]', box).map(function (li) { var el = li.querySelector('[data-winner-name]'); return { li: li, el: el, name: el ? el.textContent : '' }; })
      .filter(function (r) { return r.el; });
    if (pool.length < 2 || rows.length === 0) { return; }
    var label = box.querySelector('[data-draw-label]');
    var labelText = label ? label.textContent : '';
    var list = box.querySelector('.mv-draw__winners');
    if (label) { label.textContent = t('Js.Draw.Spinning'); }
    if (list) { list.setAttribute('aria-busy', 'true'); }
    box.classList.add('is-spinning');
    rows.forEach(function (r) { r.li.classList.remove('is-landed'); r.li.classList.add('is-spinning'); });
    var start = Date.now();
    var timer = setInterval(function () {
      var elapsed = Date.now() - start;
      var spinning = 0;
      rows.forEach(function (r, i) {
        if (r.done) { return; }
        if (elapsed >= 1200 + i * 900) {
          r.done = true;
          r.el.textContent = r.name;
          r.li.classList.remove('is-spinning');
          r.li.classList.add('is-landed');
          return;
        }
        spinning++;
        r.el.textContent = pool[Math.floor(Math.random() * pool.length)];
      });
      if (spinning === 0) {
        clearInterval(timer);
        box.classList.remove('is-spinning');
        if (label) { label.textContent = labelText; }
        if (list) { list.removeAttribute('aria-busy'); }
      }
    }, 90);
  }
  // data-* attributes are always rendered by Razor (an empty one for "not this draw"), so the value is compared
  reveal(document.querySelector('[data-draw-reveal="1"]'));

  // ---- the presentation: all questions, or one by one
  var present = document.querySelector('[data-present]');
  var slides = { mode: 'all', index: 0 };
  var nav = document.querySelector('[data-slides-nav]');
  var pos = document.querySelector('[data-slide-pos]');
  var modes = document.querySelector('[data-present-modes]');

  function cards() { return all('.mv-results .mv-result'); }

  function applySlides() {
    if (!present) { return; }
    var list = cards();
    var single = slides.mode === 'single' && list.length > 1;
    slides.index = Math.max(0, Math.min(slides.index, list.length - 1));
    present.classList.toggle('is-slides', single);
    list.forEach(function (c, i) { c.classList.toggle('is-current', i === slides.index); });
    if (nav) { nav.hidden = !single; }
    if (pos) { pos.textContent = (pos.getAttribute('data-format') || '{0} / {1}').replace('{0}', String(slides.index + 1)).replace('{1}', String(list.length)); }
    if (modes) { all('[data-present-mode]', modes).forEach(function (b) { b.setAttribute('aria-pressed', b.getAttribute('data-present-mode') === slides.mode ? 'true' : 'false'); }); }
  }

  function go(step) {
    if (!present || slides.mode !== 'single') { return; }
    slides.index += step;
    applySlides();
  }

  if (present) {
    var stored = null;
    try { stored = localStorage.getItem('mv.present.mode'); } catch (e) { stored = null; }
    slides.mode = stored === 'all' || stored === 'single' ? stored : (parseInt(present.getAttribute('data-questions'), 10) > 3 ? 'single' : 'all');
    if (modes) {
      modes.hidden = false;
      modes.addEventListener('click', function (e) {
        var b = e.target.closest('[data-present-mode]');
        if (!b) { return; }
        slides.mode = b.getAttribute('data-present-mode');
        try { localStorage.setItem('mv.present.mode', slides.mode); } catch (err) { /* private mode */ }
        applySlides();
      });
    }
    if (nav) { nav.addEventListener('click', function (e) { var b = e.target.closest('[data-slide]'); if (b) { go(parseInt(b.getAttribute('data-slide'), 10) || 0); } }); }
    document.addEventListener('keydown', function (e) {
      if (e.altKey || e.ctrlKey || e.metaKey || (e.target && e.target.closest && e.target.closest('input, textarea, select, [contenteditable]'))) { return; }
      if (e.key === 'ArrowRight' || e.key === 'PageDown') { if (slides.mode === 'single') { e.preventDefault(); go(1); } }
      else if (e.key === 'ArrowLeft' || e.key === 'PageUp') { if (slides.mode === 'single') { e.preventDefault(); go(-1); } }
    });
    applySlides();
  }

  // ---- full screen (the presentation)
  all('[data-fullscreen]').forEach(function (button) {
    if (!document.fullscreenEnabled) { return; }
    button.hidden = false;
    button.addEventListener('click', function () {
      if (document.fullscreenElement) { document.exitFullscreen(); } else { document.documentElement.requestFullscreen().catch(function () { /* refused */ }); }
    });
  });
})();
