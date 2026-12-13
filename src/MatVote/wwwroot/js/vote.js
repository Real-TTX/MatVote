/* MatVote: the ballot of the link.
   - Draft: what the voter fills in is kept on this device (localStorage mv.draft.<poll>) until the vote is counted; a reload or a lost connection loses nothing.
   - Offline: a ballot sent without a network waits on this device (mv.pending.<poll>) and is sent by itself when the network is back.
   - Progress: the bar at the foot counts the answered questions ("3 of 8 answered") while the voter fills in the ballot.
   - Points: the pill says what is left of the budget (too many: red; all spread: green), the small meter fills up; stars and the order of a ranking are the toolkit's controls.
   - Several choices with a limit: the other boxes are turned off once the limit is reached, and the line above the question says "2 of 3 chosen".
   - A ballot that came back with errors: the first question with an error is scrolled to and its title gets the focus.
   - The closing time is shown in the time zone of the device.
   Without the script the ballot is a plain form (the server counts the progress and the points of the page as it was sent). The server checks every answer again: nothing here is trusted. */
(function () {
  'use strict';

  var TEXTS = (function () { try { return JSON.parse(document.getElementById('mv-texts').textContent); } catch (e) { return {}; } })();
  function t(key) { var a = arguments; return (TEXTS[key] || key).replace(/\{(\d)\}/g, function (m, i) { return a[+i + 1] !== undefined ? a[+i + 1] : m; }); }
  function toast(message, tone) { if (window.MatUi && MatUi.toast) { MatUi.toast(message, { tone: tone || 'info' }); } }
  function store(key, value) { try { if (value === null) { localStorage.removeItem(key); } else { localStorage.setItem(key, value); } } catch (e) { /* private mode */ } }
  function read(key) { try { return localStorage.getItem(key); } catch (e) { return null; } }
  function all(sel, scope) { return Array.prototype.slice.call((scope || document).querySelectorAll(sel)); }
  function width(fill, percent) { if (!fill) { return; } fill.setAttribute('data-value', String(percent)); fill.style.width = percent + '%'; }

  // the closing time in the zone of this device
  all('[data-local-time]').forEach(function (el) {
    var when = new Date(el.getAttribute('datetime'));
    if (isNaN(when)) { return; }
    try { el.textContent = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(when); } catch (e) { /* keep the server's */ }
  });

  all('[data-reload]').forEach(function (b) { b.addEventListener('click', function () { location.reload(); }); });

  var root = document.querySelector('[data-vote]');
  var form = document.querySelector('[data-ballot]');
  if (!root) { return; }
  var poll = root.getAttribute('data-vote');
  var draftKey = 'mv.draft.' + poll;
  var pendingKey = 'mv.pending.' + poll;
  var voted = root.getAttribute('data-voted') === 'true';

  // a counted vote needs no draft any more
  if (voted) { store(draftKey, null); store(pendingKey, null); }
  if (!form) { return; }

  // ---- points: what is left of the budget
  function points(list) {
    var budget = parseInt(list.getAttribute('data-budget'), 10) || 0;
    var field = list.getAttribute('data-points');
    var sum = 0;
    all('input[type=number]', list).forEach(function (i) { var v = parseInt(i.value, 10); if (v > 0) { sum += v; } });
    var pill = form.querySelector('[data-points-for="' + field + '"]');
    if (pill) {
      pill.textContent = sum > budget ? t('Js.Vote.PointsOver', sum - budget) : sum === budget ? t('Js.Vote.PointsDone', budget) : t('Js.Vote.PointsLeft', budget - sum);
      pill.classList.toggle('mat-pill--error', sum > budget);
      pill.classList.toggle('mat-pill--ok', sum === budget);
      pill.classList.toggle('mat-pill--accent', sum < budget);
    }
    width(form.querySelector('[data-points-meter="' + field + '"]'), budget > 0 ? Math.min(100, Math.round(sum * 100 / budget)) : 0);
  }
  var pointLists = all('[data-points]', form);

  // ---- several choices with a limit: the line above the question says how many are chosen
  function limit(group) {
    var max = parseInt(group.getAttribute('data-max'), 10);
    if (!max) { return; }
    var boxes = all('input[type=checkbox]', group);
    var chosen = boxes.filter(function (b) { return b.checked; }).length;
    boxes.forEach(function (b) { b.disabled = !b.checked && chosen >= max; });
    var set = group.closest('fieldset');
    var hint = set && set.querySelector('[data-question-hint]');
    if (hint) { hint.textContent = chosen > 0 ? t('Js.Vote.Chosen', chosen, max) : hint.getAttribute('data-question-hint'); }
  }
  var limited = all('[data-max]', form);

  // ---- the progress: answered questions of those that count (a draw does not; a ranking always is answered)
  var sets = all('fieldset[data-counts]', form);
  var progress = form.querySelector('[data-progress]');
  function answered(set) {
    switch (set.getAttribute('data-question')) {
      case 'points': return all('input[type=number]', set).some(function (i) { return parseInt(i.value, 10) > 0; });
      case 'rating': return all('input.mat-rating__input:checked', set).some(function (i) { return i.value !== '0' && i.value !== ''; });
      case 'ranking': return true;
      case 'text': return all('textarea', set).some(function (x) { return x.value.trim() !== ''; });
      default: return !!set.querySelector('input[type=radio]:checked, input[type=checkbox]:checked');
    }
  }
  // a question with an error that the voter answers now: the mark goes (the server checks it again)
  function settle(target) {
    var set = target && target.closest && target.closest('fieldset[data-counts]');
    var card = set && set.closest('.mv-question');
    if (!card || !card.classList.contains('is-invalid') || !answered(set)) { return; }
    card.classList.remove('is-invalid');
    set.classList.remove('is-invalid');
    var error = set.querySelector('.mv-question__error');
    if (error) { error.textContent = ''; }
  }
  function count() {
    if (!progress || sets.length === 0) { return; }
    var n = sets.filter(answered).length;
    var done = n === sets.length;
    var text = progress.querySelector('[data-progress-text]');
    if (text) { text.textContent = done ? t('Js.Vote.ProgressDone') : t('Js.Vote.Progress', n, sets.length); }
    progress.classList.toggle('is-done', done);
    width(progress.querySelector('[data-progress-fill]'), Math.round(n * 100 / sets.length));
  }

  function refresh() { pointLists.forEach(points); limited.forEach(limit); count(); }

  // ---- the draft: every field by its name, in the order of the page (the order of a ranking is the order of its hidden inputs)
  function snapshot() {
    var data = [];
    Array.prototype.forEach.call(form.elements, function (el) {
      if (!el.name || el.name === '__RequestVerificationToken' || el.disabled) { return; }
      if ((el.type === 'checkbox' || el.type === 'radio') && !el.checked) { return; }
      data.push([el.name, el.value]);
    });
    return data;
  }

  function saveDraft() { store(draftKey, JSON.stringify(snapshot())); }

  function restore(data) {
    var byName = {};
    data.forEach(function (pair) { (byName[pair[0]] = byName[pair[0]] || []).push(pair[1]); });
    // a ranking: put the rows into the stored order
    all('.mv-ranking', form).forEach(function (list) {
      var hidden = list.querySelector('input[type=hidden]');
      var order = hidden && byName[hidden.name];
      if (!order) { return; }
      order.forEach(function (value) {
        var input = list.querySelector('input[type=hidden][value="' + CSS.escape(value) + '"]');
        if (input) { list.appendChild(input.closest('li')); }
      });
    });
    Array.prototype.forEach.call(form.elements, function (el) {
      var values = byName[el.name];
      if (!values || el.type === 'hidden') { return; }
      if (el.type === 'checkbox' || el.type === 'radio') { el.checked = values.indexOf(el.value) !== -1; } else { el.value = values[0]; }
      el.dispatchEvent(new Event('change', { bubbles: true }));
    });
    if (window.MatUi && MatUi.refresh) { MatUi.refresh(form); }
  }

  var firstInvalid = form.querySelector('.mv-question.is-invalid, .mat-field.is-invalid');
  var draft = read(draftKey);
  if (draft && !voted && !firstInvalid) {
    try { restore(JSON.parse(draft)); toast(t('Js.Vote.Restored')); } catch (e) { store(draftKey, null); }
  }

  form.addEventListener('input', function (e) { refresh(); settle(e.target); saveDraft(); });
  form.addEventListener('change', function (e) { refresh(); settle(e.target); saveDraft(); });
  document.addEventListener('mat:reorder', function (e) { if (form.contains(e.target)) { saveDraft(); } });
  document.addEventListener('mat:rating-change', function (e) { if (form.contains(e.target)) { refresh(); settle(e.target); saveDraft(); } });
  refresh();

  // ---- a ballot that came back with errors: to the first question with one, its title focused (the sticky bar stays clear of it)
  if (firstInvalid) {
    var target = firstInvalid.querySelector('legend[tabindex]') || firstInvalid.querySelector('input, textarea');
    firstInvalid.scrollIntoView({ block: 'start', behavior: 'auto' });
    if (target) { try { target.focus({ preventScroll: true }); } catch (e) { target.focus(); } }
  }

  // ---- offline: the ballot waits on this device and goes out when the network is back
  var note = form.querySelector('[data-offline-note]');
  form.addEventListener('submit', function (e) {
    saveDraft();
    if (navigator.onLine === false) {
      e.preventDefault();
      store(pendingKey, '1');
      if (note) { note.hidden = false; }
      toast(t('Js.Vote.Offline'), 'warning');
    } else {
      store(pendingKey, null);
    }
  }, true);

  function sendPending() {
    if (read(pendingKey) !== '1' || navigator.onLine === false) { return; }
    store(pendingKey, null);
    toast(t('Js.Vote.Sending'));
    if (form.requestSubmit) { form.requestSubmit(); } else { form.submit(); }
  }
  window.addEventListener('online', sendPending);
  if (!voted) { sendPending(); }
})();
