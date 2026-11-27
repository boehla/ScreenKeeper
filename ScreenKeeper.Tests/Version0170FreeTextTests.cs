using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenKeeper.Models;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.17.0, freier Text („Fixe Schriftgröße“): ein Wort breiter als die Umbruchbreite wird wie in der Inline-TextBox
/// innerhalb des Worts umbrochen statt gekürzt (bis dahin kürzte <see cref="FormattedText"/> es mit „…“), und freier Text
/// hat keine Größen-Anfasser mehr – weder ausgewählt noch in Bearbeitung.
/// </summary>
public class Version0170FreeTextTests {
    // genau das beobachtete Objekt (kein height: freier Text mit Umbruchbreite 81)
    private const string observedJson = """{ "formatVersion": 1, "annotations": [ {"type":"text","x":740,"y":248,"text":"testasdfaasfsdfsdf","fontSize":37,"width":81,"autoFontSize":false,"alignment":"topLeft"} ] }""";

    // wie EditorWindow.TextEditing.cs (Rahmen 1 + Textansicht 2 DIP)
    private const double textBoxInsetX = 3;

    private static TextAnnotation observed() {
        CaptureDocument document = CaptureDocumentSerializer.Deserialize(observedJson);
        TextAnnotation text = Assert.IsType<TextAnnotation>(Assert.Single(document.Annotations));
        Assert.False(TextLayout.IsField(text));
        Assert.Equal(81, text.Width);
        return text;
    }

    private static TextArrangement arrange(TextAnnotation text) {
        return TextLayout.Arrange(text, Brushes.Black);
    }

    /// <summary>Zeilen des gezeichneten Texts: jedes Zeichen nach der Lage seines Markierungsrechtecks gruppiert.</summary>
    private static List<string> drawnLines(TextArrangement layout, string text) {
        List<(double Top, char Character)> characters = new List<(double Top, char Character)>();
        for(int i = 0; i < text.Length; i++) {
            Geometry? highlight = layout.Text.BuildHighlightGeometry(new Point(0, 0), i, 1);
            Assert.NotNull(highlight);
            characters.Add((Math.Round(highlight!.Bounds.Top, 1), text[i]));
        }
        return characters.GroupBy(c => c.Top).OrderBy(g => g.Key).Select(g => new string(g.Select(c => c.Character).ToArray())).ToList();
    }

    /// <summary>Zeilen der Inline-TextBox, eingestellt wie in <c>EditorWindow.updateTextEditorLayout</c> (freier Text).</summary>
    private static List<string> textBoxLines(TextAnnotation text, double zoom) {
        TextArrangement layout = arrange(text);
        double padding = layout.Padding * zoom;
        TextBox box = new TextBox {
            Text = text.Text,
            FontFamily = TextLayout.GetFontFamily(text.FontFamily),
            FontWeight = text.Bold ? FontWeights.Bold : FontWeights.Normal,
            FontSize = Math.Max(1, layout.FontSize * zoom),
            TextWrapping = text.Width.HasValue ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextAlignment = TextLayout.GetTextAlignment(text),
            AcceptsReturn = true,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(padding),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Width = text.Width!.Value * zoom + 2 * padding + 2 * textBoxInsetX
        };
        // die TextBox ordnet ihre Zeilen erst in einem sichtbaren Fenster an (weit außerhalb des Bildschirms)
        Window window = new Window {
            Content = box,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Left = -30000,
            Top = -30000
        };
        try {
            window.Show();
            box.UpdateLayout();
            Assert.True(box.LineCount > 0);
            List<string> lines = new List<string>();
            for(int i = 0; i < box.LineCount; i++) lines.Add(box.GetLineText(i));
            return lines;
        } finally {
            window.Close();
        }
    }

    private static EditorViewModel create(TextAnnotation text) {
        CaptureDocument document = new CaptureDocument {
            VirtualScreen = new PixelRect(0, 0, 1000, 600),
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = new PixelRect(0, 0, 1000, 600), Primary = true } },
            Annotations = new List<Annotation> { text }
        };
        return new EditorViewModel(document, TestImages.CreatePattern(1000, 600), new TestEditorHost(), new AppSettings());
    }

    private static PointerInput at(double x, double y, int clicks = 0) {
        return PointerInput.AtPixel(new PixelPoint((int)Math.Floor(x), (int)Math.Floor(y)), ModifierKeys.None) with { ClickCount = clicks };
    }

    private static void drag(EditorViewModel vm, int x1, int y1, int x2, int y2) {
        vm.PointerDown(at(x1, y1, 1));
        for(int i = 1; i <= 10; i++) vm.PointerMove(at(x1 + (x2 - x1) * i / 10, y1 + (y2 - y1) * i / 10));
        vm.PointerUp(at(x2, y2));
    }

    private static bool isResizeCursor(EditorCursor cursor) {
        return cursor == EditorCursor.SizeNS || cursor == EditorCursor.SizeWE || cursor == EditorCursor.SizeNWSE || cursor == EditorCursor.SizeNESW;
    }

    /// <summary>Punkte auf dem Rand des Textfelds, wo ein festes Feld seine Anfasser hat.</summary>
    private static IEnumerable<Point> edgePoints(Rect bounds) {
        double centerX = bounds.X + bounds.Width / 2;
        double centerY = bounds.Y + bounds.Height / 2;
        yield return new Point(bounds.Left, bounds.Top);
        yield return new Point(centerX, bounds.Top);
        yield return new Point(bounds.Right, bounds.Top);
        yield return new Point(bounds.Right, centerY);
        yield return new Point(bounds.Right, bounds.Bottom);
        yield return new Point(centerX, bounds.Bottom);
        yield return new Point(bounds.Left, bounds.Bottom);
        yield return new Point(bounds.Left, centerY);
    }

    // ---------- Fehler 1: Anzeige = Bearbeitung, nichts abgeschnitten ----------

    [Fact]
    public void ObservedText_WordWiderThanWrapWidth_IsWrappedNotTrimmed() {
        Sta.Run(() => {
            TextAnnotation text = observed();
            TextArrangement layout = arrange(text);
            Assert.Equal(TextTrimming.None, layout.Text.Trimming);
            Assert.Equal(81, layout.Text.MaxTextWidth);
            // das Wort ist viel breiter als die Umbruchbreite …
            Assert.True(layout.Text.MinWidth > 3 * 81);
            // … und steht ganz da, auf mehrere Zeilen verteilt, ohne „…“
            List<string> lines = drawnLines(layout, text.Text);
            Assert.True(lines.Count >= 3, string.Join("|", lines));
            Assert.Equal(text.Text, string.Concat(lines));
            double lineHeight = TextLayout.GetFontFamily(text.FontFamily).LineSpacing * layout.FontSize;
            Assert.Equal(lines.Count * lineHeight, layout.Text.Height, 1);
            // die Box wächst in der Höhe mit, die Breite bleibt Umbruchbreite plus Innenabstand
            Assert.Equal(Math.Ceiling(81 + 2 * layout.Padding), layout.Bounds.Width);
            Assert.Equal(Math.Ceiling(layout.Text.Height + 2 * layout.Padding), layout.Bounds.Height);
            Assert.True(layout.Text.Width <= 81 + 0.01);
            // gezeichnete Glyphen liegen ganz in der Box (Hintergrund, Auswahlrahmen, Treffertest)
            Rect ink = layout.Text.BuildGeometry(layout.Origin).Bounds;
            Assert.True(layout.Bounds.Contains(ink), $"{ink} in {layout.Bounds}");
            Assert.Equal(layout.Bounds, TextLayout.GetBounds(text));
        });
    }

    [Fact]
    public void ObservedText_DrawnLinesEqualInlineTextBoxLines_AtSeveralZooms() {
        Sta.Run(() => {
            TextAnnotation text = observed();
            List<string> drawn = drawnLines(arrange(text), text.Text);
            foreach(double zoom in new[] { 1.0, 0.5, 2.0 }) {
                List<string> edited = textBoxLines(text, zoom);
                Assert.True(drawn.SequenceEqual(edited), $"Zoom {zoom}: gezeichnet {string.Join("|", drawn)}, bearbeitet {string.Join("|", edited)}");
            }
            // dasselbe für gewöhnlichen Text mit Wortumbruch und gemischt (langes Wort zwischen kurzen)
            foreach(string content in new[] { "Hallo Welt, das ist ein Satz", "ab Donaudampfschifffahrt cd" }) {
                TextAnnotation other = (TextAnnotation)text.Clone();
                other.Text = content;
                other.FontSize = 24;
                other.Width = 120;
                List<string> otherDrawn = drawnLines(arrange(other), content);
                List<string> otherEdited = textBoxLines(other, 1);
                Assert.True(otherDrawn.SequenceEqual(otherEdited), $"„{content}“: gezeichnet {string.Join("|", otherDrawn)}, bearbeitet {string.Join("|", otherEdited)}");
            }
        });
    }

    [Fact]
    public void ObservedText_RenderAndExport_ShowWholeText() {
        Sta.Run(() => {
            TextAnnotation text = observed();
            text.Background = "#FFFFFFFF";
            TextArrangement layout = arrange(text);
            BitmapSource original = TestImages.CreatePattern(1000, 600);
            CaptureDocument document = new CaptureDocument { Annotations = new List<Annotation> { text } };
            // eine Zeichnung für Anzeige und Export: Hintergrund = Textfeld, Text auf mehreren Zeilen darin
            Rect drawing = new RenderService().BuildAnnotationDrawing(document, original).Bounds;
            Assert.Equal(layout.Bounds, drawing);
            TextAnnotation withoutBackground = (TextAnnotation)text.Clone();
            withoutBackground.Background = null;
            CaptureDocument plain = new CaptureDocument { Annotations = new List<Annotation> { withoutBackground } };
            Rect ink = new RenderService().BuildAnnotationDrawing(plain, original).Bounds;
            Assert.True(layout.Bounds.Contains(ink), $"{ink} in {layout.Bounds}");
            double lineHeight = TextLayout.GetFontFamily(text.FontFamily).LineSpacing * layout.FontSize;
            Assert.True(ink.Height > 2 * lineHeight, $"{ink.Height} bei Zeilenhöhe {lineHeight}");
        });
    }

    [Fact]
    public void Field_ManualFontSize_StillClipsAtFieldEdge() {
        Sta.Run(() => {
            TextAnnotation field = observed();
            field.Height = 50;
            Assert.True(TextLayout.IsField(field));
            TextArrangement layout = arrange(field);
            // gleicher Umbruch innerhalb des Worts wie in der TextBox, aber das Feld bleibt 81 × 50 und schneidet ab
            Assert.Equal(TextTrimming.None, layout.Text.Trimming);
            Assert.True(layout.Text.Height > field.Height);
            Assert.Equal(new Rect(740, 248, 81, 50), layout.Bounds);
            CaptureDocument document = new CaptureDocument { Annotations = new List<Annotation> { field } };
            Rect drawing = new RenderService().BuildAnnotationDrawing(document, TestImages.CreatePattern(1000, 600)).Bounds;
            Assert.True(layout.Bounds.Contains(drawing), $"{drawing} in {layout.Bounds}");
        });
    }

    [Fact]
    public void ObservedText_ModeSwitch_StaysNeutral() {
        Sta.Run(() => {
            TextAnnotation free = observed();
            TextArrangement before = arrange(free);
            List<string> beforeLines = drawnLines(before, free.Text);
            TextAnnotation field = (TextAnnotation)free.Clone();
            TextModeSwitch.ToField(field);
            Assert.True(TextLayout.IsField(field));
            // „Auto“ trennt nie Wörter: die feste Größe bleibt, das Feld zeigt dieselben Zeilen an derselben Stelle
            Assert.False(field.AutoFontSize);
            TextArrangement asField = arrange(field);
            Assert.Equal(before.FontSize, asField.FontSize);
            Assert.Equal(before.Bounds, asField.Bounds);
            Assert.Equal(before.Origin, asField.Origin);
            Assert.Equal(before.Text.Height, asField.Text.Height, 3);
            Assert.Equal(beforeLines, drawnLines(asField, field.Text));
            // nichts abgeschnitten: der Text passt ganz ins Feld
            Assert.True(asField.Text.Height + 2 * asField.Padding <= asField.Bounds.Height + 0.01);
            // und zurück
            TextModeSwitch.ToFree(field);
            Assert.False(TextLayout.IsField(field));
            Assert.Equal(free.ToJson(), field.ToJson());
        });
    }

    // ---------- Fehler 2: freier Text hat keine Größen-Anfasser ----------

    [Fact]
    public void FreeText_Selected_FrameWithoutHandles_NoResizeCursor_DragOnlyMoves() {
        Sta.Run(() => {
            foreach(int? wrap in new int?[] { 81, null }) {
                TextAnnotation text = observed();
                text.Width = wrap;
                EditorViewModel vm = create(text);
                vm.SelectTool(vm.ObjectSelectTool);
                vm.SelectAnnotation(text);
                Rect bounds = TextLayout.GetBounds(text);
                ObjectSelectionVisual visual = vm.GetSelectionVisual()!;
                Assert.NotNull(visual);
                Assert.True(visual.ShowFrame);
                Assert.Equal(bounds, visual.Bounds);
                Assert.Empty(visual.Handles);
                foreach(Point point in edgePoints(bounds)) {
                    Assert.False(isResizeCursor(vm.GetCursor(at(point.X, point.Y))), $"{point}");
                    Assert.False(isResizeCursor(vm.GetCursor(at(point.X - 1, point.Y - 1))), $"{point}");
                }
                // Ziehen an der Ecke rechts unten (bis 0.16: Schrift skalieren) verschiebt nur
                int x = (int)bounds.Right - 1;
                int y = (int)bounds.Bottom - 1;
                drag(vm, x, y, x + 30, y + 20);
                TextAnnotation moved = Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>());
                Assert.Equal((770, 268), (moved.X, moved.Y));
                Assert.Equal(37, moved.FontSize);
                Assert.Equal(wrap, moved.Width);
                Assert.Null(moved.Height);
                // Ziehen am rechten Rand (bis 0.16: Umbruchbreite) verschiebt höchstens (Treffer-Toleranz), Größe bleibt
                Rect after = TextLayout.GetBounds(moved);
                drag(vm, (int)after.Right, (int)(after.Y + after.Height / 2), (int)after.Right + 40, (int)(after.Y + after.Height / 2));
                TextAnnotation dragged = Assert.Single(vm.Document.Annotations.OfType<TextAnnotation>());
                Assert.Equal((37.0, wrap, (int?)null), (dragged.FontSize, dragged.Width, dragged.Height));
                Assert.Equal(after.Size, TextLayout.GetBounds(dragged).Size);
            }
        });
    }

    [Fact]
    public void FreeText_WhileEditing_NoHandles_AfterEscSelectedWithoutHandles() {
        Sta.Run(() => {
            TextAnnotation text = observed();
            EditorViewModel vm = create(text);
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            Rect bounds = TextLayout.GetBounds(text);
            vm.PointerDown(at(bounds.X + 10, bounds.Y + 10, 1));
            vm.PointerUp(at(bounds.X + 10, bounds.Y + 10));
            Assert.True(vm.IsTextEditing);
            Assert.Equal(text.Id, vm.EditingText!.Id);
            Assert.Null(vm.GetSelectionVisual());
            foreach(Point point in edgePoints(bounds)) {
                Assert.Equal(ObjectHandle.None, vm.HitEditingTextHandle(at(point.X, point.Y)));
                Assert.False(isResizeCursor(vm.GetCursor(at(point.X, point.Y))), $"{point}");
            }
            // Esc: übernehmen und zu „Auswahl“; ausgewählt: Rahmen ja, Anfasser nein
            vm.CommitTextEditAndSelect();
            Assert.False(vm.IsTextEditing);
            vm.SelectAnnotation(Assert.Single(vm.Document.Annotations));
            Assert.Empty(vm.GetSelectionVisual()!.Handles);
            foreach(Point point in edgePoints(bounds)) Assert.False(isResizeCursor(vm.GetCursor(at(point.X, point.Y))), $"{point}");

            // neu angelegter freier Text mit Umbruchbreite (Aufziehen bleibt): nach Esc ebenfalls ohne Anfasser
            Assert.True(vm.SelectToolByKey(TextTool.ToolKey));
            drag(vm, 100, 100, 260, 100);
            Assert.True(vm.IsTextEditing);
            Assert.NotNull(vm.EditingText!.Width);
            Assert.Null(vm.EditingText.Height);
            vm.UpdateEditingText("neu");
            vm.CommitTextEditAndSelect();
            Assert.Empty(vm.GetSelectionVisual()!.Handles);
        });
    }

    [Fact]
    public void Field_KeepsAllHandles_SelectedAndWhileEditing() {
        Sta.Run(() => {
            TextAnnotation field = new TextAnnotation { X = 100, Y = 100, Text = "Hallo", Width = 200, Height = 80, AutoFontSize = true, FontSize = 20 };
            EditorViewModel vm = create(field);
            vm.SelectTool(vm.ObjectSelectTool);
            vm.SelectAnnotation(field);
            Assert.Equal(8, vm.GetSelectionVisual()!.Handles.Count);
            Assert.Equal(EditorCursor.SizeWE, vm.GetCursor(at(300, 140)));
            Assert.True(vm.SelectToolByKey(TextBoxTool.ToolKey));
            vm.PointerDown(at(150, 130, 1));
            vm.PointerUp(at(150, 130));
            Assert.True(vm.IsTextEditing);
            Assert.Equal(8, vm.GetSelectionVisual()!.Handles.Count);
            Assert.Equal(ObjectHandle.BottomRight, vm.HitEditingTextHandle(at(300, 180)));
        });
    }
}
