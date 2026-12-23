# ScreenKeeper – Tests ausführen

Alle Befehle aus dem Repo-Root (Ordner mit `SPEC.md`). Voraussetzung: .NET SDK 10, Windows 10 (ab 2004) oder 11.
Für Aufnahmen muss der Desktop entsperrt sein (bei gesperrtem Bildschirm oder minimiertem Remotedesktop-Fenster
meldet `--capture` „Windows-Fehler 5“ und endet mit Exit-Code 1).

## 1. Build

```
dotnet build ScreenKeeper\ScreenKeeper.csproj -c Release --no-incremental
```

Erwartet: `0 Warning(s)`, `0 Error(s)` (bzw. `0 Warnung(en)`, `0 Fehler` bei deutscher SDK-Ausgabe). Die EXE liegt unter
`ScreenKeeper\bin\Release\net10.0-windows10.0.19041.0\ScreenKeeper.exe` (im Folgenden `ScreenKeeper.exe`).

## 2. Unit-Tests (xUnit)

```
dotnet test ScreenKeeper.Tests\ScreenKeeper.Tests.csproj
```

Erwartet: `Passed!  - Failed: 0, Passed: 612, Skipped: 0, Total: 612` (Stand 0.18.1; 0.17.0: 574). In einer getrennten
Remotedesktop-Sitzung scheitern die drei `RenderServiceTests` `Render_FullImageIsIdentical`,
`Render_DrawsCapturedCursorAtHotspot` und `Render_CutsRegionExactly` (kein Rendern ohne Bildschirm), ebenso
`Version0150OcrTests.Storage_SaveNewCapture_WritesCrop_AndUpdateThumbnailRewritesIt` (rendert den Zuschnitt). Die
Windows-Texterkennung selbst ist nicht Teil der Unit-Tests (nur Umrechnung, Wortauswahl, Format; siehe unten
`--capture --no-editor`). Die Tests schreiben nur in
`%TEMP%\ScreenKeeperTests\…` und räumen danach auf; sie brauchen keinen entsperrten Desktop.

## 3. Headless-Testschalter

Mit einem dieser Schalter startet ScreenKeeper **ohne** Tray, Mutex und Hotkeys (läuft also auch neben einer
laufenden Instanz), schreibt Ergebnisse auf stdout und endet mit Exit-Code 0 (Erfolg) bzw. 1 (Fehler, Meldung auf
stderr). Die EXE ist eine Windows-Anwendung; damit PowerShell auf das Ende wartet und den Exit-Code sieht:

```powershell
$exe = ".\ScreenKeeper\bin\Release\net10.0-windows10.0.19041.0\ScreenKeeper.exe"
$p = Start-Process $exe -ArgumentList "--version" -Wait -PassThru -RedirectStandardOutput out.txt -RedirectStandardError err.txt
$p.ExitCode; Get-Content out.txt
```

Testordner (`<Ordner>`) am besten unter `%TEMP%` anlegen, damit nichts im echten Bilder-Ordner landet.

| Befehl | Was passiert | Erwartete Ausgabe |
|---|---|---|
| `--version` | Version ausgeben | `0.6.0` |
| `--capture --no-editor --folder <Ordner>` | echte Aufnahme aller Monitore, speichern, Zuschnitt und Texterkennung abwarten | drei Zeilen: Pfade von `.png`, `.json`, `.thumb.jpg` unter `<Ordner>\JJJJ\MM\`; daneben `<Name>.crop.png` (gleiche Größe wie das PNG); die JSON enthält `ocrText` (Text des ganzen Bildes, kein `ocr`-Objekt), sofern eine Windows-OCR-Sprache installiert ist (sonst Protokoll `Texterkennung nicht verfügbar …`, `ocrText: null`) |
| `--capture --folder <Ordner>` | wie oben, danach Vollbild-Editor (Esc schließt) | drei Pfade; Exit 0 nach dem Schließen |
| `--capture --test-capture-timing --folder <Ordner>` | Editor vorwärmen (wie der Tray-Betrieb beim Start), dann 3× Aufnahme + Editor wie per Hotkey, Zeit bis zum sichtbaren Editor messen, Editor schließen | `warmUpMs=…`, `run=1 visibleMs=…` … `run=3 …`, `min=… max=… warmAvg=…` (Ziel: alle < 300) |
| `--open <json>` | vorhandene Aufnahme im Editor öffnen (Vollbild bei gleicher Monitor-Anordnung, sonst Fenster) | Exit 0 nach dem Schließen; JSON neu geschrieben |
| `--open <json> --test-select x,y,w,h` | Bereich setzen, nach 1 s in die Zwischenablage kopieren, schließen | Exit 0; Log: `Zwischenablage: w×h bei x,y` |
| `--open <json> --test-annotate` | jedes Zeichenwerkzeug über echte Maus-Sequenzen bedienen (ab 0.17 auch „Fixe Textbox“ per Klick und den Marker-Stift als sich kreuzende Schleife mit Höhenänderung unterwegs), verschieben, vergrößern, 3× Rückgängig/Wiederholen, speichern | Exit 0; Log: `Test: Marker-Stift N Punkte, B×H bei X,Y (Höhe 24 → 26)` und `Test: 14 Objekte hinzugefügt, 21 Rückgängig-Schritte, Typen: …` (alle 11 Typen; mindestens 21 Schritte, weniger als 22, wenn gemerkte Linienenden schon passen) |
| `--open <json> --test-magnifier` | Lupen-Zoom und -Größe über dieselben Wege wie Rad und +/- je einen Schritt ändern, Tastenhilfe prüfen, „Letzten Bereich“ mit einem Bereich in der Bildmitte übernehmen; speichert keine Einstellungen | Exit 0; `zoom=8->9 size=160->170 changed=True pendingSave=True`, `hints="…" hintsOk=True mode=…`, `lastSelection state=… applied=… selectionOk=True undoSteps=…` (Vollbild: `Available`/`True`/`1`, Fenster: `OtherLayout`/`False`/`0`) |
| `--render <json> <out.png> --region selection\|full\|monitor:<n>` | Dokument mit Zeichnungen rendern (derselbe Weg wie der Export) | Pfad von `out.png` |
| `--history --folder <Ordner> --test-history` | History öffnen, alle Einträge nachladen, Kennzahlen ausgeben, schließen | `entries=60 … firstBlockMs=…`, `total=… allMs=…`, `bindingErrors=0` |
| `--history --folder <Ordner> --test-edit <Name>` | Bearbeiten-Befehl der History, Editor nach 1 s schließen, Eintrag aktualisiert? | `edited=<Name> mode=… editorActive=True … hasJson=True reloaded=True` |
| `--history --folder <Ordner> --test-delete <Name>` | Aufnahme über den Löschen-Befehl der History in den Papierkorb | `deleted=<Name> before=… remaining=… filesLeft=0` |
| `--history --folder <Ordner> --test-duplicate <Name>` | Kopie über den Befehl der History anlegen | `duplicated=<Name> copy=<Name>_2 newFiles=3 … newIds=True originalUnchanged=True adjacent=True selected=True` |
| `--history --folder <Ordner> --test-permanent <Name>` | „Permanent“ umschalten, JSON prüfen, zurückschalten | `permanent=<Name> … json=True … restored=True ok=True` |
| `--retention --folder <Ordner> [--days <n>] [--dry-run]` | ein Aufräum-Lauf wie im Tray-Betrieb (Papierkorb) | `days=… expired=… keptPermanent=… filesLeft=0` |
| `--settings --test-settings` | alle Seiten des Einstellungsfensters laden, Kennzahlen, schließen ohne Speichern | `tabs=3 storage=… export=… preview=…`, `hotkeys=… status=… autostart=…`, `remote=True delay=3 ask=False after=edit`, `bindingErrors=0` |

Hinweise:

- `--test-annotate` immer auf einer **frischen** Aufnahme (bzw. Kopie) laufen lassen: Das Ergebnis wird gespeichert,
  ein zweiter Lauf auf derselben Datei trifft mit den Text-Werkzeugen die vorhandenen Texte (öffnet sie zum Bearbeiten
  statt neue Objekte anzulegen) und meldet dann zu wenige Schritte (Exit 1).
- `--test-select` überschreibt die Zwischenablage. Prüfen, dass Bitmap **und** PNG darin liegen:

  ```powershell
  Add-Type -AssemblyName System.Windows.Forms, System.Drawing
  (Get-Clipboard -Format Image).Size                                   # z. B. {Width=300, Height=200}
  $data = [Windows.Forms.Clipboard]::GetDataObject(); $data.GetFormats($false)   # Bitmap, PNG
  [Drawing.Image]::FromStream($data.GetData('PNG')).Size              # gleiche Größe, 32 bpp mit Alpha
  ```

- Für eine History mit vielen Einträgen genügen kleine PNGs mit passendem Namen (`JJJJ-MM-TT_HH-mm-ss.png` in
  `<Ordner>\JJJJ\MM\`); fehlende JSON-Dateien und Vorschaubilder sind erlaubt. Richtwerte bei 5.000 Aufnahmen:
  erster Block ca. 0,6 s, alle ca. 3,5 s.

## 4. Tray-Betrieb (manuell bzw. per Skript)

1. `ScreenKeeper.exe` ohne Argumente starten. Nach 1–3 s steht im Protokoll `%APPDATA%\ScreenKeeper\log.txt`:
   `ScreenKeeper 0.6.0 gestartet, Ablage: …`, je Hotkey `… registriert` oder `… nicht registrierbar (Fehler 1409) –
   Tastatur-Hook wird verwendet` und ggf. `Tastatur-Hook installiert für …`, danach `Editor vorgewärmt in … ms`.
2. Druck drücken → Vollbild-Editor im Vordergrund; Protokoll `Aufnahme … (Zeiger …, Bild …, Monitore/Fenster …)` und
   `Editor sichtbar nach … ms`. Esc → `Bearbeitungsstand gespeichert in … ms`.
3. Automatisiert lässt sich das mit `SendInput` für `VK_SNAPSHOT` (0x2C) nachstellen; der Editor wird über den
   Fenstertitel „ScreenKeeper – Bearbeiten“ gefunden und mit `PostMessage(WM_KEYDOWN, VK_ESCAPE)` geschlossen.
   Die Aufnahme landet im Standard-Ablageordner `Bilder\ScreenKeeper` – danach wieder löschen.
4. Beenden über Tray → *Beenden* (bei offenem Editor wird dessen Stand vorher gespeichert).

## 5. Manuelle Prüfung: Remotedesktop, verzögerte Aufnahme, Lupe, letzter Bereich

Nicht automatisierbar (braucht eine echte Remotedesktop-Verbindung bzw. Fokus und Bildschirm). Protokoll jeweils in
`%APPDATA%\ScreenKeeper\log.txt`.

**Hotkeys im Remotedesktop-Vollbild** (Einstellung „Hotkeys auch in Remotedesktop-Sitzungen abfangen“ an):

1. ScreenKeeper starten (nicht als Administrator), mstsc mit einer Sitzung im Vollbild öffnen. Protokoll:
   `Remotedesktop-Erfassung aktiv für Fensterklasse(n) TscShellContainerClass` und beim Aktivieren
   `Remotedesktop-Fenster (TscShellContainerClass) im Vordergrund – Tastatur-Hook wird neu gesetzt`.
2. Im Vollbild Druck, Strg+Druck, Shift+Druck drücken: jeweils genau eine Aktion (Editor bzw. gespeichert bzw.
   History), die Sitzung bekommt die Taste nicht.
3. Win, Alt+Tab, Strg+Alt+Ende, normales Tippen in der Sitzung: unverändert in der Sitzung.
4. Aus dem Vollbild zu einem lokalen Fenster wechseln (Protokoll `… nicht mehr im Vordergrund`), Hotkeys drücken:
   jeweils genau eine Aktion (kein doppelter Editor, keine doppelte Aufnahme).
5. Zurück ins Vollbild, Hotkeys erneut prüfen (Hook wird bei jeder Aktivierung neu gesetzt).
6. Einstellungen → Hotkeys, ein Hotkey-Feld anklicken (Aufzeichnung): Während der Aufzeichnung darf im RDP-Fenster
   nichts geschluckt werden; nach dem Verlassen des Felds wieder wie in 2.
7. Schalter aus → Übernehmen: Im Vollbild kommen die Hotkeys nicht mehr an (Verhalten wie vor 0.9).
8. mstsc als Administrator starten, ScreenKeeper nicht: Protokoll-Hinweis `… läuft mit Administratorrechten …`.
9. ScreenKeeper starten, während das RDP-Vollbild schon vorne ist: Protokoll `… bereits im Vordergrund …`, Hotkeys
   funktionieren sofort.

**Druck an Remotesitzung durchreichen** (z. B. Strg+Umschalt+Druck):

1. In der Sitzung ein Programm öffnen, das Druck sichtbar verarbeitet (z. B. Paint: nach Druck Strg+V).
2. Im RDP-Vollbild Strg+Umschalt+Druck: lokal keine Aufnahme, in der Sitzung landet ein Bildschirmfoto in deren
   Zwischenablage; Protokoll `Druck an die Remotesitzung durchgereicht (2 Zusatztaste(n) kurz losgelassen)`.
3. Zusatztasten danach weiter halten und eine andere Taste drücken: die Sitzung sieht sie weiterhin als gehalten.
4. Lokal (außerhalb RDP) Strg+Umschalt+Druck: geht unverändert an das lokale Programm (weder Aufnahme noch Durchreichen).
5. Gleiche Kombination wie ein anderer Hotkey eintragen → beim Speichern Fehler „… gleich …“.

**Verzögerte Aufnahme** (Hotkey z. B. Strg+Alt+D):

1. Feste Verzögerung 3 s: Hotkey, im Zielprogramm ein Menü aufklappen. Overlay rechts unten auf dem Monitor mit dem
   Mauszeiger zählt 3, 2, 1, Tray-Tooltip zeigt `Aufnahme in … s`; das Menü bleibt offen (kein Fokuswechsel), die
   Aufnahme zeigt das Menü, aber **nicht** das Overlay.
2. Esc während des Countdowns → Abbruch (Protokoll `Verzögerte Aufnahme abgebrochen (Esc)`); danach geht Esc wieder
   normal an die Programme. Ebenso Klick aufs Tray-Symbol, ebenso Druck (normale Aufnahme, Countdown bricht ab).
3. Hotkey während des Countdowns → sofort aufnehmen.
4. „Jedes Mal nach der Verzögerung fragen“ an: Dialog erscheint vorne, Wert vorbelegt; 5 s anklicken → Dialog weg,
   das vorherige Fenster hat wieder den Fokus, Countdown 5 s; beim nächsten Mal ist 5 vorbelegt. Enter bzw. der
   Hotkey im Dialog startet mit dem eingetragenen Wert, Esc bricht ab.
5. „Danach: Aufnahme nur speichern“: nach Ablauf Benachrichtigung statt Editor.
6. Editor offen → Hotkey holt nur den Editor nach vorne.
7. Im RDP-Vollbild: Hotkey und Esc funktionieren ebenso; die Aufnahme zeigt den lokalen Bildschirm mit dem RDP-Fenster.
8. Tray-Menü → *Verzögerte Aufnahme* startet mit der eingestellten Betriebsart.

**Lupe im Editor verstellen** (frische Aufnahme per Druck, Vollbild-Editor; Werkzeug „Bereich“, noch kein Bereich):

1. Unter der Lupe steht eine zweite, kleinere Zeile `Rad: Zoom 8×   +/-: Größe 160 px`.
2. Mausrad rauf/runter: Zoom ändert sich in ganzen Schritten (4–16), die Zeile zeigt den Wert, die Lupe folgt sofort
   ohne Mausbewegung. + / - (Haupttastatur und Ziffernblock): Größe in 10er-Schritten (80–400 px); in einer Ecke des
   Monitors ragt die vergrößerte Lupe nicht hinaus.
3. Etwa 1 s nach dem letzten Schritt Protokoll `Lupe: Zoom …, Größe … gespeichert` (einmal, nicht je Schritt);
   Einstellungen → Editor zeigt dieselben Werte. Ist das Einstellungsfenster dabei offen, zieht es die Werte nach;
   Übernehmen schreibt nicht die alten zurück.
4. Text-Werkzeug, Text mit + und - tippen: Zeichen landen im Text, die Lupe ändert sich nicht.
   Ist ein Nummern-Stempel ausgewählt (ab 0.12), ändern + und - dessen Nummer statt der Lupengröße.
5. Aufnahme mit anderer Monitor-Anordnung aus der History (Fenster-Editor): Rad scrollt, Strg+Rad zoomt die Ansicht,
   **Alt+Rad** ändert den Lupen-Zoom; Zeile `Alt+Rad: …`; nach dem Loslassen von Alt ist das Fenstermenü nicht aktiv
   (der nächste Tastendruck wirkt normal).
6. Einstellungen → „Tastenhilfe unter der Lupe, am Nummern-Stempel und am Marker-Stift anzeigen“ aus → nächster
   Editor ohne die Zeile.

**Letzten Bereich** (Vollbild-Editor):

1. Bereich aufziehen, mit Enter kopieren (oder Esc). Protokoll `Letzter Bereich gemerkt: B×H bei X,Y (Bildschirm)`.
2. Neue Aufnahme: Knopf „Letzten Bereich“ (direkt nach den Werkzeugen) bzw. **Strg+L** setzt denselben Bereich an
   derselben Bildschirmstelle; Strg+Z nimmt ihn in einem Schritt zurück. `settings.json` enthält `lastSelection`.
3. „Aufnahme verwerfen“ mit geändertem Bereich: `lastSelection` bleibt unverändert.
4. Alte Aufnahme aus der History nur öffnen und schließen: `lastSelection` bleibt unverändert.
5. Fenster-Editor (andere Anordnung): Knopf ausgegraut, Tooltip nennt den Grund; ebenso ohne gemerkten Bereich.

**Text-Werkzeug: festes Feld, Auto-Größe, Ausrichtung** (ab 0.10, Editor mit beliebiger Aufnahme; ab 0.17 gilt
das Feld für das Werkzeug „Fixe Textbox“, siehe den Abschnitt danach):

1. Fixe Textbox (T, T), Feld aufziehen: gestrichelte Vorschau wie beim Rechteck (Shift = Quadrat, am Bildrand begrenzt). Danach
   Eingabefeld genau in Feldgröße mit schwarz-weiß gestricheltem Rahmen.
2. Schriftgröße → „Auto“, viel Text tippen: die Schrift wird beim Tippen kleiner, der Knopf zeigt „Auto“ und darunter
   die wirksame Größe „… px“ (zweizeilig ab 0.17; bis 0.16 „Auto (… px)“).
   Enter → neue Zeile; Strg+Enter (oder Klick daneben) → gezeichneter Text sieht genauso aus wie im Eingabefeld.
3. Mit „Auswahl“ (oder weiter mit T) an einem Eck-/Seitenanfasser ziehen: Feld ändert Breite/Höhe, Auto-Schrift
   wächst bzw. schrumpft mit; bei fester Größe bleibt die Schrift, überstehender Text wird am Feldrand abgeschnitten
   (auch nach Strg+C / Export).
4. Schriftgröße-Menü: ins Eingabefeld klicken, `18,5` + Enter → Knopf „18,5 px“, „Auto“ aus; Backspace/Buchstaben im
   Eingabefeld löschen kein Objekt und wechseln kein Werkzeug; danach tippt man im Textfeld weiter.
5. Ausrichtung: 3×3-Raster, Tooltips; „Mitte“ zentriert den Text im Feld, „unten rechts“ setzt ihn rechtsbündig an den
   unteren Rand. Freier Text (Werkzeug „Fixe Schriftgröße“) wächst, nur horizontale Ausrichtung.
6. Editor schließen, neu öffnen: das nächste Textfeld übernimmt Auto/feste Größe, Ausrichtung, Farbe, Hintergrund
   (`settings.json`: ab 0.17 `defaultTextBoxAutoFontSize`/`defaultTextBoxFontSize`, `defaultTextAlignment`).
7. Eine Aufnahme aus 0.9 mit Text öffnen: Text sieht unverändert aus.

**Zwei Text-Werkzeuge und Moduswechsel** (ab 0.17, Editor mit beliebiger Aufnahme):

1. Werkzeugleiste: „T“ (fixe Schriftgröße) und „T im Rahmen“ (fixe Textbox) bilden die Gruppe „Text“ (Knopf nach
   dem Textmarker, Spalte beim Überfahren, siehe „Werkzeug-Gruppen“); beide Tooltips nennen (T). Knöpfe rechts vom
   Optionsplatz wandern beim Werkzeugwechsel nicht.
2. T → „Fixe Schriftgröße“ aktiv, Mauszeiger Textcursor. T → „Fixe Textbox“, Zeiger Fadenkreuz (über vorhandenem
   Text Textcursor). T → wieder „Fixe Schriftgröße“. Rechteck (R), dann T → das zuletzt benutzte Text-Werkzeug.
3. Fixe Schriftgröße: Klick, tippen → Text wächst in Breite und Höhe, kein gestrichelter Rahmen, keine Anfasser.
   Waagrecht ziehen (auch schräg): Vorschau nur so hoch wie eine Zeile; danach bricht der Text an der gezogenen Breite
   um und wächst nach unten. Schriftgröße-Menü ohne „Auto“.
4. Fixe Textbox: einfacher Klick → Feld 240 × 80 ab dem Klickpunkt (nahe dem rechten/unteren Bildrand ins Bild
   geschoben), sofort tippen; Schriftgröße „Auto“ (Menü mit „Auto“). Auf feste Größe umstellen → Umbruch und
   Abschneiden am Feldrand wie bisher.
5. Schriftgröße getrennt: bei „Fixe Schriftgröße“ 32 px wählen, bei „Fixe Textbox“ bleibt „Auto“ (bzw. deren Wert);
   nach Neustart des Editors beides wie zuletzt.
6. Klick auf einen vorhandenen freien Text bzw. ein Feld bearbeitet ihn – in beiden Werkzeugen.
7. Wechsel-Knopf (rechts neben der Ausrichtung): ohne ausgewählten/bearbeiteten Text ausgegraut (Tooltip sagt, dass ein
   Text ausgewählt sein muss). Text auswählen: Symbol und Tooltip zeigen den Zielmodus. Klicken → der Text sieht gleich
   aus (Feld → frei: gleiche Schrift und Zeilen, gestrichelter Rahmen/Anfasser weg; frei → Feld: Rahmen in Textgröße,
   Knopf „Auto“ mit nahezu gleicher Größe). Strg+Z nimmt den Wechsel in einem Schritt zurück; das aktive Werkzeug
   bleibt. Während der Eingabe: Wechsel möglich, das Eingabefeld passt sich an (Rahmen/Anfasser erscheinen bzw.
   verschwinden), weiter tippen geht.
8. Optionsplatz: mit allen Text-Optionen inklusive Wechsel-Knopf (auch mit „Auto“ und 400 px) nichts abgeschnitten.
9. Freier Text ohne Größen-Anfasser: Fixe Schriftgröße, Text tippen, Esc → Text ausgewählt, Auswahlrahmen sichtbar,
   aber keine Anfasser; über Ecken und Seiten des Rahmens kein Doppelpfeil-Zeiger (nur Verschieben-Zeiger auf dem
   Text), Ziehen dort verschiebt nur. Genauso in „Auswahl“ und während der Bearbeitung. Feld (Fixe Textbox) zum
   Vergleich: alle 8 Anfasser wie bisher. Schriftgröße über das Menü ändern → Rahmen folgt dem Text.
10. Langes Wort, schmale Umbruchbreite: Fixe Schriftgröße, 37 px, ca. 80 px breit aufziehen, „testasdfaasfsdfsdf“
    tippen → das Wort bricht innerhalb um; nach Strg+Enter sieht der gezeichnete Text genauso aus (gleiche Zeilen,
    nichts mit „…“ gekürzt oder abgeschnitten, Rahmen/Hintergrund umfasst alles), erneut hineinklicken → unverändert.
    Kopieren/Speichern bzw. `--render`: ebenfalls ganz zu sehen. Wechsel-Knopf → Feld mit denselben Zeilen.

**Werkzeug-Gruppen** (ab 0.17, frische Aufnahme per Druck; vorher `%APPDATA%\ScreenKeeper\settings.json` sichern,
wenn das eigene Layout erhalten bleiben soll):

1. Leiste: 9 Werkzeug-Knöpfe – Bereich, Auswahl, Rechteck, Pfeil, Textmarker, T, Verpixeln, Stempel, Text auswählen.
   Rechteck, Pfeil, Textmarker (mit Marker-Stift), T, Verpixeln und Stempel tragen unten rechts ein kleines Dreieck, die
   übrigen nicht.
2. Maus auf „Rechteck“ (ohne Klick): nach kurzer Zeit (ca. 0,15 s) klappt darunter eine Spalte mit „Ellipse“ aus –
   gleiche Knopfgröße und Hintergrund wie die Leiste, Knopf genau unter dem Rechteck, keine Lücke; Tooltip in der
   Spalte. Die Leiste ändert Breite und Lage nicht. Bei „Pfeil“: Linie, Freihand (in dieser Reihenfolge).
3. Von „Rechteck“ in die Spalte fahren: sie bleibt offen. Spalte und Knopf verlassen: sie schließt kurz danach. Über
   „Rechteck“ zu „Pfeil“ wechseln: nur noch die Spalte von „Pfeil“ ist offen. Über Einzel-Knöpfen (Bereich, Text auswählen)
   klappt nichts aus.
4. In der Spalte „Ellipse“ klicken: Ellipse aktiv (Knopf in der Leiste blau, Symbol jetzt Ellipse), Spalte zu; erneutes
   Überfahren zeigt „Rechteck“ in der Spalte. Klick auf den Gruppen-Knopf aktiviert sofort die Ellipse. Ein Klick in die
   Spalte zeichnet nichts auf das Bild; danach funktionieren Tastenkürzel sofort (z. B. R, Strg+Z).
5. Kürzel: R → Rechteck rückt in die Leiste; L / F → Linie bzw. Freihand im Pfeil-Knopf; T, T → wechselt zwischen
   „T“ und „T im Rahmen“ im Text-Knopf; H, H → wechselt zwischen Textmarker und Marker-Stift im Textmarker-Knopf;
   B, N, M, P entsprechend. Werkzeug „Bereich“ + Rechtsklick → „Auswahl“
   hervorgehoben; Pfeil zeichnen + Esc → „Auswahl“.
6. Leiste unten (Bereich bis knapp über den unteren Monitorrand ziehen, Leiste steht darüber bzw. am unteren Rand;
   oder ohne Bereich ausweichen lassen): Spalte klappt nach oben aus, ebenfalls ohne Lücke. Auf einem zweiten Monitor
   (auch mit anderer Skalierung) richtig unter bzw. über dem Knopf.
7. Spalte offen, Bereich ändern über Strg+Z: die Leiste bleibt stehen, solange Maus über Knopf/Spalte ist. Beim
   Aufziehen eines neuen Bereichs (Leiste verschwindet) ist auch die Spalte weg. Alt+Tab bei offener Spalte: Spalte zu.
8. Ellipse und Freihand wählen, Esc (Editor zu), neue Aufnahme: Rechteck-Knopf zeigt Ellipse, Pfeil-Knopf Freihand;
   `settings.json` enthält `toolGroups` mit `"shown": "ellipse"` bzw. `"freehand"`. `toolGroups` von Hand verderben
   (z. B. `"toolGroups": 5` oder unbekannte Keys): Leiste mit Standard bzw. bereinigtem Layout, die übrigen
   Einstellungen bleiben erhalten, keine `settings.json.broken`.

**Werkzeuge umziehen und zurücksetzen** (ab 0.17, frische Aufnahme per Druck; vorher `settings.json` sichern):

1. Tooltip von „Rechteck“ (Gruppe mit Spalte): zweite Zeile „Gedrückt halten und ziehen: Werkzeug umsortieren“;
   Text auswählen, Bereich und die Knöpfe in einer Spalte ohne diese Zeile.
2. Kurzer Klick auf „Text auswählen“ (auch mit leichtem Verrutschen, auch 0,3 s gedrückt): Werkzeug wird aktiv wie bisher.
   0,4 s ruhig halten: ein größeres, halbtransparentes Symbol hängt am Zeiger, der Knopf ist abgedunkelt; sofort an
   derselben Stelle loslassen: nichts ändert sich, kein Werkzeugwechsel.
3. „Text auswählen“ abheben und auf die Mitte von „Rechteck“ ziehen: weißer Rahmen um „Rechteck“, die Spalte klappt aus;
   Loslassen auf dem Knopf: Leiste einen Knopf schmaler, Spalte von „Rechteck“ = Ellipse, Text auswählen; aktives
   Werkzeug unverändert (nicht Text auswählen). In die Spalte fahren: waagrechter Strich zwischen bzw. über/unter den
   Einträgen; an einer Stelle loslassen → Reihenfolge entsprechend (nächstes Überfahren prüfen).
4. „Ellipse“ aus der Spalte abheben und an den Rand zwischen „Auswahl“ und „Rechteck“ (äußeres Viertel eines Knopfs)
   ziehen: senkrechter Strich; Loslassen → eigener Knopf an dieser Stelle. Ebenso ganz links an der Leistenkante und
   direkt hinter dem letzten Werkzeug-Knopf (vor „Letzter Bereich“).
5. „Linie“ aus der Pfeil-Spalte nach unten ins Bild ziehen und loslassen: eigener Knopf rechts neben „Pfeil“; kein
   Strich gezeichnet, kein Bereich begonnen. „Text auswählen“ (Einzel-Knopf) ins Bild bzw. auf Optionen/Rückgängig: nichts
   ändert sich.
6. Abbrechen: während des Ziehens Esc (Editor bleibt offen, Werkzeug bleibt), Rechtsklick, Alt+Tab – jeweils keine
   Änderung, Abbild weg, Knopf wieder normal hell; danach normale Klicks und Kürzel funktionieren.
7. Aktives Werkzeug (z. B. Freihand) in eine andere Gruppe ziehen: bleibt aktiv, wird dort gezeigt und ist blau.
8. Nach jedem Umziehen (ohne den Editor zu schließen) enthält `settings.json` sofort das neue `toolGroups`; zweite
   Aufnahme zeigt dasselbe Layout. Leiste ohne Bereich (oben mittig) und mit Bereich: nach dem Umziehen springt sie
   nicht unter der Maus weg und ragt nicht aus dem Monitor (erst nach dem Verlassen wird sie wieder mittig gesetzt).
9. Einstellungen → Editor → „Werkzeugleiste zurücksetzen“ (ausgegraut, solange nichts umgezogen wurde): bei offenem
   Editor sofort 9 Standard-Knöpfe (aktives Werkzeug bleibt), Meldung „Werkzeugleiste zurückgesetzt“ unten links,
   `toolGroups` fehlt in `settings.json`; andere ungespeicherte Eingaben im Einstellungsfenster bleiben.
10. Ziehen in einer Spalte, die nach oben ausklappt (Leiste unten), und auf einem zweiten Monitor mit anderer
    Skalierung: Einfügestriche und Ziele passen zur Mausposition.

**Werkzeugleiste weicht beim Bereich-Wählen aus** (ab 0.14.1, frische Aufnahme per Druck, Werkzeug „Bereich“):

1. Zeiger langsam von unten an die Leiste (oben mittig) heranführen: etwa 12 px davor springt sie nach unten mittig
   (gleicher Monitor). Ebenso bei einem schnellen Schwung direkt in die Leiste.
2. Direkt unter der früheren Lage einen Bereich aufziehen: geht, während des Ziehens ist die Leiste ausgeblendet, danach
   steht sie unter dem Bereich (bzw. darüber/innen wie gewohnt).
3. Ohne Bereich zur Leiste unten fahren: sie springt wieder nach oben mittig, unten lässt sich ein Bereich beginnen.
   Mit gedrückter Strg-Taste hinfahren: sie bleibt stehen, Knöpfe und Menüs sind bedienbar. Solange Strg gedrückt ist,
   hat die Leiste einen blauen Rahmen (gleiche Größe, nichts verrutscht); nach dem Loslassen ist er wieder grau.
4. Bereich mit Strg+Z zurücknehmen: Leiste wieder oben mittig. Anderes Werkzeug (z. B. Rechteck) aktiv: kein Ausweichen.
5. Werkzeug „Rechteck“, über die Leiste auf „Bereich“ klicken: die Leiste bleibt unter der Maus stehen.

**Zuschnitt, Texterkennung, „Text auswählen“** (ab 0.15, frische Aufnahme per Druck):

1. Gleich nach der Aufnahme liegt neben dem PNG `<Name>.crop.png` (ganzes Bild mit Mauszeiger). Bereich wählen, einen
   Pfeil zeichnen, Esc: `.crop.png` zeigt genau den Bereich mit Pfeil (wie Strg+C).
2. Nach etwa 1 s im Protokoll `Texterkennung (de-DE): … Zeile(n) in B×H bei X,Y …`; nach jeder Bereichsänderung erneut
   (mit dem neuen Bereich). Editor sofort nach dem Bereich-Wählen mit Esc schließen: kurz danach
   `Texterkennung gespeichert: …json`, `ocrText` enthält nur den Text des Bereichs, ein `ocr`-Objekt gibt es nicht.
   Dieselbe Aufnahme aus der History öffnen: wieder `Texterkennung (…)` im Protokoll, „Text auswählen“ funktioniert.
3. Werkzeug I (Mauszeiger = Textcursor): über Text ziehen → Wörter blau hinterlegt, auch über mehrere Zeilen;
   Doppelklick markiert ein Wort; Strg+A alles. Strg+C → Text in der Zwischenablage (Zeilenumbrüche), Editor bleibt
   offen. Esc hebt die Markierung auf, das nächste Esc wechselt (ab 0.16) zu „Auswahl“, erst das dritte schließt. Ohne
   Markierung kopiert Strg+C das Bild und schließt.
   Rückgängig ist durch das Markieren nicht aktiv geworden; die Werkzeugleiste ändert ihre Breite nicht.
4. History: Suche nach einem Wort aus dem Bild findet die Aufnahme. Löschen/Verwerfen/Kopie anlegen: `.crop.png`
   wandert mit bzw. wird mitkopiert; die History zeigt keinen zusätzlichen Eintrag für `.crop.png`.
5. Einstellungen → Allgemein: beide Häkchen aus → neue Aufnahme ohne `.crop.png`, `ocrText` bleibt `null`, kein
   Protokolleintrag zur Texterkennung.
6. Erkennung aus, eine Aufnahme **mit** `ocrText` öffnen und den Bereich ändern: trotzdem `Texterkennung (…)` im
   Protokoll, `ocrText` passt danach zum neuen Bereich. Sofort nach der Änderung mit Esc schließen: die JSON hat
   zunächst `ocrText: null`, kurz danach den neuen Text. Ohne installierte OCR-Sprache bleibt `ocrText: null`.

**Stempel-Vorschau, Rechtsklick, Monitor-Rahmen, Esc-Stufen** (ab 0.16, frische Aufnahme per Druck):

1. Gleich nach dem Öffnen: blauer Rahmen (3 Gerätepixel, deckend) innen an jedem Monitor. Bereich aufziehen: schon beim
   Ziehen ist der Rahmen weg; Strg+Z (kein Bereich mehr) → wieder da. Fenster-Editor (andere Anordnung): kein Rahmen.
   Strg+C/Export enthält den Rahmen nie.
2. N (Nummern-Stempel): halbtransparenter Stempel „1“ in aktueller Farbe/Größe läuft mit der Maus mit, der Zeiger bleibt
   das Fadenkreuz. Klick: der Stempel landet genau an der Vorschau-Stelle. Über dem gerade gesetzten (ausgewählten)
   Stempel keine Vorschau (Zeiger zum Verschieben), daneben „2“. Farbe/Größe ändern → Vorschau folgt; +/− am
   ausgewählten Stempel → nächste Nummer der Vorschau folgt. Pfeiltasten: Vorschau springt pixelweise mit. Maus auf die
   Werkzeugleiste: Vorschau weg. Am Bildrand bleibt die Vorschau auf dem Rand stehen wie der echte Stempel.
   Vor dem ersten Stempel (nichts ausgewählt) **+** drücken: Vorschau und Anzeige in der Leiste zählen hoch, **-** wieder
   herunter (nicht unter 1); der Klick setzt die gewählte Nummer, die Vorschau zeigt danach die folgende.
   Unter der Vorschau steht „+/-: Nummer 1“ (mit der aktuellen Nummer), nach dem Klick „+/-: Nummer“ unter dem gesetzten (ausgewählten) Stempel statt an der
   Vorschau, am unteren Monitorrand darüber; Einstellung „Tastenhilfe“ aus → kein Hinweis.
3. Fenster-Editor: mit Strg+Rad zoomen – die Vorschau zoomt mit; Leertaste halten bzw. mittlere Taste ziehen: Vorschau
   weg, nach dem Loslassen wieder da.
4. Werkzeug „Bereich“: beim Aufziehen (linke Taste gedrückt) Rechtsklick → Aufziehen abgebrochen, kein Bereich, Loslassen
   setzt nichts; ebenso bei einer Tastatur-Auswahl (Leertaste gesetzt). Ohne laufenden Vorgang Rechtsklick → Werkzeug
   „Auswahl“ (auch mit vorhandenem Bereich, der bleibt). Bei anderen Werkzeugen tut Rechtsklick nichts. Tooltip von
   „Bereich“ nennt den Rechtsklick.
5. Rechteck zeichnen, Esc → Werkzeug „Auswahl“, Rechteck noch ausgewählt; Esc → Editor zu.
   Mit „Bereich“ aktiv schließt Esc sofort, auch mit ausgewähltem Objekt.
6. T, klicken, etwas tippen, Esc → Text bleibt stehen und ist ausgewählt, Werkzeug „Auswahl“ aktiv; Esc → Editor zu.

**Marker-Stift** (ab 0.17, frische Aufnahme mit Text per Druck; Fenster-Editor zusätzlich über eine Aufnahme mit anderer
Monitor-Anordnung):

1. Textmarker-Knopf überfahren: Spalte mit „Marker-Stift“ (eigenes Symbol, Tooltip „Marker-Stift (H) – …“). H → Textmarker,
   H → Marker-Stift (rückt in die Leiste), H → Textmarker; R, dann H → das zuletzt benutzte der beiden.
2. Marker-Stift aktiv: am Zeiger ein schmaler senkrechter Balken in Markerfarbe wie ein Textcursor, 24 px hoch, mittig
   um die Mausposition, auf hellem und dunklem Untergrund gut zu sehen; darunter „+/-: Höhe 24“. Optionen: Farbe und
   „−  24 px  +“. Kein Fadenkreuz: der Balken ist der Zeiger (auch bei Höhe 6 und in stark verkleinerter Ansicht gut zu
   sehen); über Anfassern, der Werkzeugleiste und beim Verschieben der Ansicht erscheint der normale Zeiger.
3. Frei über Text ziehen (Bögen, auch senkrecht, eine Schleife, die sich kreuzt, und mehrmals hin und her über dieselbe
   Stelle): die Spitze markiert genau den überstrichenen Weg in Vorschau-Höhe, ohne Löcher, überall gleich hell (nicht
   dunkler, wo mehrfach überstrichen), Text darunter bleibt dunkel; die Vorschau folgt der Maus. Loslassen: Strich
   ausgewählt, Auswahlrahmen umschließt die Form, Strg+Z nimmt ihn in einem Schritt zurück. Klick ohne Ziehen: nichts.
   Mit gedrückter Shift-Taste ziehen: gerader Balken auf der Zeile des Startpunkts (Auf- und Abbewegungen zählen
   nicht), die Vorschau bleibt auf dieser Zeile; Shift während des Ziehens drücken/loslassen schaltet beim nächsten
   Bewegen um.
4. **+**/**-** (Hauptreihe und Ziffernblock), ohne die Maus zu bewegen: Vorschau, Hinweis und Anzeige in der Leiste ändern
   sich sofort in 2er-Schritten (6 … 200, an den Grenzen sind −/+ ausgegraut). Während des Ziehens: der ganze laufende
   Strich wird sofort höher/niedriger. Mit dem gerade gezeichneten (ausgewählten) Strich: nur die Stifthöhe ändert sich,
   der Strich nicht (kein Rückgängig-Schritt).
5. Klick neben die Form, aber in ihr umschließendes Rechteck (z. B. innen in einer Schleife): wählt den Strich nicht aus.
   Strich verschieben, an einem Eck-Anfasser vergrößern (Form und Höhe wachsen mit), Farbe ändern, Strg+D: alles wie bei
   anderen Objekten, jeweils mit Rückgängig. Nahe am Bildrand: Form am Rand abgeschnitten.
6. Vorschau weg: über dem ausgewählten Strich (Zeiger zum Verschieben), über der Werkzeugleiste, beim Verschieben der
   Ansicht (Leertaste/mittlere Taste); Fenster-Editor mit Strg+Rad: Vorschau und Hinweis zoomen mit. Einstellung
   „Tastenhilfe“ aus → kein Hinweis. Strg+C/Export und Vorschaubild der History: keine Vorschau, Strich wie im Editor.
   Ein langer, wilder Strich über einen Full-HD-Monitor bleibt beim Zeichnen flüssig.
7. Editor schließen, neue Aufnahme: Höhe wie zuletzt (`settings.json`: `defaultMarkerPenHeight`). Ein gespeichertes
   `toolGroups` ohne `markerPen` (z. B. Textmarker vorher in die Rechteck-Gruppe gezogen): der Marker-Stift steht direkt
   hinter dem Textmarker in dessen Gruppe, das übrige Layout bleibt.

## 6. Kodierung

Quelldateien `.cs`/`.xaml`: UTF-8 **mit** BOM, `.csproj`/`.resx`/`.manifest`/`.md`: UTF-8 ohne BOM; überall CRLF
(siehe `.editorconfig`). Prüfen z. B. mit einem kleinen Skript, das je Datei BOM und Zeilenenden vergleicht – erwartet
0 Abweichungen.
