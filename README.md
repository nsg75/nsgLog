# nsgLog

Log-Dateien speichern, als Grafik ansehen und vergleichen – zum Beispiel die Datenlogs aus dem Steuergerät eines Autos.
Eine App für MatOS: sieht aus und verhält sich wie die Mat-Apps (MatUi, MatPlatform), Anmeldung über MatIdentity.

Konzept und Ausbaustufen: [docs/KONZEPT.md](docs/KONZEPT.md).

## Was es kann (Stufen 1 bis 3)

- **Import ohne feste Spalten**: Trennzeichen, Dezimalkomma, Metadaten vor der Tabelle (`#Schlüssel: Wert`, `Schlüssel,Wert`), Kopfzeile
  `Name (Einheit)` oder `Name [Einheit]`, eine Zeile mit Einheiten unter den Namen, die Zeitspalte (Sekunden, Millisekunden, Uhrzeit, ISO-Zeitstempel)
  und Text-Spalten werden aus jeder Datei gelesen. Erkannt werden zusätzlich MHD (Version, Map) und RaceBox (Einheiten). **VBO** (Racelogic VBOX,
  Export von RaceBox, Dragy, RaceChrono …) hat einen eigenen Leser. Doppelte Dateien werden erkannt, die Originaldatei bleibt erhalten.
- **Einzelansicht**: Kanäle ein- und ausblenden (die Auswahl wird für das nächste Log gemerkt), eine Y-Achse pro Einheit, Lücken der Aufzeichnung,
  Zoomen per Ziehen oder Knopf, Werte am Cursor, Min/Max/Ø/Anfang/Ende/Differenz für den sichtbaren Bereich.
- **Lauf erkennen** (Gaspedal ab 95 %, Schaltpausen bis 1,5 s überbrückt) und **Bereich als neues Log speichern** (das Original bleibt).
- **Entwürfe**: Logs, die nicht direkt freigegeben werden, warten unter *Entwürfe*.
- **Öffentlicher Link** pro Log (`/l/<id>`), ohne Anmeldung sichtbar, solange das Log freigegeben und öffentlich ist; die Fahrgestellnummer bleibt
  dann verborgen.
- **Vergleich** von bis zu 8 Logs (`/v/<id>`): pro Log ein Startpunkt und ein Versatz, Verschieben per Ziehen in der Grafik oder in 0,1-s-Schritten,
  automatisch ausrichten an einem Ereignis (z. B. Vollgas, Drehzahl 3.000, Gangwechsel), X-Achse Zeit oder ein Kanal wie die Drehzahl (bis zum ersten
  Schaltvorgang), Werte aller Logs am Cursor mit Differenz zum ersten. Gespeicherte Vergleiche haben einen eigenen öffentlichen Link.
- **Zusammenführen**: Logs verschiedener Logger (z. B. MHD und RaceBox) im Vergleich nach Uhrzeit ausrichten, fein nachschieben und zu einem
  neuen Log mit allen Kanälen auf einer Zeitachse zusammenführen; die Originale bleiben.
- **Ortsdaten** (Breiten- und Längengrad) sieht nur, wer angemeldet ist – in öffentlichen Logs und Vergleichen fehlen sie.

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
Die lokale Anmeldung bleibt unter `/Account/Login?local=1`.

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
