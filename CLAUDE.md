# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What MatVote is

Polls, surveys and random draws through an **anonymous link**. The owner of a poll (an account) asks one or more questions and gives out the link `/v/<token>` (copy, share sheet,
QR code, presentation, invitation by mail); voters need no account and vote once per browser; the results appear live as charts.
Kinds of questions (`QuestionKind`): YesNo (+ abstain), SingleChoice, MultipleChoice (+ limit), Points (a budget spread over the options), Rating (stars per option),
Ranking (Borda count), Text, Draw (from the options, or among the voters who join with a name; plus the tie-break of the first place of any choice question by lot).
Part of the Mat family on **MatPlatform 2.4** (platform contract 2, the Mat app model, MatDesign `docs/APP-MODEL.md`): MatVote **consumes** `identity.oidc` (sign-in through
**MatIdentity**) and `mail.smtp` (invitations through **MatSMTP**), both optional and set by their environment variables; it provides nothing. A broker (**Mattiverse**) passes
the variables; *Administration → Connections* (`<mat-connections />`) shows them. It **contributes** the launcher MatVote (New poll, Open polls, All polls) and two admin widgets
(Polls, Active users) to a shell. MatVote works without any of the variables.

Stack: ASP.NET Core on **.NET 10**, C#, **Razor Pages**, EF Core + **PostgreSQL**, the **MatUi** toolkit of the sister project MatDesign (`wwwroot/matui`, 0.20.0, copied: never edit by hand),
QRCoder, plain JavaScript, no build step. Docker-first. Web port **7083** (pgAdmin 7090, local Postgres 7091; 7084–7089 belong to MatGit/MatContactHub). UI languages: English and German
(catalog in `Resources/Texts/*.json`). Accent: magenta `#c2189b` (white text 5.4:1; links in dark mode `#f57ad6`). The look is `airy` (`data-look` on `<html>` in every layout, MatDesign rule COLOR-12).

## Build / run / test

- **Build:** `dotnet build MatVote.slnx` (SDK 10, `global.json`). Expected: 0 warnings, 0 errors.
- **Tests:** `dotnet test`. The tests that need PostgreSQL run when `MATVOTE_TEST_DB` is set (an administrator connection string, e.g.
  `Host=localhost;Port=7091;Username=matvote;Password=matvote;Database=postgres` while the local stack runs); each test creates, migrates and drops a database of its own (this tests the migrations too).
  Without the variable those tests are skipped. `TextCatalogTests` checks that every text key of the code exists in English and German; `IconTests` that every `Ui.Icon` name is in a sprite.
  The UI culture of the machine may be German: never compare a test with an English text of the catalog unless it sets the language (`Languages.In`).
- **Run / test the app: always rebuild the container** (`./scripts/redeploy.ps1`, `-Clean` for empty volumes). CSS, JS and cshtml are baked into the image.
- **Real tests are end to end in a browser** (Playwright's own headless shell, see the `screenshots` skill): register `admin@example.com` / `Start12345`, create a poll with every kind,
  vote from several browser contexts (each has its own voter cookie), one a phone (390 px), look at results, draw, present, dark mode; collect console errors (the CSP shows up there).
  The stars of MatUi take a click by position (click the `.mat-rating__stars` at x = (value − ½) / max), not a click on the hidden radio. Scroll to the top before a full-page screenshot
  (a fixed element is otherwise drawn relative to the scroll position).
- **Migrations:** `dotnet ef migrations add <Name> -p src/MatVote -o Data/Migrations` (local tool in `dotnet-tools.json`; a design-time factory exists). Applied at start-up.
- **Icons:** `node tools/icons.js` (needs `playwright-core` through `NODE_PATH`) renders the PNG icons from the SVG sources; the logo sources are in `wwwroot/img/logo` and `docs/logo`.
- Write files with the editor tools, not with shell heredocs that contain apostrophes.

## Map

```
src/MatVote
  Program.cs                 composition root: services, cookie auth (+ MatIdentity), razor conventions (/Vote anonymous, /Admin admins), rate limits (sign-in; ballots 120/min per address), endpoints
  Infrastructure.cs          HealthCheck (--healthcheck), Database.MigrateWithRetry + SeedAdmin, SecurityHeaders (CSP: no inline script/style), MaintenanceService (every minute: close polls whose time ran out; every 6 h: housekeeping), EmptyStringBinderProvider
  Data/                      Entities.cs (User, UserSession, Poll, Question, QuestionOption, Ballot, Answer, Draw, DrawWinner, VoterRoll, PollImage, SystemSetting), AppDbContext.cs, Migrations/
  Services/Polls/            THE business layer, static classes (permission check in every function, not in the pages):
                             PollAccess (owned polls only, by token for the link; StatusOf = Open with a passed ClosesAt is Closed; ResultsVisible), Outcome<T>,
                             PollService (list (+ last ballot)/counts/recent/overview (running, drafts, ballots today, next to close), header of the tabs, create with the first question, update, open/close, duplicate, delete (soft), new token, reset, ballots list (+ answered questions per ballot), take a ballot out, close expired),
                             QuestionService (Check = the rules of every kind, Save with options kept by id (votes stay; another kind drops the answers), delete, move),
                             BallotService (the page of the link: Load with the voter's values and the shuffled options; Submit = every field checked against its question, one ballot per voter token),
                             ResultService (counting per kind, ties, draws, QuestionResult.TieBreak = the newest lot, only while the options that tie now are the ones it was drawn from; revision for the live update, CSV), DrawService (RandomNumberGenerator, winners stored with their labels),
                             InviteService (addresses parsed, mails queued through MailService; addresses kept nowhere), VoteEndpoints (/v/{token}/qr.svg|png, /v/{token}/header) + Links (public address; Short = without the scheme),
                             PollImageService (the optional header image: PNG/JPEG/WebP by magic bytes, never SVG, 5 MB; a table of its own so no poll query carries bytes; Poll.HeaderImageVersion in the address = cached for good)
  Services/Accounts/          Profiles (own account), UserAdmin (accounts for administrators; the last administrator stays)
  Services/Mail/MailService  MatSMTP through MailKit, queued in the background; off unless MATSMTP_HOST is set
  Services/Auth/             CurrentUser, PasswordService, SessionService (sessions in the DB), AccountService, ExternalSignInService (MatIdentity), AccountDataService (GDPR export/erase)
  Services/                  Ui (icons, logo, state pills (Status + StatusBusy), PollHome (draft → Questions, else Results), Count (key / keyOne), numbers), MenuService, InstanceService (numbers, settings, housekeeping),
                             ListModels (toolbar, pager), Dates (zones, ToUtc/ToFields, StampRelative "Heute, 14:05"), EmptyStateModel (+ StateCardModel, StateAction), Assets
  MatPlatform/               copy of the shared package (MatDesign 2.4.0; tools/matplatform-copy.js of MatDesign). Never edit here.
  Platform/                  MatVotePlatform (the description: tiles, settings, actions, consumes, launcher + quick actions, admin widgets), MatVoteIdentityUsers
  Controls/                  ONE code base per control: <mv-field> (text … choices (cards with an icon; compact tiles; a Choice can be Disabled alone + DescribedBy), stepper (unit), short, switch, date/time pickers, show-if),
                             <mv-buttons> (sticky), <mv-table>, <mv-tabs>/<mv-tab>
  Pages/Polls/               Index (list: overview tiles unfiltered, a title per state filter, quick starts on the first run), Edit (tab General (?kind= of the address checked by QuestionService.ParseKind); also the creation with the first question; handler Status = start/close/restart from the state bar of every tab), Questions (tab, list),
                             Question (one question: text → kind (folded "Change kind" once it exists) → the value of the kind → options → checks), _PollSettings (the settings in two groups: who votes, results + end), OptionsEditorModel, Share (tab Link: link, QR, web share, mail), Results (tab: live partial, draws, CSV, reset), Ballots (tab, list), Present (projector, _LayoutPublic)
  Pages/Error                every status code + exceptions: ErrorModel.Describe(code, failed path, signed in) = kind, texts, icon, frame (under /v/: _LayoutPublic, a 404 = "this link does not work", no button;
                             signed in: the shell; else _LayoutAuth; a 500 never the shell), drawn as _StateCard
  Pages/Vote/                Index (/v/{token}: the ballot ("Question 3 of 8" + the kind's hint above every title, a sticky bar with progress and send, errors listed at the top and under each title),
                             after voting a thank-you _StateCard instead of the ballot (?change=true opens it again where the poll allows a change, a secret ballot too), closed/draft as _StateCard,
                             a draw shows its winners in its own question; voter cookie "mv.voter" with the path of the link), Results (/v/{token}/results, as far as the poll allows; "Your choice" = ResultsView.Mine, "Vote now" for who has not voted)
  Pages/Shared/              _Layout (shell), _LayoutPublic (link and presentation, no menu; MatVote only at the foot, the offline badge in the corner), _LayoutAuth, _Prefs (language + theme side by side, at the foot of both), _Menu, _PollHead (tabs + state bar),
                             _PollTopActions (present + open the link, top bar of every tab), _Results (THE results partial, live), _Toolbar, _Pager, _Empty, _StateCard (a state instead of content: icon tile, title, text, actions), _OptionsEditor (THE option rows + paste box: creation and question editor), _KindHints (the sentence of the chosen kind under the compact tiles, pure CSS)
  wwwroot/css/app.css        the accent + the mv- patterns, in 16 banner sections with an owner each (1 tokens, 2 patterns: icon tile/line, surface, eyebrow, facts, state card, form column, date/count, 3 canvas, 4 shell, 5 poll head ...)
  Pages/Index                the start page: words left, a drawn result right (.mv-demo, built from the bars of the real results; one sentence for screen readers), four facts
  Pages/ResultsView.cs       the model of _Results (Won/Tied = who stands on the winner's panel, an open tie has none; Wide = which cards take the whole row of the two-column grid; owner or not, the fragment address of the live update, the draw to reveal, the projector (Large); Final, Empty; "At a glance" (Summary), ranking places, the line under a draw; VoterChoice = what this voter chose, for "Your choice")
  Resources/Texts/           the text catalog (en + de): Polls (+ Kind), Questions, Vote, Results (+ Draw, Present, Ballots, Csv), Share (+ Invite), About, Js (for scripts) ...
  wwwroot/js/poll-edit.js    option rows (add, move, remove, renumber), leaving the draw resets its source to "from a list", the line of the folded settings (words from EditModel.SettingsWords, same result as EditModel.Summary), Web Share button
  wwwroot/js/vote.js         the ballot: draft on the device (mv.draft.<token>), offline queue (mv.pending.<token>), progress of the bar, points left (pill + meter), limit of a multiple choice ("2 of 3 chosen"), first error focused, local closing time
  wwwroot/js/results.js      live update (?rev= → 204 or the new partial, MatUi.refresh; data-final = the final result, it stops), offline state, the reveal of a draw (rows land one by one; on the projector also a draw that comes with the live update), full screen, slides of the projector (all / one by one, arrow keys, mv.present.mode)
  wwwroot/sw.js              service worker: static cache, the pages of a link offline (mv-pages), offline.html; never the live fragment, the QR codes or a POST
tests/MatVote.Tests          PollTests (business layer on PostgreSQL + rules), PlatformTests/PlatformAppTests, AccountTests, ErrorPageTests, HeadlessInstallTests, TextCatalogTests (+ no text of another app), IconTests, UiTests (Ui/Dates helpers, mv-field/mv-buttons attributes), ResultsViewTests (at a glance, places, draw line), BallotViewTests (short link, answered questions, hints/progress of the ballot, "Your choice")
```

## Conventions

**Database (PostgreSQL)**: tables PascalCase and singular, key always `Id` BIGINT, every record has `CreateDate/CreateUserId/UpdateDate/UpdateUserId` (filled by `AppDbContext.SaveChanges`),
`UpdateState` (0 deleted, 1 created, 2 updated) for soft delete (`User`, `Poll`, `Ballot`), a `Token` (uuid) for a security key (`UserSession.Token`, `Poll.Token` = the link,
`Ballot.Token` = the voter). `Poll.Revision` goes up with every ballot and every change: the live update compares it.

**Anonymity**: a ballot is linked to nothing but the random voter token of a browser (cookie `mv.voter`, path `/v/<token>`, HttpOnly). No account, no address, no IP is stored with it.
A name is only what a voter types (poll setting `Names`, or to join a draw among the voters). A **secret ballot** (`VoterNames.Secret`, switched only before the first ballot) puts the name onto `VoterRoll` (one row per poll, a sorted `text[]`, added in the same transaction as a new ballot by one upsert, no time and no order per name) and never onto the ballot; its CSV has no name column, single ballots cannot be taken out, a draw among the voters draws from the roll, and the tab Ballots shows the roll instead of the ballots. Limit: old row versions of `VoterRoll` stay in the database files until VACUUM, so somebody with raw access to the files could, in theory, see the order of the names. Invitation addresses are used for the mail and kept nowhere. The ballots page shows who
(name) and when, never what they answered; the CSV export (owner only) lists the answers per ballot.

**Security**: every poll query of the owner goes through `PollAccess` (an administrator has NO access to the polls of others); a poll you may not see answers 404. The link reaches a poll
only by its token and only as a voter; the results of the link follow `PollAccess.ResultsVisible`. Every answer is checked against its question in `BallotService` (option of this question,
limits, budget, a full ranking). The CSP forbids inline script and style (bars are toolkit meters with `data-value`; scripts set styles through the CSSOM). CSV cells that a spreadsheet
would read as a formula get an apostrophe. Draws use `RandomNumberGenerator`.

**Texts**: one short sentence that says what to do, or none; no menu paths, no names of variables, no second sentence that explains the first (both languages).

**UI (MatDesign rules)**: CRUD = list page (toolbar above, table, pager under it, actions left below) + separate edit page (Save, Back, space, Delete); a poll has five **tabs**
(General, Questions, Link, Results, Ballots) that are pages of their own, with the state bar under them (on a phone the inactive tabs show icon + count only); crumbs Polls / title (`Ui.PollHome`) / tab. A state pill is a dot + word (no icon), it pulses only in the state bar. The top-bar "+" only on the list of polls (`MenuService.ShowsNewButton`) and only up to 900 px; a poll title links to `Ui.PollHome` everywhere (list, menu, crumbs). Dates and counts use `.mv-date`/`.mv-count`, not mono. Icons via `Ui.Icon` (toolkit sprite + `wwwroot/img/app-icons.svg`; a missing name
fails `IconTests`). Every `td` has `data-label`. The version at the foot of the menu links to `/About`. The pages of the link are phone-first (one column, 44 px targets, 16 px fields).

**Code**: Microsoft C# guidelines, file-scoped namespaces, `.editorconfig`. The business layer is static classes taking the `AppDbContext` and the actor. No database queries in page models or views
beyond calling the business layer. English identifiers and comments, UI texts only in the catalog.

**Compose files**: no environment variables to set, no placeholders; a stack (`name:`) per file; `docker-compose.yml` (release), `.dev.yml` (nightly + pgAdmin), `.local.yml` (build + pgAdmin, subnet 10.253.71.0/24).

**Git**: commit under the user's name; never add a Claude/Anthropic co-author trailer or a "generated with" line (global rule of the user; it overrides any default). Branches: `main` = release, `dev` =
development. Versions: release `<major>.<minor>.<build>-<date>`, development `nightly-<build>-<date>`, local `local-<date>` (`Directory.Build.props`; `.github/workflows/build.yml` builds, tests and pushes the image).
