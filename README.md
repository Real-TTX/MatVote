<div align="center">

<img src="docs/logo/matvote-mark.svg" width="96" alt="MatVote" />

# MatVote

**Abstimmungen, Umfragen und Zufallsziehungen über einen anonymen Link – Frage stellen, Link oder QR-Code verteilen, Ergebnis live als Diagramm sehen.**

Ein App-Container und PostgreSQL. Port **7083**.

</div>

![Die Ergebnisse einer Abstimmung: Balken, Ja/Nein-Verteilung, Gewinner](docs/images/results.png)

Wie die Oberfläche im Dezember 2026 überarbeitet wurde (vorher/nachher): [docs/redesign-2026-12.md](docs/redesign-2026-12.md).

---

## Auf einen Blick

**Fragen jeder Art** – eine Frage oder ein ganzes Formular
- **Einfachauswahl** („Welchen Film schauen wir?“), **Mehrfachauswahl** (auf Wunsch begrenzt), **Ja / Nein** (auf Wunsch mit Enthaltung)
- **Punkte verteilen**: jede Person verteilt ein Budget (z. B. 10 Punkte) auf eine Liste von Spielen, Filmen, Ideen
- **Sterne** für jede Option, **Rangfolge** per Ziehen (gezählt nach Borda), **Freitext**
- **Zufallsziehung**: aus einer Liste („Wer fängt an?“) oder unter allen, die mitmachen (Verlosung mit Namen); ein **Gleichstand** auf Platz 1 einer anderen Frage lässt sich **per Los** entscheiden. Gezogen wird mit dem Zufall des Betriebssystems, jede Ziehung bleibt gespeichert
- Optionen mit Notiz (Jahr, Link, Detail), **gemischte Reihenfolge** pro Person, eine ganze Liste auf einmal einfügen
- **Titelbild** (optional), Titel und Beschreibung stehen über den Fragen – auf der Seite des Links, bei den Ergebnissen und in der Präsentation

**Anonym per Link**
- Wer abstimmt, braucht **kein Konto**: Link öffnen oder **QR-Code** scannen; eine Stimme **pro Gerät** (ein zufälliges Token im Cookie dieser Abstimmung, sonst nichts), änderbar, solange die Abstimmung läuft – wenn erlaubt
- Namen: **anonym**, **freiwillig**, **nötig** oder **geheime Wahl** – der Name ist nur, was jemand eintippt. Bei der geheimen Wahl siehst du, *wer* abgestimmt hat (alphabetische Liste ohne Uhrzeiten), aber die Namen liegen getrennt von den Stimmen: wer was gewählt hat, ist nirgends gespeichert, auch nicht im CSV-Export
- Wer die Ergebnisse sieht: **alle live**, **nach der Stimmabgabe**, **nach dem Ende** oder **nur ich**
- **Start / Ende** von Hand oder mit **Endzeitpunkt**; ein **neuer Link** macht den alten ungültig
- **Verteilen**: kopieren, Teilen-Menü des Geräts, QR-Code (SVG zum Anzeigen, PNG zum Herunterladen), **Einladung per E-Mail** über MatSMTP (die Adressen werden nirgends gespeichert)

**Ergebnisse**
- **Live**: Balken, Anteile und Ja/Nein-Verteilung aktualisieren sich von selbst, der **Gewinner** jeder Frage ist hervorgehoben
- **Präsentationsmodus** für Beamer und großen Bildschirm: QR-Code und Ergebnisse nebeneinander, Vollbild
- **Stimmen**-Liste (wer, wann), einzelne Stimmen herausnehmen, alles als **CSV** exportieren, alle Stimmen zurücksetzen

**Oberfläche**
- **Deutsch und Englisch**, **hell / dunkel**, Farbschemata; Design von [MatDesign](https://github.com/Real-TTX/MatDesign) (MatUi)
- **PWA**: installierbar; eine einmal geöffnete Abstimmung lässt sich **offline ausfüllen** – die Stimme wird gesendet, sobald das Netz zurück ist. Antworten bleiben beim Neuladen erhalten (Entwurf auf dem Gerät)
- **Smartphone** zuerst: große Ziele, keine ungewollte Vergrößerung, Safe Areas für iPhone; auf den Seiten des Links steht MatVote nur unten, neben Sprache und Hell/Dunkel
- **Deine Daten (DSGVO)**: alles als JSON herunterladen und das Konto endgültig löschen. Das erste Konto ist der Administrator

## Screenshots

![Die Startseite mit einem Beispiel-Ergebnis](docs/images/landing.png)

| Neue Abstimmung | Link, QR-Code, Einladung |
|---|---|
| ![Eine neue Abstimmung mit ihrer ersten Frage](docs/images/new-poll.png) | ![Der Link einer Abstimmung](docs/images/share.png) |

| Fragen einer Abstimmung | Zufallsziehung |
|---|---|
| ![Acht Fragen jeder Art](docs/images/questions.png) | ![Eine Verlosung unter den Teilnehmenden](docs/images/draw.png) |

| Präsentieren | Dunkel |
|---|---|
| ![QR-Code und Ergebnisse für den Beamer](docs/images/present.png) | ![Die Ergebnisse im dunklen Design](docs/images/results-dark.png) |

| Abstimmen mit Titelbild (dunkel) |
|---|
| ![Die Seite des Links mit Titelbild, dunkel](docs/images/ballot-dark.png) |

| Abstimmen am Smartphone | Ergebnisse am Smartphone | Abstimmungen |
|---|---|---|
| <img src="docs/images/ballot-phone.png" width="260" alt="Der Stimmzettel auf dem Smartphone"> | <img src="docs/images/results-phone.png" width="260" alt="Die Ergebnisse auf dem Smartphone"> | ![Die Liste der Abstimmungen](docs/images/polls.png) |

## Starten

```bash
docker compose up -d                                       # Release (Branch main, Image :latest)
docker compose -f docker-compose.dev.yml up -d             # Development (Branch dev, Image :nightly) mit pgAdmin auf 7090
docker compose -f docker-compose.local.yml up -d --build   # lokal aus dem Quellcode, mit pgAdmin (7090) und Postgres auf 7091
```

Dann **http://localhost:7083** öffnen und registrieren – das erste Konto ist Administrator. Danach ist die Registrierung **geschlossen**: weitere Konten legt ein Administrator an (*Administration → Benutzer*), oder er öffnet die Registrierung (*Administration → System*). Wer abstimmt, braucht kein Konto.

| Datei | Branch | Image | Dienste |
|---|---|---|---|
| `docker-compose.yml` | main | `ghcr.io/real-ttx/matvote:latest` | web, db |
| `docker-compose.dev.yml` | dev | `ghcr.io/real-ttx/matvote:nightly` | web, db, pgadmin |
| `docker-compose.local.yml` | – | lokal gebaut (`matvote:local`) | web, db, pgadmin |

Ein Stack je Datei (`matvote`, `matvote-dev`, `matvote-local`); Volumes je Stack: `web-data` (Schlüssel der Sitzungen) und `db-data` (PostgreSQL 17), bei dev/local zusätzlich `pgadmin-data`. Die Compose-Dateien brauchen **keine** Variablen. Für den Betrieb im Internet das Datenbank-Passwort ändern und einen TLS-Proxy (Caddy, Traefik) davorsetzen, der `X-Forwarded-Proto` / `X-Forwarded-Host` setzt.

### Einstellungen (Umgebung)

Keine davon ist nötig; ohne sie läuft MatVote allein mit eigenen Konten und ohne E-Mails. Mattiverse setzt sie, wenn es MatVote installiert.

| Variable | Bedeutung |
|---|---|
| `ConnectionStrings__Default` | Verbindung zu PostgreSQL (Standard im Image: `Host=db;Database=matvote;Username=matvote;Password=matvote`) |
| `MATVOTE_ADMIN_PASSWORD` | Installation ohne Einrichten: solange es keinen Benutzer gibt, wird beim Start der Administrator `admin@matvote.local` mit diesem Passwort angelegt; damit ist die Registrierung von Anfang an geschlossen |
| `MAT_API_KEY` | Schlüssel für die Plattform-API `/api/*` (Header `X-Api-Key`) |
| `MAT_PUBLIC_URL` | öffentliche Adresse (für die Links, den QR-Code und die E-Mails); solange sie gesetzt ist, steht sie auf *Administration → System* fest |
| `MAT_FRAME_ANCESTORS` | Adressen, die MatVote in einem Frame zeigen dürfen (Mattiverse), durch Leerzeichen getrennt |
| `MATIDENTITY_AUTHORITY`, `MATIDENTITY_CLIENT_ID`, `MATIDENTITY_CLIENT_SECRET`, `MATIDENTITY_INTERNAL_URL` | Anmeldung über MatIdentity |
| `MATSMTP_HOST`, `MATSMTP_PORT`, `MATSMTP_USERNAME`, `MATSMTP_PASSWORD`, `MATSMTP_FROM`, `MATSMTP_TLS` | E-Mails über MatSMTP (Einladungen zu einer Abstimmung) |

## Plattform (Mattiverse, MatIdentity, MatSMTP)

MatVote erfüllt den Plattform-Vertrag 2 der Mat-Apps ([MatDesign `docs/PLATFORM.md`](https://github.com/Real-TTX/MatDesign/blob/main/docs/PLATFORM.md), das App-Modell in `docs/APP-MODEL.md`; Paket MatPlatform 2.4.0 in `src/MatVote/MatPlatform`, eine Kopie).

| Endpunkt | Inhalt | Zugriff |
|---|---|---|
| `GET /api` | Beschreibung: Seiten *Übersicht* und *Einstellungen*, Kacheln, Felder, Schaltflächen, Rollen `admin`/`user`, was MatVote nutzt (`consumes`) und einem Home-Screen hinzufügt (`contributes`) | anonym |
| `GET /api/health` | `ok` / `degraded` (kein aktiver Administrator) / `down` (Datenbank weg) | anonym |
| `GET /api/state[/{key}]` | Kacheln: aktive Benutzer, Abstimmungen, laufende Abstimmungen, abgegebene Stimmen, Stimmen in 7 Tagen, Registrierung, letzte Stimmabgabe | Schlüssel oder Token |
| `GET`/`PUT /api/configure` | Registrierung offen, öffentliche Adresse (fest, solange `MAT_PUBLIC_URL` gesetzt ist) | Schlüssel oder Token |
| `POST /api/actions/cleanUp` | beendete Sitzungen und vor über 30 Tagen gelöschte Abstimmungen endgültig entfernen | Schlüssel oder Token |
| `GET /api/connections` | dasselbe wie die Seite *Verbindungen*, als JSON | Schlüssel oder Token |

**Was MatVote nutzt** – beides optional: `identity.oidc` (Anmeldung über **MatIdentity**: OpenID Connect mit PKCE, Back-Channel-Logout unter `/signout-backchannel`; lokale Anmeldung unter `/Account/Login?local=1`) und `mail.smtp` (Einladungen über **MatSMTP**). *Administration → Verbindungen* zeigt, was verbunden ist.

**Was MatVote einem Home-Screen hinzufügt**: das Symbol **MatVote** (`/Polls`) mit *Neue Abstimmung*, *Laufende Abstimmungen* und *Alle Abstimmungen*; für Administratoren die Widgets **Abstimmungen** und **Aktive Benutzer**.

## Entwicklung

- .NET 10, ASP.NET Core **Razor Pages**, EF Core + **PostgreSQL**, MatUi-Toolkit von MatDesign (kopiert nach `wwwroot/matui`), eigenes JavaScript ohne Build-Schritt, QR-Codes mit QRCoder
- Geschäftslogik in statischen Klassen mit Rechteprüfung in jeder Funktion (`Services/Polls`, `Services/Accounts`); keine Datenbankabfragen in Seiten
- `dotnet build MatVote.slnx`, `dotnet test` – mit `MATVOTE_TEST_DB` (z. B. `Host=localhost;Port=7091;Username=matvote;Password=matvote;Database=postgres`) laufen auch die Datenbank-Tests, jeder in einer eigenen Datenbank
- `./scripts/redeploy.ps1` baut den Container neu und startet den lokalen Stack (`-Clean` = leere Datenbank)
- Migrationen: `dotnet ef migrations add <Name> -p src/MatVote -o Data/Migrations` (werden beim Start angewendet)
- Texte: `src/MatVote/Resources/Texts/*.json` (`{"en": …, "de": …}`); ein Test prüft, dass jeder benutzte Schlüssel in beiden Sprachen existiert
- Icons: `node tools/icons.js` rendert die PNG-Icons aus den SVG-Quellen (braucht `playwright-core`, siehe Kopf der Datei)
- Mehr zur Architektur in [CLAUDE.md](CLAUDE.md)

### Versionierung und Branches

| Branch | Kanal | Version | Image-Tags |
|---|---|---|---|
| `main` | Release | `0.1.<build>-<datum>` | `<version>`, `latest`, `release` |
| `dev` | Nightly | `nightly-<build>-<datum>` | `<version>`, `nightly` |
| andere / lokal | Local | `local-<datum>` | – |

Major/Minor stehen in `Directory.Build.props`; die GitHub Action `.github/workflows/build.yml` baut, testet und veröffentlicht die Images (amd64 + arm64) nach `ghcr.io/real-ttx/matvote`. Die Version steht unten im Menü und führt zur *Über*-Seite.

## Logo

| Favicon (16–32 px) | App-Icon | Maskable (PWA) | Logo hell | Logo dunkel | Einfarbig |
|---|---|---|---|---|---|
| <img src="docs/logo/matvote-favicon.svg" width="32"> | <img src="docs/logo/matvote-mark.svg" width="64"> | <img src="docs/logo/matvote-maskable.svg" width="64"> | <img src="docs/logo/matvote-logo.svg" width="200"> | <img src="docs/logo/matvote-logo-dark.svg" width="200"> | <img src="docs/logo/matvote-mono.svg" width="64"> |

Eine Wahlurne, in die ein Stimmzettel mit Haken fällt, auf dem MatVote-Magenta **#C2189B** (weiße Schrift darauf: 5,4 : 1). Das Favicon lässt den Zettel weg: nur Haken und Urne, damit es bei 16 px lesbar bleibt.
