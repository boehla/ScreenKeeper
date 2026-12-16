using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ScreenKeeper.Models;
using ScreenKeeper.Resources;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.17.0: das Text-Werkzeug ist aufgeteilt in „Fixe Schriftgröße“ (freier Text, wächst mit dem Inhalt; Ziehen legt nur
/// die Umbruchbreite fest) und „Fixe Textbox“ (festes Feld, Klick = Standardgröße, Schrift „Auto“). Klick auf vorhandenen
/// Text bearbeitet ihn in beiden, die Schriftgröße wird je Werkzeug getrennt gemerkt, T schaltet zwischen beiden um und ein
/// Knopf in den Text-Optionen wandelt einen Text optisch neutral zwischen beiden Modi um.
/// </summary>
public class Version0170TextToolTests {
    private static EditorViewModel create(AppSettings? settings = null) {
        CaptureDocument document = new CaptureDocument {
            VirtualScreen = new PixelRect(0, 0, 400, 300),
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = new PixelRect(0, 0, 400, 300), Primary = true } }
        };
        return new EditorViewModel(document, TestImages.CreatePattern(400, 300), new TestEditorHost(), settings ?? new AppSettings());
    }

    private static PointerInput at(int x, int y, ModifierKeys modifiers = ModifierKeys.None, int clicks = 0) {
        return PointerInput.AtPixel(new PixelPoint(x, y), modifiers) with { ClickCount = clicks };
    }

    private static void click(EditorViewModel vm, string tool, int x, int y) {
        if(tool.Length > 0) Assert.True(vm.SelectToolByKey(tool));
        vm.PointerDown(at(x, y, ModifierKeys.None, 1));
        vm.PointerUp(at(x, y));
    }

    private static void drag(EditorViewModel vm, string tool, int x1, int y1, int x2, int y2, ModifierKeys modifiers = ModifierKeys.None) {
        if(tool.Length > 0) Assert.True(vm.SelectToolByKey(tool));
        vm.PointerDown(at(x1, y1, modifiers, 1));
        for(int i = 1; i <= 10; i++) vm.PointerMove(at(x1 + (x2 - x1) * i / 10, y1 + (y2 - y1) * i / 10, modifiers));
        vm.PointerUp(at(x2, y2, modifiers));
    }

    private static TextArrangement arrange(TextAnnotation text) {
        return TextLayout.Arrange(text, Brushes.Black);
    }

    // ---------- Werkzeuge, Keys, Tasten ----------

    [Fact]
    public void Tools_TwoTextButtonsSideBySide_UniqueKeys_DistinctIcons() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            List<string> keys = vm.Tools.Select(t => t.Tool.Key).ToList();
            // stabile, eindeutige Keys aller Werkzeuge (Grundlage für gespeicherte Gruppen-Layouts)
            Assert.Equal(new[] { "region", "object", "rectangle", "ellipse", "line", "arrow", "freehand", "text", "textbox", "highlight", "markerPen", "pixelate", "blur", "number", "cursor", "textselect" }, keys);
            Assert.Equal(keys.Count, keys.Distinct().Count());
            int index = keys.IndexOf(TextTool.ToolKey);
            Assert.Equal(TextBoxTool.ToolKey, keys[index + 1]);
            Assert.NotEqual(vm.FindTool(TextTool.ToolKey)!.IconData, vm.FindTool(TextBoxTool.ToolKey)!.IconData);
            Assert.Contains("(T)", vm.FindTool(TextTool.ToolKey)!.ToolTip);
            Assert.Contains("(T)", vm.FindTool(TextBoxTool.ToolKey)!.ToolTip);
            Assert.NotEqual(vm.FindTool(TextTool.ToolKey)!.ToolTip, vm.FindTool(TextBoxTool.ToolKey)!.ToolTip);
        });
    }

    [Fact]
    public void ShortcutT_TogglesBetweenTextTools_OtherwiseLastUsed() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.Equal(TextTool.ToolKey, ToolShortcuts.GetToolKey(Key.T));
            // keins aktiv → zuletzt benutztes (anfangs „Fixe Schriftgröße“)
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextTool>(vm.ActiveTool);
            // eins aktiv → das andere
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextBoxTool>(vm.ActiveTool);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextTool>(vm.ActiveTool);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            // anderes Werkzeug, dann T: das zuletzt benutzte („Fixe Textbox“)
            Assert.True(vm.SelectToolForShortcut(RectangleTool.ToolKey));
            Assert.IsType<RectangleTool>(vm.ActiveTool);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextBoxTool>(vm.ActiveTool);
            // per Knopf gewählt zählt genauso
            vm.SelectTool(vm.FindTool(TextTool.ToolKey)!);
            vm.SelectTool(vm.ObjectSelectTool);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextTool>(vm.ActiveTool);
            // die übrigen Kürzel unverändert
            foreach(Key key in new[] { Key.S, Key.R, Key.E, Key.L, Key.A, Key.F, Key.H, Key.P, Key.B, Key.N, Key.M, Key.I }) {
                string toolKey = ToolShortcuts.GetToolKey(key)!;
                Assert.True(vm.SelectToolForShortcut(toolKey));
                Assert.Equal(toolKey, vm.ActiveTool.Key);
            }
        });
    }

    // ---------- Fixe Schriftgröße ----------

    [Fact]
    public void FreeTool_Click_CreatesGrowingText_WithFixedSize_IBeam() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.Options.FontSize = 20;
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            Assert.Equal(EditorCursor.IBeam, vm.GetCursor(at(100, 100)));
            Assert.False(vm.IsAutoFontSizeActive);
            Assert.DoesNotContain(vm.FontSizeChoices, c => c.Kind == OptionKind.AutoFontSize);
            click(vm, "", 100, 100);
            TextAnnotation text = vm.EditingText!;
            Assert.True(vm.IsEditingNewText);
            Assert.Null(text.Width);
            Assert.Null(text.Height);
            Assert.False(text.AutoFontSize);
            Assert.Equal(20, text.FontSize);
            Assert.Equal(100, text.X + (int)TextLayout.GetPadding(20));
            // wächst in Breite und Höhe mit dem Text
            Rect empty = TextLayout.GetBounds(text);
            vm.UpdateEditingText("Eine längere Zeile\nund noch eine");
            Rect filled = TextLayout.GetBounds(vm.EditingText!);
            Assert.True(filled.Width > empty.Width && filled.Height > empty.Height);
            // „Auto“ gibt es hier nicht
            Assert.DoesNotContain(vm.FontSizeChoices, c => c.Kind == OptionKind.AutoFontSize);
            vm.SetAutoFontSize();
            Assert.False(vm.EditingText!.AutoFontSize);
            Assert.False(vm.IsAutoFontSizeActive);
        });
    }

    [Fact]
    public void FreeTool_Drag_SetsOnlyWrapWidth_SmallDragIsClick() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            double padding = TextLayout.GetPadding(vm.Options.FontSize);
            // Vorschau: Breite folgt der Maus, Höhe bleibt eine Zeile (senkrechte Bewegung zählt nicht)
            vm.PointerDown(at(50, 50, ModifierKeys.None, 1));
            vm.PointerMove(at(150, 60));
            PixelRect first = vm.ToolPreviewRect!.Value;
            vm.PointerMove(at(250, 200));
            PixelRect second = vm.ToolPreviewRect!.Value;
            Assert.Equal((50, 50, 201), (second.X, second.Y, second.Width));
            Assert.Equal(first.Height, second.Height);
            Assert.Equal(EditorCursor.IBeam, vm.GetCursor(at(250, 200)));
            vm.PointerUp(at(250, 200));
            Assert.Null(vm.ToolPreviewRect);
            TextAnnotation text = vm.EditingText!;
            Assert.Equal((50, 50), (text.X, text.Y));
            Assert.Equal(201 - 2 * (int)padding, text.Width);
            Assert.Null(text.Height);
            Assert.False(TextLayout.IsField(text));
            // das Textfeld (mit Innenabstand) ist so breit wie gezogen
            Assert.Equal(201, TextLayout.GetBounds(text).Width);
            vm.CancelTextEdit();

            // nach links ziehen: linke Kante = Mausposition
            drag(vm, "", 200, 100, 90, 140);
            Assert.Equal((90, 100), (vm.EditingText!.X, vm.EditingText.Y));
            vm.CancelTextEdit();

            // fast senkrecht (schmaler als die Mindestgröße): wie ein Klick am Startpunkt
            drag(vm, "", 100, 100, 105, 180);
            TextAnnotation clicked = vm.EditingText!;
            Assert.Null(clicked.Width);
            Assert.Equal(100, clicked.X + (int)padding);
            vm.CancelTextEdit();
        });
    }

    // ---------- Fixe Textbox ----------

    [Fact]
    public void BoxTool_Click_DefaultSizeAtClick_KeptInImage_AutoFontSize_Cross() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.SelectToolByKey(TextBoxTool.ToolKey));
            Assert.Equal(EditorCursor.Cross, vm.GetCursor(at(50, 60)));
            Assert.True(vm.IsAutoFontSizeActive);
            Assert.Equal(OptionKind.AutoFontSize, vm.FontSizeChoices[0].Kind);
            click(vm, "", 50, 60);
            TextAnnotation text = vm.EditingText!;
            Assert.True(vm.IsEditingNewText);
            Assert.Equal((50, 60, TextBoxTool.DefaultWidth, TextBoxTool.DefaultHeight), (text.X, text.Y, text.Width!.Value, text.Height!.Value));
            Assert.Equal((240, 80), (TextBoxTool.DefaultWidth, TextBoxTool.DefaultHeight));
            Assert.True(text.AutoFontSize);
            Assert.True(TextLayout.IsField(text));
            vm.CancelTextEdit();

            // am Bildrand: ins Bild geschoben (400 × 300)
            click(vm, "", 300, 250);
            TextAnnotation edge = vm.EditingText!;
            Assert.Equal((160, 220, 240, 80), (edge.X, edge.Y, edge.Width!.Value, edge.Height!.Value));
            vm.CancelTextEdit();

            // Aufziehen: Feld in gezogener Größe, Shift = Quadrat
            drag(vm, "", 20, 30, 120, 60);
            Assert.Equal((20, 30, 101, 31), (vm.EditingText!.X, vm.EditingText.Y, vm.EditingText.Width!.Value, vm.EditingText.Height!.Value));
            vm.CancelTextEdit();
            drag(vm, "", 20, 30, 120, 60, ModifierKeys.Shift);
            Assert.Equal((101, 101), (vm.EditingText!.Width!.Value, vm.EditingText.Height!.Value));
            vm.CancelTextEdit();

            // feste Größe gewählt: neue Felder mit fester Schrift (Umbruch + Abschneiden wie bisher)
            vm.SetFontSize(18);
            Assert.False(vm.Options.TextBoxAutoFontSize);
            click(vm, "", 10, 10);
            Assert.False(vm.EditingText!.AutoFontSize);
            Assert.Equal(18, TextLayout.GetEffectiveFontSize(vm.EditingText));
            vm.CancelTextEdit();
        });
    }

    [Fact]
    public void ClickOnExistingText_EditsIt_InBothTools_WithIBeamCursor() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            TextAnnotation free = new TextAnnotation { X = 20, Y = 20, Text = "Frei", FontSize = 24 };
            TextAnnotation box = new TextAnnotation { X = 200, Y = 150, Text = "Feld", Width = 150, Height = 80, AutoFontSize = true };
            vm.Document.Annotations.Add(free);
            vm.Document.Annotations.Add(box);
            foreach(string tool in new[] { TextTool.ToolKey, TextBoxTool.ToolKey }) {
                Assert.True(vm.SelectToolByKey(tool));
                Assert.Equal(EditorCursor.IBeam, vm.GetCursor(at(30, 30)));
                Assert.Equal(EditorCursor.IBeam, vm.GetCursor(at(250, 180)));
                foreach(TextAnnotation existing in new[] { free, box }) {
                    click(vm, "", existing.X + 10, existing.Y + 10);
                    Assert.True(vm.IsTextEditing, tool);
                    Assert.False(vm.IsEditingNewText, tool);
                    Assert.Equal(existing.Id, vm.EditingText!.Id);
                    Assert.Equal(TextLayout.IsField(existing), TextLayout.IsField(vm.EditingText));
                    vm.CancelTextEdit();
                    vm.SelectAnnotation(null);
                }
            }
            Assert.Equal(2, vm.Document.Annotations.Count);
        });
    }

    // ---------- Getrennte Schriftgrößen ----------

    [Fact]
    public void FontSizes_RememberedPerTool_TextModeDecidesWhenTargeted() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            vm.SetFontSize(32);
            Assert.Equal(32, vm.Options.FontSize);
            Assert.Equal(24, vm.Options.TextBoxFontSize);
            Assert.True(vm.Options.TextBoxAutoFontSize);

            Assert.True(vm.SelectToolByKey(TextBoxTool.ToolKey));
            Assert.Equal(Strings.FontSizeAuto, vm.CurrentFontSizeText);
            vm.SetFontSize(18);
            Assert.Equal((18.0, false), (vm.Options.TextBoxFontSize, vm.Options.TextBoxAutoFontSize));
            Assert.Equal(32, vm.Options.FontSize);
            Assert.Equal("18", vm.CurrentFontSizeValueText);
            vm.SetAutoFontSize();
            Assert.True(vm.Options.TextBoxAutoFontSize);

            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            Assert.Equal(Strings.Format(Strings.OptionValuePixels, "32"), vm.CurrentFontSizeText);
            Assert.Equal("32", vm.CurrentFontSizeValueText);

            // ausgewählter Text: sein Modus entscheidet (Auto-Eintrag, gemerkter Wert)
            TextAnnotation free = new TextAnnotation { X = 20, Y = 20, Text = "Frei", FontSize = 40 };
            TextAnnotation box = new TextAnnotation { X = 200, Y = 150, Text = "Feld", Width = 150, Height = 80, AutoFontSize = true };
            vm.Document.Annotations.Add(free);
            vm.Document.Annotations.Add(box);
            vm.SelectTool(vm.ObjectSelectTool);
            vm.SelectAnnotation(free);
            Assert.DoesNotContain(vm.FontSizeChoices, c => c.Kind == OptionKind.AutoFontSize);
            vm.SetFontSize(48);
            Assert.Equal(48, vm.Options.FontSize);
            Assert.Equal(18, vm.Options.TextBoxFontSize);
            vm.SelectAnnotation(box);
            Assert.Equal(OptionKind.AutoFontSize, vm.FontSizeChoices[0].Kind);
            Assert.True(vm.IsAutoFontSizeActive);
            vm.SetFontSize(14);
            Assert.Equal((14.0, false), (vm.Options.TextBoxFontSize, vm.Options.TextBoxAutoFontSize));
            Assert.Equal(48, vm.Options.FontSize);
        });
    }

    [Fact]
    public void FontSizes_SettingsRoundTrip_AndOldSettingsCompatible() {
        using (TempFolder temp = new TempFolder()) {
            string path = Path.Combine(temp.Path, "settings.json");
            // Einstellungen bis 0.16: eine Schriftgröße und „Auto“ für Felder (hier aus)
            File.WriteAllText(path, "{ \"defaultFontSize\": 30, \"defaultTextAutoFontSize\": false }");
            SettingsService service = new SettingsService(path);
            service.Load();
            AppSettings settings = service.Settings;
            Assert.Equal(30, settings.DefaultFontSize);
            Assert.Equal(24, settings.DefaultTextBoxFontSize);
            Assert.True(settings.DefaultTextBoxAutoFontSize);
            Assert.Null(settings.DefaultTextAutoFontSize);
            ToolOptions options = ToolOptions.FromSettings(settings);
            Assert.Equal((30.0, 24.0, true), (options.FontSize, options.TextBoxFontSize, options.TextBoxAutoFontSize));

            options.FontSize = 36;
            options.TextBoxFontSize = 20;
            options.TextBoxAutoFontSize = false;
            Assert.True(options.ApplyTo(settings));
            Assert.False(options.ApplyTo(settings));
            service.Save();
            string json = File.ReadAllText(path);
            Assert.DoesNotContain("defaultTextAutoFontSize", json);
            Assert.Contains("\"defaultTextBoxFontSize\": 20", json);
            Assert.Contains("\"defaultTextBoxAutoFontSize\": false", json);

            SettingsService reloaded = new SettingsService(path);
            reloaded.Load();
            ToolOptions next = ToolOptions.FromSettings(reloaded.Settings);
            Assert.Equal((36.0, 20.0, false), (next.FontSize, next.TextBoxFontSize, next.TextBoxAutoFontSize));
        }
        // ungültige Größe → Standard
        AppSettings invalid = new AppSettings { DefaultTextBoxFontSize = 1000 };
        invalid.Normalize();
        Assert.Equal(24, invalid.DefaultTextBoxFontSize);
    }

    // ---------- Moduswechsel ----------

    [Fact]
    public void ToggleMode_Button_DisabledWithoutText_IconAndToolTipShowTarget() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.False(vm.ShowTextModeOption);
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            Assert.True(vm.ShowTextModeOption);
            Assert.False(vm.CanToggleTextMode);
            Assert.False(vm.ToggleTextModeCommand.CanExecute(null));
            Assert.Equal(Strings.OptionTextModeNone, vm.TextModeToolTip);
            Assert.False(vm.ToggleTextMode());
            Assert.True(vm.TextModeSwitchesToField);
            Assert.True(vm.SelectToolByKey(TextBoxTool.ToolKey));
            Assert.True(vm.ShowTextModeOption);
            Assert.False(vm.TextModeSwitchesToField);

            // Feld anlegen (danach ausgewählt): Knopf wirksam, zeigt den Weg zum freien Text
            drag(vm, "", 20, 20, 220, 100);
            vm.UpdateEditingText("Hallo");
            vm.CommitTextEdit();
            Assert.True(vm.CanToggleTextMode);
            Assert.True(vm.ToggleTextModeCommand.CanExecute(null));
            Assert.False(vm.TextModeSwitchesToField);
            Assert.Equal(Strings.OptionTextModeToFree, vm.TextModeToolTip);
            Assert.True(vm.ToggleTextMode());
            Assert.Equal(Strings.OptionTextModeToBox, vm.TextModeToolTip);
            Assert.True(vm.TextModeSwitchesToField);
            // das Werkzeug bleibt
            Assert.IsType<TextBoxTool>(vm.ActiveTool);
        });
    }

    [Fact]
    public void ToggleMode_FieldToFree_KeepsLook_OneUndoStep() {
        Sta.Run(() => {
            foreach(string alignment in new[] { TextAlignments.TopLeft, TextAlignments.MiddleCenter, TextAlignments.BottomRight }) {
                foreach(bool auto in new[] { true, false }) {
                    EditorViewModel vm = create();
                    TextAnnotation field = new TextAnnotation { X = 20, Y = 30, Text = "Hallo Welt, zwei Zeilen", Width = 160, Height = 90, AutoFontSize = auto, FontSize = 20, Alignment = alignment };
                    vm.Document.Annotations.Add(field);
                    TextArrangement before = arrange(field);
                    vm.SelectTool(vm.ObjectSelectTool);
                    vm.SelectAnnotation(field);
                    int steps = vm.UndoStack.UndoCount;
                    Assert.True(vm.ToggleTextMode());
                    Assert.Equal(steps + 1, vm.UndoStack.UndoCount);
                    TextAnnotation free = Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>());
                    Assert.False(TextLayout.IsField(free));
                    Assert.Null(free.Height);
                    Assert.False(free.AutoFontSize);
                    Assert.Equal(before.FontSize, free.FontSize);
                    TextArrangement after = arrange(free);
                    string state = $"{alignment}/{auto}";
                    // gleiche Umbruchbreite, gleiche Zeilen, erste Zeile an derselben Stelle (auf ganze Pixel gerundet)
                    Assert.Equal(before.Text.MaxTextWidth, after.Text.MaxTextWidth);
                    Assert.Equal(before.Text.Height, after.Text.Height, 3);
                    Assert.Equal(before.Origin.X, after.Origin.X, 3);
                    Assert.InRange(after.Origin.Y - before.Origin.Y, -0.5, 0.5);
                    Assert.Equal(before.Bounds.Width, after.Bounds.Width);
                    Assert.True(after.Text.TextAlignment == before.Text.TextAlignment, state);
                    vm.Undo();
                    TextAnnotation restored = Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>());
                    Assert.Equal(field.ToJson(), restored.ToJson());
                }
            }
        });
    }

    [Fact]
    public void ToggleMode_FreeToField_KeepsLook_AutoKeepsSize() {
        Sta.Run(() => {
            string[] texts = { "Hallo", "Hallo Welt\nzweite, längere Zeile", "i", "WWWWWWWWWW" };
            int autoKept = 0;
            int total = 0;
            foreach(string content in texts) {
                foreach(double fontSize in new double[] { 12, 20, 24, 37.5, 64 }) {
                    foreach(int? wrap in new int?[] { null, 120 }) {
                        TextAnnotation free = new TextAnnotation { X = 15, Y = 25, Text = content, FontSize = fontSize, Width = wrap };
                        TextArrangement before = arrange(free);
                        TextAnnotation field = (TextAnnotation)free.Clone();
                        TextModeSwitch.ToField(field);
                        total++;
                        string state =$"„{content}“ {fontSize} px, Umbruch {wrap}";
                        Assert.True(TextLayout.IsField(field), state);
                        Assert.Equal(fontSize, field.FontSize);
                        TextArrangement after = arrange(field);
                        if(!field.AutoFontSize) {
                            // nur wenn ein Wort breiter ist als die Umbruchbreite: feste Größe statt sichtbar kleinerer Auto-Größe
                            Assert.True(wrap.HasValue, state);
                            Assert.True(before.Text.MinWidth > wrap!.Value, state);
                            Assert.Equal(fontSize, after.FontSize);
                            Assert.Equal(before.Bounds, after.Bounds);
                            Assert.Equal(before.Text.Height, after.Text.Height, 3);
                            autoKept++;
                            continue;
                        }
                        // „Auto“ rechnet höchstens um das Raster der automatischen Größe abweichend, nie kleiner
                        Assert.InRange(after.FontSize, fontSize, fontSize + 2 * TextLayout.AutoFontSizeStep);
                        // Feld = gemessene Maße (höchstens wenige Pixel größer)
                        Assert.InRange(after.Bounds.Width - before.Bounds.Width, 0, 4);
                        Assert.InRange(after.Bounds.Height - before.Bounds.Height, 0, 4);
                        Assert.InRange(after.Origin.X - before.Origin.X, -1, 1);
                        Assert.InRange(after.Origin.Y - before.Origin.Y, -1.5, 1.5);
                        // zurück: wieder freier Text mit (fast) derselben Größe
                        TextModeSwitch.ToFree(field);
                        Assert.False(TextLayout.IsField(field), state);
                        Assert.InRange(field.FontSize, fontSize, fontSize + 2 * TextLayout.AutoFontSizeStep);
                    }
                }
            }
            // die Ausnahme ist selten: in der großen Mehrzahl rechnet das neue Feld mit „Auto“
            Assert.True(autoKept * 4 < total, $"{autoKept} von {total} ohne Auto");
            // leerer Text: eine Zeile, dreimal so breit wie hoch
            TextAnnotation empty = new TextAnnotation { X = 5, Y = 5, Text = "", FontSize = 24 };
            TextModeSwitch.ToField(empty);
            Assert.True(TextLayout.IsField(empty));
            Assert.True(empty.Width >= 3 * empty.Height!.Value - 1);
            Assert.True(empty.Height >= TextToolBase.MinFieldSize);
        });
    }

    [Fact]
    public void ToggleMode_DuringEditing_EditorFollows_CommitIsOneStep() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            int events = 0;
            vm.TextEditChanged += (s, e) => events++;
            click(vm, TextTool.ToolKey, 50, 50);
            vm.UpdateEditingText("Hallo Welt");
            Assert.Null(vm.GetSelectionVisual());
            Assert.True(vm.CanToggleTextMode);
            int before = events;
            Assert.True(vm.ToggleTextMode());
            Assert.True(events > before);
            Assert.True(vm.IsTextEditing);
            Assert.True(TextLayout.IsField(vm.EditingText!));
            // festes Feld in Bearbeitung: Rahmen und Anfasser zum Größe-Ändern, Auto im Menü
            Assert.NotNull(vm.GetSelectionVisual());
            Assert.Equal(OptionKind.AutoFontSize, vm.FontSizeChoices[0].Kind);
            Assert.True(vm.IsAutoFontSizeActive);
            Assert.IsType<TextTool>(vm.ActiveTool);
            Assert.Equal(0, vm.UndoStack.UndoCount);

            // wieder zurück und übernehmen: ein Schritt (Einfügen)
            Assert.True(vm.ToggleTextMode());
            Assert.False(TextLayout.IsField(vm.EditingText!));
            Assert.True(vm.ToggleTextMode());
            vm.CommitTextEdit();
            Assert.Equal(1, vm.UndoStack.UndoCount);
            TextAnnotation committed = Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>());
            Assert.True(TextLayout.IsField(committed));

            // vorhandenen Text bearbeiten und umwandeln: ein Änderungsschritt beim Übernehmen
            click(vm, "", committed.X + 5, committed.Y + 5);
            Assert.False(vm.IsEditingNewText);
            Assert.True(vm.ToggleTextMode());
            vm.CommitTextEdit();
            Assert.Equal(2, vm.UndoStack.UndoCount);
            Assert.False(TextLayout.IsField(Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>())));
            vm.Undo();
            Assert.True(TextLayout.IsField(Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>())));
        });
    }

    [Fact]
    public void BothModes_StillSerializedAsTextType() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            click(vm, TextTool.ToolKey, 20, 20);
            vm.UpdateEditingText("frei");
            vm.CommitTextEdit();
            click(vm, TextBoxTool.ToolKey, 100, 150);
            vm.UpdateEditingText("Feld");
            vm.CommitTextEdit();
            string json = CaptureDocumentSerializer.Serialize(vm.Document);
            CaptureDocument loaded = CaptureDocumentSerializer.Deserialize(json);
            Assert.Equal(2, loaded.Annotations.OfType<TextAnnotation>().Count());
            Assert.All(loaded.Annotations, a => Assert.Equal(AnnotationTypes.Text, a.Type));
            Assert.Equal(1, loaded.Annotations.OfType<TextAnnotation>().Count(TextLayout.IsField));
        });
    }
}
