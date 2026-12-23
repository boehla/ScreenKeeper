using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenKeeper.Models;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.18.0: Fenster innerhalb eines Remotedesktop-Fensters aus dem Bild erkennen – und nur dort.
/// </summary>
public class Version0180RemoteWindowTests {
    private const int width = 1000;
    private const int height = 700;
    private static readonly PixelRect image = new PixelRect(0, 0, width, height);
    private static readonly IReadOnlyList<string> remoteClasses = RemoteSession.ParseWindowClasses(RemoteSession.DefaultWindowClasses);

    /// <summary>Einfache Zeichenfläche mit gemalten Fenstern (Rahmen, Titelleiste, Schließen-Kreuz, „Text“).</summary>
    private sealed class Canvas {
        public byte[] Pixels { get; } = new byte[width * height * 4];

        public Canvas(byte background = 90) {
            Fill(image, background);
        }

        public void Fill(PixelRect rect, byte gray) {
            PixelRect clipped = rect.Intersect(image);
            for(int y = clipped.Y; y < clipped.Bottom; y++) {
                for(int x = clipped.X; x < clipped.Right; x++) set(x, y, gray);
            }
        }

        public void Window(PixelRect rect, bool border = true, bool cross = true, int crossSize = 10) {
            Fill(rect, border ? (byte)160 : (byte)255);
            if(border) Fill(new PixelRect(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2), 255);
            for(int y = rect.Y + 50; y < rect.Bottom - 20; y += 20) {
                for(int x = rect.X + 20; x < rect.Right - 60; x += 9) Fill(new PixelRect(x, y, 4, 8), 40);
            }
            if(!cross) return;
            int left = rect.Right - 23 - crossSize / 2;
            int top = rect.Y + 16 - crossSize / 2;
            for(int i = 0; i < crossSize; i++) {
                set(left + i, top + i, 0);
                set(left + crossSize - 1 - i, top + i, 0);
            }
        }

        public List<PixelRect> Find(params PixelRect[] covered) {
            return ImageWindowDetector.Find(Pixels, width, height, covered);
        }

        public BitmapSource ToBitmap() {
            BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, Pixels, width * 4);
            bitmap.Freeze();
            return bitmap;
        }

        private void set(int x, int y, byte gray) {
            int at = (y * width + x) * 4;
            Pixels[at] = Pixels[at + 1] = Pixels[at + 2] = gray;
        }
    }

    private static void assertNear(PixelRect expected, PixelRect actual) {
        bool near = Math.Abs(expected.X - actual.X) <= 2 && Math.Abs(expected.Y - actual.Y) <= 2 && Math.Abs(expected.Right - actual.Right) <= 2 && Math.Abs(expected.Bottom - actual.Bottom) <= 2;
        Assert.True(near, $"erwartet {expected}, gefunden {actual}");
    }

    // ---------- Erkennung im Bild ----------

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(13)]
    [InlineData(15)]
    public void Detector_FindsSingleWindow_AtDifferentScales(int crossSize) {
        Canvas canvas = new Canvas();
        PixelRect window = new PixelRect(120, 80, 500, 400);
        canvas.Window(window, crossSize: crossSize);
        assertNear(window, Assert.Single(canvas.Find()));
    }

    [Fact]
    public void Detector_OverlappingWindows_FrontFirst() {
        Canvas canvas = new Canvas();
        PixelRect back = new PixelRect(80, 60, 600, 450);
        PixelRect front = new PixelRect(400, 250, 500, 350);
        canvas.Window(back);
        canvas.Window(front);
        List<PixelRect> found = canvas.Find();
        Assert.Equal(2, found.Count);
        assertNear(front, found[0]);
        assertNear(back, found[1]);
    }

    [Fact]
    public void Detector_MaximizedWindow_EndsAtTaskbar() {
        Canvas canvas = new Canvas();
        PixelRect maximized = new PixelRect(0, 0, width, height - 48);
        PixelRect dialog = new PixelRect(300, 200, 400, 250);
        canvas.Window(maximized, border: false);
        canvas.Window(dialog);
        canvas.Fill(new PixelRect(0, height - 48, width, 48), 30);
        List<PixelRect> found = canvas.Find();
        Assert.Equal(2, found.Count);
        assertNear(dialog, found[0]);
        assertNear(maximized, found[1]);
    }

    /// <summary>
    /// Eine Textzeile des maximierten Fensters dahinter stößt genau auf Höhe der Oberkante an das vordere Fenster (echter
    /// Fall aus einer Remotesitzung): Sie ist keine durchlaufende Linie, das vordere Fenster bleibt das vordere.
    /// </summary>
    [Fact]
    public void Detector_TextBehindWindowCorner_IsNotALine() {
        Canvas canvas = new Canvas();
        PixelRect maximized = new PixelRect(0, 0, width, height - 48);
        PixelRect front = new PixelRect(300, 200, 450, 300);
        canvas.Window(maximized, border: false);
        // dicht gesetzte „Buchstaben“ mit weicher Oberkante (zwei Zeilen), genau auf Höhe des Fensterrahmens
        for(int x = 200; x < 300; x += 4) {
            canvas.Fill(new PixelRect(x, 200, 3, 1), 150);
            canvas.Fill(new PixelRect(x, 201, 3, 8), 40);
        }
        canvas.Window(front);
        canvas.Fill(new PixelRect(0, height - 48, width, 48), 30);
        List<PixelRect> found = canvas.Find();
        Assert.Equal(2, found.Count);
        assertNear(front, found[0]);
        assertNear(maximized, found[1]);
    }

    [Fact]
    public void Detector_TakesOuterEdgeOfThinBorder() {
        Canvas canvas = new Canvas();
        PixelRect window = new PixelRect(120, 80, 500, 400);
        canvas.Window(window);
        Assert.Equal(window, Assert.Single(canvas.Find()));
    }

    [Fact]
    public void Detector_WithoutCross_OrTooSmall_FindsNothing() {
        Canvas canvas = new Canvas();
        canvas.Window(new PixelRect(120, 80, 500, 400), cross: false);
        Assert.Empty(canvas.Find());
        Assert.Empty(new Canvas().Find());
        Assert.Empty(ImageWindowDetector.Find(new byte[50 * 50 * 4], 50, 50, Array.Empty<PixelRect>()));
    }

    [Fact]
    public void Detector_IgnoresCoveredArea() {
        Canvas canvas = new Canvas();
        PixelRect remote = new PixelRect(80, 60, 600, 450);
        PixelRect local = new PixelRect(400, 250, 500, 350);
        canvas.Window(remote);
        canvas.Window(local);
        assertNear(remote, Assert.Single(canvas.Find(local)));
    }

    [Fact]
    public void Detector_CanBeCancelled() {
        Canvas canvas = new Canvas();
        canvas.Window(new PixelRect(120, 80, 500, 400));
        Assert.ThrowsAny<OperationCanceledException>(() => ImageWindowDetector.Find(canvas.Pixels, width, height, Array.Empty<PixelRect>(), new CancellationToken(true)));
    }

    // ---------- nur im Remotedesktop ----------

    private static readonly PixelRect sessionBounds = new PixelRect(50, 20, 900, 660);
    private static readonly PixelRect sessionClient = new PixelRect(51, 51, 898, 628);
    private static readonly PixelRect inner = new PixelRect(200, 150, 500, 350);

    private static CaptureDocument createDocument(string className) {
        return new CaptureDocument {
            VirtualScreen = image,
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = image, Primary = true } },
            Windows = new List<WindowInfo> {
                new WindowInfo { Title = "Sitzung", Process = "mstsc", ClassName = className, Bounds = sessionBounds, ClientBounds = sessionClient, Z = 1 },
                new WindowInfo { Title = "Program Manager", Process = "explorer", ClassName = "Progman", Bounds = image, Z = 2 }
            }
        };
    }

    private static BitmapSource createImage() {
        Canvas canvas = new Canvas(60);
        canvas.Window(sessionBounds);
        canvas.Fill(sessionClient, 110);
        canvas.Window(inner);
        return canvas.ToBitmap();
    }

    [Fact]
    public void Scanner_ReturnsImageCoordinates_OnlyForRemoteWindows() {
        BitmapSource bitmap = createImage();
        CaptureDocument remote = createDocument(RemoteSession.DefaultWindowClasses);
        Assert.True(RemoteWindowScanner.IsNeeded(remote, remoteClasses));
        RemoteWindowContent content = Assert.Single(RemoteWindowScanner.Scan(bitmap, remote, remoteClasses));
        Assert.Same(remote.Windows[0], content.Window);
        assertNear(inner, Assert.Single(content.Regions));

        CaptureDocument local = createDocument("Notepad");
        Assert.False(RemoteWindowScanner.IsNeeded(local, remoteClasses));
        Assert.Empty(RemoteWindowScanner.Scan(bitmap, local, remoteClasses));
    }

    [Fact]
    public void Click_InRemoteSession_TakesInnerWindow_OtherwiseTheSession() {
        Sta.Run(() => {
            BitmapSource bitmap = createImage();
            CaptureDocument document = createDocument(RemoteSession.DefaultWindowClasses);
            EditorViewModel vm = new EditorViewModel(document, bitmap, new TestEditorHost(), new AppSettings());
            int changes = 0;
            vm.OverlayChanged += (s, e) => changes++;
            vm.PointerMove(at(400, 300));
            // noch nicht erkannt: das ganze Remotedesktop-Fenster
            Assert.Equal(sessionBounds, vm.WindowTarget);

            changes = 0;
            vm.RemoteContents = RemoteWindowScanner.Scan(bitmap, document, remoteClasses);
            Assert.Equal(1, changes);
            PixelRect target = Assert.NotNull(vm.WindowTarget);
            assertNear(inner, target);
            vm.PointerDown(at(400, 300));
            vm.PointerUp(at(400, 300));
            Assert.Equal(target, vm.Selection);

            vm.Undo();
            // neben dem erkannten Fenster (Desktop der Gegenseite)
            vm.PointerMove(at(100, 600));
            Assert.Equal(sessionBounds, vm.WindowTarget);
        });
    }

    [Fact]
    public void LocalWindowInFront_WinsOverRemoteContent() {
        CaptureDocument document = createDocument(RemoteSession.DefaultWindowClasses);
        PixelRect local = new PixelRect(300, 200, 200, 150);
        document.Windows.Add(new WindowInfo { Title = "Editor", Process = "notepad", ClassName = "Notepad", Bounds = local, Z = 0 });
        RemoteWindowContent[] contents = { new RemoteWindowContent(document.Windows[0], new[] { inner }) };
        Assert.Equal(local, WindowSnapping.FindRegion(document, new PixelPoint(350, 250), image, contents));
        Assert.Equal(inner, WindowSnapping.FindRegion(document, new PixelPoint(250, 160), image, contents));
    }

    // ---------- TeamViewer (ab 0.18.1) ----------

    private static readonly PixelRect picture = new PixelRect(110, 90, 780, 520);

    /// <summary>TeamViewer-Fenster über dem ganzen Bild: Werkzeugleiste, dunkler Rand, mittig das Bild der Gegenseite.</summary>
    private static Canvas createTeamViewer(PixelRect remotePicture, PixelRect dialog) {
        Canvas canvas = new Canvas(25);
        canvas.Fill(new PixelRect(0, 0, width, 40), 240);
        canvas.Fill(remotePicture, 110);
        canvas.Window(new PixelRect(remotePicture.X, remotePicture.Y, remotePicture.Width, remotePicture.Height - 48), border: false);
        canvas.Window(dialog);
        canvas.Fill(new PixelRect(remotePicture.X, remotePicture.Bottom - 48, remotePicture.Width, 48), 200);
        // Griff der Seitenleiste am Fensterrand
        canvas.Fill(new PixelRect(width - 12, 300, 12, 40), 200);
        return canvas;
    }

    private static CaptureDocument createTeamViewerDocument(string process, string className) {
        CaptureDocument document = createDocument(className);
        document.Windows[0] = new WindowInfo { Title = "PC - TeamViewer", Process = process, ClassName = className, Bounds = image, Z = 1 };
        return document;
    }

    [Theory]
    [InlineData("sciter-frame")]
    [InlineData("TV_CClientWindowClass")]
    public void TeamViewer_FindsWindowsInsideThePicture(string className) {
        PixelRect dialog = new PixelRect(250, 200, 420, 260);
        CaptureDocument document = createTeamViewerDocument("TeamViewer", className);
        Assert.True(RemoteWindowScanner.IsNeeded(document, remoteClasses));
        RemoteWindowContent content = Assert.Single(RemoteWindowScanner.Scan(createTeamViewer(picture, dialog).ToBitmap(), document, remoteClasses));
        Assert.Equal(2, content.Regions.Count);
        assertNear(dialog, content.Regions[0]);
        // maximiert: das Bild ohne Rand, Werkzeugleiste und Taskleiste der Gegenseite
        assertNear(new PixelRect(picture.X, picture.Y, picture.Width, picture.Height - 48), content.Regions[1]);
    }

    [Fact]
    public void TeamViewer_OnlyItsOwnWindows_AndHotkeysUnchanged() {
        // dieselbe Fensterklasse nutzen auch andere Programme
        Assert.False(RemoteWindowScanner.IsNeeded(createTeamViewerDocument("andereApp", "sciter-frame"), remoteClasses));
        Assert.False(RemoteWindowScanner.IsNeeded(createTeamViewerDocument("TeamViewer", "MainWindowFull"), remoteClasses));
        // das Abfangen der Hotkeys richtet sich nur nach den eingestellten Klassen
        Assert.False(RemoteSession.IsRemoteWindowClass("sciter-frame", remoteClasses));
    }

    [Fact]
    public void TeamViewer_FindPicture_IgnoresMarginAndToolbar() {
        PixelRect dialog = new PixelRect(250, 200, 420, 260);
        Assert.Equal(picture, RemoteWindowScanner.FindPicture(createTeamViewer(picture, dialog).Pixels, width, height, Array.Empty<PixelRect>()));
        // lokale Taskleiste über dem unteren Rand
        Canvas covered = createTeamViewer(picture, dialog);
        PixelRect taskbar = new PixelRect(0, height - 48, width, 48);
        covered.Fill(taskbar, 220);
        Assert.Equal(picture, RemoteWindowScanner.FindPicture(covered.Pixels, width, height, new[] { taskbar }));
        // Rand nur oben und unten
        PixelRect wide = new PixelRect(0, 90, width, 520);
        Assert.Equal(wide, RemoteWindowScanner.FindPicture(createTeamViewer(wide, dialog).Pixels, width, height, Array.Empty<PixelRect>()));
    }

    [Fact]
    public void TeamViewer_FindPicture_WithoutClearMargin_IsTheWholeWindow() {
        Canvas full = new Canvas(110);
        full.Window(new PixelRect(200, 150, 500, 350));
        Assert.Equal(image, RemoteWindowScanner.FindPicture(full.Pixels, width, height, Array.Empty<PixelRect>()));
        // nicht mittig: kein Rand um ein Bild
        Canvas shifted = new Canvas(25);
        shifted.Fill(new PixelRect(300, 0, 700, height), 110);
        Assert.Equal(image, RemoteWindowScanner.FindPicture(shifted.Pixels, width, height, Array.Empty<PixelRect>()));
    }

    [Fact]
    public void ClientBounds_RoundTrip_AndOmittedWhenUnknown() {
        CaptureDocument document = createDocument(RemoteSession.DefaultWindowClasses);
        string json = CaptureDocumentSerializer.Serialize(document);
        Assert.Equal(1, json.Split("\"clientBounds\"").Length - 1);
        CaptureDocument loaded = CaptureDocumentSerializer.Deserialize(json);
        Assert.Equal(sessionClient, loaded.Windows[0].ClientBounds);
        Assert.Null(loaded.Windows[1].ClientBounds);
    }

    private static PointerInput at(int x, int y) {
        return PointerInput.AtPixel(new PixelPoint(x, y), ModifierKeys.None);
    }
}
