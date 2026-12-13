# Redesign Dezember 2026 (MatVote 0.2)

Audit am 12.12.2026: alle Seiten in Desktop- und Handybreite, hell und dunkel (`tests/e2e/screens.js`, 104 Bilder), fünf Prüfer
(Arbeitsbereich, Bearbeiten, Ergebnisse, Stimmzettel, System), daraus der Plan [ux-plan-2026-12.md](ux-plan-2026-12.md) mit sieben Paketen.
Umgesetzt am 13.12.2026, Fehler und kaputte Darstellung zuerst, dann der Feinschliff.

## Behoben: Fehler und kaputte Darstellung

- Rosa Streifen statt gleichmäßigem Hintergrund auf Start-, Anmelde- und Stimmzettelseite.
- Handy: Brotkrumen ausgeblendet; die fünf Reiter einer Abstimmung passten nicht in die Breite.
- „+“ in der Kopfleiste auf Admin-, Konto- und Reiterseiten (dreimal „Neu“ auf einer Seite).
- Spalte „Geändert“ mit der nicht vorhandenen Klasse `mat-hide-md`; Titel in Liste und Menü führten auf den falschen Reiter.
- `?kind=` in der Adresse ungeprüft (auch Zahlen wie `99`).
- Nach Formularfehler standen eingefügte Optionen doppelt da, das zweite Speichern scheiterte mit „jede Option nur einmal“.
- Nach dem Abstimmen zeigte der Link den ganzen Stimmzettel erneut statt einer Bestätigung; Ziehungsergebnisse standen oben statt in ihrer Frage.
- Fehler auf dem Stimmzettel schwer zu finden (jetzt Liste oben, Meldung unter dem Fragetitel, Sprung zur ersten).
- Präsentation: eine neue Ziehung kam ohne Enthüllung an; die letzte Ziehung wurde bei jedem Öffnen erneut animiert.
- CSV-Export bei null Stimmen klickbar.
- Texte aus einer anderen App (Projekte, Aufgaben, Schnelleingabe „Milch kaufen…“) in Registrierung, Datenexport, Konto löschen, Benutzer löschen.
- Letzte Anmeldung nach der Registrierung leer.
- Toter Link `/v/…` zeigte die allgemeine Fehlerseite mit „Startseite“; jetzt „Dieser Link funktioniert nicht“ im Rahmen des Links.
- Sterne-Spalten auf dem Desktop nicht bündig.

## Feinschliff

Überblick-Kacheln über der Liste, ruhigere Zeilen mit „Letzte Stimme“, Status als Punkt + Wort, Schnellstart beim ersten Mal; neue Startseite;
Anlegen in der Reihenfolge Titel → Frage → Optionen, Einstellungen eingeklappt mit einer Zusammenfassung; ein Options-Editor für Anlegen und Frage;
Ergebnisse mit „Auf einen Blick“, nummerierten Fragen, großen Prozenten; Präsentation mit Folienmodus; Link-Reiter mit ganzer Adresse und QR daneben;
Stimmzettel mit „Frage 3 von 8“, Fortschritt und Absenden in einer festen Leiste, Danke-Karte, „Deine Wahl“ in den Ergebnissen;
Konto-, Admin- und Über-Seiten in Abschnitten, Fehlerseiten als Zustandskarte.

## Vorher / nachher

| Seite | Vorher | Nachher |
|---|---|---|
| Startseite | ![](images/redesign/before/01-landing-desktop-light.png) | ![](images/redesign/after/01-landing-desktop-light.png) |
| Abstimmungen | ![](images/redesign/before/07-polls-desktop-light.png) | ![](images/redesign/after/07-polls-desktop-light.png) |
| Abstimmungen (Handy) | <img src="images/redesign/before/07-polls-phone-light.png" width="260"> | <img src="images/redesign/after/07-polls-phone-light.png" width="260"> |
| Neue Abstimmung | ![](images/redesign/before/04-poll-new-desktop-light.png) | ![](images/redesign/after/04-poll-new-desktop-light.png) |
| Allgemein | ![](images/redesign/before/08-poll-general-desktop-light.png) | ![](images/redesign/after/08-poll-general-desktop-light.png) |
| Frage bearbeiten | ![](images/redesign/before/12-question-single-desktop-light.png) | ![](images/redesign/after/12-question-single-desktop-light.png) |
| Link teilen | ![](images/redesign/before/20-share-desktop-light.png) | ![](images/redesign/after/20-share-desktop-light.png) |
| Ergebnisse | ![](images/redesign/before/21-results-desktop-light.png) | ![](images/redesign/after/21-results-desktop-light.png) |
| Ergebnisse (Handy, dunkel) | <img src="images/redesign/before/21-results-phone-dark.png" width="260"> | <img src="images/redesign/after/21-results-phone-dark.png" width="260"> |
| Präsentation | ![](images/redesign/before/28-present-desktop-light.png) | ![](images/redesign/after/28-present-desktop-light.png) |
| Stimmzettel (Handy) | <img src="images/redesign/before/29-ballot-team-phone-light.png" width="260"> | <img src="images/redesign/after/29-ballot-team-phone-light.png" width="260"> |
| Nach dem Abstimmen | <img src="images/redesign/before/32-ballot-thanks-phone-light.png" width="260"> | <img src="images/redesign/after/32-ballot-thanks-phone-light.png" width="260"> |
| Öffentliche Ergebnisse | <img src="images/redesign/before/34-public-results-phone-light.png" width="260"> | <img src="images/redesign/after/34-public-results-phone-light.png" width="260"> |
| System | ![](images/redesign/before/40-admin-system-desktop-light.png) | ![](images/redesign/after/40-admin-system-desktop-light.png) |
| Toter Link | <img src="images/redesign/before/47-link-404-phone-light.png" width="260"> | <img src="images/redesign/after/47-link-404-phone-light.png" width="260"> |

## Offen

- Fortschritt eines leeren Stimmzettels zeigt „1 von 8 beantwortet“, weil eine Rangfolge immer eine Reihenfolge hat.
- Klein: Pokal nur bei Platz 1 einer Ziehung mit mehreren Gewinnern; Notizspalte im Options-Editor schneidet ab; Typ-Kacheln mit
  Silbentrennung („Mehrfachaus-wahl“) ungleich hoch; Beschreibungsfeld (2 Zeilen) auf dem Handy; „Abbrechen“ im Ändern-Hinweis eingerückt;
  „Im Topf (n)“ mit nativem Dreieck; Fokusrahmen nach Fehlern überdeckt knapp die Beschreibung; Hintergrund-Leuchten auf dem Desktop nur oben links.
- MatUi-Hinweise (gehören ins Toolkit): Plan Abschnitt 5.
