# nsgLog

Log-Dateien speichern, als Grafik ansehen und vergleichen – zum Beispiel die Datenlogs aus dem Steuergerät eines Autos.
Eine App für MatOS: sieht aus und verhält sich wie die Mat-Apps (MatUi, MatPlatform), Anmeldung über MatIdentity.

Konzept und Ausbaustufen: [docs/KONZEPT.md](docs/KONZEPT.md).

## Was es kann (Stufen 1 bis 3 und mehrere Benutzer)

- **Import ohne feste Spalten**: Trennzeichen, Dezimalkomma, Metadaten vor der Tabelle (`#Schlüssel: Wert`, `Schlüssel,Wert`), Kopfzeile
  `Name (Einheit)` oder `Name [Einheit]`, eine Zeile mit Einheiten unter den Namen, die Zeitspalte (Sekunden, Millisekunden, Uhrzeit, ISO-Zeitstempel)
  und Text-Spalten werden aus jeder Datei gelesen. Erkannt werden zusätzlich MHD (Version, Map) und RaceBox (Einheiten). **VBO** (Racelogic VBOX,
  Export von RaceBox, Dragy, RaceChrono …) hat einen eigenen Leser. Doppelte Dateien werden erkannt, die Originaldatei bleibt erhalten.
- **Einzelansicht**: Kanäle ein- und ausblenden (die Auswahl wird für das nächste Log gemerkt), eine Y-Achse pro Einheit, Lücken der Aufzeichnung,
  Zoomen per Ziehen oder Knopf, Werte am Cursor, Min/Max/Ø/Anfang/Ende/Differenz für den sichtbaren Bereich. Am Handy: seitlich wischen zeigt die
  Werte, zwei Finger zoomen und verschieben, `+` und `−` zoomen um die zuletzt berührte Stelle (auch im Vergleich).
- **Lauf erkennen** (Gaspedal ab 95 %, Schaltpausen bis 1,5 s überbrückt) und **Bereich als neues Log speichern** (das Original bleibt).
- **Entwürfe**: Logs, die nicht direkt freigegeben werden, warten unter *Entwürfe*.
- **Mehrere Benutzer** ([docs/MEHRBENUTZER.md](docs/MEHRBENUTZER.md)): jedes Log, jeder Entwurf und jeder Vergleich hat einen Besitzer und eine
  Sichtbarkeit wie in MatCan – *Privat* (nur der Besitzer), *Benutzer* (alle Angemeldeten, unter „Von anderen“) oder *Öffentlich* (jeder mit dem
  Link `/l/<id>`). Ändern, Zuschneiden, Freigeben und Löschen darf nur der Besitzer; Entwürfe sieht nur er. Was jemand nicht sehen darf, antwortet
  wie etwas, das es nicht gibt. Die Voreinstellung für neue Logs (Standard *Privat*) steht im Profil. Administratoren sehen unter *Benutzer*, wer
  nsgLog nutzt – aber keine Inhalte anderer.
- **Vergleich** von bis zu 8 Logs (`/v/<id>`): pro Log ein Startpunkt und ein Versatz, Verschieben per Ziehen in der Grafik oder in 0,1-s-Schritten,
  automatisch ausrichten an einem Ereignis (z. B. Vollgas, Drehzahl 3.000, Gangwechsel), X-Achse Zeit oder ein Kanal wie die Drehzahl (bis zum ersten
  Schaltvorgang), Werte aller Logs am Cursor mit Differenz zum ersten. Gespeicherte Vergleiche haben einen eigenen Link und eine eigene
  Sichtbarkeit; die eigenen Logs darin zeigt ein Vergleich so, wie er sichtbar ist, Logs anderer nur dem, der sie ohnehin sehen darf.
- **Zusammenführen**: Logs verschiedener Logger (z. B. MHD und RaceBox) im Vergleich **automatisch abgleichen** und zu einem neuen Log mit
  allen Kanälen auf einer Zeitachse zusammenführen; die Originale bleiben. Der Abgleich nimmt die Uhrzeit der Logger als Anker (zwei Handys liegen
  oft 0,5–2 s auseinander) und sucht ±5 s darum die Stelle, an der die relative Änderung von Geschwindigkeit und Drehzahl am besten übereinstimmt
  (im Gang sind beide proportional, die Übersetzung muss man nicht kennen). An echten Logs liegt er etwa 0,3–0,5 s genau; Feinjustieren per
  Ziehen oder Pfeil bleibt möglich.
- **Ortsdaten** (Breiten- und Längengrad), Map und Fahrgestellnummer sieht nur der Besitzer eines Logs – auch beim Zusammenführen mit Logs
  anderer kommen sie nicht mit.

## Unterstützte Formate

nsgLog liest CSV-Dateien allgemein (die Spalten kommen aus der Datei) und VBO mit einem eigenen Leser. Geprüft:

| Logger | Prüfung | Besonderheit, die nsgLog behandelt |
|---|---|---|
| MHD | echte Logs | `#Schlüssel: Wert`, `(*C)` = °C, letzte Spalte mit dem Tune-Namen → Metadaten |
| RaceBox (CSV, VBO) | echte Logs | `Schlüssel,Wert` vor der Tabelle, ISO-Zeit in UTC, Einheiten, Positionen in Minuten (VBO) |
| bootmod3 | Beispiel nach Recherche | Einheiten in `[ ]` ohne Leerzeichen |
| JB4 | Beispiel nach Recherche | Einstellungszeilen über der Tabelle, Zeit in Zehntelsekunden |
| COBB Accessport | Beispiel nach Recherche | Spalte `AP Info:[…]` → Metadaten, on/off-Spalten, `.csv.gz` |
| VCDS | Beispiel nach Recherche | Gruppen-, Namen- und Einheitenzeile, eine Zeitspalte je Messwert |
| Torque Pro | Beispiel nach Recherche | `-` als Platzhalter, Zeit als Text |
| OBDLink | Beispiel nach Recherche | `# StartTime = …` |
| Car Scanner | Beispiel nach Recherche | ein Wert pro Zeile (`SECONDS;PID;VALUE;UNITS`) → eine Spalte pro Wert |
| RaceChrono (CSV v3) | Beispiel nach Recherche | Einheiten- und Quellenzeile, Unix-Zeit, doppelte Namen |
| AiM, MoTeC i2, Link PCLink | Beispiel nach Recherche | Metadatenzeilen (auch zwei Paare pro Zeile), Einheitenzeile, Werte in Anführungszeichen |
| ECUMaster, HP Tuners (CSV-Export) | Beispiel nach Recherche | lückenhafte Spalten werden zwischen ihren Werten aufgefüllt; Abschnitte `[…]` |
| EvoScan, Tactrix, RomRaider, ME7Logger, MegaSquirt (.msl), Hondata, SimosTools | Beispiel nach Recherche | Zählerspalten, Millisekunden, Dezimalkomma mit `;`, Kopfzeilen über mehrere Zeilen, `MARK`-Zeilen |

Noch nicht: Haltech NSP (die Rohwerte müssen je Kanaltyp umgerechnet werden) und Binärformate (MoTeC `.ld`, AiM `.xrk`, HP Tuners `.hpl`,
MegaSquirt `.mlg`, Link `.llg`, Hondata `.fpdl`/`.kdl`, Dragy `.dragy`). Für die „nach Recherche“ geprüften Formate fehlt noch ein echtes Log.

## Einstellungen

| Variable | Bedeutung |
|---|---|
| `NSGLOG_DATA_DIR` | Datenordner (im Container `/data`): Datenbank, Originaldateien, Messwerte, Schlüssel |
| `NSGLOG_ADMIN_PASSWORD` | Passwort des lokalen Administrators `admin` (MatOS erzeugt es); ohne: kein lokaler Zugang außer in der Entwicklung (`admin`/`admin`) |
| `MAT_API_KEY` | Schlüssel für `/api/*` (MatOS setzt ihn) |
| `MATIDENTITY_AUTHORITY` | Adresse von MatIdentity: Anmeldung über MatIdentity |
| `MATIDENTITY_CLIENT_ID` | Client in MatIdentity (Standard: `nsglog`) |
| `MATIDENTITY_CLIENT_SECRET` | sein Geheimnis |
| `MATIDENTITY_INTERNAL_URL` | wo nsgLog MatIdentity im Docker-Netz erreicht |
| `MAT_FRAME_ANCESTORS` | wer nsgLog in einem Rahmen zeigen darf (MatOS) |

Mit MatIdentity: Rücksprung `/signin-oidc`, nach dem Abmelden `/signout-callback-oidc`, Back-Channel-Logout `/signout-backchannel`.
Die lokale Anmeldung bleibt unter `/Account/Login?local=1`. Ihr Formular lässt sich von einer Adresse höchstens **zehnmal pro Minute** absenden, das
Öffnen der Seite und die Anmeldung über MatIdentity zählen nicht.

## Entwickeln

```
dotnet run --project src/NsgLog.Web          # Daten in src/NsgLog.Web/appdata, Anmeldung admin/admin
dotnet test NsgLog.slnx
```

## Bauen und in MatOS installieren

GitHub Actions testet jeden Push und baut auf `main` das Image `ghcr.io/nsg75/nsglog:latest`. Für MatOS:
`catalog/nsglog.yml` nach `/data/catalog/` im MatOS-Volume kopieren, **Store → Reload catalog**, installieren.

## Fremder Code

| Teil | Ort | Herkunft |
|---|---|---|
| MatUi 0.12.0 | `src/NsgLog.Web/wwwroot/matui/` | [Real-TTX/MatDesign](https://github.com/Real-TTX/MatDesign), mit Erlaubnis des Autors kopiert; Änderungen dort, nicht hier |
| MatPlatform 2.4.0 | `src/NsgLog.Web/MatPlatform/` | [Real-TTX/MatDesign](https://github.com/Real-TTX/MatDesign), mit Erlaubnis des Autors kopiert; Änderungen dort, nicht hier |
| uPlot 1.6.32 | `src/NsgLog.Web/wwwroot/lib/uplot/` | [leeoniya/uPlot](https://github.com/leeoniya/uPlot), MIT-Lizenz (`LICENSE.txt` daneben) |

Diese Teile gehören ihren Autoren und stehen unter deren Bedingungen.

## Lizenz

Der eigene Code von nsgLog steht unter der [MIT-Lizenz](LICENSE). Ausgenommen sind die Teile unter „Fremder Code“.
