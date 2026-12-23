# ScreenKeeper – verbindliche Architektur- und Arbeitsregeln

Dieses Dokument ergänzt `SPEC.md` (die fachliche Spezifikation) um technische Festlegungen,
damit alle Phasen zusammenpassen. Es gilt für jeden, der an diesem Code arbeitet.

## Ordnerstruktur

```
<Repo-Root>\
   SPEC.md, ARCHITECTURE.md
   ScreenKeeper\                 ← DAS Projekt (eine .csproj, Auslieferungs-Einheit)
      ScreenKeeper.csproj, app.manifest, App.xaml(.cs), ScreenKeeper.ico
      Models\  Services\  Services\Native\  ViewModels\  ViewModels\Undo\  Views\  Resources\
      README.md, CHANGELOG.md
   ScreenKeeper.Tests\           ← xUnit-Testprojekt (darf NuGet nutzen, gehört nicht zur Auslieferung)
```

## Projektdatei

- `net10.0-windows10.0.19041.0`, `UseWPF=true`, `Nullable=enable`, `ImplicitUsings=enable`, `LangVersion=latest`.
- `UseWindowsForms=true` ist erlaubt (Framework-Bestandteil, kein NuGet) – ausschließlich für `NotifyIcon`
  und `FolderBrowserDialog`. Sonst nichts aus WinForms verwenden.
- **Keine NuGet-Pakete** im Hauptprojekt. Alles Win32 über P/Invoke in `Services\Native\`.
- `app.manifest` mit `dpiAwareness = PerMonitorV2` (plus `dpiAware true/PM` als Fallback), `supportedOS` für Win10/11.
- `<Version>` in der csproj; `<ApplicationIcon>ScreenKeeper.ico</ApplicationIcon>`.
- Quelldateien UTF-8 mit BOM, Zeilenende CRLF (siehe `.editorconfig` im Root).

## Lokalisierung

- Alle UI-Texte in `Resources\Strings.resx` (Deutsch, neutrale Kultur).
- `dotnet build` führt den ResX-Codegenerator **nicht** aus. Deshalb: eine handgepflegte statische Klasse
  `Resources\Strings.cs` mit `ResourceManager` und einer Eigenschaft je Schlüssel (`public static string Capture => rm.GetString("Capture")!;`),
  plus eine XAML-Markup-Extension `{loc:Str Key}` (`Resources\LocExtension.cs`).
  Jeder neue Text: Eintrag in der .resx UND Eigenschaft in `Strings.cs`.

## Datenmodell (`Models\`)

- `CaptureDocument` exakt nach SPEC Abschnitt 4. Alle Koordinaten in **Bildpixeln** (int).
- `PixelRect { X, Y, Width, Height }` und `PixelPoint { X, Y }` als eigene kleine record structs (int).
- `Annotation` ist abstrakt; Unterklassen: `RectangleAnnotation`, `EllipseAnnotation`, `LineAnnotation`, `ArrowAnnotation`,
  `FreehandAnnotation`, `TextAnnotation`, `HighlightAnnotation`, `PixelateAnnotation`, `BlurAnnotation`, `NumberStampAnnotation`,
  `CursorAnnotation`. Jede hat `Id` (string, Guid "N") und `Type`-Diskriminator.
- JSON über `System.Text.Json`: `[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]` + `[JsonDerivedType]`,
  `JsonSerializerOptions` mit `AllowOutOfOrderMetadataProperties = true`, camelCase, `WriteIndented = true`,
  `DefaultIgnoreCondition = WhenWritingNull`. Unbekannte Annotation-Typen beim Lesen **nicht** werfen lassen –
  stattdessen vorher per `JsonDocument` filtern und in `UnknownAnnotation` (Rohdaten als `JsonElement`) aufheben, damit sie
  beim Speichern unverändert zurückgeschrieben werden.
- Farben als `#AARRGGBB`-Strings im Modell. `formatVersion` = 1.
- Das Modell hat **keine** WPF-Abhängigkeit (kein `System.Windows.*`), damit Tests leicht bleiben.

## Services (`Services\`)

Alle Services als Klassen mit Interface (`ICaptureService` usw.), ohne DI-Framework. Komposition in `App.xaml.cs`
über eine kleine statische Klasse `AppServices` (Eigenschaften je Service, in `OnStartup` befüllt).

- `SettingsService`: `%APPDATA%\ScreenKeeper\settings.json`, Klasse `AppSettings`; Laden tolerant (fehlende Werte → Standard),
  Speichern atomar. Ereignis `Changed`.
- `StorageService`: Ablageordner (Standard: Known Folder *Pictures*\ScreenKeeper), Unterordner `JJJJ\MM`,
  Dateinamen-Muster mit Platzhaltern, Kollisionssuffix `_2`, `_3` …; `SaveNewCapture` (PNG + JSON + Thumb),
  `SaveDocument` (JSON atomar: `.tmp` + `File.Move(overwrite)`), `UpdateThumbnail`, `LoadDocument`, `EnumerateCaptures`
  (lazy, neueste zuerst), `DeleteToRecycleBin` (SHFileOperation, FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT).
  Ab 0.15 gehört der Zuschnitt `<Name>.crop.png` (`CaptureFiles.CropPath`, `AllPaths`) zu jeder Aufnahme: bei
  `SaveNewCapture` per `WriteCropInBackground` (Dokument-Kopie, eigener `RenderService` auf einem STA-Thread), bei
  `UpdateThumbnail` aus demselben Render wie das Vorschaubild; Schreibvorgänge derselben Datei laufen nacheinander
  (`startChainedWrite`), Löschen/Kopieren warten darauf. `ReadFolder` überspringt `*.crop.png`.
  `SetRecognizedText` schreibt nur den Text (`ocrText`) eines OCR-Ergebnisses und nur, wenn der Ausschnitt
  (`GetCropRegion`) noch passt.
- `OcrService` (`IOcrService`): `Windows.Media.Ocr` über die WinRT-Projektion des TFM (keine csproj-Änderung nötig),
  Engine einmal per `TryCreateFromUserProfileLanguages`, Aufrufe nacheinander, nie Ausnahmen nach außen (null + Log).
  Pixel des Ausschnitts als Bgra32 kopiert und mit `OcrLayout` (rein, testbar) skaliert; Rechtecke über
  `OcrLayout.ToImage` in Bildpixel des Originals. Modell `RecognizedText`/`RecognizedLine`/`RecognizedWord` gilt
  **nur im Arbeitsspeicher** (`EditorViewModel.RecognizedText`, für „Text auswählen“); in der JSON steht nur `ocrText`.
  Ein `ocr`-Feld aus Vorabversionen verwirft der Serializer beim Lesen (nicht in `ExtensionData` aufheben). Im Editor
  plant `EditorWindow.Ocr.cs` die Erkennung (beim Öffnen immer neu, verzögert, abbrechbar); passt `ocrText` beim
  Schließen nicht zum Bereich, übernimmt `CaptureWorkflow.RecognizeAndStore` im Hintergrund. Ob erkannt wird,
  entscheidet `EditorViewModel.ShouldRecognize`/`PrepareOcrTextForClose`: bei ausgeschalteter Einstellung nur für einen
  durch Bereichsänderung veralteten `ocrText` (der beim Schließen vorher auf null gesetzt, bei Fehlschlag im Editor
  über `OnOcrFailed` entfernt wird).
- `CaptureService`: BitBlt von `GetDC(NULL)` über den virtuellen Bildschirm (physische Pixel, Prozess ist PerMonitorV2)
  → `BitmapSource` (Bgra32, eingefroren). Ohne Cursor. Zusätzlich Monitore (`EnumDisplayMonitors`/`GetMonitorInfo`,
  Skalierung über `GetDpiForMonitor`), Cursor (`GetCursorInfo`, `GetIconInfo`, Farb- und Maskenbitmap → PNG-Bytes mit
  Transparenz, monochrome Cursor behandeln), Fenster (`EnumWindows`, sichtbar, nicht cloaked (`DWMWA_CLOAKED`),
  `DWMWA_EXTENDED_FRAME_BOUNDS`, Titel, Prozessname). Ergebnis `CaptureResult { Bitmap, Document }`.
- `RenderService`: **der eine Render-Pfad**. `Drawing BuildAnnotationDrawing(CaptureDocument doc, BitmapSource original)`
  liefert die Zeichnungen (inkl. Pixelate/Blur aus dem Original berechnet, inkl. Cursor-Annotationen) als
  `DrawingGroup` in Bildpixel-Koordinaten. Der Textmarker wird im Modus „Multiplizieren“ als Bitmap berechnet
  (`ImageEffects.Multiply`): Untergrund ist das Original, oder – wenn vorher gezeichnete Objekte das Rechteck berühren –
  Original plus diese Objekte per `RenderTargetBitmap` (so scheint unter einer Verpixelung nie das Original durch). `BitmapSource Render(CaptureDocument doc, BitmapSource original, PixelRect region)`
  zeichnet Original + Annotation-Drawing per `DrawingVisual`/`RenderTargetBitmap` (96 dpi, Pbgra32) und schneidet auf `region`.
  Der Editor zeigt dasselbe `Drawing` live an (z. B. über ein `DrawingImage`/`DrawingBrush` oder ein Host-Element) –
  so ist Anzeige = Export.
- `TextLayout`: **die eine Text-Anordnung** (`Arrange`) für Anzeige, Export, Treffertest und Inline-Bearbeitung –
  wirksame Schriftgröße (bei „Auto“ binäre Suche im 0,5-px-Raster, 6–400 px, Ergebnis je Text/Schrift/Feldgröße
  zwischengespeichert), Innenabstand, Feld und Zeichenpunkt je Ausrichtung. Festes Textfeld (`width` + `height` =
  äußere Feldgröße) wird beim Zeichnen auf das Feld beschnitten; freier Text (ohne `height`) wie bis 0.9, nie gekürzt
  (`FormattedText.Trimming = None`: ein Wort breiter als die Umbruchbreite wird wie in der Inline-TextBox mit
  `TextWrapping.Wrap` innerhalb des Worts umbrochen) und ohne Größen-Anfasser (`AnnotationEditing.GetHandles`).
- `ClipboardService`: Bild als `CF_BITMAP`/DIB **und** als `PNG`-Format setzen (`DataObject` mit `SetImage` + `SetData("PNG", MemoryStream)`),
  mit Wiederholversuchen (Zwischenablage kann belegt sein).
- `HotkeyService`: `RegisterHotKey` über ein verstecktes `HwndSource`-Fenster; Fallback `WH_KEYBOARD_LL` für die Druck-Taste.
  Der LL-Hook (`KeyboardHook`, eigener Thread) ist nur installiert, wenn nötig: Hook-Fallback vorhanden, Esc im
  Countdown oder ein Remotedesktop-Fenster im Vordergrund (dann alle Hotkeys über den Hook, `HotkeyFilter` mit
  `HotkeyScope.RemoteOnly`; außerhalb lässt der Hook sie für WM_HOTKEY durch).
  Hotkey-Modell `HotkeyBinding { Modifiers, Key }` serialisierbar als String (`"Ctrl+Shift+PrintScreen"`).
- `AutostartService`: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Wert `ScreenKeeper` = `"<Pfad zur EXE>"`.
- `ElevatedAutostartService`: Autostart mit Adminrechten über die Aufgabe `ScreenKeeper\Autostart-<SID>` (bei Anmeldung,
  höchste Privilegien). Anlegen/Löschen per erhöhtem Hilfsaufruf der eigenen EXE (`--elevated-autostart on|off --sid
  <SID> --exe <Pfad>`, `schtasks /Create /XML` bzw. `/Delete`), Merker `elevatedAutostart` in `settings.json`. Ein
  normaler Start ohne Adminrechte startet bei eingeschaltetem Merker die Aufgabe (`schtasks /Run`) und beendet sich; die
  Aufgabe übergibt `--elevated-task`, damit das nie im Kreis läuft.
- `EnvironmentCheckService`: Hinweise erkennen (Snipping-Registry-Wert, Prozess `Greenshot`).

## Editor (`ViewModels\EditorViewModel`, `Views\EditorWindow`)

- Arbeitet ausschließlich auf `CaptureDocument`; alle Änderungen gehen durch `UndoStack` (`ViewModels\Undo\`, `IUndoableCommand`
  mit `Do()`/`Undo()`), mindestens 100 Schritte.
- Zwei Darstellungsmodi mit **derselben** Oberfläche: `Fullscreen` (rahmenlos, Topmost, über den virtuellen Bildschirm,
  1:1 physische Pixel, Fensterposition per `SetWindowPos` in physischen Pixeln) und `Windowed` (maximiert, Zoom per Strg+Mausrad,
  Verschieben mit Leertaste+Ziehen oder mittlerer Maustaste). Die Zeichenfläche ist ein Element in Bildpixel-Koordinaten unter einer
  `ScaleTransform`/`TranslateTransform` (Zoom/Pan); im Vollbild ist Zoom = 1 / DPI-Skalierung, damit 1 Bildpixel = 1 Gerätepixel.
  `RenderOptions.BitmapScalingMode=NearestNeighbor`, `UseLayoutRounding=true`, `SnapsToDevicePixels=true`.
- Beim Schließen (auch Esc) immer: Dokument speichern + Thumbnail (und ggf. Zuschnitt) aktualisieren.
- Reiner Ansichtszustand wie die Textmarkierung des Werkzeugs „Text auswählen“ (`TextSelectTool`, Logik in
  `OcrTextSelection`) läuft **nicht** über den `UndoStack` und landet nicht im Dokument; ebenso wenig das OCR-Ergebnis
  (aus dem Bild abgeleitet, `EditorViewModel.ApplyOcrResult`).
- Ab 0.16 (`EditorViewModel.Gestures.cs`): Entscheidungen für Rechtsklick (`RightClick` → `RightClickResult`) und
  Esc-Stufen (`Escape` → `EscapeResult`) liegen im ViewModel; das Fenster beendet vorher nur das Verschieben der Ansicht,
  gibt den Mausfang frei und schließt bei `EscapeResult.Close`. Die Stempel-Vorschau (`GetStampPreview`) zeichnet ein
  zweiter `DrawingHost` in der Zeichenfläche (`IsHitTestVisible=False`, 50 % Deckkraft, Lage per `TranslateTransform`)
  mit `RenderService.DrawNumberStamp` – derselben Funktion wie der Export. Die Monitor-Rahmen berechnet
  `MonitorFramePlacement` (UI-frei), gezeichnet von `Views\MonitorFrameOverlay` im Overlay unter Lupe und Werkzeugleiste.
- Ab 0.17 (`EditorViewModel.ToolGroups.cs`): Werkzeug-Gruppen der Leiste als UI-freies Modell `ToolbarLayout`
  (unveränderliche `ToolbarGroup`s; `Show`, `MoveToGroup`, `MoveToOwnGroup`, `Reset`, `Load`/`ToSettings`, `Normalize`).
  Änderungen nur über das Modell; das ViewModel gleicht `ToolGroups` (`ToolGroupItem`) über `Changed` ab und hält das
  aktive Werkzeug als gezeigtes (`SelectTool` → `Show`). Gespeichert als `AppSettings.ToolGroups` (nachsichtiger
  `ToolGroupsJsonConverter`). Die Spalte ist ein `Popup` (StaysOpen=True) in `EditorToolbar`, Öffnen/Schließen per
  Hover-Timern im Code-Behind, Richtung über `ToolbarPlacement.FlyoutOpensDown`. Umziehen per Maus
  (`Views\EditorToolbar.ToolDrag.cs`): Gedrückthalten per Timer an den Knopf-Vorlagen, danach Mausfang auf der Leiste,
  Abbild als eigenes Popup; das Ziel bestimmt UI-frei `ToolDragTargeting.Find` (Knopf-Rechtecke in DIPs der Leiste rein,
  `ToolDropTarget` raus), angewendet über `ToolbarLayout.Drop`/`EditorViewModel.DropTool`. Das Fenster speichert danach
  sofort (`SaveToolLayout`: nur `toolGroups` ins gemeinsame `AppSettings`-Objekt, dann `Save`) und übernimmt bei
  `ISettingsService.Changed` ein fremd geändertes Layout (`ApplyStoredToolLayout`, z. B. „Werkzeugleiste zurücksetzen“).
  Fehlt einem gespeicherten Layout ein Werkzeug, setzt `ToolbarLayout.Normalize` es zu seinen Geschwistern aus der
  Standard-Gruppe (sonst als Einzel-Knopf hinten); Keys werden ohne Rücksicht auf die Schreibweise erkannt.
- Marker-Stift (ab 0.17, `ViewModels\Tools\MarkerPenTool.cs`): ein `DrawingToolBase`, das eine `HighlightAnnotation`
  erzeugt (kein eigener Typ): frei als Strich (`Points` + `PenHeight`, `Rect` immer als umschließendes Rechteck über
  `UpdateRect`/`GetShapeBounds` gepflegt), mit Shift als Rechteck (`MarkerPenTool.GetBar`). Die Form eines Strichs
  liefert `Services\HighlightStroke` (je Segment die konvexe Hülle zweier Spitzen, gleicher Umlaufsinn, Füllregel
  Nonzero = Vereinigung) für Treffertest und Rendern; `RenderService.drawHighlight` zeichnet die einmal multiplizierte
  Fläche durch diese Form als Clip, ohne Objekte darunter aus 256-px-Kacheln (`GetHighlightTiles`, Effekt-Cache mit
  leerer Objekt-Kennung, da die Kachel nur von Lage und Farbe abhängt). `AnnotationEditing` verschiebt Punkte mit und
  skaliert sie samt Stifthöhe wie bei Freihand. Die neuen JSON-Felder lesen nachsichtige Konverter
  (`LenientPointListConverter`, `LenientDoubleConverter`). Die Stifthöhe ist eine
  Werkzeug-Option (`ToolOptions.MarkerPenHeight` ↔ `AppSettings.DefaultMarkerPenHeight`), geändert nur über
  `EditorViewModel.ChangeMarkerPenHeight` – nie am ausgewählten Objekt, kein Rückgängig-Schritt; ein laufender Strich
  passt sich über `DrawingToolBase.RefreshGesture` (letzte Mausposition) an. Taste H wie T über
  `SelectToolForShortcut`. Die Vorschau am Zeiger (`GetMarkerPenPreview`) zeichnet das Fenster neben der
  Stempel-Vorschau in einem eigenen `DrawingHost` (ohne Deckkraft, Lage per `TranslateTransform`); beide laufen über
  `updateToolPreview` und teilen sich den Tastenhinweis `keyHint` (Lage über `StampHintPlacement`).
- Einrasten auf Fenster (ab 0.18): `WindowSnapping.FindRegion` (UI-frei) sucht im Dokument das oberste Fenster an einem
  Bildpixel. `SelectionTool` hält beim Drücken `pressedWindow` und bleibt bis zur Zieh-Schwelle in `Gesture.Pending`;
  Loslassen dort = Klick. Was ein Klick nehmen würde, liefert `EditorViewModel.WindowTarget` – dieselbe Prüfung wie beim
  Klick; das Fenster zeichnet es über `SelectionOverlay.UpdateWindow`.
- Fenster in Remotedesktop-Fenstern: `RemoteWindowScanner.Scan` (Ausschnitt – bei TeamViewer das Bild ohne
  Rand, `FindPicture` –, lokale Fenster davor, Umrechnung in Bildpixel) ruft `ImageWindowDetector.Find` (nur Pixel und Zahlen, kein Win32/WPF). `EditorWindow.RemoteWindows.cs` startet
  das im Hintergrund, das Ergebnis steht in `EditorViewModel.RemoteContents` (Ansichtszustand wie das OCR-Ergebnis, nicht
  im Dokument) und geht als letzter Parameter in `WindowSnapping.FindRegion`.

## Kommandozeile (für automatisierte Tests, nicht in der README bewerben)

`App` wertet `Environment.GetCommandLineArgs()` aus; mit einem dieser Schalter läuft **kein** Tray/Mutex, die App arbeitet
headless und beendet sich mit Exit-Code 0 (Erfolg) bzw. 1 (Fehler, Meldung auf stderr):

- `--capture [--no-editor] [--folder <Ablageordner>]` → Aufnahme machen, PNG/JSON/Thumb (und ggf. Zuschnitt) speichern, die
  drei Pfade auf stdout ausgeben (je eine Zeile). Mit `--no-editor` wird vorher die Texterkennung des ganzen Bildes
  abgewartet und in die JSON geschrieben; ohne `--no-editor` öffnet zusätzlich der Editor.
- `--render <json> <out.png> [--region selection|full|monitor:<index>]` → Dokument laden, rendern, PNG schreiben.
- `--open <json>` → Editor für vorhandene Aufnahme öffnen (wie aus der History).
- `--version` → Version auf stdout.

## Code-Stil (verbindlich)

- Klammern K&R (öffnende Klammer auf derselben Zeile), `if(x) {` ohne Leerzeichen vor `(` bei Schlüsselwörtern,
  `} catch(Exception ex) {`. Private Felder camelCase **ohne** Unterstrich, private Methoden camelCase,
  öffentliche Member PascalCase. Explizite Typen statt `var`. `using (…) { }`-Blöcke statt using-Deklarationen.
  Catch-Variable immer `ex`. Keine Blockkommentare. Kommentare und UI-Texte Deutsch, Bezeichner Englisch.
- Keine absoluten Pfade, keine Benutzer- oder Rechnernamen im Code.
- Jede Phase: `CHANGELOG.md` ergänzen.
