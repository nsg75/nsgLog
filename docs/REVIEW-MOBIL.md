# Review: nsgLog am Handy

Stand 29.12.2026, geprüft wurde Version 0.5.0 (`db2cce1`). Schwerpunkt: Darstellung und Bedienung am Handy, dazu Fehler, die dabei im Code
aufgefallen sind.

**Nachtrag 30.12.2026:** Die fünf hohen Punkte (L1 bis L5) und L56 sind in 0.5.1 behoben, mitbehoben sind Teile von L14 und L42, in 0.5.2 ein Teil von L24. Alles andere ist offen.
Die Beschreibungen unten zeigen den Stand davor.

## Ergebnis

Die Grundlage stimmt: Mit normalen Titeln scrollt bei 390 und 320 px keine Seite seitlich, alle Eingabefelder haben mindestens 16 px Schrift, Menü, Dialoge
und Dunkelmodus sind in Ordnung. Schwach ist die App dort, wo sie eigenes JavaScript statt MatUi verwendet: **in der Log-Ansicht und vor allem im
Vergleich**. Beide sind für die Maus gebaut.

| Schwere | Anzahl | Bedeutung |
|---|---|---|
| hoch | 5 | Aufgabe am Handy nicht oder nur falsch lösbar |
| mittel | 23 | geht, aber mit Umweg, Fehltipps oder falscher Anzeige |
| niedrig | 27 | Schönheitsfehler, seltene Fälle |

## So wurde geprüft

- Alle Seiten in Chrome mit iPhone-Emulation: 390 × 844, 320 × 568 und Querformat, hell und dunkel, mit echten Touch-Ereignissen, als Besitzer,
  zweiter Benutzer und Gast. Gearbeitet wurde nur mit Kopien der Testdaten.
- Jeder Befund wurde danach ein zweites Mal unabhängig nachgestellt mit dem Ziel, ihn zu widerlegen. Übertriebene sind herabgestuft.
- **✔** heißt: Die Lösung wurde in einer Kopie oder direkt auf der Seite ausprobiert und wirkt. Ohne ✔ ist sie nur am Code überlegt.
- **Nicht geprüft:** ein echtes iPhone. Safari, die App vom Home-Bildschirm, die iOS-Tastatur und VoiceOver können abweichen.

Pfade gelten ab `src/NsgLog.Web/`. Aufwand: klein = wenige Zeilen, mittel = eigener Arbeitsschritt.

## Vorschlag für die Reihenfolge

1. **Lesbar und ohne Datenverlust** (alles klein): L1, L2, L4, L5, L6, L7, L20, L21
2. **Grafik mit dem Finger**: L3, L17, L18 – ein gemeinsames Skript für Log-Ansicht und Vergleich
3. **Falsche Werte und Abstürze**: L26, L27, L28
4. **Vergleich für das Handy umbauen**: L9 bis L16
5. **Listen und Upload**: L8, L22 bis L25, danach die niedrigen Punkte

---

## Hoch

### L1 · Statistik „Im sichtbaren Bereich“ zeigt sechs Zahlen ohne Bezeichnung – behoben in 0.5.1
`wwwroot/js/viewer.js:297` · klein · ✔

Unter 720 px macht MatUi aus Tabellenzeilen Karten und blendet den Kopf aus. Die Zellen aus dem Skript haben kein `data-label`. Pro Kanal stehen deshalb
Min, Max, Ø, Anfang, Ende und Differenz als nackte Zahlen untereinander. „Höchster Ladedruck im Lauf“ ist so nicht ablesbar.

**Lösung:** Erste Zelle `mat-table__primary`, jede Wertzelle `data-label` und `mat-table__keep-label`. Kein eigenes CSS nötig, die Karte wird bei drei
Kanälen 340 statt 877 px hoch.

### L2 · „Werte am Cursor“ sagt nicht, welcher Wert zu welchem Log gehört – behoben in 0.5.1
`wwwroot/js/compare.js:364` · klein · ✔

Gleiche Ursache. Es fehlen Log-Name und Farbe, also genau das, worum es beim Vergleich geht. Im Querformat stimmt die Tabelle.

**Lösung:** `data-label` mit dem Titel des Logs, dazu das Farbfeld in die Zelle. Wert und Differenz in ein gemeinsames `<span>`. Damit lange Titel den Wert
nicht hinausschieben: `.nsg-stats td::before { flex: 0 1 auto; min-width: 0; overflow-wrap: anywhere }` unter 720 px.

### L3 · Die Grafik kennt keine Fingergesten – behoben in 0.5.1, auf einem echten iPhone noch nicht geprüft
`wwwroot/js/viewer.js:184`, `:239` · `wwwroot/js/compare.js:268` · mittel · ✔ (in der Log-Ansicht)

uPlot verarbeitet nur Mausereignisse. Wischen und Ziehen tun nichts, zwei Finger vergrößern die ganze Webseite statt der Zeitachse. Es bleiben `+` und `−`,
und die zoomen immer um die Mitte. Ein Bereich am Rand ist nicht erreichbar, und „Bereich als neues Log“ kann keinen frei gewählten Bereich ausschneiden. Im
Vergleich verschwindet ein kurzes Log am Anfang schon nach dem ersten `+`.

**Lösung:** Ein kleines gemeinsames Skript für beide Ansichten: `touch-action: pan-y`, ein Finger waagerecht liest Werte ab, zwei Finger zoomen, senkrecht
scrollt weiter die Seite (`e.targetTouches` verwenden, bei eingeschaltetem „Verschieben“ aussetzen). Zusätzlich `+` und `−` um die zuletzt angetippte Stelle
zoomen lassen. Auf einem echten iPhone prüfen.

### L4 · Alle Rückmeldungen beim Ausrichten sind unsichtbar – behoben in 0.5.1
`wwwroot/css/app.css:33` · `Pages/Compare/View.cshtml:84` · klein · ✔

`.nsg-hint` wird auf Touch-Geräten ausgeblendet, um Maus-Hinweise zu verstecken. Die Ergebniszeile trägt dieselbe Klasse. „nicht gefunden in …“, „keine
sichere Übereinstimmung“ und „Der Abgleich ist fehlgeschlagen“ sieht am Handy niemand. Im Test ersetzte „Automatisch abgleichen“ eine gute Ausrichtung durch
eine unbrauchbare, ohne sichtbare Erklärung.

**Lösung:** Ergebniszeile mit eigener Klasse und `role="status"`. Auch die Erklärungen in Zeile 53 und 71 sichtbar lassen. Ausblenden nur den Satz mit
„Ziehen markiert … Doppelklick“.

### L5 · Zwei Knöpfe „Speichern“, der untere verwirft die Ausrichtung – behoben in 0.5.1
`Pages/Compare/View.cshtml:147` · `wwwroot/js/compare.js:714` · klein · ✔

Der obere Knopf speichert Ausrichtung und Kanäle, der untere nur Titel und Sichtbarkeit. Wer unten speichert, liest „Gespeichert.“ und hat die Ausrichtung
verloren. Der Stand „Nicht gespeichert“ steht rund 2500 px weiter oben.

**Lösung:** Beim Absenden der Eigenschaften zuerst `save()` abwarten, dann das Formular senden. Scheitert `save()`, nicht senden und unten melden.

---

## Mittel

### Überall

**L6 · Lange Namen ohne Leerzeichen sprengen die Seite** · `wwwroot/css/app.css` · klein · ✔
Ohne Aufnahmedatum wird der Dateiname zum Titel, oft mit Unterstrichen. Dann lassen sich Log-Ansicht, Vergleich und Upload-Ergebnis seitlich schieben (771 px
Inhalt bei 390 px), der Löschdialog schneidet den Namen ab.
Lösung: `overflow-wrap: anywhere` für `.mat-page__title h1`, `.nsg-results li`, `td.mat-table__primary a`, `.u-label` (dort auch `white-space: normal`) und
`.mat-dialog p`; `.nsg-results` mit `grid-template-columns: minmax(0, 1fr)`.

**L7 · Die Auswahl-Leiste scrollt weg und verschiebt die Liste** · `Pages/Index.cshtml:42` · klein · ✔
„Vergleichen“ und „Löschen“ stehen über der Liste. Beim ersten Häkchen rutschen die Zeilen um 116 px nach unten, der zweite Tipp geht daneben. Ab dem dritten
Log ist die Leiste nicht mehr zu sehen.
Lösung: Leiste hinter die Tabelle, `position: sticky` am unteren Rand mit deckendem Hintergrund. Gilt auch für `Drafts`, `Others` und `Compare/Index`.

**L20 · „Link kopieren“ gibt keine Rückmeldung** · `Pages/Logs/View.cshtml:34`, `Pages/Compare/View.cshtml:20` · klein · ✔
MatUi zeigt „Kopiert“ nur im Tooltip, den es am Handy nicht gibt. Dass andere den Link zu einem privaten Log nicht öffnen können, erfährt man auch nicht.
Lösung: In einem Skript für alle Seiten bei `[data-copy]` `MatUi.toast('Link kopiert')`, bei „Privat“ mit Zusatz.

**L24 · Abgelehnte Formulare enden auf einer leeren Seite** · `Pages/Error.cshtml:1` · klein · ✔
Passt das Formular nicht mehr zur Sitzung, kommt Status 400 ohne Inhalt. Die Fehlerseite wird als POST erneut ausgeführt und scheitert selbst an der
Token-Prüfung. In der installierten App gibt es dann keinen Weg zurück.
Lösung: `@attribute [IgnoreAntiforgeryToken]` und eigener Text für 400 („Die Seite war zu lange offen“) mit Knopf „Anmelden“. Betrifft auch nsgVaultSync.
Stand 0.5.2: Die Fehlerseite erscheint statt der leeren Seite. Der eigene Text für 400 und der Knopf „Anmelden“ fehlen noch.

**L25 · Geteilter Link ohne Anmeldung endet in „Diese Seite gibt es nicht“** · `Pages/Error.cshtml:10` · klein · ✔
Wer einen Link auf ein Log für angemeldete Benutzer öffnet, bekommt keinen Hinweis auf die Anmeldung, und danach ist der Link verloren.
Lösung: Für Gäste auf jeder 404 „Anmelden“ mit `returnUrl` anbieten. Weil der Knopf immer erscheint, verrät er nicht, ob es das Log gibt.

### Log-Ansicht

**L17 · Ab der dritten Einheit fehlt die Skala** · `wwwroot/js/viewer.js:149`, `wwwroot/js/compare.js:174` · mittel · ✔ (Zusatz „ohne Achse“)
Unter 560 px gibt es nur zwei Achsen. Die Voreinstellung wählt aber drei Einheiten, Boost bleibt ohne Skala und ohne Hinweis. Im Vergleich trifft es ganze Logs
anderer Geräte.
Lösung: Achsen nur für Einheiten mit Werten im Bild vergeben, bei den übrigen „ohne Achse“ oder besser den Wertebereich in die Legende schreiben.

**L18 · Nach dem Drehen passt die Grafik nicht** · `wwwroot/js/viewer.js:308`, `wwwroot/js/compare.js:717` · klein · ✔
Nur die Breite wird angepasst. Im Querformat ist die Grafik höher als der Bildschirm, zurück im Hochformat bleiben 94 px Zeichenfläche.
Lösung: Höhe im `ResizeObserver` neu berechnen, beim Wechsel über 560 px neu zeichnen.

**L19 · Kanäle wählen ist mühsam** · `wwwroot/css/app.css:22` · mittel · ✔ (Zeilenhöhe)
Liste in der Liste mit zwei bis vier sichtbaren Zeilen, Gewähltes nicht oben, „Alle abwählen“ ganz am Ende.
Lösung: Einheit neben den Namen (44 statt 65 px je Zeile), „Alle abwählen“ in den Kartenkopf, Gewählte beim Laden zuerst. Größerer Schritt: Kanäle als Dialog
an der Grafik.

### Vergleich

**L9 · Grafik und Ausrichten sind nie zusammen im Bild** · `wwwroot/css/app.css:57` · mittel
Pfeile, Start, Versatz und Vorgaben liegen mehr als einen Bildschirm unter der Linie, die sie bewegen.
Lösung: Leiste direkt unter der Grafik mit Log-Auswahl (Farbfeld) und ±0,1 s, dazu die Meldung aus L4. Löst auch L11.

**L10 · Nach dem Tippen in die Grafik ist kein Wert im Bild** · `wwwroot/js/compare.js:193` · mittel
Lösung: Legende abschalten und die Wertetabelle direkt unter die Zeichenfläche stellen. Nicht `legend.live: true` verwenden: uPlot zeigt dann für ein längst
beendetes Log noch Werte an.

**L11 · „Verschieben“ sagt nicht, welches Log bewegt wird** · `wwwroot/js/compare.js:276` · mittel
Der Hinweis ist ausgeblendet, der Auswahlpunkt ist 13 × 13 px groß. Mit einem Kanal als X-Achse passiert beim Tippen gar nichts.
Lösung: Farbfeld, Name und Punkt als `label` mit 44 px Höhe, Log-Name neben dem Knopf, bei anderer X-Achse den Grund nennen.

**L12 · Legende: gleiche Kästchen für alle Kanäle eines Logs** · `wwwroot/js/compare.js:193` · klein · ✔
Farbe steht für das Log, das Strichmuster für den Kanal, die Legende zeigt aber nur durchgezogene Kästchen. Ab dem fünften Kanal wiederholen sich die Muster.
Lösung: Kleiner SVG-Strich mit dem echten Muster in Legende und Kanalliste (dort neben dem Namen), weitere Muster ergänzen.

**L13 · Nach einer Zahleneingabe geht der nächste Tipp verloren** · `wwwroot/js/compare.js:432` · klein · ✔
Jede Änderung baut die Liste neu auf, das angetippte Ziel gibt es dann nicht mehr.
Lösung: In den `change`-Behandlern und in `nudge` nur den Wert nachziehen statt `renderLogs()`.

**L14 · Fehler bleiben stumm oder stehen außerhalb des Bildes** · `wwwroot/js/compare.js:691` · klein · ✔ (Speichern)
Ohne Netz reagieren Speichern, Abgleichen, Hinzufügen und Zusammenführen nicht. Die Absage beim Zusammenführen steht oben im Seitenkopf.
Lösung: `try/catch` und ein `mat-alert--danger` direkt am auslösenden Knopf.

**L15 · Speichern liegt nur ganz oben, und die Seite springt** · `Pages/Compare/View.cshtml:17` · mittel · ✔ (Springen)
„Nicht gespeichert“ bricht den Titel um, die Grafik rutscht unter dem Finger um 32 px weg.
Lösung: Leiste mit `mat-btn-row--sticky` am unteren Rand, sobald etwas geändert ist. Das Springen behebt schon L29.

**L16 · Der Log-Name verlässt die Seite, Ungespeichertes ist weg** · `wwwroot/js/compare.js:421`, `:714` · mittel
Der Name neben dem kleinen Auswahlpunkt sieht nach Auswählen aus, ist aber ein Link. Der einzige Schutz ist `beforeunload`; iOS zeigt dafür vermutlich keine
Frage.
Lösung: Name wählt aus, Öffnen über einen eigenen Symbol-Knopf. Links bei ungespeicherten Änderungen mit `MatUi.confirm` abfangen.

**L21 · Liste der Vergleiche nennt die Logs nicht** · `Pages/Compare/Index.cshtml:40`, `:53` · klein · ✔
Alle heißen „Vergleich Datum Uhrzeit“, die Spalte „Logs“ ist am Handy ausgeblendet.
Lösung: `mat-hide-sm` dort entfernen, Standardtitel aus den Log-Titeln bilden.

**L26 · Falsche Einheit und falsche Texte bei Logs verschiedener Herkunft** · `wwwroot/js/compare.js:46` · mittel · ✔
Gleichnamige Kanäle übernehmen Einheit und Textliste des ersten Logs. 17,4 psi stehen dann unter „bar“, mit sinnloser Differenz. In den vorhandenen
Testlogs (MHD und RaceBox) kommt der Fall nicht vor.
Lösung: Beim Laden in `prepare()` umrechnen (bar/psi/kPa, km/h/mph), Texte auf eine gemeinsame Liste, sonst eigener Kanal.

### Listen, Upload, Import

**L8 · Log-Karten sind hoch, nur der kleine Titel öffnet das Log** · `Pages/Shared/_LogTable.cshtml:27` · mittel · ✔
183 px je Log, das Häkchen allein in einer Zeile, der Titel klein und rechts. Ein Tipp auf die Karte bewirkt nichts.
Lösung: Eigene Klasse `nsg-logs`, die unter 720 px die kompakte MatUi-Karte für Zeilen mit Häkchen nachbildet. Die Liste ist dann weniger als halb so lang.
Beschriftungen mit `clip-path` verstecken, damit Screenreader sie noch lesen.

**L22 · Hochladen zeigt keinen Fortschritt** · `Pages/Upload.cshtml:51` · mittel · ✔
Der Knopf ändert sich nicht. Wer noch einmal tippt, bricht ab und beginnt von vorn.
Lösung: Beim Absenden `is-loading` und `aria-busy`, weitere Tipps verwerfen, „Wird hochgeladen …“ mit `role="status"` neben dem Knopf.

**L23 · Lösch-Rückfrage nennt weder Anzahl noch Namen** · `Pages/Index.cshtml:46`, `Pages/Compare/Index.cshtml:31` · klein · ✔
Der Dialog füllt den Bildschirm, die Auswahl ist nicht mehr zu sehen, das Löschen ist endgültig.
Lösung: `data-confirm` und `data-confirm-title` bei jeder Auswahl neu setzen („3 Logs löschen? …“).

**L27 · Ausschnitte behalten die Uhrzeit des ganzen Logs** · `Services/LogService.cs:219`, `:319` · klein · ✔ (Ausschnitt)
Ein Ausschnitt ab Sekunde 50 hat dieselbe Aufnahmezeit wie sein Original. „Nach Uhrzeit“ und der automatische Abgleich liegen dann falsch. Zusammengeführte
Logs haben dasselbe Problem.
Lösung: `source.RecordedAt?.AddSeconds(first)`; beim Zusammenführen `first.RecordedAt + (origin + Start − Versatz des ersten Logs)`. Vorhandene Ausschnitte
einmalig um `RangeStart` verschieben.

**L28 · Doppelte Kopfzeilen lassen den ganzen Upload abstürzen** · `Services/LogService.cs:85` · klein · ✔
Eine VBO-Datei mit zwei Kommentarzeilen genügt. Fehler 500, die Dateien danach werden nicht mehr importiert, die schuldige wird nicht genannt.
Lösung: Nach Schlüssel gruppieren und Werte verbinden. In `Upload.cshtml.cs` Fehler je Datei abfangen. Test ergänzen.

---

## Niedrig

| Nr. | Befund | Stelle | Lösung |
|---|---|---|---|
| L29 | Seitenkopf: Knöpfe ohne Abstand, Text in schmaler Spalte. `mat-page__actions` ist nirgends definiert | `Pages/Shared/_Layout.cshtml:116`, `css/app.css` | `.mat-page__actions` als `flex` mit `gap`, Kopf am Handy untereinander ✔ |
| L30 | Kanäle wechseln ihre Farbe beim Neuladen und Abwählen | `js/viewer.js:43` | gespeicherte Reihenfolge behalten, feste Farbe je Kanal ✔ |
| L31 | Achsenzahlen in schwachen Linienfarben, hell und dunkel; Farben wiederholen sich ab Kanal 13 | `js/viewer.js:13` | Zahlen in `--mat-text-muted`, Violett und Indigo im Dunkeln aufhellen |
| L32 | Beim Laden leere Fläche; schnelles Ankreuzen lässt die Grafik kurz verschwinden | `js/viewer.js:205` | überholte Antworten verwerfen ✔, Ladetext mit `role="status"` |
| L33 | Ladefehler ohne „Erneut versuchen“, Text bleibt später stehen | `js/viewer.js:201` | Text in jedem Zweig setzen wie in `compare.js:222` |
| L34 | „Der Bereich ist zu kurz“ erscheint grün als Erfolg | `Pages/Logs/View.cshtml.cs:85` | Knopf sperren oder `mat-alert--warning` |
| L35 | „rpm“ überdeckt die Zahlen der rechten Achse | `js/viewer.js:158`, `js/compare.js:175` | `size` 48, `labelSize` 16, `gap` 3, Striche 4 ✔ |
| L36 | Löschen: Knopf heißt „OK“, danach keine Meldung | `Pages/Logs/View.cshtml:148`, `Pages/Compare/View.cshtml:151` | `data-confirm-ok="Löschen"` und `Message` setzen |
| L37 | `+` springt nach dem ersten Tippen auf die andere Seite | `Pages/Compare/View.cshtml:108` | Bereichsangabe ans Ende mit fester Höhe ✔ |
| L38 | Nach „Zurück“ zeigen Start und Versatz alte Zahlen | `js/compare.js:382` | `input.autocomplete = 'off'` ✔ |
| L39 | Log ohne gewählten Kanal verschwindet ohne Hinweis aus der Grafik | `js/compare.js:404` | Hinweiszeile unter dem Namen, Start begrenzen |
| L40 | Vergleich: Achsen behalten die alte Farbe, wenn das System auf dunkel wechselt | `js/compare.js:718` | `matchMedia`-Zuhörer aus `viewer.js:310` übernehmen ✔ |
| L41 | 320 px: Pfeile reißen auseinander, Kanalauswahl zeigt nur „Ac“ | `css/app.css:64` | Zeile ohne Umbruch, Kanalauswahl in eigener Zeile ✔ |
| L42 | Texte sprechen von Maus, Klick und „links“ | `js/compare.js:327`, `Pages/Compare/Index.cshtml:19`, `Pages/Logs/View.cshtml:97` | „Tippe in die Grafik“, „wähle“ |
| L43 | Lange Listen ohne Anzahl, „Alle auswählen“ fehlt im Hochformat, leere Suche ohne „Zurücksetzen“ | `Services/LogService.cs:108`, `Pages/Index.cshtml` | in dieser Reihenfolge: Zurücksetzen, Anzahl, „Alle“ in die Leiste |
| L44 | Querformat: Inhalt reicht bis unter die Kamera-Aussparung | `css/app.css:48` | seitlicher Abstand mit `--mat-safe-left/right` ✔ |
| L45 | Mehr als 8 Logs im Vergleich: der Rest fällt ohne Hinweis weg | `Services/ComparisonService.cs:36` | Meldung als `mat-alert--info` |
| L46 | „Alle freigeben“ ohne Rückfrage, auch bei nicht privaten Entwürfen | `Pages/Drafts.cshtml:13` | Rückfrage nur, wenn andere danach etwas sehen ✔ |
| L47 | Ohne Netz nur die Fehlerseite des Browsers | `sw.js:13` | kleine `offline.html` mit „Erneut versuchen“ ✔ |
| L48 | Anmeldung scheitert bei großem Anfangsbuchstaben im Benutzernamen | `Pages/Account/Login.cshtml:40` | `autocapitalize="none"`, Vergleich ohne Groß/Klein |
| L49 | Upload-Zeit steht unter „Aufgezeichnet“ | `Pages/Shared/_LogTable.cshtml:34` | „hochgeladen …“ in den Wert schreiben |
| L50 | Nach dem Löschen ist die Suche weg | `Pages/Index.cshtml:40` | `asp-route-q="@Model.Q"` am Formular ✔ |
| L51 | Upload-Feld ohne Dateiliste, 100-MB-Grenze nirgends genannt | `Pages/Upload.cshtml:43` | `mat-upload` von MatUi mit `data-max-size` ✔ |
| L52 | Benutzerliste zeigt eine Zahl ohne Bezeichnung | `Pages/Admin/Users.cshtml:33`, `:36` | `mat-table__keep-label` ✔ |
| L53 | Dauer ab einer Stunde: „1:48:19 min“ | `Infrastructure/Ui.cs:25` | ab 3600 s „h“ |
| L54 | Service Worker behält alte Dateien im Speicher | `sw.js:15` | Einträge mit altem `?v=` löschen, `/icon` nicht speichern |
| L55 | Grüne Statusleiste passt nicht zur grauen Kopfleiste | `Pages/Shared/_Head.cshtml:5` | Farbe der Kopfleiste setzen, oder MatUi ab 0.13.1 |

**Beim Beheben gefunden (30.12.2026), behoben in 0.5.1:**

| Nr. | Problem | Stelle | Lösung |
|---|---|---|---|
| L56 | Mit MatIdentity wirken `?local=1`, `?signedOut=1` und `?ssoError=1` nicht, nur `true` wird gelesen: „Lokal anmelden“ und Abmelden führen wieder zu MatIdentity ✔ | `Pages/Account/Login.cshtml.cs` | Werte selbst aus der Adresse lesen, wie nsgVaultSync 0.1.1 |

## Was gut ist

- Menü-Schublade mit Knopf und Wischen, Fokus kehrt zurück, von jeder Seite kommt man ohne Zurück-Knopf weg.
- „Lauf erkennen“ trifft den Volllastlauf mit einem Tipp. Senkrechtes Wischen über die Grafik scrollt normal.
- „Verschieben“ im Vergleich folgt dem Finger flüssig, auch auf stark gebremster CPU.
- Upload beantwortet leere, falsche und doppelte Dateien mit eigenen, verständlichen Meldungen.
- Ändern, Löschen und Herunterladen fremder Logs weist der Server ab, GPS-Kanäle gibt er an andere nicht heraus.
- Alle 79 vorhandenen Tests sind grün.

## Offen: nur am iPhone zu klären

- Fingergesten aus L3, Doppeltipp und langes Drücken auf der Grafik
- ob Safari beim Verlassen ungespeicherter Änderungen fragt (L5, L16)
- ob `.vbo`, `.msl` und `.gz` im Dateidialog wählbar sind
- Herunterladen in der App vom Home-Bildschirm, VoiceOver
