/* MatVote: the editor of the options of a question, and the "Send …" button of the link (Web Share).
   - Options: add a row (from the <template>), move a row up and down, remove it; the rows are numbered again after each change. Every row keeps its hidden
     OptionId, so an option that is moved or renamed keeps its votes on the server. Without the script the form still works (the empty rows and the pasted list).
   - Kind: leaving the draw sets its source back to "from a list" (the options show again).
   - Web Share: shown only where the browser can share (a phone, mostly); it hands the link to the apps of the device. */
(function () {
  'use strict';

  var list = document.querySelector('[data-options]');
  var template = document.querySelector('[data-option-template]');
  var add = document.querySelector('[data-option-add]');

  function format(text, n) { return (text || '').replace('{0}', String(n)); }

  function renumber() {
    if (!list) { return; }
    var rows = list.querySelectorAll('[data-option]');
    Array.prototype.forEach.call(rows, function (row, i) {
      var n = i + 1;
      var num = row.querySelector('.mv-option__num');
      if (num) { num.textContent = String(n); }
      var inputs = row.querySelectorAll('input.mat-input');
      if (inputs[0]) { inputs[0].setAttribute('aria-label', format(list.getAttribute('data-label'), n)); }
      if (inputs[1]) { inputs[1].setAttribute('aria-label', format(list.getAttribute('data-note-label'), n)); }
      var up = row.querySelector('[data-option-up]');
      var down = row.querySelector('[data-option-down]');
      if (up) { up.disabled = i === 0; }
      if (down) { down.disabled = i === rows.length - 1; }
    });
  }

  function addRow(focus) {
    if (!list || !template) { return null; }
    var row = template.content.firstElementChild.cloneNode(true);
    list.appendChild(row);
    renumber();
    if (focus) { row.querySelector('input.mat-input').focus(); }
    return row;
  }

  if (list) {
    if (add) {
      add.hidden = false;
      add.addEventListener('click', function () { addRow(true); });
    }

    list.addEventListener('click', function (e) {
      var button = e.target.closest('button');
      if (!button) { return; }
      var row = button.closest('[data-option]');
      if (button.hasAttribute('data-option-remove')) {
        var next = row.nextElementSibling || row.previousElementSibling;
        row.remove();
        if (!list.querySelector('[data-option]')) { addRow(false); }
        renumber();
        var target = next && next.querySelector('input.mat-input');
        if (target) { target.focus(); }
      } else if (button.hasAttribute('data-option-up') && row.previousElementSibling) {
        list.insertBefore(row, row.previousElementSibling);
        renumber();
        button.disabled ? row.querySelector('[data-option-down]').focus() : button.focus();
      } else if (button.hasAttribute('data-option-down') && row.nextElementSibling) {
        list.insertBefore(row.nextElementSibling, row);
        renumber();
        button.disabled ? row.querySelector('[data-option-up]').focus() : button.focus();
      }
    });

    // Enter in the last option adds a row (instead of sending the form)
    list.addEventListener('keydown', function (e) {
      if (e.key !== 'Enter' || !e.target.matches('input[name="OptionText"]')) { return; }
      e.preventDefault();
      var row = e.target.closest('[data-option]');
      if (row.nextElementSibling) { row.nextElementSibling.querySelector('input.mat-input').focus(); } else { addRow(true); }
    });

    renumber();
  }

  // A kind other than the draw: the draw source goes back to "from a list", so the options (shown only for a draw from a list) come back
  document.addEventListener('change', function (e) {
    if (!e.target.matches || !e.target.matches('input[name="Kind"]') || e.target.value === 'Draw') { return; }
    var list = document.querySelector('input[name="DrawFromVoters"][value="false"]');
    if (list && !list.checked) {
      list.checked = true;
      list.dispatchEvent(new Event('change', { bubbles: true }));
    }
  });

  // Web Share: the link to the apps of the device (WhatsApp, Signal, mail ...)
  Array.prototype.forEach.call(document.querySelectorAll('[data-web-share]'), function (button) {
    if (!navigator.share) { return; }
    button.hidden = false;
    button.addEventListener('click', function () {
      navigator.share({ title: button.getAttribute('data-share-title'), text: button.getAttribute('data-share-text'), url: button.getAttribute('data-share-url') })
        .catch(function () { /* the person closed the sheet */ });
    });
  });
})();
