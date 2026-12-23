#!/usr/bin/env node
/*
 * tests/e2e/screens.js — shoots every page of MatVote in a fixed set of scenes (for a before/after comparison of a redesign).
 *
 * NEEDS A FRESH DATABASE: the script registers the first account (admin@example.com / Start12345, "Matthias") through the setup page, so the
 * installation must not have any user yet. It then creates German demo content through the UI (five polls in different states, every kind
 * of question), votes from six browser contexts (one a phone), draws, and screenshots every page in light/dark, desktop/phone.
 *
 * How to run (Git Bash; playwright-core is not a dependency of the repository, install it anywhere and point NODE_PATH at it):
 *   1. a fresh database, e.g.  ssh ve-docker-2 "docker exec mv-ux-pg psql -U matvote -d postgres
 *        -c 'DROP DATABASE IF EXISTS matvote_ux WITH (FORCE)' -c 'CREATE DATABASE matvote_ux'"
 *   2. the app, natively:  cd src/MatVote && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:9310
 *        MAT_PUBLIC_URL=http://127.0.0.1:9310 ConnectionStrings__Default="Host=…;Database=matvote_ux;…" dotnet run
 *   3. NODE_PATH=<dir>/node_modules BASE=http://127.0.0.1:9310 OUT=<folder for the PNGs> node tests/e2e/screens.js
 *      (BASE and OUT may also be given as the first and second argument.)
 *
 * Browser: on Windows Playwright's own headless shell (never Edge/Chrome there: their start-up costs a failed Windows logon), see __launchTarget.
 * Console errors (the CSP reports there), page errors, failed requests and HTTP errors are collected and printed at the end (and written to
 * OUT/console.json). The exit code is 1 when a scene failed.
 */
'use strict';

const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright-core');

const BASE = (process.argv[2] || process.env.BASE || 'http://127.0.0.1:9310').replace(/\/$/, '');
const OUT = path.resolve(process.argv[3] || process.env.OUT || 'screens');
const EMAIL = 'admin@example.com';
const PASSWORD = 'Start12345';

const DESKTOP = { width: 1280, height: 900 };
const PHONE = { width: 390, height: 844 };

const problems = [];   // console errors, page errors, failed requests
const failures = [];   // scenes that could not be shot
const shots = [];      // what was written

fs.mkdirSync(OUT, { recursive: true });

// ------------------------------------------------------------------------------------------------ browser + contexts

let browser;

function watch(page, label) {
  page.on('console', (m) => {
    if (m.type() === 'error' || m.type() === 'warning') {
      const text = m.text();
      if (m.type() === 'warning' && !/Content.Security|CSP|Refused/i.test(text)) return;
      if (page.__expect404 && /status of 404/.test(text)) return; // the error pages that are shot on purpose
      problems.push({ kind: 'console.' + m.type(), context: label, url: page.url(), text });
    }
  });
  page.on('pageerror', (e) => problems.push({ kind: 'pageerror', context: label, url: page.url(), text: String(e && e.stack || e) }));
  page.on('requestfailed', (r) => {
    const f = r.failure() && r.failure().errorText || '';
    if (/ERR_ABORTED/.test(f)) return; // navigations away, aborted polls
    problems.push({ kind: 'requestfailed', context: label, url: r.url(), text: f });
  });
  page.on('response', (r) => {
    if (r.status() >= 400 && !page.__expect404) problems.push({ kind: 'http ' + r.status(), context: label, url: r.url(), text: r.request().method() });
  });
}

/** A browser context: desktop or phone, light or dark, German, Berlin; optionally with the owner's cookies. */
async function context({ phone = false, dark = false, state, label }) {
  const ctx = await browser.newContext({
    viewport: phone ? PHONE : DESKTOP,
    deviceScaleFactor: phone ? 2 : 1,
    isMobile: phone,
    hasTouch: phone,
    locale: 'de-DE',
    timezoneId: 'Europe/Berlin',
    colorScheme: dark ? 'dark' : 'light',
    storageState: state,
  });
  // the theme the way the app keeps it: MatUi's localStorage "mat-theme", read by matui.boot.js before the first paint
  await ctx.addInitScript((t) => { try { localStorage.setItem('mat-theme', t); } catch (e) { /* ignore */ } }, dark ? 'dark' : 'light');
  const page = await ctx.newPage();
  page.setDefaultTimeout(20000);
  watch(page, label || ((phone ? 'phone' : 'desktop') + (dark ? '-dark' : '')));
  return { ctx, page };
}

async function go(page, url, { expect404 = false } = {}) {
  page.__expect404 = expect404;
  await page.goto(BASE + url, { waitUntil: 'load' });
  await settle(page);
  page.__expect404 = false;
}

async function settle(page, ms = 350) {
  try { await page.evaluate(() => document.fonts && document.fonts.ready); } catch (e) { /* navigation */ }
  await page.waitForTimeout(ms);
}

/** One screenshot: <name>-<desktop|phone>-<light|dark>.png, full page, scrolled to the top first. */
async function shot(page, name, { full = true, top = full } = {}) {
  const vp = page.viewportSize();
  const device = vp.width < 600 ? 'phone' : 'desktop';
  const theme = await page.evaluate(() => {
    const t = document.documentElement.getAttribute('data-theme');
    if (t) return t;
    return matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  });
  const file = path.join(OUT, `${name}-${device}-${theme}.png`);
  try {
    if (top) await page.evaluate(() => { window.scrollTo(0, 0); document.querySelectorAll('.mat-main').forEach((m) => m.scrollTo(0, 0)); });
    await page.waitForTimeout(150);
    // The shell scrolls inside .mat-main (html and body do not scroll), so Playwright's fullPage would only see the viewport: the viewport is made as
    // tall as the content for the shot (the menu stretches with it) and set back afterwards.
    let height = vp.height;
    if (full) {
      for (let i = 0; i < 4; i++) {
        const extra = await page.evaluate(() => {
          // the document itself (the pages of the link scroll the document) or the tallest scrolling container (the shell scrolls in .mat-main)
          let most = document.documentElement.scrollHeight - window.innerHeight;
          for (const el of document.querySelectorAll('body *')) {
            const oy = getComputedStyle(el).overflowY;
            if ((oy === 'auto' || oy === 'scroll') && el.clientHeight > 200) most = Math.max(most, el.scrollHeight - el.clientHeight);
          }
          return most;
        });
        if (extra <= 2) break;
        height = Math.min(height + extra, 16000);
        await page.setViewportSize({ width: vp.width, height });
        await page.waitForTimeout(250);
      }
    }
    await page.screenshot({ path: file, fullPage: full, animations: 'disabled' });
    if (height !== vp.height) await page.setViewportSize(vp);
    shots.push({ file, url: page.url(), viewport: `${vp.width}x${vp.height}`, theme });
    console.log('  shot ' + path.basename(file));
  } catch (e) {
    failures.push({ scene: name, error: e.message });
    console.warn('  FAILED ' + name + ': ' + e.message);
  }
}

/** Runs one scene; an error is noted and the next scene goes on. */
async function scene(name, fn) {
  try { await fn(); } catch (e) {
    failures.push({ scene: name, error: e.message.split('\n')[0] });
    console.warn('  FAILED scene ' + name + ': ' + e.message.split('\n')[0]);
  }
}

// ------------------------------------------------------------------------------------------------ form helpers

async function pick(page, name, value) {
  await page.locator(`label:has(> input[name="${name}"][value="${value}"])`).first().click();
}

async function setSwitch(page, id, on) {
  const box = page.locator('#' + id);
  if ((await box.isChecked()) !== on) await page.locator(`label:has(> #${id})`).click();
}

async function setValue(page, selector, value) {
  await page.$eval(selector, (el, v) => {
    el.value = v;
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }, value);
}

async function save(page) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), page.locator('.mv-btn-row button.mat-btn--primary[type=submit]').click()]);
  await settle(page);
  const error = await page.locator('.mat-alert--danger, .mat-field.is-invalid .mat-error, .mat-error-summary').allInnerTexts().catch(() => []);
  const text = error.map((t) => t.trim()).filter(Boolean);
  if (text.length) throw new Error('form not saved: ' + text.join(' | '));
}

/** Confirms the MatUi dialog of a data-confirm button. */
async function confirmDialog(page) {
  const ok = page.locator('dialog[open] .mat-btn--primary, dialog[open] .mat-btn--danger').last();
  await ok.waitFor();
  await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), ok.click()]);
  await settle(page);
}

/** Fills the option rows of the options editor (creation and question editor): row i gets [text, note]; rows are added with the add button. */
async function fillOptions(page, options) {
  for (let i = 0; i < options.length; i++) {
    const [text, note] = Array.isArray(options[i]) ? options[i] : [options[i], ''];
    if ((await page.locator('input[name="OptionText"]').count()) <= i) await page.locator('[data-option-add]').click();
    await page.locator('input[name="OptionText"]').nth(i).fill(text);
    if (note) await page.locator('input[name="OptionNote"]').nth(i).fill(note);
  }
}

/** Opens the folded box (<details>) that holds the given element. */
async function unfold(page, selector) {
  await page.$eval(selector, (el) => { for (let d = el.closest('details'); d; d = d.parentElement && d.parentElement.closest('details')) d.open = true; });
}

/** The Friday after today as yyyy-MM-dd (the end of a poll must lie in the future). */
function nextFriday() {
  const d = new Date();
  d.setDate(d.getDate() + ((5 - d.getDay() + 7) % 7 || 7));
  return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
}

const idOf = (url) => Number(new URL(url).searchParams.get('id'));

/**
 * Creates a poll on /Polls/Edit (title, description, settings and the first question) and returns { id, token }.
 * first = { kind, text, options: [..], budget, abstain, fromVoters }
 */
async function createPoll(page, p, { shootNew } = {}) {
  await go(page, '/Polls/Edit');
  if (shootNew) await shootNew();
  if (p.image) await page.setInputFiles('#HeaderImage', p.image);
  await page.fill('#Title', p.title);
  if (p.description) await page.fill('#Description', p.description);
  await pick(page, 'Kind', p.first.kind);
  if (p.first.text) await page.fill('#QuestionText', p.first.text);
  if (p.first.fromVoters) await pick(page, 'DrawFromVoters', 'true');
  if (p.first.options) await fillOptions(page, p.first.options);
  if (p.first.budget) await page.fill('#PointsBudget', String(p.first.budget));
  if (p.first.abstain) await setSwitch(page, 'AllowAbstain', true);
  // the settings are folded behind "Einstellungen anpassen"
  await unfold(page, '#AllowChange');
  await pick(page, 'Results', p.results || 'AfterVote');
  await pick(page, 'Names', p.names || 'Anonymous');
  await setSwitch(page, 'AllowChange', p.allowChange !== false);
  if (p.closesDate) await setValue(page, '#ClosesDate', p.closesDate);
  if (p.closesTime) await setValue(page, '#ClosesTime', p.closesTime);
  await setSwitch(page, 'OpenNow', p.open !== false);
  await save(page);
  const id = idOf(page.url());
  const token = await page.locator('a[href^="/v/"]').first().getAttribute('href');
  return { id, token: token.split('/')[2] };
}

/** The ids of the questions of a poll, in their order. */
async function questionIds(page, pollId) {
  await go(page, `/Polls/Questions?id=${pollId}`);
  const hrefs = await page.locator('a.mv-name').evaluateAll((as) => as.map((a) => a.getAttribute('href')));
  return hrefs.map((h) => Number(new URL(h, 'http://x').searchParams.get('question')));
}

/** Adds (question = null) or changes a question: q = { kind, text, description, options: [[text, note]], required, shuffle, abstain, max, budget, ratingMax, drawCount, fromVoters } */
async function saveQuestion(page, pollId, questionId, q) {
  await go(page, `/Polls/Question?id=${pollId}` + (questionId ? `&question=${questionId}` : ''));
  if (q.kind) await pick(page, 'Kind', q.kind);
  if (q.text) await page.fill('#Text', q.text);
  if (q.description) await page.fill('#Description', q.description);
  if (q.fromVoters !== undefined) await pick(page, 'DrawFromVoters', String(q.fromVoters));
  if (q.options) await fillOptions(page, q.options);
  if (q.required !== undefined) await setSwitch(page, 'Required', q.required);
  if (q.shuffle !== undefined) await setSwitch(page, 'ShuffleOptions', q.shuffle);
  if (q.abstain !== undefined) await setSwitch(page, 'AllowAbstain', q.abstain);
  if (q.max !== undefined) await page.fill('#MaxChoices', String(q.max));
  if (q.budget !== undefined) await page.fill('#PointsBudget', String(q.budget));
  if (q.ratingMax !== undefined) await page.fill('#RatingMax', String(q.ratingMax));
  if (q.drawCount !== undefined) await page.fill('#DrawCount', String(q.drawCount));
  await save(page);
}

// ------------------------------------------------------------------------------------------------ the ballot

/**
 * Fills the ballot of /v/<token> and sends it. answers: one entry per answerable question (in their order):
 *   'yes'|'no'|'abstain' · ['Option', ...] (choice) · { 'Option': points } (points) · { 'Option': stars } with stars: true · ['A','B',...] with rank: true
 *   · 'text' · true (join the draw) · null (leave empty)
 */
async function fillBallot(page, { name, answers }) {
  const sections = page.locator('section.mv-question:has(fieldset.mv-question__set)');
  const n = await sections.count();
  for (let i = 0; i < n && i < answers.length; i++) {
    const a = answers[i];
    if (a === null || a === undefined) continue;
    const s = sections.nth(i);
    if (await s.locator('.mv-yesno').count()) {
      await s.locator(`label:has(> input[value="${a}"])`).click();
    } else if (await s.locator('.mv-options-vote').count()) {
      for (const text of [].concat(a)) await s.locator('label.mat-choice', { hasText: text }).first().click();
    } else if (await s.locator('.mv-points').count()) {
      for (const [text, pts] of Object.entries(a)) {
        const row = s.locator('.mv-points__row', { hasText: text }).first();
        await row.locator('input').fill(String(pts));
        await row.locator('input').dispatchEvent('input');
      }
    } else if (await s.locator('.mv-ratings').count()) {
      for (const [text, stars] of Object.entries(a.stars)) {
        const set = s.locator('fieldset.mv-rating', { hasText: text }).first();
        const max = await set.locator('input.mat-rating__input').count() - 1;
        const strip = set.locator('.mat-rating__stars');
        // a click by position inside the strip (Playwright scrolls it into view and waits until it stands still; a click measured by hand
        // during a smooth scroll lands on the wrong row)
        const box = await strip.boundingBox();
        await strip.click({ position: { x: box.width * (stars - 0.5) / max, y: box.height / 2 } });
      }
    } else if (await s.locator('.mv-ranking').count()) {
      // the order of the hidden inputs is the ranking; the list is put into the wanted order (as dragging would)
      await s.locator('.mv-ranking').evaluate((ol, order) => {
        const items = [...ol.querySelectorAll('li.mat-item')];
        order.forEach((t) => { const li = items.find((x) => x.textContent.includes(t)); if (li) ol.appendChild(li); });
        ol.dispatchEvent(new Event('change', { bubbles: true }));
      }, a.rank);
    } else if (await s.locator('textarea').count()) {
      await s.locator('textarea').fill(a);
    } else if (await s.locator('.mv-join').count()) {
      if (a === true) await s.locator('label.mv-join').click();
    }
  }
  // the name: at the top, or (a poll without names) under "join the draw", shown once the voter joins
  const field = page.locator('input[name="VoterName"]:visible');
  if (name && await field.count()) await field.first().fill(name);
}

async function submitBallot(page) {
  await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), page.locator('.mv-ballot__bar button[type=submit]').click()]);
  await settle(page);
  if (!(await page.locator('.mv-state').count())) {
    const errs = (await page.locator('.mat-error, .mat-alert').allInnerTexts()).map((t) => t.trim()).filter(Boolean);
    throw new Error('ballot not counted: ' + errs.join(' | '));
  }
}

// ------------------------------------------------------------------------------------------------ demo content

/** A banner for the header image of a poll, drawn by the browser itself (a gradient with soft shapes and a title). */
async function makeBanner(file) {
  const page = await browser.newPage({ viewport: { width: 1600, height: 520 }, deviceScaleFactor: 1 });
  await page.setContent(`<!doctype html><html><head><style>
    html,body{margin:0;width:1600px;height:520px;overflow:hidden;font-family:"Segoe UI",system-ui,sans-serif}
    .b{position:relative;width:100%;height:100%;background:linear-gradient(120deg,#3b0a45 0%,#8e1a73 38%,#c2189b 62%,#f06292 100%)}
    .c{position:absolute;border-radius:50%;filter:blur(2px)}
    .c1{width:620px;height:620px;right:-120px;top:-260px;background:radial-gradient(circle,#ffb3e6 0%,rgba(255,179,230,0) 70%);opacity:.55}
    .c2{width:520px;height:520px;left:-160px;bottom:-300px;background:radial-gradient(circle,#7c4dff 0%,rgba(124,77,255,0) 70%);opacity:.6}
    .grid{position:absolute;inset:0;background-image:radial-gradient(rgba(255,255,255,.18) 1.5px,transparent 1.5px);background-size:28px 28px;mask-image:linear-gradient(90deg,transparent,#000 60%)}
    .t{position:absolute;left:96px;bottom:92px;color:#fff}
    .t small{display:block;font-size:30px;letter-spacing:.18em;text-transform:uppercase;opacity:.85;margin-bottom:10px}
    .t b{font-size:96px;font-weight:700;letter-spacing:-.02em}
    .box{position:absolute;right:150px;top:110px;width:230px;height:300px;border-radius:26px;background:rgba(255,255,255,.14);border:2px solid rgba(255,255,255,.35)}
    .box:before{content:"";position:absolute;left:50%;top:-22px;transform:translateX(-50%);width:120px;height:14px;border-radius:7px;background:rgba(255,255,255,.7)}
    .tick{position:absolute;right:205px;top:205px;width:120px;height:60px;border-left:16px solid #fff;border-bottom:16px solid #fff;transform:rotate(-45deg);border-radius:4px}
  </style></head><body><div class="b"><div class="grid"></div><div class="c c1"></div><div class="c c2"></div>
  <div class="box"></div><div class="tick"></div>
  <div class="t"><small>Sportverein Grün-Weiß 1921 e.V.</small><b>Vorstandswahl 2027</b></div></div></body></html>`);
  await page.screenshot({ path: file });
  await page.close();
}

const VOTERS = [
  { name: 'Anna Becker' },
  { name: 'Jonas Weber' },
  { name: 'Lea Hoffmann' },
  { name: 'Mehmet Yılmaz' },
  { name: 'Sophie Schulz', phone: true },
  { name: 'Lukas Neumann' },
];

// one ballot per voter for the multi-kind poll "Teamevent 2027"
const TEAM_BALLOTS = [
  ['Kletterwald im Harz', 'yes', ['19. Juni', '26. Juni'], { 'Grillabend am See': 5, 'Workshop Teamwork': 2, 'Stadtführung': 0, 'Bootstour': 3 },
    { stars: { 'Gutes Essen': 5, 'Sport und Bewegung': 4, 'Zeit zum Reden': 4, 'Übernachtung': 2 } }, { rank: ['Italienisch', 'Burger & BBQ', 'Griechisch', 'Veganes Buffet'] },
    'Bitte an die Kolleginnen und Kollegen mit Rollstuhl denken – der Ort sollte barrierefrei sein.', true],
  ['Kanutour auf der Lahn', 'yes', ['26. Juni', '3. Juli'], { 'Grillabend am See': 4, 'Workshop Teamwork': 0, 'Stadtführung': 2, 'Bootstour': 4 },
    { stars: { 'Gutes Essen': 4, 'Sport und Bewegung': 5, 'Zeit zum Reden': 3, 'Übernachtung': 3 } }, { rank: ['Burger & BBQ', 'Griechisch', 'Italienisch', 'Veganes Buffet'] },
    'Nicht zu früh starten, gern ab 10 Uhr.', true],
  ['Kletterwald im Harz', 'abstain', ['19. Juni'], { 'Grillabend am See': 6, 'Workshop Teamwork': 0, 'Stadtführung': 4, 'Bootstour': 0 },
    { stars: { 'Gutes Essen': 5, 'Sport und Bewegung': 2, 'Zeit zum Reden': 5, 'Übernachtung': 1 } }, { rank: ['Veganes Buffet', 'Italienisch', 'Griechisch', 'Burger & BBQ'] },
    null, false],
  ['Escape Room & Pizza', 'no', ['3. Juli', '10. Juli'], { 'Grillabend am See': 3, 'Workshop Teamwork': 3, 'Stadtführung': 2, 'Bootstour': 2 },
    { stars: { 'Gutes Essen': 3, 'Sport und Bewegung': 3, 'Zeit zum Reden': 4, 'Übernachtung': 4 } }, { rank: ['Griechisch', 'Italienisch', 'Burger & BBQ', 'Veganes Buffet'] },
    'Vegetarische Optionen wären super.', true],
  ['Kletterwald im Harz', 'yes', ['26. Juni'], { 'Grillabend am See': 2, 'Workshop Teamwork': 0, 'Stadtführung': 3, 'Bootstour': 5 },
    { stars: { 'Gutes Essen': 4, 'Sport und Bewegung': 4, 'Zeit zum Reden': 5, 'Übernachtung': 3 } }, { rank: ['Italienisch', 'Griechisch', 'Veganes Buffet', 'Burger & BBQ'] },
    'Fotos machen und hinterher teilen!', true],
  ['Weinwanderung an der Mosel', 'yes', ['19. Juni', '10. Juli'], { 'Grillabend am See': 5, 'Workshop Teamwork': 1, 'Stadtführung': 1, 'Bootstour': 3 },
    { stars: { 'Gutes Essen': 5, 'Sport und Bewegung': 1, 'Zeit zum Reden': 5, 'Übernachtung': 5 } }, { rank: ['Italienisch', 'Veganes Buffet', 'Griechisch', 'Burger & BBQ'] },
    null, false],
];

const FILM = ['Der letzte Leuchtturm', 'Ein Sommer in Lindau', 'Drei Tage Montag', 'Madame Klee zieht um', 'Sterne über Orbit 9'];
const FILM_BALLOTS = [['Sterne über Orbit 9'], ['Ein Sommer in Lindau'], ['Sterne über Orbit 9'], ['Der letzte Leuchtturm'], ['Drei Tage Montag'], ['Sterne über Orbit 9']];
const BOARD_BALLOTS = [
  [['Dr. Sabine Krüger'], 'yes', ['Paul Schneider', 'Fatma Aydın', 'Nils Brandt']],
  [['Thomas Wagner'], 'yes', ['Paul Schneider', 'Clara Vogel']],
  [['Dr. Sabine Krüger'], 'abstain', ['Fatma Aydın', 'Clara Vogel', 'Nils Brandt']],
  [['Aylin Demir'], 'no', ['Paul Schneider']],
  [['Dr. Sabine Krüger'], 'yes', ['Fatma Aydın', 'Nils Brandt']],
  [['Dr. Sabine Krüger'], 'yes', ['Paul Schneider', 'Fatma Aydın', 'Clara Vogel']],
];
const SUMMER_BALLOTS = [
  [{ stars: { 'Essen & Getränke': 5, 'Musik': 4, 'Kinderprogramm': 5, 'Organisation': 4 } }, 'yes', 'Die Hüpfburg war der Hit!'],
  [{ stars: { 'Essen & Getränke': 4, 'Musik': 3, 'Kinderprogramm': 4, 'Organisation': 5 } }, 'yes', 'Nächstes Mal mehr Schattenplätze.'],
  [{ stars: { 'Essen & Getränke': 3, 'Musik': 5, 'Kinderprogramm': 3, 'Organisation': 4 } }, 'no', null],
];

// ------------------------------------------------------------------------------------------------ the run

(async () => {
  browser = await chromium.launch({ ...__launchTarget('msedge'), headless: true });
  const banner = path.join(OUT, '_banner-vorstandswahl.png');
  await makeBanner(banner);

  const polls = {};
  const desk = await context({ label: 'owner' });
  const page = desk.page;

  console.log('signed out');
  await scene('landing', async () => {
    await go(page, '/');
    await shot(page, '01-landing');
    const p = await context({ phone: true, label: 'guest-phone' });
    await go(p.page, '/');
    await shot(p.page, '01-landing');
    await go(p.page, '/Account/Register');
    await shot(p.page, '02-setup');
    await p.ctx.close();
    const d = await context({ dark: true, label: 'guest-dark' });
    await go(d.page, '/');
    await shot(d.page, '01-landing');
    await d.ctx.close();
  });

  await scene('setup', async () => {
    await go(page, '/Account/Register');
    await shot(page, '02-setup');
    // the empty form sent: the validation state
    await page.locator('form.mat-form button[type=submit]').click();
    await settle(page);
    await shot(page, '02-setup-errors', { full: false });
    await page.fill('#DisplayName', 'Matthias');
    await page.fill('#Email', EMAIL);
    await page.fill('#Password', PASSWORD);
    await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), page.locator('form.mat-form button[type=submit]').click()]);
    await settle(page);
    if (!page.url().includes('/Polls')) throw new Error('registration did not reach /Polls: ' + page.url());
  });
  if (failures.some((f) => f.scene === 'setup')) throw new Error('the first account could not be registered (is the database fresh?)');

  const state = await desk.ctx.storageState();
  const phoneOwner = await context({ phone: true, state, label: 'owner-phone' });
  const darkOwner = await context({ dark: true, state, label: 'owner-dark' });
  const darkPhoneOwner = await context({ phone: true, dark: true, state, label: 'owner-phone-dark' });

  console.log('empty');
  await scene('polls-empty', async () => {
    await go(page, '/Polls');
    await shot(page, '03-polls-empty');
    await go(phoneOwner.page, '/Polls');
    await shot(phoneOwner.page, '03-polls-empty');
  });

  console.log('content');
  await scene('teamevent', async () => {
    polls.team = await createPoll(page, {
      title: 'Teamevent 2027',
      description: 'Unser Sommer-Teamevent steht an! Stimmt bis Ende Januar ab, wohin es geht, wann es passt und was auf keinen Fall fehlen darf.',
      names: 'Optional',
      results: 'AfterVote',
      first: { kind: 'SingleChoice', text: 'Wohin soll der Ausflug gehen?', options: ['Kletterwald im Harz', 'Kanutour auf der Lahn', 'Escape Room & Pizza', 'Weinwanderung an der Mosel'] },
    }, {
      shootNew: async () => {
        await shot(page, '04-poll-new');
        await go(phoneOwner.page, '/Polls/Edit');
        await shot(phoneOwner.page, '04-poll-new');
        await go(darkOwner.page, '/Polls/Edit');
        await shot(darkOwner.page, '04-poll-new');
        // the validation state of an empty new poll
        await phoneOwner.page.locator('.mv-btn-row button.mat-btn--primary[type=submit]').click();
        await settle(phoneOwner.page);
        await shot(phoneOwner.page, '04-poll-new-errors', { full: false });
      },
    });
    const [q1] = await questionIds(page, polls.team.id);
    await saveQuestion(page, polls.team.id, q1, {
      description: 'Alle Ziele sind mit dem Bus in höchstens zwei Stunden erreichbar.',
      options: [['Kletterwald im Harz', 'Hochseilgarten mit 8 Parcours, auch für Einsteiger'], ['Kanutour auf der Lahn', '12 km gemütlich paddeln, mit Picknick'],
        ['Escape Room & Pizza', 'Drei Räume in Frankfurt, danach Pizza für alle'], ['Weinwanderung an der Mosel', 'Rundweg mit Weinprobe, ca. 9 km']],
    });
    await go(page, `/Polls/Question?id=${polls.team.id}`);
    await shot(page, '05-question-new');
    await saveQuestion(page, polls.team.id, null, { kind: 'YesNo', text: 'Dürfen Partnerinnen und Partner mitkommen?', abstain: true });
    await saveQuestion(page, polls.team.id, null, {
      kind: 'MultipleChoice', text: 'Welche Termine passen dir?', description: 'Wähle bis zu zwei Freitage.', max: 2,
      options: ['12. Juni', '19. Juni', '26. Juni', '3. Juli', '10. Juli'],
    });
    await saveQuestion(page, polls.team.id, null, {
      kind: 'Points', text: 'Verteile 10 Punkte auf das Rahmenprogramm', budget: 10,
      options: [['Grillabend am See', 'mit Lagerfeuer'], 'Workshop Teamwork', 'Stadtführung', 'Bootstour'],
    });
    await saveQuestion(page, polls.team.id, null, {
      kind: 'Rating', text: 'Wie wichtig ist dir …', ratingMax: 5, required: false,
      options: ['Gutes Essen', 'Sport und Bewegung', 'Zeit zum Reden', 'Übernachtung'],
    });
    await saveQuestion(page, polls.team.id, null, {
      kind: 'Ranking', text: 'Bring die Küche in deine Reihenfolge', options: ['Italienisch', 'Griechisch', 'Veganes Buffet', 'Burger & BBQ'],
    });
    await saveQuestion(page, polls.team.id, null, { kind: 'Text', text: 'Was sollten wir unbedingt beachten?', required: false, description: 'Allergien, Wünsche, Ideen – alles hilft.' });
    await saveQuestion(page, polls.team.id, null, {
      kind: 'Draw', text: 'Verlosung: zwei Gutscheine für das Lieblingsrestaurant', fromVoters: true, drawCount: 2,
      description: 'Wer mitmacht, landet im Lostopf. Die Ziehung ist beim nächsten Teammeeting.',
    });
  });

  await scene('filmabend', async () => {
    polls.film = await createPoll(page, {
      title: 'Filmabend Freitag',
      description: 'Wir treffen uns um 20 Uhr bei Lena. Die Vorauswahl steht – welcher Film soll es werden?',
      names: 'Optional', results: 'Always', closesDate: nextFriday(), closesTime: '18:00',
      first: { kind: 'SingleChoice', text: 'Welchen Film schauen wir?', options: FILM },
    });
    const [q1] = await questionIds(page, polls.film.id);
    await saveQuestion(page, polls.film.id, q1, {
      options: [['Der letzte Leuchtturm', '2023 · Drama · 3 Std.'], ['Ein Sommer in Lindau', '2006 · Drama · 2 Std. 17 Min.'], ['Drei Tage Montag', '2022 · Sci-Fi-Komödie · 2 Std. 19 Min.'],
        ['Madame Klee zieht um', '2001 · Komödie · 2 Std. 2 Min.'], ['Sterne über Orbit 9', '2024 · Science-Fiction · 2 Std. 46 Min.']],
    });
    await saveQuestion(page, polls.film.id, null, {
      kind: 'Draw', text: 'Wer bringt das Popcorn mit?', drawCount: 1, options: ['Lena', 'Kai', 'Miriam', 'Ole', 'Paula'],
    });
  });

  await scene('vorstandswahl', async () => {
    polls.board = await createPoll(page, {
      title: 'Vorstandswahl 2027',
      description: 'Geheime Wahl auf der Mitgliederversammlung am 24. Januar 2027. Euer Name kommt nur auf die Liste der Wählenden – niemand sieht, wie ihr gewählt habt.',
      names: 'Secret', results: 'AfterClose', allowChange: false, image: banner,
      first: { kind: 'SingleChoice', text: 'Wer soll den Vorsitz übernehmen?', options: ['Dr. Sabine Krüger', 'Thomas Wagner', 'Aylin Demir'] },
    });
    await saveQuestion(page, polls.board.id, null, { kind: 'YesNo', text: 'Entlastung des bisherigen Vorstands', abstain: true });
    await saveQuestion(page, polls.board.id, null, {
      kind: 'MultipleChoice', text: 'Beisitzerinnen und Beisitzer', description: 'Bis zu drei Stimmen.', max: 3,
      options: ['Paul Schneider', 'Fatma Aydın', 'Clara Vogel', 'Nils Brandt'],
    });
  });

  await scene('sommerfest', async () => {
    polls.summer = await createPoll(page, {
      title: 'Sommerfest 2026 – Rückblick', description: 'Danke fürs Mitfeiern! Wie hat es euch gefallen?', results: 'Always',
      first: { kind: 'Rating', text: 'Wie fandest du …', options: ['Essen & Getränke', 'Musik', 'Kinderprogramm', 'Organisation'] },
    });
    await saveQuestion(page, polls.summer.id, null, { kind: 'YesNo', text: 'Sollen wir das Fest wieder im Stadtpark feiern?' });
    await saveQuestion(page, polls.summer.id, null, { kind: 'Text', text: 'Was können wir besser machen?', required: false });
  });

  await scene('weihnachtsfeier', async () => {
    polls.xmas = await createPoll(page, {
      title: 'Weihnachtsfeier 2027', description: 'Noch in Vorbereitung.', open: false,
      first: { kind: 'MultipleChoice', text: 'Welche Location gefällt dir?', options: ['Brauhaus am Markt', 'Hütte am Waldrand', 'Bowlingcenter'] },
    });
  });

  console.log('voting');
  const voters = [];
  for (let i = 0; i < VOTERS.length; i++) {
    const v = VOTERS[i];
    const c = await context({ phone: !!v.phone, label: 'voter-' + (i + 1) });
    voters.push(c);
    await scene('vote-team-' + (i + 1), async () => {
      await go(c.page, `/v/${polls.team.token}`);
      const b = TEAM_BALLOTS[i];
      // the "draw only" name of an anonymous poll: names are optional here, Lea and Lukas leave it empty
      await fillBallot(c.page, { name: i === 2 || i === 5 ? null : v.name, answers: b });
      if (i === 0) await shot(c.page, '29-ballot-team-filled');
      await submitBallot(c.page);
      if (i === 0 || v.phone) await shot(c.page, '32-ballot-thanks');
    });
    await scene('vote-film-' + (i + 1), async () => {
      await go(c.page, `/v/${polls.film.token}`);
      await fillBallot(c.page, { name: i % 2 ? v.name : null, answers: [FILM_BALLOTS[i]] });
      await submitBallot(c.page);
    });
    await scene('vote-board-' + (i + 1), async () => {
      await go(c.page, `/v/${polls.board.token}`);
      await fillBallot(c.page, { name: v.name, answers: BOARD_BALLOTS[i] });
      await submitBallot(c.page);
      if (v.phone) await shot(c.page, '32-ballot-secret-thanks');
    });
    if (i < SUMMER_BALLOTS.length) {
      await scene('vote-summer-' + (i + 1), async () => {
        await go(c.page, `/v/${polls.summer.token}`);
        await fillBallot(c.page, { answers: SUMMER_BALLOTS[i] });
        await submitBallot(c.page);
      });
    }
  }

  await scene('close-summer', async () => {
    await go(page, `/Polls/Results?id=${polls.summer.id}`);
    await page.locator('.mv-statebar__action button[value=closed]').click();
    await page.locator('dialog[open]').waitFor();
    await page.waitForTimeout(400);
    await shot(page, '48-confirm-close', { full: false });
    await confirmDialog(page);
  });

  await scene('draws', async () => {
    await go(page, `/Polls/Results?id=${polls.team.id}`);
    await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), page.locator('form.mv-draw__action button[type=submit]').first().click()]);
    // the page comes back at #q<question> (the draw card) and runs the names through the winner rows
    await page.waitForTimeout(500);
    await shot(page, '21-results-draw-reveal', { full: false });
    await page.waitForTimeout(5000);
    await shot(page, '21-results-draw-landed', { full: false });
    await go(page, `/Polls/Results?id=${polls.film.id}`);
    await Promise.all([page.waitForNavigation({ waitUntil: 'load' }), page.locator('form.mv-draw__action button[type=submit]').first().click()]);
    await page.waitForTimeout(5000);
  });

  console.log('signed-out pages');
  await scene('login', async () => {
    const g = await context({ label: 'guest' });
    await go(g.page, '/Account/Login');
    await shot(g.page, '06-login');
    await go(g.page, '/Account/Register');
    await shot(g.page, '06-register-closed');
    await go(g.page, '/');
    await shot(g.page, '01-landing-after-setup');
    await g.ctx.close();
    const p = await context({ phone: true, label: 'guest-phone' });
    await go(p.page, '/Account/Login');
    await shot(p.page, '06-login');
    await p.ctx.close();
  });

  console.log('owner pages');
  const ownerPages = async (o) => {
    await go(o.page, '/Polls');
    await shot(o.page, '07-polls');
    await go(o.page, `/Polls/Edit?id=${polls.team.id}`);
    await shot(o.page, '08-poll-general');
    await go(o.page, `/Polls/Questions?id=${polls.team.id}`);
    await shot(o.page, '10-questions');
    await go(o.page, `/Polls/Share?id=${polls.team.id}`);
    await shot(o.page, '20-share');
    await go(o.page, `/Polls/Results?id=${polls.team.id}`);
    await page.waitForTimeout(300);
    await shot(o.page, '21-results');
  };
  await scene('owner-desktop', () => ownerPages(desk));
  await scene('owner-phone', () => ownerPages(phoneOwner));
  await scene('owner-dark', () => ownerPages(darkOwner));
  await scene('owner-dark-phone', async () => {
    await go(darkPhoneOwner.page, '/Polls');
    await shot(darkPhoneOwner.page, '07-polls');
    await go(darkPhoneOwner.page, `/Polls/Results?id=${polls.team.id}`);
    await shot(darkPhoneOwner.page, '21-results');
  });

  await scene('menu-phone', async () => {
    await go(phoneOwner.page, '/Polls');
    await phoneOwner.page.locator('[data-nav-toggle]').click();
    await phoneOwner.page.waitForTimeout(500);
    await shot(phoneOwner.page, '07-menu-open', { full: false });
  });

  await scene('user-menu', async () => {
    await go(page, '/Polls');
    await page.locator('[data-menu-toggle="user-menu"]').click();
    await page.waitForTimeout(400);
    await shot(page, '07-user-menu', { full: false });
  });

  await scene('question-editors', async () => {
    const ids = await questionIds(page, polls.team.id);
    const names = ['12-question-single', '11-question-yesno', '13-question-multiple', '14-question-points', '15-question-rating', '16-question-ranking', '17-question-text', '18-question-draw-voters'];
    for (let i = 0; i < ids.length && i < names.length; i++) {
      await go(page, `/Polls/Question?id=${polls.team.id}&question=${ids[i]}`);
      await shot(page, names[i]);
    }
    await go(phoneOwner.page, `/Polls/Question?id=${polls.team.id}&question=${ids[0]}`);
    await shot(phoneOwner.page, '12-question-single');
    await go(darkOwner.page, `/Polls/Question?id=${polls.team.id}&question=${ids[0]}`);
    await shot(darkOwner.page, '12-question-single');
    const film = await questionIds(page, polls.film.id);
    await go(page, `/Polls/Question?id=${polls.film.id}&question=${film[1]}`);
    await shot(page, '19-question-draw-options');
  });

  await scene('other-polls', async () => {
    await go(page, `/Polls/Edit?id=${polls.board.id}`);
    await shot(page, '09-poll-general-image');
    await go(page, `/Polls/Results?id=${polls.film.id}`);
    await shot(page, '22-results-film');
    await go(page, `/Polls/Results?id=${polls.board.id}`);
    await shot(page, '23-results-secret');
    await go(page, `/Polls/Results?id=${polls.summer.id}`);
    await shot(page, '24-results-closed');
    await go(page, `/Polls/Results?id=${polls.xmas.id}`);
    await shot(page, '25-results-draft');
    await go(page, `/Polls/Ballots?id=${polls.team.id}`);
    await shot(page, '26-ballots');
    await go(page, `/Polls/Ballots?id=${polls.board.id}`);
    await shot(page, '27-ballots-secret');
    await go(page, `/Polls/Share?id=${polls.board.id}`);
    await shot(page, '20-share-secret');
    await go(page, `/Polls/Present?id=${polls.team.id}`);
    await page.waitForTimeout(500);
    await shot(page, '28-present');
    // more than three questions start one by one; the same poll with all questions at once
    await page.locator('[data-present-mode="all"]').click();
    await page.waitForTimeout(400);
    await shot(page, '28-present-all');
    await page.evaluate(() => localStorage.removeItem('mv.present.mode')); // back to the default of each poll
    await go(page, `/Polls/Present?id=${polls.film.id}`);
    await page.waitForTimeout(500);
    await shot(page, '28-present-film');
  });

  await scene('present-dark', async () => {
    await go(darkOwner.page, `/Polls/Present?id=${polls.team.id}`);
    await darkOwner.page.waitForTimeout(500);
    await shot(darkOwner.page, '28-present');
  });

  console.log('public pages');
  await scene('ballots-guest', async () => {
    for (const opt of [{}, { phone: true }, { dark: true }, { phone: true, dark: true }]) {
      const g = await context({ ...opt, label: 'guest-ballot' });
      await go(g.page, `/v/${polls.team.token}`);
      await shot(g.page, '29-ballot-team');
      await go(g.page, `/v/${polls.board.token}`);
      await shot(g.page, '30-ballot-secret');
      if (opt.phone && !opt.dark) {
        await go(g.page, `/v/${polls.film.token}`);
        await shot(g.page, '31-ballot-film');
        await go(g.page, `/v/${polls.summer.token}`);
        await shot(g.page, '35-ballot-closed');
        await go(g.page, `/v/${polls.xmas.token}`);
        await shot(g.page, '36-ballot-draft');
        // the ballot sent without the required answers
        await go(g.page, `/v/${polls.team.token}`);
        await g.page.locator('.mv-ballot__bar button[type=submit]').click();
        await settle(g.page, 800);
        await shot(g.page, '29-ballot-team-errors');
      }
      if (!opt.phone && !opt.dark) {
        await go(g.page, `/v/${polls.film.token}`);
        await shot(g.page, '31-ballot-film');
        await go(g.page, `/v/${polls.film.token}/results`);
        await shot(g.page, '34-public-results-film');
      }
      await g.ctx.close();
    }
  });

  await scene('voted-states', async () => {
    const v1 = voters[0].page;
    await go(v1, `/v/${polls.team.token}`);
    await shot(v1, '33-ballot-already');
    await go(v1, `/v/${polls.team.token}?change=true`);
    await shot(v1, '33-ballot-change');
    await go(v1, `/v/${polls.team.token}/results`);
    await shot(v1, '34-public-results');
    const v5 = voters[4].page; // the phone
    await go(v5, `/v/${polls.team.token}/results`);
    await shot(v5, '34-public-results');
    await go(v5, `/v/${polls.board.token}`);
    await shot(v5, '33-ballot-secret-already');
    // dark: the same voter cookie in a dark context
    for (const [i, phone] of [[0, false], [4, true]]) {
      const st = await voters[i].ctx.storageState();
      const d = await context({ phone, dark: true, state: st, label: 'voter-dark' });
      await go(d.page, `/v/${polls.team.token}/results`);
      await shot(d.page, '34-public-results');
      await go(d.page, `/v/${polls.team.token}`);
      await shot(d.page, '33-ballot-already');
      await d.ctx.close();
    }
  });

  console.log('account + admin');
  await scene('admin-users-create', async () => {
    for (const u of [{ name: 'Julia Richter', email: 'julia.richter@example.com', role: 'User' }, { name: 'Tobias Lange', email: 'tobias.lange@example.com', role: 'Admin' }]) {
      await go(page, '/Admin/Users/Edit');
      await page.fill('#DisplayName', u.name);
      await page.fill('#Email', u.email);
      await pick(page, 'Role', u.role);
      await page.fill('#Password', PASSWORD);
      await save(page);
    }
  });
  await scene('account-admin', async () => {
    const list = [
      ['/Account', '37-account'], ['/Account/Password', '38-account-password'], ['/Account/Data', '39-account-data'],
      ['/Admin/System', '40-admin-system'], ['/Admin/Users', '41-admin-users'], ['/Admin/Users/Edit', '43-admin-user-new'],
      ['/Admin/Connections', '44-admin-connections'], ['/About', '45-about'],
    ];
    for (const [url, name] of list) { await go(page, url); await shot(page, name); }
    const href = await (async () => { await go(page, '/Admin/Users'); return page.locator('a[href^="/Admin/Users/Edit?id="]').nth(1).getAttribute('href'); })();
    await go(page, href);
    await shot(page, '42-admin-user-edit');
    await go(phoneOwner.page, '/Admin/Users');
    await shot(phoneOwner.page, '41-admin-users');
    await go(darkOwner.page, '/Account');
    await shot(darkOwner.page, '37-account');
  });

  await scene('errors', async () => {
    await go(page, '/gibt-es-nicht', { expect404: true });
    await shot(page, '46-error-404');
    await go(page, '/Polls/Edit?id=987654', { expect404: true });
    await shot(page, '47-poll-404');
    await go(page, '/v/00000000-0000-0000-0000-000000000000', { expect404: true });
    await shot(page, '47-link-404');
    const p = await context({ phone: true, label: 'guest-phone' });
    await go(p.page, '/v/00000000-0000-0000-0000-000000000000', { expect404: true });
    await shot(p.page, '47-link-404');
    await p.ctx.close();
  });

  await browser.close();

  fs.writeFileSync(path.join(OUT, 'console.json'), JSON.stringify({ problems, failures, shots, polls }, null, 2));
  console.log(`\n${shots.length} screenshots in ${OUT}`);
  if (problems.length) {
    console.log(`\n${problems.length} console/network problems:`);
    for (const p of problems) console.log(`  [${p.kind}] ${p.context} ${p.url}\n      ${p.text.split('\n')[0]}`);
  }
  if (failures.length) {
    console.log(`\n${failures.length} failed scenes:`);
    for (const f of failures) console.log(`  ${f.scene}: ${f.error}`);
    process.exit(1);
  }
})().catch(async (err) => {
  console.error(err);
  try { await browser.close(); } catch (e) { /* ignore */ }
  process.exit(1);
});

// On Windows, Playwright's own headless shell instead of Edge/Chrome: at start-up Edge checks whether the
// Windows account has a blank password by signing in without one, and that counts as a failed logon.
// Playwright gives every launch a fresh profile, so every run costs one, and ten lock the account.
// Elsewhere (CI on Linux) and without an installed headless shell the channel stays as it was.
function __launchTarget(channel) {
  if (process.platform !== 'win32') return { channel };
  const fs = process.getBuiltinModule('fs'), path = process.getBuiltinModule('path');
  const root = path.join(process.env.LOCALAPPDATA || '', 'ms-playwright');
  const shells = fs.existsSync(root) ? fs.readdirSync(root).filter(d => d.startsWith('chromium_headless_shell-')) : [];
  shells.sort((a, b) => Number(b.split('-')[1]) - Number(a.split('-')[1]));
  for (const d of shells) {
    const exe = path.join(root, d, 'chrome-headless-shell-win64', 'chrome-headless-shell.exe');
    if (fs.existsSync(exe)) return { executablePath: exe };
  }
  return { channel };
}
