# nsgLog – Konzept

Stand: 30.11.2026, abgestimmt. Stufen 1 bis 3 sind gebaut (siehe Abschnitt 11), dazu RaceBox, VBO, Zusammenführen von Logs und mehrere
Benutzer (0.5, [MEHRBENUTZER.md](MEHRBENUTZER.md) – ersetzt Abschnitt 1).

nsgLog speichert Log-Dateien (zum Beispiel aus dem Steuergerät eines Autos), zeigt sie als Grafik und vergleicht sie.
Vorbild ist die Einzelansicht von Datazap, mit drei Verbesserungen: Ausschnitte als eigenes Log speichern, Logs beim
Vergleichen exakt ausrichten und neue Logs vom iPhone automatisch als Entwurf übernehmen.

Die App sieht aus und verhält sich wie die anderen Apps in MatOS: MatUi als Oberfläche, Anmeldung über MatIdentity,
Mails über MatSMTP, Kachel und Benachrichtigungen in MatOS, installierbar auf dem Handy (PWA).

---

## 1. Wer was darf

> Seit 0.5 gilt [MEHRBENUTZER.md](MEHRBENUTZER.md): Besitzer und Sichtbarkeit (Privat, Benutzer, Öffentlich) statt des Schalters
> „Öffentlich“. Die Tabelle unten beschreibt den Stand mit einem Benutzer.

| | ohne Anmeldung | angemeldet (nur du) |
|---|---|---|
| Ein Log ansehen (über seinen Link) | ja | ja |
| Einen gespeicherten Vergleich ansehen (über seinen Link) | ja | ja |
| Liste aller Logs, Suche, Fahrzeuge | nein | ja |
| Hochladen, Entwürfe, Zuschneiden, Bearbeiten, Löschen | nein | ja |

- Jedes Log und jeder gespeicherte Vergleich hat einen **nicht erratbaren Link** (`nsglog.graets.ch/l/8fK3w…`). Wer den Link hat,
  sieht das Log; eine Übersicht aller Logs gibt es öffentlich nicht.
- Pro Log ein Schalter **„Öffentlich“** (Standard: an). Aus = Link geht nur noch angemeldet.
- In der öffentlichen Ansicht wird die **Fahrgestellnummer (VIN) ausgeblendet**. Suchmaschinen werden ausgesperrt (`noindex`).
- Map-Namen und Dateinamen enthalten oft persönliche Angaben: Sie werden öffentlich nicht gezeigt, der Titel eines Logs ist frei änderbar.

## 2. Import: Spalten werden pro Log gelesen, nichts ist fest verdrahtet

Ein allgemeiner CSV-Leser, der sich nach der Datei richtet:

- **Trennzeichen** (`,` `;` Tab) und **Dezimaltrennzeichen** werden erkannt, ebenso UTF-8 mit und ohne BOM.
- **Metadaten-Zeilen** am Anfang (`#Schlüssel: Wert`, bei MHD z. B. VIN, CALID, PRGID) werden als Eigenschaften des Logs gespeichert.
- Die **Kopfzeile** liefert die Kanäle. `Name (Einheit)` wird in Name und Einheit getrennt, `*` wird zu `°` (`(*C)` → °C).
  Ein Kanal ohne Einheit bleibt ohne Einheit.
- **Zeitspalte**: die Spalte `Time`/`Zeit`/`t`, sonst die erste Spalte, wenn sie stetig steigt. Die Zeit wird auf 0 am Log-Anfang
  gesetzt (der Originalwert bleibt gespeichert; das dritte Beispiel-Log beginnt bei 835 s).
- Spalten mit Text statt Zahlen werden als **Status-Kanal** übernommen (Stufen statt Kurve).
- **Konstante Kanäle** werden markiert und standardmäßig ausgeblendet. Bei MHD ist das z. B. die letzte Spalte, deren Kopf
  „MHD 5.24 … .mhd“ lautet und die immer 0 enthält.
- **Lücken** in der Aufzeichnung (mehr als das Fünffache des üblichen Abstands; in den Beispielen bis 4 s) werden als Unterbrechung
  gezeichnet, nicht als Linie quer darüber.
- **Erkennung als Zugabe, nicht als Voraussetzung**: Erkennt nsgLog ein bekanntes Format (zuerst MHD), liest es zusätzliche Angaben
  heraus, z. B. Logger-Version und Map-Name aus der MHD-Kopfzeile. Unbekannte Formate funktionieren trotzdem.
- **Doppelte Dateien** werden über eine Prüfsumme des Inhalts erkannt und nicht zweimal importiert.
- Die **Originaldatei** wird unverändert aufbewahrt und kann wieder heruntergeladen werden.

Gelesen an den drei Beispielen: 50 Kanäle plus Zeit, rund 10 Werte pro Sekunde, 110 bis 1.400 Zeilen.

## 3. Entwürfe

Alles, was automatisch kommt (iPhone, Mail), landet zuerst unter **Entwürfe** und erscheint erst nach **Freigeben** in der Liste.
Hochladen im Browser kann wahlweise direkt freigeben.

Im Entwurf kannst du vor der Freigabe:
- den **erkannten Lauf** übernehmen oder den Bereich selbst setzen (siehe 4.3), also gleich zuschneiden,
- Titel, Fahrzeug, Tags und Notiz setzen,
- verwerfen.

MatOS zeigt „2 neue Logs warten auf Freigabe“ (Benachrichtigung und Kachel); auf Wunsch zusätzlich eine Mail über MatSMTP.

## 4. Einzelansicht

### 4.1 Grafik
- Kanalliste mit Häkchen zum Ein- und Ausblenden, Suche, Gruppen (nach Einheit oder eigenen Gruppen).
- Kanäle mit gleicher Einheit teilen sich eine Y-Achse; mehrere Achsen links und rechts.
- Wahlweise **mehrere Diagramme untereinander** mit gemeinsamer Zeitachse (z. B. oben Ladedruck, unten Zündung).
- Zoomen per Ziehen (Maus) oder Spreizen (Handy), Verschieben, „Alles zeigen“.
- **Cursor**: Beim Darüberfahren stehen die Werte aller sichtbaren Kanäle an dieser Stelle in einer Tabelle.
- **X-Achse umschaltbar**: Zeit, Drehzahl oder ein beliebiger anderer Kanal.
- **Einheiten umrechnen**: bar ↔ psi, °C ↔ °F, km/h ↔ mph, AFR ↔ Lambda.

### 4.2 Statistik für den sichtbaren Bereich
Min, Max, Durchschnitt und Differenz Anfang/Ende pro sichtbarem Kanal, dazu die Dauer des Bereichs.

### 4.3 Lauf erkennen und Ausschnitt speichern
- **„Lauf erkennen“** schlägt den interessanten Bereich vor: Gaspedal ab 95 % bis zum Gaswegnehmen; kurze Unterbrechungen beim Schalten
  (unter 1,5 s) werden überbrückt. Kanal und Schwelle sind einstellbar, der Pedal-Kanal wird am Namen geraten.
  An den Beispielen getestet: 29,9–42,4 s (2. bis 4. Gang), 129,3–144,9 s, 839,1–842,7 s.
- **„Bereich als neues Log speichern“**: Ist die Ansicht auf einen Zeitraum eingeschränkt, wird genau dieser Zeitraum ein eigenes Log.
  Das Original bleibt erhalten; das neue Log merkt sich, woraus es stammt („Ausschnitt aus …“), mit Link zurück.

### 4.4 Messwerte
- **Ohne Geschwindigkeit**: Zeit für einen Drehzahlbereich in einem Gang, z. B. 3.000 → 6.000 U/min im 3. Gang. Das funktioniert mit den
  Beispiel-Logs sofort und ist für den Vergleich zweier Abstimmungen gut geeignet.
- **Mit Geschwindigkeit**: 0–100, 100–200, 60–100 km/h usw. Die Beispiel-Logs haben **keinen Geschwindigkeits-Kanal**. Entweder der Logger
  zeichnet einen auf, oder nsgLog berechnet ihn aus Drehzahl und Gang über ein Fahrzeugprofil (Übersetzungen, Achsübersetzung,
  Reifengröße); er ist dann als „berechnet“ gekennzeichnet.

### 4.5 Ansichten
Kanalauswahl, Achsen und Diagramm-Aufteilung als benannte **Ansicht** speichern („Ladedruck“, „Zündung & Klopfen“) und bei jedem Log
mit einem Klick anwenden. Kanäle, die einem Log fehlen, werden übersprungen.

## 5. Vergleich

- 2 bis 8 Logs (oder gespeicherte Ausschnitte) in einer Grafik, jedes Log in eigener Farbe; die Kanalauswahl gilt für alle.
- **Startpunkt pro Log**: Ein Marker je Log legt fest, ab wann verglichen wird. Alle Logs beginnen dann bei 0.
- **Verschieben**: Jedes Log lässt sich auf der X-Achse ziehen (Maus/Finger, dazu Feinschritte per Pfeiltaste), um es exakt
  auszurichten. Der Versatz wird angezeigt.
- **Automatisch ausrichten**: „Ausrichten an …“ einem Ereignis, z. B. Gaspedal erreicht 100 %, Drehzahl überschreitet 3.000 oder
  Gangwechsel 2 → 3. Danach per Schieben feinjustieren.
- **X-Achse** auch hier umschaltbar (Zeit oder Drehzahl). Über Drehzahl entfällt das Ausrichten oft ganz.
- Cursor-Tabelle mit den Werten aller Logs an der Stelle und der **Differenz** zum ersten Log.
- **Vergleich speichern** (Logs, Startpunkte, Versätze, Kanäle) mit eigenem Namen und eigenem öffentlichem Link.

## 6. Ordnung

- **Fahrzeuge**: Name, Bild optional, VIN; ein Log wird über die VIN aus den Metadaten automatisch zugeordnet.
- **Tags und Notiz** pro Log (Map-Version, Sprit, Außentemperatur, Strecke …); die Map-Version wird bei MHD aus dem Map-Namen vorgeschlagen.
- Liste mit Suche, Filter (Fahrzeug, Tag, Zeitraum) und Sortierung; Auswahl mehrerer Logs → „Vergleichen“.

## 7. Berechnete Kanäle

Eigene Kanäle per Formel aus vorhandenen Kanälen, z. B. `Ladedruck absolut = Boost + Amb. pressure` oder
`Abweichung = Boost target − Boost`. Gespeichert pro Fahrzeug, berechnet beim Ansehen, gekennzeichnet als „berechnet“.
Kanäle werden über ihren Namen angesprochen, nicht über eine Spaltennummer.

## 8. Vom iPhone automatisch importieren

Eine Web-App kann auf dem iPhone keinen Ordner überwachen. Der Weg führt über die Kurzbefehle-App, die zu iOS gehört:

- **A – voll automatisch** (wenn der MHD-Ordner in der Dateien-App sichtbar ist): Eine **Automation „Wenn MHD geschlossen wird“**
  startet einen Kurzbefehl. Er liest den Log-Ordner und schickt jede Datei an nsgLog. Bereits bekannte Dateien erkennt nsgLog an der
  Prüfsumme und ignoriert sie. MHDs Dateien werden nicht verändert.
- **B – zwei Fingertipps**: In MHD ein Log teilen → Kurzbefehl „An nsgLog senden“ im Teilen-Menü.
- **C – per Mail** (falls MHDs Teilen-Menü nur Mail anbietet): Log an eine eigene Adresse unter graets.ch schicken; nsgLog holt die Anhänge
  aus diesem Postfach ab. Das Postfach-Passwort steht dann nur in den Einstellungen auf dem Server, nie im Repo.
- Für A und B legt nsgLog einen **persönlichen Upload-Schlüssel** an (in den Einstellungen, einmal angezeigt, jederzeit neu erzeugbar).
  Ich liefere den fertigen Kurzbefehl mit Anleitung; den Schlüssel trägst du selbst ein.

Welcher Weg geht, hängt davon ab, was MHD auf deinem iPhone anbietet (siehe offene Punkte).

## 9. In MatOS

- Katalogdatei `nsglog.yml` im MatOS-Volume (`/data/catalog/`), App-ID `nsglog`, Adresse **nsglog.graets.ch**.
- Nutzt `identity.oidc` (Anmeldung), `mail.smtp` (Mails) und `notify` (Benachrichtigungen in MatOS).
- `platform: true`: Verwalten-Seite in MatOS (Einstellungen wie Schwellwert der Lauferkennung, öffentlicher Standard, Upload-Schlüssel),
  Kachel **„Entwürfe“** mit Anzahl, Kachel **„Neueste Logs“**, Schnellaktion **„Log hochladen“**.
- Abmelden in MatIdentity meldet auch in nsgLog ab (Back-Channel-Logout); der lokale Notzugang `?local=1` bleibt.
- Läuft auch ohne MatOS mit eigener Anmeldung (Regel der Plattform).

## 10. Technik

- **.NET 10**, ASP.NET Core, **EF Core mit SQLite** – wie MatSplit und MatTrakr.
- **MatUi** (Aussehen) und **MatPlatform 2.4** (Anmeldung, Mail, `/api`, Kacheln) werden aus MatDesign in die App kopiert, wie bei den
  anderen Apps vorgesehen.
- **Grafik mit uPlot** (MIT-Lizenz, klein, zeichnet auch lange Logs flüssig), ebenfalls in die App kopiert, damit sie offline und ohne
  fremde Server läuft.
- **Daten**: Originaldatei unter `/data/files`, die Messwerte zusätzlich kompakt pro Kanal unter `/data/series`, damit eine Ansicht nur
  die sichtbaren Kanäle lädt. Bei langen Logs wird für die Übersicht verdichtet (Min/Max pro Bildpunkt), beim Hineinzoomen kommen alle Werte.
- **Akzentfarbe**: ein Ton, den noch keine Mat-App nutzt (Vorschlag Olivgrün `#4d7c0f`; wird beim Bauen auf Kontrast und Abstand geprüft).
- **Code und Build**: Repo `nsglog` in deinem GitHub-Account, GitHub Actions baut das Image nach `ghcr.io/<account>/nsglog`.
- Englische und deutsche Oberfläche, hell und dunkel, Handy-Layout – wie alle Mat-Apps.

## 11. Reihenfolge des Bauens

Alles gehört zur ersten Version; gebaut wird in Stufen, damit du früh testen kannst:

1. **Grundgerüst in MatOS**: App mit Anmeldung, Hochladen, Liste, Einzelansicht mit Kanalauswahl, öffentlicher Link. Läuft auf nsglog.graets.ch.
2. **Ausschnitte**: Statistik, Lauf erkennen, Bereich als neues Log, Entwürfe.
3. **Vergleich**: Startpunkte, Verschieben, automatisch ausrichten, X-Achse Drehzahl, gespeicherte Vergleiche.
4. **iPhone und MatOS**: Upload-Schlüssel, Kurzbefehl, Benachrichtigungen, Kacheln, Verwalten-Seite.
5. **Ausbau**: Fahrzeuge, Tags, Ansichten, Einheiten, berechnete Kanäle, Messwerte.

## 12. Offene Punkte

1. **iPhone**: Siehst du in der Dateien-App unter „Auf meinem iPhone“ einen Ordner **MHD** (mit „DataLogging“)? Und was bietet MHD beim
   Teilen eines Logs an? Davon hängt ab, ob Weg A, B oder C aus Abschnitt 8 geht.
2. **Geschwindigkeit**: Kann MHD einen Geschwindigkeits-Kanal mitloggen? Sonst brauche ich für km/h-Messwerte die Übersetzungen und
   die Reifengröße des Autos.

Geklärt: Repo und Image sind öffentlich (GitHub `nsg75/nsgLog`, `ghcr.io/nsg75/nsglog`); MatUi und MatPlatform dürfen kopiert werden.
