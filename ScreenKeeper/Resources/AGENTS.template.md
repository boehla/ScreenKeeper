# ScreenKeeper-Ablageordner – Hinweise für KI-Agenten und Skripte

Geschrieben von ScreenKeeper {{VERSION}}. Diese Datei legt ScreenKeeper automatisch an und überschreibt sie, sobald sich
ihr Inhalt ändert (z. B. mit einer neuen Programmversion) – eigene Änderungen hier gehen verloren.

ScreenKeeper ist ein Screenshot-Tool für Windows. Jede Aufnahme fotografiert den **ganzen virtuellen Bildschirm**
(alle Monitore). Dieses Original-PNG wird nie verändert. Bereich, Zeichnungen, Kommentar und Metadaten stehen getrennt
davon in einer JSON-Datei daneben.

## Ordnerstruktur und Dateinamen

```
<Ablageordner>\
   AGENTS.md                       ← diese Datei
   <JJJJ>\<MM>\                    ← Jahr (4 Ziffern) und Monat (2 Ziffern) der Aufnahmezeit
      <Name>.png                   ← Original (verlustfrei, unverändert, ohne Mauszeiger)
      <Name>.json                  ← Metadaten und Bearbeitungsstand (siehe unten)
      <Name>.thumb.jpg             ← Vorschaubild für die History (JPEG, höchstens 320 px breit)
      <Name>.crop.png              ← Zuschnitt: Bereich mit Zeichnungen (ohne Bereich das ganze Bild), siehe unten
   Export\                         ← Standard-Exportordner (gerenderte Ausschnitte, frei benannt; kann umgestellt sein)
```

- `<Name>` entsteht aus einem einstellbaren Muster mit den Platzhaltern `{yyyy}` `{MM}` `{dd}` `{HH}` `{mm}` `{ss}`;
  Standard ist `{yyyy}-{MM}-{dd}_{HH}-{mm}-{ss}`, z. B. `2026-11-09_14-32-05`. Die Zeit ist die Uhrzeit bei der
  Aufnahme (lokale Zeit mit dem in `capturedAt` gespeicherten Offset). Ungültige Zeichen im Namen werden zu `_`.
- Bei Namensgleichheit (zwei Aufnahmen in derselben Sekunde, eine „Kopie anlegen“) wird `_2`, `_3` … angehängt, z. B.
  `2026-11-09_14-32-05_2.png`. Eine Kopie liegt im selben Ordner wie das Original, hat ein eigenes PNG (Byte-Kopie des
  Originals), eine eigene JSON mit neuen `id`s und ist nicht permanent.
- Zusammengehörige Dateien haben denselben Basisnamen. Ein PNG kann ohne JSON vorkommen (z. B. von Hand abgelegt);
  ScreenKeeper legt die JSON beim ersten Bearbeiten an. Vorschaubilder können fehlen.
- Kurzlebig bzw. als Sicherung können vorkommen: `<Datei>.tmp` (atomares Schreiben läuft gerade) und
  `<Name>.json.broken` (Kopie einer nicht lesbaren JSON, bevor sie neu angelegt wurde). Beides ist keine Aufnahme.
- Das Original-PNG ist **unverändert**: genau die aufgenommenen Bildschirmpixel, ohne Mauszeiger, ohne Bereich, ohne
  Zeichnungen. Zeichnungen, Bereich, virtuelle Maus und Kommentar stehen **nur in der JSON**. Das Vorschaubild
  (`.thumb.jpg`) und die Dateien im Exportordner sind dagegen gerendert (Bereich mit Zeichnungen).
- **Zuschnitt** `<Name>.crop.png` (Einstellung „Zuschnitt zusätzlich als Bild speichern“, Standard an): genau das Bild,
  das „Bereich → Zwischenablage“ liefern würde – der Bereich (`selection`) mit allen Zeichnungen und der virtuellen Maus,
  ohne Bereich das ganze Bild. Er entsteht gleich bei der Aufnahme und wird bei jedem Schließen des Editors neu
  geschrieben (atomar), hat also einen festen Pfad für andere Programme. Er wird mit der Aufnahme gelöscht, kopiert und
  verworfen und ist **keine** eigene Aufnahme. Fehlt er (Einstellung aus, ältere Aufnahme), gibt es keinen.
- Andere Dateien und Ordner (auch diese AGENTS.md) ignoriert ScreenKeeper; gelesen werden nur `JJJJ\MM\*.png` (außer
  `*.crop.png`) mit der zugehörigen `.json`.

## Koordinatensystem

- Alle Koordinaten in der JSON sind ganzzahlige **Bildpixel des Original-PNGs**: (0, 0) ist die linke obere Ecke des
  PNGs, x nach rechts, y nach unten. Das PNG ist genau `virtualScreen.width` × `virtualScreen.height` Pixel groß.
- Einzige Ausnahme: `virtualScreen` selbst hält Lage und Größe des virtuellen Bildschirms in **Bildschirmkoordinaten**
  (physische Pixel, kann negativ sein) fest. Umrechnung: Bildschirm-x = Bild-x + `virtualScreen.x`, Bildschirm-y =
  Bild-y + `virtualScreen.y`.
- Ein Rechteck ist `{ "x": …, "y": …, "width": …, "height": … }`; rechte und untere Kante sind exklusiv
  (`x + width` liegt schon außerhalb).
- Ein Punkt ist ein Array `[x, y]` (gelesen wird auch `{ "x": …, "y": … }`).
- Farben sind Strings `#AARRGGBB` (Alpha zuerst, hexadezimal), z. B. `#FFE53935` = deckendes Rot, `#80FFEB3B` =
  halbtransparentes Gelb.
- Längen (Strichstärke, Schriftgröße, Durchmesser, Radius, Blockgröße) sind ebenfalls in Bildpixeln.

## Aufbau der JSON (`<Name>.json`)

UTF-8, eingerückt, Feldnamen in camelCase. Felder mit dem Wert `null` werden in der Regel weggelassen; fehlende Felder
haben den genannten Standardwert. Unbekannte Felder (z. B. aus neueren Versionen) bleiben beim Speichern erhalten.

| Feld | Typ | Bedeutung |
|---|---|---|
| `formatVersion` | Zahl | Formatversion, derzeit `1`. Neuere Versionen werden toleriert. |
| `capturedAt` | String | Aufnahmezeitpunkt ISO 8601 mit Offset, z. B. `2026-11-09T14:32:05+01:00` |
| `image` | String | Dateiname des Original-PNGs (ohne Ordner, relativ zur JSON) |
| `virtualScreen` | Rechteck | virtueller Bildschirm in Bildschirmkoordinaten (siehe oben) |
| `monitors` | Array | Monitore bei der Aufnahme (siehe unten) |
| `windows` | Array | sichtbare Top-Level-Fenster bei der Aufnahme (siehe unten) |
| `foreground` | Objekt | Programm im Vordergrund: `title` (Fenstertitel, kann leer sein), `process` (Prozessname ohne `.exe`); fehlt = unbekannt |
| `cursor` | Objekt | aufgenommener Mauszeiger (siehe unten); fehlt = keiner |
| `permanent` | bool | `true` = vom automatischen Aufräumen ausgenommen; nur geschrieben, wenn `true` (fehlt = `false`) |
| `comment` | String | **Kommentar** zur Aufnahme, freier mehrzeiliger Text (Zeilenumbruch `\r\n`); nur geschrieben, wenn nicht leer (fehlt = kein Kommentar). Die History durchsucht ihn. |
| `selection` | Rechteck | gewählter Bereich (Ausschnitt für Zwischenablage, Export, Vorschaubild); fehlt = kein Bereich, gemeint ist dann das ganze Bild |
| `annotations` | Array | Zeichenobjekte in Zeichenreihenfolge (das erste liegt unten), siehe nächster Abschnitt |
| `ocrText` | String | erkannter Text des Bereichs (ohne Bereich des ganzen Bildes), Zeilen durch `\n` getrennt; wird immer geschrieben, `null` = (noch) keine Texterkennung, `""` = kein Text gefunden. Windows-Texterkennung im Hintergrund auf den reinen Bildpixeln ohne Zeichnungen (Einstellung „Text erkennen (OCR)“, Standard an); die Lage der Wörter wird nicht gespeichert. Nach einer Bereichsänderung im Editor wird neu erkannt (auch bei ausgeschalteter Einstellung); gelingt das nicht, wird er `null`. Die History durchsucht ihn. |

`monitors[]`:

| Feld | Typ | Bedeutung |
|---|---|---|
| `device` | String | Gerätename, z. B. `\\.\DISPLAY1`; leer bei Dokumenten, die ScreenKeeper für ein PNG ohne JSON angelegt hat |
| `bounds` | Rechteck | Monitorfläche in Bildpixeln |
| `primary` | bool | Hauptmonitor |
| `scale` | Zahl | Skalierung der Anzeige (1.0 = 100 %, 1.5 = 150 %) |

`windows[]` (sichtbare Fenster bei der Aufnahme; im Editor rastet der Bereich per Klick darauf ein):

| Feld | Typ | Bedeutung |
|---|---|---|
| `title` | String | Fenstertitel |
| `process` | String | Prozessname ohne `.exe` |
| `className` | String | Fensterklasse, z. B. `Progman` (Desktop) oder `Shell_TrayWnd` (Taskleiste); fehlt bei älteren Aufnahmen |
| `bounds` | Rechteck | sichtbarer Fensterrahmen in Bildpixeln |
| `clientBounds` | Rechteck | nur bei Remotedesktop-Fenstern: Innenfläche mit dem Bild der Gegenseite, in Bildpixeln |
| `z` | Zahl | Z-Reihenfolge, 0 = oberstes Fenster |
| `foreground` | bool | dieses Fenster hatte den Fokus; nur geschrieben, wenn `true` |

`cursor`:

| Feld | Typ | Bedeutung |
|---|---|---|
| `png` | String | Zeigerbild als Base64-PNG mit Transparenz; fehlt = nicht ermittelbar |
| `x`, `y` | Zahl | Position des Hotspots in Bildpixeln |
| `hotspotX`, `hotspotY` | Zahl | Hotspot im Zeigerbild; das Bild wird bei (`x − hotspotX`, `y − hotspotY`) gezeichnet |
| `capturedVisible` | bool | war der Zeiger bei der Aufnahme sichtbar |

## Zeichenobjekte (`annotations[]`)

Jedes Objekt hat den Typ-Diskriminator `type` (wird als erstes Feld geschrieben) und `id` (String, Guid ohne
Bindestriche). Die Reihenfolge der Felder ist beim Lesen egal. Objekte mit unbekanntem `type`
werden unverändert aufbewahrt und nicht gezeichnet. Alle Zeichenobjekte sind nicht destruktiv: auch Verpixeln und
Weichzeichnen werden bei jeder Anzeige bzw. jedem Export neu aus dem Original berechnet.

Linienenden (`startCap`/`endCap`) haben die Werte `none`, `arrow`, `dot`, `square`, `triangle`. Fehlt das Feld oder ist
es `null`, gilt der Standard des Typs; unbekannte Werte werden ohne Symbol gezeichnet.

### `rectangle` – Rechteck

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `rect` | Rechteck | | Lage und Größe |
| `stroke` | Farbe | `#FFE53935` | Rahmenfarbe |
| `thickness` | Zahl | `4` | Strichstärke |
| `fill` | Farbe | fehlt | Füllfarbe (Transparenz erlaubt); fehlt/`null`/`false` = keine Füllung, `true` (ältere Dateien) = in der Rahmenfarbe |

### `ellipse` – Ellipse

Ellipse innerhalb von `rect`; Felder wie `rectangle`: `rect`, `stroke`, `thickness`, `fill`.

### `line` – Linie

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `points` | Punkte | | genau zwei: Anfang `[x, y]`, Ende `[x, y]` |
| `stroke` | Farbe | `#FFE53935` | Farbe |
| `thickness` | Zahl | `4` | Strichstärke |
| `startCap` | String | `none` | Symbol am Anfang |
| `endCap` | String | `none` | Symbol am Ende |

### `arrow` – Pfeil

Wie `line` (`points` mit Anfang und Spitze, `stroke`, `thickness`, `startCap`, `endCap`), aber Standard `startCap` =
`none` und `endCap` = `arrow`.

### `freehand` – Freihand

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `points` | Punkte | | alle Punkte der Linie in Zeichenreihenfolge |
| `stroke` | Farbe | `#FFE53935` | Farbe |
| `thickness` | Zahl | `4` | Strichstärke |
| `smooth` | bool | `true` | Linie geglättet zeichnen |
| `startCap` | String | `none` | Symbol am ersten Punkt |
| `endCap` | String | `none` | Symbol am letzten Punkt |

### `text` – Text

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `x`, `y` | Zahl | | linke obere Ecke des Textfelds |
| `text` | String | `""` | Text (mehrzeilig möglich) |
| `fontFamily` | String | `Segoe UI` | Schriftart |
| `fontSize` | Zahl | `24` | Schriftgröße in Bildpixeln (bei `autoFontSize` die zuletzt gewählte feste Größe, nicht verwendet) |
| `bold` | bool | `false` | fett |
| `foreground` | Farbe | `#FFE53935` | Textfarbe |
| `background` | Farbe | fehlt | Hintergrundfarbe; fehlt = kein Hintergrund |
| `width` | Zahl | fehlt | ohne `height`: Umbruchbreite ohne Innenabstand, fehlt = ohne Umbruch; mit `height`: äußere Breite des festen Textfelds |
| `height` | Zahl | fehlt | äußere Höhe des festen Textfelds (ab 0.10); fehlt = freier Text, der mit dem Inhalt wächst |
| `autoFontSize` | bool | `false` | nur festes Feld: Schriftgröße automatisch so groß wie möglich, dass der Text ins Feld passt (6–400 px, in 0,5er-Schritten) |
| `alignment` | String | `topLeft` | `topLeft`, `topCenter`, `topRight`, `middleLeft`, `middleCenter`, `middleRight`, `bottomLeft`, `bottomCenter`, `bottomRight`; horizontal = Zeilenausrichtung, vertikal = Lage im festen Feld |

Innenabstand zwischen Feldrand und Text: `round(Schriftgröße × 0,2)`. Ein festes Feld (`width` und `height`) schneidet
Text, der nicht hineinpasst, am Feldrand ab.

### `highlight` – Textmarker

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `rect` | Rechteck | | markierte Fläche; bei einem freien Strich (mit `points`) das umschließende Rechteck der Form |
| `color` | Farbe | `#FFFFEB3B` | Farbe; gezeichnet im Modus „Multiplizieren“ (je Kanal unten × Farbe / 255: Weiß wird zur Markerfarbe, dunkler Text bleibt dunkel), der Alpha-Wert wirkt als Stärke |
| `points` | Punkte | fehlt | ab 0.17 (Marker-Stift): Weg der Stiftspitze; fehlt = Rechteck `rect` |
| `penHeight` | Zahl | fehlt | ab 0.17: Höhe der Stiftspitze in Pixeln; nur mit `points` |

Freier Strich (`points` und `penHeight` > 0): Die senkrechte Stiftspitze – 1 px breit (x bis x + 1), `penHeight` hoch und
um y zentriert – wird von Punkt zu Punkt geführt; markiert ist die Vereinigung aller überstrichenen Flächen (je Segment
die konvexe Hülle der beiden Spitzen). Mehrfach überstrichene Stellen werden nur einmal multipliziert. Fehlt einer der
beiden Werte oder ist er unbrauchbar, gilt `rect`.

### `pixelate` – Verpixeln

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `rect` | Rechteck | | verpixelte Fläche |
| `blockSize` | Zahl | `10` | Kantenlänge eines Blocks |

### `blur` – Weichzeichnen

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `rect` | Rechteck | | weichgezeichnete Fläche |
| `radius` | Zahl | `8` | Stärke (Radius) |

### `number` – Nummern-Stempel

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `x`, `y` | Zahl | | Mittelpunkt des Kreises |
| `number` | Zahl | `1` | angezeigte Zahl |
| `color` | Farbe | `#FFE53935` | Kreisfarbe |
| `size` | Zahl | `32` | Durchmesser |

### `cursor` – virtuelle Maus

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `x`, `y` | Zahl | | Position des Hotspots |
| `kind` | String | `captured` | `captured` (Bild aus `cursor.png` der Aufnahme), `arrow`, `hand`, `ibeam` (Windows-Standardzeiger) |
| `visible` | bool | `true` | `false` = gespeichert, aber nicht gezeichnet |

War der Zeiger bei der Aufnahme sichtbar, enthält eine neue Aufnahme ein `cursor`-Objekt mit `kind` = `captured` an der
aufgenommenen Zeigerposition (`visible` nach der Einstellung „Aufgenommenen Mauszeiger standardmäßig anzeigen“); es zählt nicht als
Bearbeitung.

## Beispiel

```json
{
  "formatVersion": 1,
  "capturedAt": "2026-11-09T14:32:05+01:00",
  "image": "2026-11-09_14-32-05.png",
  "virtualScreen": { "x": -1920, "y": 0, "width": 3840, "height": 1080 },
  "monitors": [
    { "device": "\\\\.\\DISPLAY1", "bounds": { "x": 1920, "y": 0, "width": 1920, "height": 1080 }, "primary": true, "scale": 1.0 }
  ],
  "windows": [
    { "title": "Rechner", "process": "CalculatorApp", "bounds": { "x": 100, "y": 80, "width": 400, "height": 600 }, "z": 0, "foreground": true }
  ],
  "foreground": { "title": "Rechner", "process": "CalculatorApp" },
  "cursor": { "png": "<base64>", "x": 512, "y": 300, "hotspotX": 0, "hotspotY": 0, "capturedVisible": true },
  "permanent": true,
  "comment": "Fehlermeldung beim Speichern\r\nTicket 4711",
  "selection": { "x": 80, "y": 60, "width": 640, "height": 480 },
  "annotations": [
    { "type": "arrow", "points": [[100, 100], [220, 180]], "stroke": "#FFE53935", "thickness": 4, "startCap": "none", "endCap": "arrow", "id": "3f2a9c…" },
    { "type": "pixelate", "rect": { "x": 300, "y": 200, "width": 120, "height": 30 }, "blockSize": 10, "id": "8c1d47…" },
    { "type": "cursor", "x": 512, "y": 300, "kind": "captured", "visible": true, "id": "a7b0e2…" }
  ],
  "ocrText": "Speichern fehlgeschlagen\nOK"
}
```

## Hinweise zum Ändern

- Das PNG nie verändern; nur die JSON. Atomar schreiben (temporäre Datei daneben, dann umbenennen), UTF-8, unbekannte
  Felder erhalten.
- Ist dieselbe Aufnahme gerade im ScreenKeeper-Editor offen, überschreibt der Editor die JSON beim Schließen.
- Nach einer Änderung an Bereich oder Zeichnungen sind Vorschaubild und Zuschnitt veraltet, bis die Aufnahme in
  ScreenKeeper bearbeitet wird (oder man `.thumb.jpg` löscht – fehlende Vorschaubilder erzeugt ScreenKeeper aus dem PNG
  neu). Nach einer Änderung an `selection` passt auch `ocrText` nicht mehr; der Editor erkennt beim nächsten Bearbeiten
  neu.
