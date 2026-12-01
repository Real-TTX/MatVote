/* MatVote: the ballot of the link.
   - Draft: what the voter fills in is kept on this device (localStorage mv.draft.<poll>) until the vote is counted; a reload or a lost connection loses nothing.
   - Offline: a ballot sent without a network waits on this device (mv.pending.<poll>) and is sent by itself when the network is back.
   - Points: the points left are counted while the voter types; stars and the order of a ranking are the toolkit's controls (rating, reorder).
   - Several choices with a limit: the other boxes are turned off once the limit is reached.
   - The closing time is shown in the time zone of the device.
   The server checks every answer again: nothing here is trusted. */
(function () {
  'use strict';

  var TEXTS = (function () { try { return JSON.parse(document.getElementById('mv-texts').textContent); } catch (e) { return {}; } })();
  function t(key) { var a = arguments; return (TEXTS[key] || key).replace(/\{(\d)\}/g, function (m, i) { return a[+i + 1] !== undefined ? a[+i + 1] : m; }); }
  function toast(message, tone) { if (window.MatUi && MatUi.toast) { MatUi.toast(message, { tone: tone || 'info' }); } }
  function store(key, value) { try { if (value === null) { localStorage.removeItem(key); } else { localStorage.setItem(key, value); } } catch (e) { /* private mode */ } }
  function read(key) { try { return localStorage.getItem(key); } catch (e) { return null; } }

  // the closing time in the zone of this device
  Array.prototype.forEach.call(document.querySelectorAll('[data-local-time]'), function (el) {
    var when = new Date(el.getAttribute('datetime'));
    if (isNaN(when)) { return; }
    try { el.textContent = new Intl.DateTimeFormat(document.documentElement.lang || undefined, { dateStyle: 'medium', timeStyle: 'short' }).format(when); } catch (e) { /* keep the server's */ }
  });

  Array.prototype.forEach.call(document.querySelectorAll('[data-reload]'), function (b) { b.addEventListener('click', function () { location.reload(); }); });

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
    var sum = 0;
    Array.prototype.forEach.call(list.querySelectorAll('input[type=number]'), function (i) { var v = parseInt(i.value, 10); if (v > 0) { sum += v; } });
    var left = document.querySelector('[data-points-for="' + list.getAttribute('data-points') + '"]');
    if (!left) { return; }
    left.textContent = sum > budget ? t('Js.Vote.PointsOver', sum - budget, budget) : t('Js.Vote.PointsLeft', budget - sum, budget);
    left.classList.toggle('is-over', sum > budget);
    left.classList.toggle('is-done', sum === budget);
  }
  var pointLists = Array.prototype.slice.call(form.querySelectorAll('[data-points]'));

  // ---- several choices with a limit
  function limit(group) {
    var max = parseInt(group.getAttribute('data-max'), 10);
    if (!max) { return; }
    var boxes = Array.prototype.slice.call(group.querySelectorAll('input[type=checkbox]'));
    var chosen = boxes.filter(function (b) { return b.checked; }).length;
    boxes.forEach(function (b) { b.disabled = !b.checked && chosen >= max; });
  }
  var limited = Array.prototype.slice.call(form.querySelectorAll('[data-max]'));

  function refresh() { pointLists.forEach(points); limited.forEach(limit); }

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
    Array.prototype.forEach.call(form.querySelectorAll('.mv-ranking'), function (list) {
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

  var hasErrors = !!form.querySelector('.is-invalid');
  var draft = read(draftKey);
  if (draft && !voted && !hasErrors) {
    try { restore(JSON.parse(draft)); toast(t('Js.Vote.Restored')); } catch (e) { store(draftKey, null); }
  }

  form.addEventListener('input', function () { refresh(); saveDraft(); });
  form.addEventListener('change', function () { refresh(); saveDraft(); });
  document.addEventListener('mat:reorder', function (e) { if (form.contains(e.target)) { saveDraft(); } });
  document.addEventListener('mat:rating-change', function (e) { if (form.contains(e.target)) { saveDraft(); } });
  refresh();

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
