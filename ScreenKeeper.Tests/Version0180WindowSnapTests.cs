using System.Windows.Input;
using ScreenKeeper.Models;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.18.0: Werkzeug „Bereich“ rastet per Klick auf das Fenster unter der Maus ein; Ziehen wählt weiter frei.
/// </summary>
public class Version0180WindowSnapTests {
    private static readonly PixelRect image = new PixelRect(0, 0, 400, 200);
    private static readonly PixelRect front = new PixelRect(50, 40, 100, 80);
    private static readonly PixelRect back = new PixelRect(20, 20, 160, 150);

    private static WindowInfo window(PixelRect bounds, int z, string className = "App") {
        return new WindowInfo { Title = "Fenster", Process = "app", ClassName = className, Bounds = bounds, Z = z };
    }

    /// <summary>Zwei Monitore nebeneinander (je 200 × 200), links zwei Fenster übereinander, dahinter der Desktop.</summary>
    private static CaptureDocument createDocument() {
        return new CaptureDocument {
            VirtualScreen = image,
            Monitors = new List<MonitorInfo> {
                new MonitorInfo { Bounds = new PixelRect(0, 0, 200, 200), Primary = true },
                new MonitorInfo { Bounds = new PixelRect(200, 0, 200, 200) }
            },
            // absichtlich nicht nach Z sortiert
            Windows = new List<WindowInfo> { window(image, 2, "Progman"), window(back, 1), window(front, 0) }
        };
    }

    private static EditorViewModel create(CaptureDocument? document = null) {
        return new EditorViewModel(document ?? createDocument(), TestImages.CreatePattern(400, 200), new TestEditorHost(), new AppSettings());
    }

    private static PointerInput at(int x, int y) {
        return PointerInput.AtPixel(new PixelPoint(x, y), ModifierKeys.None);
    }

    private static void drag(EditorViewModel vm, int x1, int y1, int x2, int y2) {
        vm.PointerMove(at(x1, y1));
        vm.PointerDown(at(x1, y1) with { ClickCount = 1 });
        vm.PointerMove(at(x2, y2));
        vm.PointerUp(at(x2, y2));
    }

    private static void click(EditorViewModel vm, int x, int y) {
        drag(vm, x, y, x, y);
    }

    // ---------- Fenstersuche ----------

    [Fact]
    public void FindRegion_TakesTopmostWindow() {
        CaptureDocument document = createDocument();
        Assert.Equal(front, WindowSnapping.FindRegion(document, new PixelPoint(60, 50), image));
        Assert.Equal(back, WindowSnapping.FindRegion(document, new PixelPoint(25, 25), image));
        // rechte/untere Kante ist exklusiv
        Assert.Equal(front, WindowSnapping.FindRegion(document, new PixelPoint(149, 119), image));
        Assert.Equal(back, WindowSnapping.FindRegion(document, new PixelPoint(150, 119), image));
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void FindRegion_Desktop_IsTheMonitor(string className) {
        CaptureDocument document = createDocument();
        document.Windows[0].ClassName = className;
        Assert.Equal(new PixelRect(0, 0, 200, 200), WindowSnapping.FindRegion(document, new PixelPoint(5, 5), image));
        Assert.Equal(new PixelRect(200, 0, 200, 200), WindowSnapping.FindRegion(document, new PixelPoint(300, 50), image));
        // auch ganz ohne Desktop-Fenster in den Daten
        document.Windows.RemoveAt(0);
        Assert.Equal(new PixelRect(200, 0, 200, 200), WindowSnapping.FindRegion(document, new PixelPoint(300, 50), image));
    }

    [Fact]
    public void FindRegion_Taskbar_IsAWindow() {
        CaptureDocument document = createDocument();
        PixelRect taskbar = new PixelRect(0, 180, 200, 20);
        document.Windows.Add(window(taskbar, -1, "Shell_TrayWnd"));
        Assert.Equal(taskbar, WindowSnapping.FindRegion(document, new PixelPoint(100, 190), image));
    }

    [Fact]
    public void FindRegion_ClipsToImage_AndSkipsSlivers() {
        CaptureDocument document = createDocument();
        document.Windows = new List<WindowInfo> {
            window(new PixelRect(100, 0, 8, 200), 0),
            window(new PixelRect(-30, -10, 180, 120), 1)
        };
        Assert.Equal(new PixelRect(0, 0, 150, 110), WindowSnapping.FindRegion(document, new PixelPoint(104, 50), image));
    }

    [Fact]
    public void FindRegion_WithoutDataOrOutsideImage_IsNull() {
        CaptureDocument document = createDocument();
        Assert.Null(WindowSnapping.FindRegion(document, new PixelPoint(-1, 50), image));
        Assert.Null(WindowSnapping.FindRegion(document, new PixelPoint(400, 50), image));
        document.Windows.Clear();
        Assert.Null(WindowSnapping.FindRegion(document, new PixelPoint(60, 50), image));
    }

    // ---------- Klick oder Ziehen ----------

    [Fact]
    public void Click_TakesHighlightedWindow_AsOneUndoStep() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.PointerMove(at(60, 50));
            Assert.Equal(front, vm.WindowTarget);
            click(vm, 60, 50);
            Assert.Equal(front, vm.Selection);
            Assert.Null(vm.WindowTarget);
            Assert.False(vm.IsGestureActive);
            Assert.Equal(1, vm.UndoStack.UndoCount);

            vm.Undo();
            Assert.Null(vm.Selection);
            Assert.Equal(front, vm.WindowTarget);
        });
    }

    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(1, 4, false)]
    // verkleinerte Ansicht: 7 Bildpixel sind 3,5 Gerätepixel
    [InlineData(0.5, 7, true)]
    [InlineData(0.5, 8, false)]
    public void SmallMovement_IsStillAClick(double scale, int distance, bool isClick) {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.DevicePixelsPerImagePixel = scale;
            drag(vm, 60, 50, 60 + distance, 51);
            Assert.Equal(isClick ? front : new PixelRect(60, 50, distance + 1, 2), vm.Selection);
        });
    }

    [Fact]
    public void Drag_StaysFree_AndHidesHighlight() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.PointerMove(at(60, 50));
            vm.PointerDown(at(60, 50));
            Assert.Equal(front, vm.WindowTarget);
            vm.PointerMove(at(100, 90));
            Assert.Null(vm.WindowTarget);
            // zurück in die Nähe des Startpunkts: bleibt ein Ziehen
            vm.PointerMove(at(61, 51));
            vm.PointerUp(at(61, 51));
            Assert.Equal(new PixelRect(60, 50, 2, 2), vm.Selection);
        });
    }

    [Fact]
    public void Drag_WithoutMoveEvent_IsADrag() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.PointerDown(at(60, 50));
            vm.PointerUp(at(100, 90));
            Assert.Equal(new PixelRect(60, 50, 41, 41), vm.Selection);
        });
    }

    [Fact]
    public void Click_WithExistingSelection_DoesNotReplaceIt() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            PixelRect selection = new PixelRect(250, 50, 60, 60);
            vm.SetSelection(selection);
            vm.PointerMove(at(60, 50));
            Assert.Null(vm.WindowTarget);
            click(vm, 60, 50);
            Assert.Equal(selection, vm.Selection);
        });
    }

    [Fact]
    public void Cancel_WhilePressed_TakesNothing() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.PointerDown(at(60, 50));
            Assert.Equal(EscapeResult.Cancelled, vm.Escape());
            vm.PointerUp(at(60, 50));
            Assert.Null(vm.Selection);
            Assert.Equal(0, vm.UndoStack.UndoCount);
        });
    }

    [Fact]
    public void OtherTool_OrKeyboardSelection_HasNoTarget() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            vm.PointerMove(at(60, 50));
            vm.KeyboardMark();
            Assert.Null(vm.WindowTarget);
            vm.CancelGesture();
            Assert.Equal(front, vm.WindowTarget);
            Assert.True(vm.SelectToolByKey(RectangleTool.ToolKey));
            Assert.Null(vm.WindowTarget);
        });
    }

    // ---------- Objekte ----------

    [Fact]
    public void Click_OnDrawnObject_SelectsIt_ThenDeselects() {
        Sta.Run(() => {
            CaptureDocument document = createDocument();
            document.Annotations.Add(new HighlightAnnotation { Rect = new PixelRect(60, 50, 40, 20) });
            EditorViewModel vm = create(document);
            vm.PointerMove(at(70, 60));
            Assert.Null(vm.WindowTarget);
            click(vm, 70, 60);
            Assert.True(vm.HasSelectedAnnotation);
            Assert.Null(vm.Selection);

            // mit ausgewähltem Objekt hebt der erste Klick daneben nur die Auswahl auf, der nächste nimmt das Fenster
            vm.PointerMove(at(130, 110));
            Assert.Null(vm.WindowTarget);
            click(vm, 130, 110);
            Assert.False(vm.HasSelectedAnnotation);
            Assert.Null(vm.Selection);
            click(vm, 130, 110);
            Assert.Equal(front, vm.Selection);
        });
    }

    [Fact]
    public void CapturedCursor_ClickTakesWindow_DragMovesCursor() {
        Sta.Run(() => {
            CaptureDocument document = createDocument();
            document.Annotations.Add(new CursorAnnotation { X = 60, Y = 50, Kind = CursorKinds.Arrow });
            EditorViewModel vm = create(document);
            // wie direkt nach der Aufnahme: die Maus steht genau auf dem aufgenommenen Zeiger
            vm.PointerMove(at(62, 54));
            Assert.IsType<CursorAnnotation>(vm.HitTestAnnotation(at(62, 54)));
            Assert.Equal(front, vm.WindowTarget);
            click(vm, 62, 54);
            Assert.Equal(front, vm.Selection);
            Assert.False(vm.HasSelectedAnnotation);
            vm.Undo();

            drag(vm, 62, 54, 82, 64);
            Assert.Null(vm.Selection);
            CursorAnnotation moved = Assert.IsType<CursorAnnotation>(Assert.Single(vm.Document.Annotations));
            Assert.Equal((80, 60), (moved.X, moved.Y));
            Assert.Equal(1, vm.UndoStack.UndoCount);
        });
    }
}
