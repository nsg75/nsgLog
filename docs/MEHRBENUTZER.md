# nsgLog – Mehrere Benutzer (Konzept)

Stand: 30.11.2026, abgestimmt und in 0.5.0 gebaut.

Vorbild ist das Teilen in **MatCan** (docs/PLAN-PLATFORM.md dort, Abschnitt „Access“) und der Grundsatz aus **MatCloud**: „Administratoren
sehen nie die Daten anderer.“ So verhält sich nsgLog wie die anderen Mat-Apps.

## 1. Wer ist ein Benutzer?

- Jeder, den MatOS für nsgLog freigibt (People → Zugriff), meldet sich über MatIdentity an; beim ersten Mal legt nsgLog das Konto selbst an.
- **Rollen** (kommen aus MatIdentity, sonst aus nsgLog):
  - **Administrator** – darf zusätzlich die Benutzerliste sehen und Einstellungen ändern, sieht aber **keine privaten Inhalte anderer**.
  - **Benutzer** – lädt hoch, vergleicht, verwaltet seine eigenen Logs.
- Der lokale `admin` bleibt der Notzugang.

## 2. Besitzer und Sichtbarkeit

Jedes **Log** (auch Ausschnitt und zusammengeführtes Log), jeder **Entwurf** und jeder **Vergleich** hat genau einen **Besitzer**: wer es
hochgeladen, ausgeschnitten, zusammengeführt oder angelegt hat.

Jedes Element hat eine **Sichtbarkeit** – die drei Stufen von MatCan:

| Sichtbarkeit | Wer sieht es | Wo erscheint es |
|---|---|---|
| **Privat** | nur der Besitzer | nur in seinen Listen |
| **Benutzer** | jeder angemeldete Benutzer von nsgLog | beim Besitzer und unter **„Von anderen“** bei allen Benutzern |
| **Öffentlich** | jeder mit dem Link, auch ohne Anmeldung | wie „Benutzer“; ohne Anmeldung nur über den Link, nie in einer Liste |

- **Was ein Nicht-Besitzer darf:** ansehen, die Werte am Cursor und die Statistik nutzen, es in **eigene** Vergleiche aufnehmen. Ändern,
  zuschneiden, freigeben, löschen und die Sichtbarkeit ändern darf nur der Besitzer.
- **Ortsdaten (GPS) und Fahrgestellnummer** sieht nur der Besitzer – auch angemeldete andere Benutzer nicht.
- **Kein Ausprobieren von Links:** Was jemand nicht sehen darf, antwortet wie etwas, das es nicht gibt (404).
- **Entwürfe** sieht nur der Besitzer; ihre Sichtbarkeit gilt ab der Freigabe.
- **Standard für neue Logs:** einstellbar je Benutzer in seinem Profil; voreingestellt **Privat** (Vorschlag – bisher war es „Öffentlich“).

## 3. Vergleiche und Zusammenführen mit Logs anderer

- In einen Vergleich kommen nur Logs, die der Besitzer des Vergleichs sehen darf (seine eigenen und solche mit „Benutzer“/„Öffentlich“).
- **Wer einen Vergleich ansieht, sieht darin nur die Logs, die er selbst sehen darf** – mit einer Ausnahme: die eigenen Logs des
  Vergleichsbesitzers zeigt der Vergleich in seiner eigenen Sichtbarkeit (so kann man einen öffentlichen Vergleich seiner privaten Logs teilen,
  wie bisher). Fremde Logs werden über einen Vergleich nie sichtbarer, als ihr Besitzer erlaubt hat; fehlt eins, steht dort
  „1 Log ist für dich nicht sichtbar“.
- **Zusammenführen** erzeugt ein neues Log des Zusammenführenden. Seine Sichtbarkeit kann höchstens so offen sein wie die des
  verschlossensten Ausgangslogs eines anderen Besitzers. Ortsdaten, Map und Fahrgestellnummer fremder Ausgangslogs kommen nicht mit.
- Ein **neuer Vergleich** ist zunächst privat.

## 4. Listen und Menü

- **Logs** – meine freigegebenen Logs (wie bisher), mit Spalte „Sichtbarkeit“.
- **Von anderen** – die freigegebenen Logs anderer mit „Benutzer“ oder „Öffentlich“, mit Spalte „Besitzer“; auswählbar zum Vergleichen.
- **Entwürfe**, **Vergleiche** – nur meine.
- **Verwaltung → Benutzer** (nur Administratoren): wer nsgLog nutzt, wie viele Logs, seit wann – ohne Inhalte.

## 5. Umsetzung

- Neue Felder `OwnerId` und `Visibility` (Privat/Benutzer/Öffentlich) an Log und Vergleich; eine zentrale Prüfung `Access`
  (Keine < Ansehen < Verwalten) hinter jeder Seite, jeder Liste und jedem Datenabruf; Tests für jede Kombination aus Besitzer, anderem
  Benutzer und Gast.
- Die Datenbank wird beim Start erweitert (neue Spalten); vorhandene Logs und Vergleiche gehören danach dem ersten Administrator, ihre
  Sichtbarkeit kommt aus dem bisherigen Schalter „Öffentlich“. Es geht also nichts verloren, obwohl keine Migration nötig wäre.
- Neue Konten über MatIdentity bekommen die Rolle **Benutzer** (bisher Administrator), außer MatIdentity sagt „admin“.

## 6. Später (nicht in diesem Schritt)

- Teilen mit einzelnen Personen („Kann ansehen“) und Teams, wie in MatCan.
- Ein Konto löschen: Inhalte an eine andere Person übergeben.
