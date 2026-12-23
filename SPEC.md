# ScreenKeeper – Spezifikation und Umsetzungsplan

Stand: 09.11.2026 · Version 1.0 des Plans

Dieses Dokument ist eigenständig: Es beschreibt vollständig, was gebaut werden soll, ohne Bezug auf einen bestimmten Rechner oder ein bestimmtes Repository. Die Integration in die Tool-Landschaft des Auftraggebers erfolgt nach der Übergabe durch den Auftraggeber (siehe Abschnitt 9).

---

## 1. Ziel

Ein Screenshot-Tool für Windows als Ersatz für Greenshot. Kernidee:

> Jede Aufnahme fotografiert **alle Monitore komplett**. Dieses Original wird **nie verändert** und dient als Backup. Bereich, Zeichnungen und virtuelle Maus werden **getrennt davon in einer JSON-Datei** gespeichert und bleiben dadurch **jederzeit nachträglich änderbar** – auch Tage später aus der History.

---

## 2. Rahmenbedingungen

| Punkt | Vorgabe |
|---|---|
| Plattform | Nur Windows 10 (ab 2004) / Windows 11, x64 |
| Sprache / UI | C#, **WPF**, MVVM-Aufbau (Views / ViewModels / Models / Services) |
| Framework | **.NET 10**, `TargetFramework` = `net10.0-windows10.0.19041.0` (nötig für die spätere OCR über `Windows.Media.Ocr`) |
| Abhängigkeiten | **Keine NuGet-Pakete** außer bei zwingendem Bedarf – vorher mit dem Auftraggeber abstimmen. Win32-Aufrufe per P/Invoke. |
| DPI | Manifest mit `PerMonitorV2`. **Version 1 unterstützt nur gleiche Skalierung auf allen Monitoren.** Das Datenmodell arbeitet aber durchgehend in Bildpixeln, damit gemischte Skalierung später ergänzt werden kann (Abschnitt 8). |
| Oberflächensprache | Deutsch (Texte zentral in einer Ressourcendatei, damit Englisch später ergänzt werden kann) |
| Einstellungen | Je Benutzer in `%APPDATA%\ScreenKeeper\settings.json` – **keine absoluten Pfade im Code**, keine Registry außer Autostart |
| Instanz | Nur eine Instanz pro Benutzer (Mutex); ein zweiter Start bringt das Hauptfenster nach vorne |
| Encoding | Quelldateien UTF-8 mit BOM, Zeilenende CRLF |
| Tests | Manuelle Abnahme je Phase (Abschnitt 7); automatisierte Tests sind optional für Datenmodell und JSON-Serialisierung |

---

## 3. Funktionen

### 3.1 Tray und Hotkeys

- Läuft im Hintergrund mit Tray-Symbol. Kontextmenü: *Aufnahme*, *Verzögerte Aufnahme* (ab 0.9), *History öffnen*, *Einstellungen*, *Beenden*. Doppelklick öffnet die History.
- Hotkeys sind **frei konfigurierbar**. Standardbelegung:

| Hotkey | Aktion |
|---|---|
| **Druck** | Aufnahme + Bearbeiten-Modus öffnen |
| Strg+Druck | Aufnahme nur speichern (kein Editor, kurze Tray-Benachrichtigung) |
| Shift+Druck | History öffnen |

- Registrierung über `RegisterHotKey`. Ist die Druck-Taste dort nicht registrierbar, wird sie über einen Low-Level-Tastatur-Hook (`WH_KEYBOARD_LL`) abgefangen.
- Remotedesktop (ab 0.9): Ist ein Fenster mit einer Klasse aus `remoteSessionWindowClasses` (Standard `TscShellContainerClass`) im Vordergrund, laufen alle eingestellten Hotkeys über den Low-Level-Hook; er wird beim Aktivieren des Fensters (per `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`) sofort und nach 250 ms erneut gesetzt, damit er vor dem Hook von mstsc liegt. Nur die eingestellten Kombinationen werden geschluckt. Außerhalb davon bleibt alles wie bisher (WM_HOTKEY). Abschaltbar (`captureHotkeysInRemoteSessions`). Optionaler Durchreich-Hotkey (`hotkeyRemotePrintScreen`): schickt dort per `SendInput` ein reines Druck an die Sitzung.
- Verzögerte Aufnahme (ab 0.9, Hotkey `hotkeyCaptureDelayed`, Tray-Menü): Countdown (`captureDelaySeconds`, 1–60) mit Overlay (fokuslos, von der Aufnahme ausgenommen) oder vorher Abfrage (`captureDelayAskEachTime`); danach Editor oder nur speichern (`delayedCaptureAction`). Esc/Tray-Klick/andere Aufnahme bricht ab, der Hotkey erneut löst sofort aus.
- Erkennen und **nur als Hinweis anzeigen** (nicht selbst ändern):
  - Windows-Einstellung „Druck-Taste öffnet Bildschirmausschnitt“ (`HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled = 1`)
  - laufendes Greenshot oder ein anderes Programm, das den Hotkey belegt.

### 3.2 Aufnahme und Backup

1. Den gesamten virtuellen Bildschirm (alle Monitore) **ohne Mauszeiger** in einem Durchgang aufnehmen.
2. Zusätzlich erfassen:
   - Monitor-Grenzen (Name, Bereich, primär ja/nein, Skalierung)
   - **Mauszeiger**: Bild (inkl. Transparenz), Position, Hotspot, sichtbar ja/nein (`GetCursorInfo`, `GetIconInfo`)
   - **sichtbare Top-Level-Fenster** mit Bereich, Titel, Prozessname und Z-Reihenfolge (`EnumWindows`, DWM-Rahmen über `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`) – für das Einrasten auf Fenster
3. **Sofort** speichern (vor dem Öffnen des Editors), damit das Backup auch bei einem Absturz vorhanden ist:

```
<Ablageordner>\<JJJJ>\<MM>\
   2026-11-09_14-32-05.png        ← Original, verlustfrei, wird nie überschrieben
   2026-11-09_14-32-05.json       ← Metadaten und Bearbeitungsstand (Abschnitt 4)
   2026-11-09_14-32-05.thumb.jpg  ← Vorschaubild für die History (max. 320 px breit)
   2026-11-09_14-32-05.crop.png   ← Zuschnitt (ab 0.15, abschaltbar): Bereich mit Zeichnungen, ohne Bereich das ganze Bild
```

- Zuschnitt (ab 0.15, Einstellung `saveCropImage`, Standard an): dasselbe Bild wie „Bereich → Zwischenablage“, bei der
  Aufnahme im Hintergrund geschrieben und bei jedem Schließen des Editors (aus dem Render des Vorschaubilds) atomar
  erneuert, damit andere Programme einen festen Pfad haben. Löschen, Aufräumen, Verwerfen und „Kopie anlegen“
  behandeln ihn mit; History und Aufräumen zählen `*.crop.png` nicht als Aufnahme.

- Standard-Ablageordner: **Bilder-Ordner des Benutzers** (Known Folder *Pictures*) `\ScreenKeeper`. Konfigurierbar.
- Dateinamen-Muster konfigurierbar mit Platzhaltern `{yyyy} {MM} {dd} {HH} {mm} {ss}`; bei Namensgleichheit Suffix `_2`, `_3` …
- Die Aufnahme muss sich „sofort“ anfühlen: Ziel **< 300 ms** vom Tastendruck bis zum sichtbaren Editor bei 2 × Full-HD. Das PNG darf im Hintergrund geschrieben werden, solange der Editor schon das Bild im Speicher anzeigt.

### 3.3 Bearbeiten-Modus (Vollbild)

**Darstellung**
- Ein rahmenloses, oberstes Fenster über den **gesamten virtuellen Bildschirm** zeigt das eingefrorene Bild 1:1. (Bei gleicher Skalierung funktioniert ein einziges Fenster zuverlässig; für gemischte Skalierung siehe Abschnitt 8.)
- Außerhalb des gewählten Bereichs wird das Bild abgedunkelt (ca. 50 %).
- Monitor-Rahmen (ab 0.16): Solange kein Bereich angezeigt wird (auch nicht als Vorschau beim Aufziehen), liegt innen an jedem Monitor ein deckend blauer Rahmen (#1E88E5, 3 Gerätepixel). Nur Anzeige, nie im Export, nur im Vollbild; keine Einstellung.
- Eine Werkzeugleiste schwebt am Bereich (unter- oder oberhalb, je nach Platz); vor der ersten Bereichswahl am oberen Rand des primären Monitors. Knöpfe werden höchstens ausgegraut, nie ausgeblendet; die Optionen des Werkzeugs bzw. Objekts (je Typ immer dieselben Knöpfe, nur bei Auswahl wirksame ausgegraut) liegen neben „Objekt löschen“ in einem Platz fester Breite. Die Leiste ist dadurch immer gleich breit und bleibt stehen, solange die Maus über ihr ist – beim Wechsel von Werkzeug, Auswahl oder Optionswert rutscht nichts unter der Maus weg (ab 0.13).
- Werkzeug-Gruppen (ab 0.17): Die Werkzeuge stehen in Gruppen; je Gruppe ein Knopf in der Leiste, der Symbol und Tooltip des *gezeigten* Werkzeugs trägt (hervorgehoben, wenn das aktive Werkzeug in der Gruppe liegt) und es beim Klick sofort aktiviert. Gruppen mit mehreren Werkzeugen tragen ein kleines Dreieck unten rechts; nach ca. 150 ms über dem Knopf klappt eine schwebende senkrechte Spalte mit den übrigen Werkzeugen der Gruppe aus (Gruppenreihenfolge, ohne das gezeigte; Knöpfe im Look der Leiste, mit Tooltip) – nach unten, ohne Platz am Monitor nach oben, ohne Lücke zum Knopf. Sie überlagert das Bild, die Leiste ändert sich nicht; sie schließt kurz (ca. 300 ms) nachdem die Maus Knopf und Spalte verlassen hat, beim Verstecken/Verschieben der Leiste und wenn der Editor nicht mehr aktiv ist; es ist immer nur eine offen. Klick in der Spalte: das Werkzeug wird aktiv und das gezeigte seiner Gruppe (rückt in die Leiste), die Spalte schließt. Allgemein wird jedes aktiv gewordene Werkzeug das gezeigte seiner Gruppe – auch per Tastenkürzel (wirken direkt auf jedes Werkzeug; T schaltet weiter zwischen den beiden Text-Werkzeugen, H ab 0.17 zwischen Textmarker und Marker-Stift), Rechtsklick oder Esc. Die offene Spalte zählt als „Leiste wird bedient“ (die Leiste bleibt stehen), lässt keine Klicks auf die Fläche durch und nimmt dem Editor nicht den Tastaturfokus. Die Breite der Leiste hängt nur von der Anzahl der Gruppen ab.
  - Standard (9 Knöpfe, anfangs jeweils das erste gezeigt): Bereich · Auswahl · Rechteck, Ellipse · Pfeil, Linie, Freihand · Textmarker, Marker-Stift · Fixe Schriftgröße, Fixe Textbox · Verpixeln, Weichzeichnen · Nummern-Stempel, Virtuelle Maus · Text auswählen.
  - Gemerkt in `settings.json` als `toolGroups` (beim Schließen des Editors, nach jedem Umziehen sofort; fehlt beim Standard-Layout): `[{ "tools": ["rectangle", "ellipse"], "shown": "ellipse" }, …]` mit den Werkzeug-Keys `region, object, rectangle, ellipse, line, arrow, freehand, text, textbox, highlight, markerPen, pixelate, blur, number, cursor, textselect` (Schreibweise beim Lesen egal). Beim Laden bereinigt: unbekannte Keys ignoriert, doppelte nur beim ersten Vorkommen, leere Gruppen entfallen, ungültiges `shown` → erstes der Gruppe, fehlende (neue) Werkzeuge kommen zu ihren Geschwistern aus dem Standard-Layout – hinter das nächste vorangehende vorhandene Werkzeug ihrer Standard-Gruppe, sonst vor das nächste folgende (so landet der Marker-Stift in der Gruppe, in der der Textmarker gerade steckt; das gezeigte Werkzeug bleibt) –, ohne vorhandenes Geschwister als Einzel-Knöpfe hinten (fehlende Geschwister finden dabei wieder zusammen), fehlendes/leeres/unlesbares Feld → Standard (der Rest der Datei bleibt gültig). Beim Öffnen ist „Bereich“ aktiv und damit das gezeigte seiner Gruppe.
  - Umziehen per Maus (ab 0.17, ohne Bearbeiten-Modus, wie im Android-Launcher): Beweglich sind nur die 16 Werkzeuge (alles vor „Letzter Bereich“, auch Bereich, Auswahl und Text auswählen); „Letzter Bereich“, „Objekt löschen“, Optionen und Aktions-Knöpfe sind fest. Linke Taste ca. 0,4 s auf einem Werkzeug-Knopf der Leiste oder einer Spalte halten (höchstens ca. 6 px Verrutschen) → der Knopf hebt ab: ein um 25 % vergrößertes, halbtransparentes Abbild des Symbols folgt dem Zeiger (an der gegriffenen Stelle), der Ursprungsknopf wird abgedunkelt. Vorher losgelassen oder weiter verrutscht ist es ein normaler Klick; nach dem Abheben löst das Loslassen nie einen Klick oder Werkzeugwechsel aus. Am Gruppen-Knopf der Leiste zieht man nur das gezeigte Werkzeug. Ablegen:
    - mittlere Hälfte eines anderen Leisten-Knopfs (weiß umrandet) → Werkzeug kommt ans Ende dieser Gruppe; hat sie eine Spalte, klappt sie nach ca. 150 ms aus. In der Spalte zeigt ein waagrechter Strich die Einfügestelle (über/unter der Mitte der Einträge); so lässt sich auch innerhalb der eigenen Gruppe umsortieren (die eigene Spalte klappt dazu über dem eigenen Knopf aus). Die Spalte enthält das gezeigte Werkzeug nicht: eingefügt wird vor dem Spalten-Eintrag an der Stelle bzw. hinter dem letzten. Die Zielgruppe zeigt weiter ihr Werkzeug.
    - äußeres Viertel eines Knopfs je Seite, Rand zwischen zwei Knöpfen, linker Rand der Leiste oder kurz hinter dem letzten Werkzeug-Knopf (senkrechter weißer Strich) → eigener Einzel-Knopf an dieser Stelle.
    - sonst (unter/über der Leiste, auf festen Knöpfen, Optionen): aus einer Gruppe → eigener Einzel-Knopf direkt rechts neben der alten Gruppe; ein Einzel-Knopf bleibt, wo er ist.
    - kein Ziel sind der eigene Knopf, die Lücken direkt neben dem eigenen Einzel-Knopf und die Stellen direkt neben sich in der eigenen Spalte (Loslassen dort ändert nichts).
    - Esc (ohne weitere Esc-Stufe), Rechtsklick, Fensterwechsel oder Verlust des Mausfangs brechen ab; andere Tasten wirken während des Ziehens nicht.
  - Während des Ziehens hat die Leiste den Mausfang (die Zeichenfläche bekommt nichts mit), gilt als „wird bedient“ (bleibt stehen, weicht nicht aus), Tooltips erscheinen nicht. Danach baut sich die Leiste neu auf (eine Gruppe mit nur noch einem Werkzeug ist ein Einzel-Knopf, Breite = Anzahl der Gruppen); ist die Maus noch über ihr, bleibt die linke Kante stehen und die Leiste wird nur in den Monitor geschoben, sonst normal platziert. Das aktive Werkzeug bleibt aktiv und das gezeigte seiner Gruppe; das gezogene wird nicht aktiv. Jede Änderung wird sofort in `settings.json` geschrieben (nur das Layout; die übrigen Editor-Werte weiter beim Schließen). Tooltips der Gruppen-Knöpfe mit Spalte nennen in einer zweiten Zeile „Gedrückt halten und ziehen: Werkzeug umsortieren“.
  - Einstellungen → Editor → Werkzeugleiste: „Werkzeugleiste zurücksetzen“ stellt sofort das Standard-Layout her (ohne OK/Übernehmen; ausgegraut, solange keins gespeichert ist), ein offener Editor übernimmt es. Ein offener Editor übernimmt ebenso ein Layout, das ein anderer Editor gerade gespeichert hat.

**Bereich wählen**
- Bereich mit der Maus aufziehen. Danach jederzeit änderbar: 8 Anfasser, Verschieben per Ziehen im Bereich, neues Aufziehen außerhalb.
- Rechtsklick (ab 0.16, nur beim Werkzeug „Bereich“): bricht einen laufenden Vorgang (Aufziehen, Anfasser, Verschieben, Tastatur-Auswahl) ab, sonst Wechsel zu „Auswahl“ (auch mit vorhandenem Bereich); während die Ansicht verschoben wird, wirkungslos. Bei anderen Werkzeugen tut der Rechtsklick nichts.
- **Lupe** (wie Greenshot), sichtbar während des Aufziehens und beim Ziehen der Anfasser:
  - Vergrößerung standardmäßig 8-fach (einstellbar 4–16), Pixelraster, Fadenkreuz
  - Anzeige: Position (x, y), Bereichsgröße (B × H), Farbwert des Pixels unter dem Fadenkreuz (Hex)
  - Lupe weicht dem Cursor aus, damit sie nie den Zielpunkt verdeckt, und bleibt innerhalb des Monitors
  - Ab 0.9 direkt im Editor verstellbar: Mausrad (Fenster-Modus Alt+Mausrad) = Zoom in ganzen Schritten, +/- = Größe in
    10er-Schritten (80–400 px); gespeichert gesammelt nach 1 s Ruhe bzw. beim Schließen. Optionale Tastenhilfe als
    zweite Zeile unter der Lupe (Einstellung, Standard an).
- **Letzten Bereich** (ab 0.9, Knopf + Strg+L): zuletzt gewählten Bereich in Bildschirmkoordinaten merken (beim
  Schließen, nur bei gleicher Monitor-Anordnung und geändertem Bereich, nicht beim Verwerfen) und auf eine neue Aufnahme
  übernehmen (ein Rückgängig-Schritt, auf das Bild begrenzt).
- **Tastatur:**
  - Pfeiltasten bewegen den Cursor (bzw. die aktive Kante) um **1 Pixel**, Shift+Pfeiltaste um 10 Pixel
  - Leertaste / Enter setzt den Startpunkt bzw. Endpunkt, wenn der Bereich per Tastatur gewählt wird
- **Einrasten auf Fenster** (ab 0.18): Solange kein Bereich gewählt ist, hebt das Werkzeug „Bereich“ das Fenster unter der Maus hervor (Rahmen innen 3 Gerätepixel #1E88E5, leichte Tönung, „B × H“; nur Anzeige, nie im Export). Klick ohne Ziehen nimmt es als Bereich (ein Rückgängig-Schritt), Ziehen wählt wie bisher frei.
  - Quelle sind die gespeicherten Fensterdaten (`windows`), also auch bei älteren Aufnahmen; ohne Fensterdaten tut der Klick wie bisher nichts. Es zählt das oberste Fenster am Punkt, auf das Bild begrenzt (verdeckende Fenster sind mit im Bereich); Fenster, die sichtbar schmaler oder niedriger als 16 px sind, zählen nicht. Über dem Desktop oder neben allen Fenstern: der Monitor.
  - Über einem Fenster beginnt das Ziehen erst ab 4 Gerätepixeln (sonst wie bisher beim ersten anderen Pixel); der Bereich beginnt trotzdem genau am gedrückten Pixel.
  - Keine Hervorhebung und kein Einrasten: mit vorhandenem Bereich, mit ausgewähltem Objekt (Klick hebt die Auswahl auf), über einem Zeichenobjekt (Klick wählt es aus), während eines Vorgangs, über der Werkzeugleiste, beim Verschieben der Ansicht. Ausnahme virtuelle Maus: Direkt nach der Aufnahme steht die Maus genau auf ihr – ohne Bereich gilt ein Klick auf sie dem Fenster, Ziehen verschiebt sie.
  - Remotedesktop: Innerhalb von Fenstern mit einer Klasse aus `remoteSessionWindowClasses` (und nur dort) werden die Fenster der Gegenseite im Bild erkannt – einmal nach dem Öffnen des Editors im Hintergrund, nicht gespeichert. Gesucht wird in `clientBounds` (Innenfläche, ab 0.18 bei diesen Fenstern erfasst; sonst `bounds`) nach Schließen-Kreuzen (8–20 px) und dazu passenden durchgehenden Kanten, von vorne nach hinten; lokale Fenster davor gelten als verdeckt. Trifft die Maus kein erkanntes Fenster oder läuft die Erkennung noch, gilt das ganze Remotedesktop-Fenster. Grenzen: verdecktes Kreuz, rahmenlose Fenster, stark komprimiertes Bild.
  - TeamViewer (ab 0.18.1): dieselbe Erkennung in Sitzungsfenstern (Prozess `TeamViewer`, Klasse `sciter-frame` bzw. `TV_CClientWindowClass`), unabhängig von `remoteSessionWindowClasses` – die Hotkeys bleiben dort unverändert. Gesucht wird nur im Bild der Gegenseite: ohne Werkzeugleiste und ohne den einfarbigen, links und rechts gleich breiten Rand; ohne eindeutigen Rand im ganzen Fenster.

**Zeichenwerkzeuge** (alle als einzelne, nachträglich auswählbare Objekte)

| Werkzeug | Eigenschaften |
|---|---|
| Auswahl / Verschieben | Objekt anklicken, verschieben, Größe ändern (nicht bei Zeiger und freiem Text), Entf löscht |
| Rechteck, Ellipse | Rahmenfarbe, Strichstärke, Füllung optional |
| Linie, Pfeil | Farbe, Strichstärke; Shift = 45°-Raster |
| Freihand | Farbe, Strichstärke, Glättung |
| Text – fixe Schriftgröße (ab 0.17, Taste T) | freier Text, wächst mit dem Inhalt in Breite und Höhe: Klick = Text beginnt am Klickpunkt, sofort im Schreibmodus; Aufziehen legt nur die Umbruchbreite fest (Textfeld so breit wie gezogen, senkrechte Bewegung zählt nicht; schmaler als 10 px = Klick); Textcursor; Schriftgröße fest (Liste oder eigene Eingabe 6–400 px, kein „Auto“); Ausrichtung nur horizontal; ein Wort breiter als die Umbruchbreite wird innerhalb des Worts umbrochen (Anzeige, Export und Eingabefeld gleich), freier Text wird nie gekürzt oder abgeschnitten; keine Größen-Anfasser (weder ausgewählt noch beim Bearbeiten, Auswahlrahmen ohne Anfasser, kein Größe-Zeiger): nur verschieben, der Rahmen folgt immer dem Text; Schriftgröße über die Optionen, Umbruchbreite nachträglich über den Wechsel zur Textbox |
| Text – fixe Textbox (ab 0.17, Taste T) | festes Textfeld wie ein Rechteck: Aufziehen = Feld in gezogener Größe (Shift = Quadrat; kleiner als 10 × 10 px = Klick), Klick = Feld 240 × 80 mit der linken oberen Ecke am Klickpunkt (ins Bild geschoben), sofort im Schreibmodus; Fadenkreuz; verschieben, an allen Anfassern in Breite/Höhe ändern, Text wird umbrochen und am Feldrand abgeschnitten; Schriftgröße „Auto“ (Standard: größte Schrift, bei der der Text ins Feld passt) oder fest; Ausrichtung 3×3 (horizontal Zeilen, vertikal Lage im Feld) |
| beide Text-Werkzeuge | bilden im Standard-Layout die Gruppe „Text“ an der Stelle des bis 0.16 einen Text-Werkzeugs (Klick = frei, Aufziehen = Feld); Farbe, Hintergrund optional; Klick (und Doppelklick, auch in „Auswahl“) auf einen vorhandenen Text bearbeitet ihn in beiden Werkzeugen, egal in welchem Modus er ist; über vorhandenem Text zeigen beide den Textcursor. T wählt das zuletzt benutzte der beiden (anfangs „fixe Schriftgröße“), ist eins aktiv, wechselt T zum anderen. Ein Knopf in den Text-Optionen wandelt den ausgewählten bzw. gerade bearbeiteten Text in den anderen Modus um (ohne Text ausgegraut; Symbol und Tooltip zeigen, wohin), optisch neutral: Feld → frei: wirksame Schriftgröße wird fest, Innenbreite des Felds wird Umbruchbreite, erste Zeile bleibt an ihrer Stelle; frei → Feld: Feld in den gemessenen Maßen des Texts (leerer Text: eine Zeile, dreimal so breit wie hoch) mit „Auto“ (höchstens um das 0,5-px-Raster größer; passt ein Wort nicht in die Umbruchbreite, bleibt die Größe fest). Ein Rückgängig-Schritt (während der Eingabe Teil des Schritts beim Übernehmen); das Werkzeug wechselt dabei nicht. Im Dokument bleibt es ein Objekt `text` (Feld = `width` + `height`) |
| Highlight (Textmarker) | Rechteck im Modus „Multiplizieren“ (Text darunter bleibt dunkel, Weiß wird zur Markerfarbe), Farbe (Standard Gelb) |
| Marker-Stift (ab 0.17, Taste H) | wie mit einem echten Markerstift über Text fahren; erzeugt einen Textmarker (`highlight`, Farbe = Textmarkerfarbe). Gedrückt ziehen: eine senkrechte Stiftspitze (1 px breit, Stifthöhe hoch, um die Maus zentriert) folgt frei dem Mauspfad (Punkte auf das Bild begrenzt); markiert ist die Vereinigung aller überstrichenen Flächen (je Segment die konvexe Hülle der beiden Spitzen, auch bei rein senkrechter Bewegung eine Fläche), einmal multipliziert – hin und her bzw. Selbstüberschneidungen werden nicht dunkler und haben keine Löcher; weiche Kanten, am Bildrand abgeschnitten. Gespeichert mit `points` (beim Loslassen wie Freihand ausgedünnt) und `penHeight`, `rect` = umschließendes Rechteck (ältere Versionen zeigen es als Rechteck; unbrauchbare `points`/`penHeight` → Rechteck). Mit Shift (während des Ziehens umschaltbar, wirkt bei der nächsten Mausbewegung): gerader Balken wie ein Rechteck-Textmarker ohne `points` – senkrecht um die Zeile des Startpunkts zentriert, waagrecht vom Start- bis zum Mauspixel, oben/unten am Bild beschnitten. Klick ohne Bewegung bzw. Ausdehnung des Wegs unter 3 px (Shift: schmaler als 3 px) legt nichts an. Danach: Treffertest auf die tatsächliche Form, Verschieben, Anfasser (Punkte und Stifthöhe skalieren wie bei Freihand), Farbe, Duplizieren, Rückgängig wie bei anderen Objekten. Beim Zeichnen wird die multiplizierte Fläche nur für die überstrichenen 256-px-Kacheln berechnet und zwischengespeichert. Höhe in Bildpixeln: Standard 24, 6–200, Schritt 2, mit „−“/„+“ in den Optionen (nur bei aktivem Marker-Stift sichtbar) bzw. Tasten -/+ (Hauptreihe und Ziffernblock) – bei aktivem Marker-Stift immer die Stifthöhe, auch während des Ziehens (der ganze laufende Strich passt sich sofort an) und bei ausgewähltem Strich (der bleibt unverändert; kein Rückgängig-Schritt); gemerkt als `defaultMarkerPenHeight` (ungültige Werte → 24, ungerade abgerundet). Vorschau am Zeiger wie die Stempel-Vorschau (gleiche Fälle ausgeblendet, zoomt mit, nie im Export): schmaler senkrechter Balken wie ein Textcursor in Markerfarbe mit dunkler und heller Kontrastkante (ersetzt das Fadenkreuz), genau so hoch und an derselben Stelle wie die Stiftspitze (folgt frei der Maus; während eines Shift-Strichs auf der Zeile des Startpunkts), darunter „+/-: Höhe 24“ (Einstellung „Tastenhilfe“). H wählt das zuletzt benutzte der beiden Marker-Werkzeuge (anfangs Textmarker), ist eins aktiv, wechselt H zum anderen |
| Verpixeln | Rechteck, Blockgröße einstellbar |
| Weichzeichnen | Rechteck, Stärke einstellbar |
| Nummern-Stempel | fortlaufend 1, 2, 3 … (nächste = höchste + 1), Farbe, Größe; Nummer des ausgewählten Stempels mit „−“/„+“ bzw. Tasten -/+ ändern (1–999, Rückgängig-Schritt, Vorrang vor der Lupengröße) (ab 0.12); Vorschau des nächsten Stempels mit 50 % Deckkraft am Zeiger, Mitte wie beim Setzen auf das Bild begrenzt, zoomt mit, nie im Export; ausgeblendet beim Verschieben der Ansicht, außerhalb der Fläche und über dem greifbaren ausgewählten Stempel (ab 0.16); beim Stempel-Werkzeug ohne ausgewählten Stempel ändern „−“/„+“ bzw. -/+ die Nummer des nächsten Stempels (1–999, kein Rückgängig-Schritt), nach jedem gesetzten oder per −/+ geänderten Stempel ist die nächste Nummer dessen Nummer + 1; der Tastenhinweis „+/-: Nummer“ steht unter dem Stempel, den die Tasten ändern – dem ausgewählten, sonst der Vorschau, dort mit der Nummer: „+/-: Nummer 3“ (über dem Stempel, wenn unten im Monitor kein Platz ist; mit der Einstellung „Tastenhilfe“ abschaltbar) (ab 0.16) |
| **Virtuelle Maus** | siehe unten |
| Text auswählen (ab 0.15, Taste I) | Textcursor; markiert erkannten Text (OCR) wie in einem Dokument: Ziehen = Wörter in Lesereihenfolge vom Start- bis zum Endpunkt (zeilenübergreifend), Doppelklick = Wort, Strg+A = alles; Strg+C kopiert den markierten Text (Zeilen durch Zeilenumbruch), ohne Markierung wie bisher den Bereich als Bild; Esc hebt zuerst die Markierung auf (ab 0.16 wechselt das nächste Esc zu „Auswahl“). Reine Ansicht (kein Objekt, kein Export, kein Rückgängig-Schritt); ohne Erkennungsergebnis wirkungslos |

- Farbe und Strichstärke über die Werkzeugleiste; zuletzt verwendete Werte werden gemerkt (beim Text auch
  Auto/feste Schriftgröße und Ausrichtung, auch wenn sie an einem vorhandenen Text geändert wurden). Die Schriftgröße
  merken sich „fixe Schriftgröße“ und „fixe Textbox“ getrennt (ab 0.17, `defaultFontSize` bzw.
  `defaultTextBoxFontSize`/`defaultTextBoxAutoFontSize`; das alte `defaultTextAutoFontSize` wird verworfen, die
  Textbox startet mit „Auto“); Farbe, Hintergrund und Ausrichtung gelten für beide. Bei einem ausgewählten bzw.
  bearbeiteten Text entscheidet dessen Modus, welche Größe angezeigt und geändert wird und ob „Auto“ angeboten wird.
- **Rückgängig / Wiederholen** (Strg+Z / Strg+Y) für alle Änderungen inkl. Bereich und Maus.
- Verpixeln und Weichzeichnen arbeiten **nicht destruktiv**: Sie werden bei Anzeige und Export aus dem Original berechnet.
- Zeichnungen dürfen außerhalb des Bereichs liegen; sie bleiben gespeichert und werden erst beim Export abgeschnitten.

**Virtuelle Maus**
- Der echte Mauszeiger ist im Original-PNG nie enthalten.
- Der aufgenommene Zeiger wird als Objekt an seiner Originalposition angezeigt (standardmäßig sichtbar, Einstellung).
- Er lässt sich verschieben, ausblenden, löschen und erneut einfügen, auch mehrfach. Auswahl des Zeigers: *aufgenommener Zeiger*, Pfeil, Hand, Textcursor (Standardzeiger von Windows).

**Knöpfe zum Beenden** (Werkzeugleiste + Tastatur)

| Knopf | Taste | Ergebnis |
|---|---|---|
| Bereich → Zwischenablage | Enter, Strg+C | gerendertes PNG des Bereichs |
| Bereich speichern | Strg+S | PNG im Exportordner (Standard: `<Ablageordner>\Export`) |
| Bereich speichern unter … | Strg+Shift+S | Dialog mit freiem Pfad, PNG oder JPG |
| Ganzer Bildschirm → Zwischenablage | Strg+Shift+C | alle Monitore inkl. Zeichnungen und Maus |
| Aktueller Monitor → Zwischenablage | – | Monitor, auf dem sich die Maus befindet |
| Abbrechen | Esc | kein Export |

- Esc in Stufen (ab 0.16): (1) Verschieben der Ansicht beenden bzw. laufenden Vorgang abbrechen, (2) Textmarkierung aufheben, (3) ist ein anderes Werkzeug als „Auswahl“ und „Bereich“ aktiv: zu „Auswahl“ wechseln (ein ausgewähltes Objekt bleibt ausgewählt), (4) bei „Auswahl“ oder „Bereich“ schließen, auch mit ausgewähltem Objekt (bis 0.15 hob Esc erst die Objektauswahl auf). Esc während der Texteingabe übernimmt den Text (bis 0.15: verworfen) und wechselt direkt zu „Auswahl“; der Text bleibt ausgewählt.
- **Bei jedem Beenden, auch bei Esc,** wird der Bearbeitungsstand in die JSON-Datei geschrieben und das Vorschaubild aktualisiert.
- Ohne gewählten Bereich sind die Bereich-Knöpfe deaktiviert.
- Zwischenablage: Bild als Bitmap **und** als PNG-Format einstellen (damit Transparenz und Qualität in Outlook, Teams usw. passen).

### 3.4 History und nachträgliches Bearbeiten

- Hauptfenster mit Vorschaubildern der Aufnahmen, neueste zuerst, nach Tagen gruppiert; Datumsfilter; Nachladen beim Scrollen (Ordner können tausende Dateien enthalten).
- Anzeige je Eintrag: Vorschaubild, Uhrzeit, Kennzeichen „bearbeitet“ (Bereich oder Zeichnungen vorhanden).
- Aktionen: **Bearbeiten** (Doppelklick), erneut in Zwischenablage, im Explorer anzeigen, löschen (**in den Papierkorb**, alle zugehörigen Dateien), **Kommentar bearbeiten** (ab 0.9).
- **Kommentar** (ab 0.9): freier, mehrzeiliger Text je Aufnahme, im Editor (Knopf in der Werkzeugleiste, ein Rückgängig-Schritt) und in der History bearbeitbar, in der History angezeigt und von der Textsuche erfasst.
- **Texterkennung** (ab 0.15, Einstellung `recognizeText`, Standard an): Windows-OCR (`Windows.Media.Ocr`, `TryCreateFromUserProfileLanguages`) im Hintergrund auf den reinen Bildpixeln des Bereichs (ohne Bereich des ganzen Bildes; ohne Zeichnungen). Ausschnitte bis 2 Megapixel werden 2-fach vergrößert, Ausschnitte über `OcrEngine.MaxImageDimension` verkleinert; Rechtecke werden in Bildpixel des Originals zurückgerechnet. Im Editor (auch beim Öffnen einer vorhandenen Aufnahme immer neu) 0,5 s nach dem Erscheinen und nach jeder Bereichsänderung (verzögert), ein Ergebnis für einen inzwischen geänderten Bereich wird verworfen; das Ergebnis mit Lage der Wörter (für „Text auswählen“) bleibt im Arbeitsspeicher, in die JSON geht nur `ocrText`. Passt `ocrText` beim Schließen nicht zum Bereich, läuft die Erkennung im Hintergrund weiter und ihr Text wird danach in die JSON geschrieben, wenn der Bereich noch passt. „Nur speichern“ erkennt das ganze Bild. Nicht verfügbar oder Fehler: still ignoriert (nur Protokoll). Ein vorhandener `ocrText` darf nach einer Bereichsänderung nie veraltet stehen bleiben: dann wird auch bei ausgeschalteter Einstellung neu erkannt (im Editor bzw. per Übergabe beim Schließen; ausgeschaltet wird der alte Text schon vor dem Speichern entfernt), und schlägt das fehl, ist `ocrText` danach `null`. Ausgeschaltet und ohne `ocrText`: keine Erkennung. Die Textsuche der History erfasst `ocrText`.
- **Bearbeiten öffnet denselben Editor** wie bei einer neuen Aufnahme, mit allen gespeicherten Daten:
  - Ist die aktuelle Monitor-Anordnung gleich der aufgenommenen → Vollbild 1:1 über die Monitore.
  - Sonst → maximiertes Fenster mit Zoom (Strg+Mausrad) und Verschieben (Leertaste+Ziehen bzw. mittlere Maustaste). Alle Funktionen gleich.
- Aufnahmen ohne JSON (z. B. beschädigt oder von Hand abgelegte PNGs) werden trotzdem angezeigt und bekommen beim ersten Bearbeiten eine neue JSON.
- Optional: automatisches Löschen von Aufnahmen älter als X Tage (Standard: **aus**), immer in den Papierkorb.

### 3.5 Einstellungen

Ablageordner · Dateinamen-Muster · Exportordner · Hotkeys (mit Konfliktprüfung) · Lupe (Zoom, Größe, Tastenhilfe) · Standardfarben und Strichstärke · Mauszeiger standardmäßig sichtbar · Autostart mit Windows (`HKCU\...\Run`) · Aufbewahrungsdauer · Tray-Benachrichtigung bei „nur speichern“ ein/aus · Zuschnitt zusätzlich speichern (ab 0.15) · Texterkennung (ab 0.15) · Hotkeys in Remotedesktop-Sitzungen abfangen · verzögerte Aufnahme (Sekunden, jedes Mal fragen, danach Editor oder nur speichern).

---

## 4. Datenformat (JSON neben dem PNG)

- Alle Koordinaten in **Bildpixeln des Original-PNGs** (0,0 = linke obere Ecke des PNGs), nicht in Bildschirmkoordinaten.
- `formatVersion` erlaubt spätere Erweiterungen; ältere Versionen müssen immer lesbar bleiben.
- Schreiben atomar (temporäre Datei + Umbenennen), damit bei Absturz keine halbe Datei entsteht.

```json
{
  "formatVersion": 1,
  "capturedAt": "2026-11-09T14:32:05+01:00",
  "image": "2026-11-09_14-32-05.png",
  "virtualScreen": { "x": -1920, "y": 0, "width": 3840, "height": 1080 },
  "monitors": [
    { "device": "\\\\.\\DISPLAY1", "bounds": { "x": 1920, "y": 0, "width": 1920, "height": 1080 }, "primary": true,  "scale": 1.0 },
    { "device": "\\\\.\\DISPLAY2", "bounds": { "x": 0,    "y": 0, "width": 1920, "height": 1080 }, "primary": false, "scale": 1.0 }
  ],
  "windows": [
    { "title": "Rechner", "process": "CalculatorApp", "bounds": { "x": 100, "y": 80, "width": 400, "height": 600 }, "z": 0 }
  ],
  "cursor": { "png": "<base64>", "x": 512, "y": 300, "hotspotX": 0, "hotspotY": 0, "capturedVisible": true },
  "selection": { "x": 80, "y": 60, "width": 640, "height": 480 },
  "annotations": [
    { "id": "3f2a…", "type": "arrow", "points": [[100,100],[220,180]], "stroke": "#FFE53935", "thickness": 4 },
    { "id": "8c1d…", "type": "pixelate", "rect": { "x": 300, "y": 200, "width": 120, "height": 30 }, "blockSize": 10 },
    { "id": "a7b0…", "type": "cursor", "x": 540, "y": 320, "kind": "captured" }
  ],
  "ocrText": null
}
```

- `monitors[].bounds` und `windows[].bounds` sind **ebenfalls in Bildpixeln** (umgerechnet über `virtualScreen`); `virtualScreen` hält die ursprünglichen Bildschirmkoordinaten fest.
- `annotations` ist eine polymorphe Liste (`type`-Diskriminator) in Zeichenreihenfolge.
- Optional (ab 0.9, `formatVersion` bleibt 1): `"comment": "…"` – Kommentar zur Aufnahme; fehlt das Feld oder ist es leer, gibt es keinen Kommentar (leer wird nicht geschrieben).
- Texterkennung (ab 0.15, `formatVersion` bleibt 1): `ocrText` = erkannter Text des Bereichs (ohne Bereich des ganzen
  Bildes), Zeilen durch `\n` (`null` = keine Erkennung, `""` = nichts gefunden). Die Lage der Zeilen und Wörter wird
  **nicht** gespeichert (die JSON bliebe sonst nicht klein); sie existiert nur im Editor im Arbeitsspeicher, der beim
  Öffnen neu erkennt. Ein Feld `ocr` (Vorabversionen von 0.15) wird beim Lesen ignoriert und nicht wieder geschrieben.
- Im Ablageordner liegt eine automatisch gepflegte `AGENTS.md` (Inhalt im Programm eingebettet, mit Programmversion), die Ordnerstruktur, Dateinamen und dieses Format für KI-Agenten und Skripte beschreibt. Sie wird nur geschrieben, wenn sie fehlt oder abweicht; History, Aufräumen und Export ignorieren sie.

---

## 5. Architektur (Vorschlag)

```
ScreenKeeper\
   ScreenKeeper.csproj, app.manifest, App.xaml
   Models\        CaptureDocument, MonitorInfo, WindowInfo, CursorInfo, Annotation (+ Unterklassen)
   Services\      HotkeyService, CaptureService, StorageService (Ablage, JSON, Thumbnails),
                  RenderService (Export: Bereich/Monitor/Gesamt), ClipboardService,
                  SettingsService, AutostartService, Native\ (P/Invoke)
   ViewModels\    EditorViewModel, HistoryViewModel, SettingsViewModel, Undo\ (Command-Stack)
   Views\         EditorWindow (Vollbild/Fenster-Modus), Magnifier, Toolbar, HistoryWindow, SettingsWindow
   Resources\     Strings.resx, Icons
   README.md, CHANGELOG.md
```

- **Ein Render-Pfad** für Anzeige und Export (`RenderService`), damit das Ergebnis in der Zwischenablage exakt dem Editor entspricht.
- Editor arbeitet ausschließlich auf `CaptureDocument`; Undo/Redo über Befehle auf diesem Modell.
- Lupe liest direkt aus dem Original-Bitmap im Speicher (nicht vom Bildschirm).

---

## 6. Phasen und Aufwand

| Phase | Inhalt | Aufwand |
|---|---|---|
| 0 | Projekt anlegen, Manifest (DPI), MVVM-Grundgerüst, Einzelinstanz, Tray, README/CHANGELOG | ½ Tag |
| 1 | Hotkeys inkl. Druck (+ Hook-Fallback, Hinweise), Aufnahme aller Monitore, Maus- und Fensterdaten, Speichern PNG + JSON + Vorschaubild | 1½–2 Tage |
| 2 | Vollbild-Editor, Bereichswahl mit Anfassern, **Lupe mit Pfeiltasten**, Ausgabe-Knöpfe, Speichern des Bearbeitungsstands → **ab hier im Alltag als Greenshot-Ersatz nutzbar** | 3–4 Tage |
| 3 | Alle Zeichenwerkzeuge, virtuelle Maus, Rückgängig/Wiederholen | 5–7 Tage |
| 4 | History-Fenster, nachträgliches Bearbeiten, Fenster-Modus mit Zoom bei geänderter Monitor-Anordnung | 2–3 Tage |
| 5 | Einstellungsmaske, Hotkey-Konfiguration mit Konfliktprüfung, Autostart, Aufbewahrung | 1–2 Tage |
| 6 | Feinschliff: Leistung, 4K, Fokus- und Vordergrundprobleme, Sonderfälle | 2–3 Tage |

**Gesamt etwa 15–21 Arbeitstage.** Jede Phase endet mit einem lauffähigen Stand und der Abnahme nach Abschnitt 7.

---

## 7. Abnahmekriterien je Phase

**Phase 1**
- [ ] Druck-Taste löst die Aufnahme aus, auch wenn Explorer, Browser oder eine Vollbild-Anwendung im Vordergrund ist.
- [ ] Ist die Snipping-Tool-Einstellung aktiv oder Greenshot gestartet, erscheint ein verständlicher Hinweis.
- [ ] PNG enthält alle Monitore in korrekter Anordnung, ohne Mauszeiger; Monitore links/oberhalb des primären (negative Koordinaten) sind korrekt.
- [ ] JSON und Vorschaubild liegen daneben; JSON ist gültig und enthält Monitore, Fenster und Maus.

**Phase 2**
- [ ] Editor ist < 300 ms nach Tastendruck sichtbar (2 × Full-HD).
- [ ] Lupe zeigt Raster, Fadenkreuz, Koordinaten, Größe und Farbwert; Pfeiltasten bewegen um genau 1 Pixel, Shift um 10.
- [ ] Ein per Lupe auf 1 Pixel genau gewählter Bereich ergibt in der Zwischenablage exakt diese Pixel (Prüfung in Paint).
- [ ] Alle Ausgabe-Knöpfe funktionieren; Esc speichert den Stand trotzdem in der JSON.

**Phase 3**
- [ ] Jedes Werkzeug erzeugt ein Objekt, das sich auswählen, verschieben, in der Größe ändern und löschen lässt.
- [ ] Verpixelte Stellen sind im Export nicht rekonstruierbar (Original-Pixel sind im Export nicht enthalten).
- [ ] Virtuelle Maus erscheint an der Originalposition, ist verschiebbar und ausblendbar.
- [ ] Rückgängig/Wiederholen funktioniert über mindestens 50 Schritte, inkl. Bereichsänderungen.

**Phase 4**
- [ ] Eine Aufnahme von gestern öffnet mit Bereich, Zeichnungen und Maus genau wie gespeichert; alles bleibt änderbar.
- [ ] Nach Abstecken eines Monitors öffnet dieselbe Aufnahme im Fenster-Modus mit Zoom.
- [ ] History bleibt bei 5.000 Aufnahmen flüssig bedienbar.
- [ ] Löschen verschiebt alle zugehörigen Dateien in den Papierkorb.

**Phase 5**
- [ ] Alle Einstellungen wirken ohne Neustart; Hotkey-Konflikte werden beim Speichern gemeldet.
- [ ] Autostart ein/aus funktioniert.

---

## 8. Spätere Ausbaustufen (nicht in Version 1)

| Ausbau | Beschreibung | Aufwand |
|---|---|---|
| ~~OCR~~ | umgesetzt in 0.15 (Abschnitt 3.4, Werkzeug „Text auswählen“, Abschnitt 4) | – |
| ~~Fenster einrasten~~ | umgesetzt in 0.18 (Abschnitt 3.3, „Bereich wählen“) | – |
| Gemischte Skalierung | Ein Editor-Fenster **pro Monitor** mit gemeinsamem Modell statt eines Fensters über alles | 2–3 Tage |
| Englische Oberfläche | Zweite Ressourcendatei | ½ Tag |

**Nicht vorgesehen:** Video-/GIF-Aufnahme, Upload ins Internet, Cloud-Ablage.

---

## 9. Übergabe und Integration

Geliefert wird:
- Quellcode als **ein Projektordner** mit einer `.csproj` (ohne eigene Solution-Abhängigkeiten), baubar mit `dotnet build` ohne weitere Schritte
- keine absoluten Pfade, keine Abhängigkeit von einem bestimmten Rechner, Laufwerk oder Benutzer
- Versionsnummer in der `.csproj` (`<Version>`), `CHANGELOG.md` je Phase
- `README.md` mit Kurzbeschreibung, Build-Befehl und Bedienung (Hotkeys, Knöpfe)
- Programmsymbol als `.ico` im Projektordner

Die Integration in das Tool-Repository des Auftraggebers (Solution, Veröffentlichung, Starter) übernimmt der Auftraggeber nach der Übergabe. Deshalb gilt: Das Programm muss **aus einem beliebigen lokalen Ordner** lauffähig sein und darf nichts neben die EXE schreiben – alle Daten nur in `%APPDATA%\ScreenKeeper\` und im konfigurierten Ablageordner.
