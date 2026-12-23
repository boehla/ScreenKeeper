using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenKeeper.Models;
using ScreenKeeper.Resources;
using ScreenKeeper.Services;
using ScreenKeeper.Services.Native;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;
using ScreenKeeper.ViewModels.Undo;

namespace ScreenKeeper.Views;

public enum EditorMode {
    /// <summary>Rahmenlos und oberstes Fenster über den virtuellen Bildschirm, 1:1 physische Pixel.</summary>
    Fullscreen,
    /// <summary>Maximiertes Fenster mit Zoom und Verschieben (z. B. bei geänderter Monitor-Anordnung).</summary>
    Windowed
}

/// <summary>
/// Editor-Fenster für beide Modi (gleiche Oberfläche). Dieser Teil: Aufbau, Zoom/Pan, Overlay-Positionen,
/// Fensterdienste für das ViewModel und Speichern beim Schließen. Eingaben siehe <c>EditorWindow.Input.cs</c>,
/// Inline-Textbearbeitung <c>EditorWindow.TextEditing.cs</c>, Remotedesktop <c>EditorWindow.RemoteWindows.cs</c>, Testhilfen <c>EditorWindow.Testing.cs</c>.
/// </summary>
public partial class EditorWindow : Window, IEditorHost {
    private const double minZoomFactor = 0.1;
    private const double maxZoomFactor = 8;
    private const double toolbarGap = 10;
    // so nah darf der Zeiger der Leiste kommen, bevor sie beim Werkzeug „Bereich“ (ohne Bereich) ausweicht
    private const double toolbarEvadeMargin = 12;
    private const double magnifierGap = 26;

    private readonly CaptureDocument document;
    private readonly BitmapSource original;
    private readonly string jsonPath;
    private readonly EditorMode mode;
    private readonly long startTimestamp;
    private readonly EditorViewModel viewModel;
    private readonly ViewTransform transform = new ViewTransform();
    private double deviceScale = 1;
    private bool viewInitialized;
    private bool testMode;
    private bool warmUp;
    private bool closed;
    private bool discarded;
    // Werkzeugleiste steht unten statt oben (dem Zeiger ausgewichen, siehe ToolbarPlacement.UpdateFlipped)
    private bool toolbarFlipped;
    // Vorschau am Zeiger (Stempel, Marker-Stift): zuletzt an updateCursor übergebene Eingabe
    private PointerInput? toolPreviewInput;
    // Stempel-Vorschau: Aussehen der aktuellen Zeichnung (Mitte 0,0) und ihre Lage
    private StampPreview? stampPreviewLook;
    private readonly TranslateTransform stampPreviewTransform = new TranslateTransform();
    // Marker-Stift-Vorschau: Aussehen der aktuellen Zeichnung (Spalte 0, oben 0) und ihre Lage
    private MarkerPenPreview? markerPenPreviewLook;
    private readonly TranslateTransform markerPenPreviewTransform = new TranslateTransform();
    private readonly ScaleTransform markerPenPreviewScale = new ScaleTransform();
    // Breite des Textcursor-Balkens bzw. je Seite seiner dunklen und der hellen Kontrastkante daneben (Bildpixel, zoomen mit)
    private const double markerPenCaretWidth = 3;
    private const double markerPenCaretEdge = 1;
    // Abstand des Tastenhinweises zum Rand des Stempels bzw. Stift-Balkens (DIPs; lässt Platz für den Auswahlrahmen)
    private const double keyHintGap = 10;

    public EditorWindow(CaptureDocument doc, BitmapSource original, string jsonPath, EditorMode mode, long startTimestamp = 0) {
        InitializeComponent();
        document = doc;
        this.original = original;
        this.jsonPath = jsonPath;
        this.mode = mode;
        this.startTimestamp = startTimestamp != 0 ? startTimestamp : Stopwatch.GetTimestamp();
        viewModel = new EditorViewModel(doc, original, this);
        // Vollbild wird genau dann gewählt, wenn die Monitor-Anordnung der Aufnahme der aktuellen entspricht – nur dann
        // passen gemerkte Bildschirmkoordinaten („Letzten Bereich“)
        viewModel.IsSameLayout = mode == EditorMode.Fullscreen;
        DataContext = viewModel;

        surface.Width = original.PixelWidth;
        surface.Height = original.PixelHeight;
        originalImage.Source = original;
        originalImage.Width = original.PixelWidth;
        originalImage.Height = original.PixelHeight;
        annotationHost.Width = original.PixelWidth;
        annotationHost.Height = original.PixelHeight;
        stampPreviewHost.RenderTransform = stampPreviewTransform;
        markerPenPreviewHost.RenderTransform = new TransformGroup { Children = { markerPenPreviewScale, markerPenPreviewTransform } };
        RefreshAnnotations();

        if(mode == EditorMode.Fullscreen) {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            SourceInitialized += (s, e) => placeOverVirtualScreen();
        } else {
            WindowState = WindowState.Maximized;
            viewport.Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B));
        }

        Loaded += onLoaded;
        ContentRendered += onContentRendered;
        DpiChanged += onDpiChanged;
        Closing += onClosing;
        Closed += (s, e) => closed = true;
        root.SizeChanged += onRootSizeChanged;
        viewModel.OverlayChanged += (s, e) => updateOverlay();
        // nach dem Bedienen der Leiste nachholen, was an Platzierung liegen geblieben ist (verzögert: kann aus updateToolbar kommen)
        toolbar.UseEnded += (s, e) => Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => {
            if(!closed) updateOverlay();
        }));
        toolbar.MouseEnter += (s, e) => onToolbarMouseEnter();
        toolbar.ToolDropped += onToolDropped;
        if(AppServices.IsInitialized) {
            AppServices.Settings.Changed += onAppSettingsChanged;
            Closed += (s, e) => AppServices.Settings.Changed -= onAppSettingsChanged;
        }
        viewModel.DocumentChanged += onDocumentChanged;
        viewModel.DuplicateRequested += onDuplicateRequested;
        viewModel.CommentEditRequested += onCommentEditRequested;
        attachInput();
        attachTextEditor();
    }

    public CaptureDocument Document => document;

    public BitmapSource Original => original;

    public string JsonPath => jsonPath;

    public EditorMode Mode => mode;

    public EditorViewModel ViewModel => viewModel;

    /// <summary>Die Aufnahme wurde verworfen: beim Schließen nichts gespeichert, die Dateien löscht der Ablauf danach.</summary>
    public bool IsDiscarded => discarded;

    /// <summary>
    /// Vorwärmen beim Programmstart (Tray-Betrieb, im Leerlauf): einen winzigen Editor außerhalb des Bildschirms anzeigen
    /// und nach dem ersten Zeichnen wieder schließen. Lädt Typen, XAML, Vorlagen, JSON-/PNG-Kodierung und die
    /// Render-Pipeline, damit schon die erste Aufnahme nach dem Start so schnell erscheint wie jede weitere (kalt sonst
    /// ca. 0,4–0,6 s mehr). Speichert nichts und holt nichts in den Vordergrund. Der Task endet, wenn das Fenster zu ist.
    /// </summary>
    public static Task WarmUp() {
        const int size = 32;
        BitmapSource image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, new byte[size * size * 4], size * 4);
        image.Freeze();
        PixelRect bounds = new PixelRect(0, 0, size, size);
        CaptureDocument document = new CaptureDocument {
            VirtualScreen = bounds,
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = bounds, Primary = true } },
            Annotations = new List<Annotation> { new CursorAnnotation { X = 1, Y = 1, Kind = CursorKinds.Arrow } }
        };
        CaptureDocumentSerializer.Deserialize(CaptureDocumentSerializer.Serialize(document));
        ImageFiles.EncodePng(image);

        EditorWindow editor = new EditorWindow(document, image, "", EditorMode.Windowed) { warmUp = true };
        editor.WindowState = WindowState.Normal;
        editor.ShowActivated = false;
        editor.ShowInTaskbar = false;
        editor.Left = -32000;
        editor.Top = -32000;
        editor.Width = 400;
        editor.Height = 300;
        TaskCompletionSource closedSource = new TaskCompletionSource();
        editor.Closed += (s, e) => closedSource.TrySetResult();
        editor.ContentRendered += (s, e) => editor.Close();
        editor.Show();
        return closedSource.Task;
    }

    /// <summary>
    /// Zeichnungen neu aufbauen (nach Änderungen an den Annotationen).
    /// </summary>
    public void RefreshAnnotations() {
        annotationHost.Drawing = AppServices.Render.BuildAnnotationDrawing(document, original, viewModel.IsAnnotationDrawn);
    }

    /// <summary>
    /// Nur für automatisierte Tests (<c>--open &lt;json&gt; --test-select x,y,w,h</c>): setzt den Bereich über denselben
    /// Rückgängig-Befehl wie die Maus, kopiert ihn nach 1 s in die Zwischenablage und schließt.
    /// </summary>
    public void RunTestSelection(PixelRect selection) {
        testMode = true;
        viewModel.SetSelection(selection);
        Log.Info($"Test: Bereich gesetzt, Rückgängig-Schritte {viewModel.UndoStack.UndoCount}");
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (s, e) => {
            timer.Stop();
            if(viewModel.CopySelectionCommand.CanExecute(null)) viewModel.CopySelectionCommand.Execute(null);
            if(!closed) Close();
        };
        timer.Start();
    }

    PixelPoint IEditorHost.GetCursorImagePoint() {
        return transform.ToPixel(getMouseInViewport());
    }

    string? IEditorHost.AskSaveAsPath(string initialFolder, string fileName) {
        bool wasTopmost = Topmost;
        // Im Vollbild läge der Dialog sonst unter dem obersten Fenster
        Topmost = false;
        try {
            SaveFileDialog dialog = new SaveFileDialog {
                Title = Strings.SaveAsTitle,
                Filter = Strings.SaveAsFilter,
                FileName = fileName,
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true
            };
            if(Directory.Exists(initialFolder)) dialog.InitialDirectory = initialFolder;
            bool? result = dialog.ShowDialog(this);
            return result == true ? dialog.FileName : null;
        } finally {
            if(!closed) {
                Topmost = wasTopmost;
                BringToFront();
            }
        }
    }

    void IEditorHost.ShowError(string message) {
        if(testMode) {
            Log.Warn($"Test: {message}");
            Console.Error.WriteLine(message);
            return;
        }
        MessageBox.Show(this, message, Strings.ErrorTitle, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    void IEditorHost.CloseEditor() {
        if(!closed) Close();
    }

    void IEditorHost.DiscardCapture() {
        if(closed || warmUp) return;
        discarded = true;
        Close();
    }

    private void onLoaded(object sender, RoutedEventArgs e) {
        deviceScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if(mode == EditorMode.Fullscreen) placeOverVirtualScreen();
        initializeView();
        configureMagnifier();
        syncPointerFromMouse();
        updateOverlay();
        BringToFront();
    }

    private void onContentRendered(object? sender, EventArgs e) {
        if(warmUp) return;
        TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        Log.Info($"Editor sichtbar nach {elapsed.TotalMilliseconds:0} ms ({mode}, {original.PixelWidth}×{original.PixelHeight}, DPI-Faktor {deviceScale:0.##})");
        BringToFront();
        startRemoteWindowScan();
        // erst nach dem ersten Zeichnen und verzögert, damit die Erkennung den Editor nie ausbremst
        scheduleOcr();
    }

    private void onDpiChanged(object sender, DpiChangedEventArgs e) {
        deviceScale = e.NewDpi.DpiScaleX;
        // WPF verschiebt das Fenster bei WM_DPICHANGED auf das vorgeschlagene Rechteck → danach wieder exakt über den
        // virtuellen Bildschirm legen (physische Pixel)
        if(mode == EditorMode.Fullscreen) Dispatcher.BeginInvoke(new Action(placeOverVirtualScreen), DispatcherPriority.Loaded);
        viewInitialized = false;
        initializeView();
        configureMagnifier();
    }

    private void onRootSizeChanged(object sender, SizeChangedEventArgs e) {
        selectionOverlay.Width = root.ActualWidth;
        selectionOverlay.Height = root.ActualHeight;
        crosshairOverlay.Width = root.ActualWidth;
        crosshairOverlay.Height = root.ActualHeight;
        annotationOverlay.Width = root.ActualWidth;
        annotationOverlay.Height = root.ActualHeight;
        monitorFrameOverlay.Width = root.ActualWidth;
        monitorFrameOverlay.Height = root.ActualHeight;
        if(!viewInitialized) initializeView();
        updateOverlay();
    }

    private void onDocumentChanged(object? sender, DocumentChangeKind kind) {
        if((kind & DocumentChangeKind.Annotations) != 0) RefreshAnnotations();
        if((kind & DocumentChangeKind.Selection) != 0) scheduleOcr();
    }

    private void onDuplicateRequested(object? sender, EventArgs e) {
        if(warmUp || closed) return;
        try {
            AppServices.Workflow.DuplicateAndContinue(this);
        } catch(Exception ex) {
            Log.Error(ex, $"Kopie von {jsonPath} fehlgeschlagen");
            ((IEditorHost)this).ShowError(Strings.Format(Strings.DuplicateFailed, ex.Message));
        }
    }

    /// <summary>
    /// Kommentar-Dialog über dem Editor (im Vollbild auf dem Monitor der Werkzeugleiste); Übernehmen ist ein
    /// Rückgängig-Schritt, gespeichert wird mit dem Dokument beim Schließen.
    /// </summary>
    private void onCommentEditRequested(object? sender, EventArgs e) {
        if(warmUp || closed) return;
        toolbar.ClosePopups();
        Point? anchor = null;
        if(toolbar.IsVisible && PresentationSource.FromVisual(toolbar) != null) {
            anchor = toolbar.PointToScreen(new Point(toolbar.ActualWidth / 2, toolbar.ActualHeight / 2));
        }
        string? text = CommentDialog.Ask(this, viewModel.Comment, anchor);
        if(closed) return;
        if(text != null && viewModel.SetComment(text)) Log.Info($"Editor: Kommentar {(viewModel.HasComment ? "gesetzt" : "entfernt")}");
        BringToFront();
    }

    private void onClosing(object? sender, CancelEventArgs e) {
        if(warmUp) return;
        toolbar.ClosePopups();
        // übernimmt auch einen gerade bearbeiteten Text
        viewModel.CancelGesture();
        storeSettings();
        if(discarded) {
            cancelOcr();
            // nichts speichern – sonst entstünden JSON und Vorschaubild neu; gelöscht wird nach dem Schließen
            Log.Info($"Bearbeitungsstand verworfen: {jsonPath}");
            return;
        }
        // schon fertige Erkennung noch mit diesem Stand speichern, veralteten Text ggf. entfernen
        prepareOcrForClose();
        try {
            long start = Stopwatch.GetTimestamp();
            AppServices.Storage.SaveDocument(document, jsonPath);
            AppServices.Storage.UpdateThumbnail(document, original, jsonPath);
            PixelRect? selection = document.Selection;
            string area = selection.HasValue ? $"{selection.Value.X},{selection.Value.Y} {selection.Value.Width}×{selection.Value.Height}" : "keiner";
            Log.Info($"Bearbeitungsstand gespeichert in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms: {jsonPath} (Bereich {area})");
        } catch(Exception ex) {
            Log.Error(ex, $"Bearbeitungsstand {jsonPath} konnte nicht gespeichert werden");
            // z. B. Ablageordner schreibgeschützt oder Laufwerk getrennt: melden statt still verlieren
            ((IEditorHost)this).ShowError(Strings.Format(Strings.ErrorEditStateSaveFailed, ex.Message));
        }
        // erst nach dem Speichern: eine noch fehlende Erkennung läuft im Hintergrund weiter und landet danach in der JSON
        finishOcrOnClose();
    }

    /// <summary>
    /// Beim Schließen in den Einstellungen merken (ein Speichervorgang für alles, nicht im Testmodus): zuletzt verwendete
    /// Werkzeug-Optionen, den gewählten Bereich für „Letzten Bereich“ (nicht beim Verwerfen) und noch nicht gespeicherte
    /// Lupen-Werte.
    /// </summary>
    private void storeSettings() {
        magnifierSaveTimer?.Stop();
        bool magnifierChanged = magnifierSavePending;
        magnifierSavePending = false;
        if(testMode) return;
        try {
            AppSettings settings = AppServices.Settings.Settings;
            bool changed = viewModel.StoreOptions(settings) | magnifierChanged;
            PixelRect? remember = viewModel.GetSelectionToRemember(discarded);
            if(remember.HasValue && settings.LastSelection != remember) {
                settings.LastSelection = remember;
                changed = true;
                Log.Info($"Letzter Bereich gemerkt: {remember.Value.Width}×{remember.Value.Height} bei {remember.Value.X},{remember.Value.Y} (Bildschirm)");
            }
            if(changed) AppServices.Settings.Save();
        } catch(Exception ex) {
            Log.Error(ex, "Einstellungen des Editors konnten nicht gespeichert werden");
        }
    }

    /// <summary>
    /// Fenster in physischen Pixeln genau über den aufgenommenen virtuellen Bildschirm legen.
    /// </summary>
    private void placeOverVirtualScreen() {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if(handle == IntPtr.Zero) return;
        PixelRect bounds = document.VirtualScreen;
        User32.SetWindowPos(handle, User32.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, User32.SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Editor in den Vordergrund holen und ihm die Tastatur geben – auch wenn gerade ein anderes Programm (Browser,
    /// Vollbild-Anwendung) den Fokus hat, z. B. bei einem zweiten Hotkey-Druck, während der Editor schon offen ist.
    /// </summary>
    public void BringToFront() {
        if(closed || warmUp) return;
        if(WindowState == WindowState.Minimized) WindowState = mode == EditorMode.Windowed ? WindowState.Maximized : WindowState.Normal;
        WindowActivation.ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
        Focus();
        Keyboard.Focus(this);
    }

    /// <summary>
    /// Vollbild: 1 Bildpixel = 1 Gerätepixel (Zoom = 1 / DPI-Skalierung), kein Pan.
    /// Fenster: einpassen (höchstens 100 %) und zentrieren.
    /// </summary>
    private void initializeView() {
        if(mode == EditorMode.Fullscreen) {
            transform.Zoom = 1.0 / deviceScale;
            transform.PanX = 0;
            transform.PanY = 0;
            viewInitialized = true;
        } else {
            double width = viewport.ActualWidth;
            double height = viewport.ActualHeight;
            if(width <= 0 || height <= 0) return;
            transform.Zoom = ViewTransform.FitZoom(original.PixelWidth, original.PixelHeight, width, height, minZoom, 1.0 / deviceScale);
            transform.Center(original.PixelWidth, original.PixelHeight, width, height);
            viewInitialized = true;
        }
        applyTransform();
    }

    private double minZoom => minZoomFactor / deviceScale;

    private double maxZoom => maxZoomFactor / deviceScale;

    private void applyTransform() {
        zoomTransform.ScaleX = transform.Zoom;
        zoomTransform.ScaleY = transform.Zoom;
        panTransform.X = transform.PanX;
        panTransform.Y = transform.PanY;
        viewModel.DevicePixelsPerImagePixel = transform.Zoom * deviceScale;
        if(mode == EditorMode.Windowed) Title = $"{Strings.EditorTitle} – {Math.Round(transform.Zoom * deviceScale * 100)} %";
        updateOverlay();
    }

    /// <summary>
    /// Overlay (Abdunkelung, Rahmen, Anfasser, Größe), Monitor-Rahmen, Werkzeugleiste, Lupe, Hilfslinien und
    /// Vorschau am Zeiger (Stempel, Marker-Stift) an den aktuellen Zustand anpassen.
    /// </summary>
    private void updateOverlay() {
        if(!IsLoaded || !viewInitialized) return;
        PixelRect? displayed = viewModel.DisplayedSelection;
        Rect imageArea = transform.ToView(viewModel.ImageBounds);
        Rect? selectionView = displayed.HasValue ? transform.ToView(displayed.Value) : null;
        selectionOverlay.Update(imageArea, selectionView, displayed, deviceScale, displayed.HasValue);
        updateWindowTarget();
        updateMonitorFrames(displayed);
        updateToolPreview();
        annotationOverlay.Update(transform, deviceScale, viewModel.GetSelectionVisual(), viewModel.GetHiddenCursorBounds(), viewModel.ToolPreviewRect, viewModel.GetTextHighlights());
        updateTextEditorLayout();
        updateToolbar(displayed, selectionView);
        updateToolbarPin();
        updateMagnifier();
    }

    private void updateToolbar(PixelRect? displayed, Rect? selectionView) {
        // Während eines Ziehvorgangs (Vorschau vorhanden) ausblenden, damit sie nicht mitspringt
        if(viewModel.PreviewSelection.HasValue) {
            toolbar.ClosePopups();
            toolbar.Visibility = Visibility.Hidden;
            return;
        }
        // Solange die Leiste bedient wird (Maus darüber, Menü offen), bleibt sie stehen – auch wenn z. B. „Rückgängig“ den
        // Bereich ändert; neu platziert wird nach dem Verlassen (UseEnded)
        if(toolbar.Visibility == Visibility.Visible && toolbar.IsInUse) return;
        toolbar.Visibility = Visibility.Visible;
        placeToolbar(displayed, selectionView);
    }

    /// <summary>
    /// Leiste platzieren. Beim Werkzeug „Bereich“ (ohne Bereich, ohne laufenden Vorgang) weicht sie dem Zeiger an die
    /// Gegenkante aus (oben ↔ unten), damit man auch dort einen Bereich beginnen kann – außer Strg ist gedrückt.
    /// </summary>
    private void placeToolbar(PixelRect? displayed, Rect? selectionView) {
        toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Rect bounds = getMonitorView(getToolbarMonitor(displayed));
        // Strg hält die Leiste fest: nur so erreicht man sie beim Werkzeug „Bereich“ ohne Bereich
        bool canEvade = toolbarEvades && !isControlDown;
        toolbarFlipped = ToolbarPlacement.UpdateFlipped(toolbarFlipped, canEvade, selectionView, getMouseInViewport(), toolbar.DesiredSize, bounds, toolbarGap, toolbarEvadeMargin);
        // die Leiste ist immer gleich groß (Optionen in festem Platz): Werkzeug, Auswahl und Optionen ändern die Lage nicht
        Point position = ToolbarPlacement.Place(selectionView, toolbar.DesiredSize, bounds, toolbarGap, toolbarFlipped);
        // eine ausgeklappte Werkzeug-Spalte hängt am alten Platz des Knopfs: beim Verschieben schließen
        if(setOverlayPosition(toolbar, position)) toolbar.CloseToolFlyout();
    }

    /// <summary>Würde die Leiste dem Zeiger gerade ausweichen (Werkzeug „Bereich“, kein Bereich, kein laufender Vorgang)?</summary>
    private bool toolbarEvades => ReferenceEquals(viewModel.ActiveTool, viewModel.SelectionTool) && !viewModel.IsGestureActive
        && !viewModel.HasSelection && !viewModel.PreviewSelection.HasValue;

    private static bool isControlDown => Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);

    /// <summary>Solange Strg die sonst ausweichende Leiste festhält, zeigt sie das mit einem blauen Rahmen.</summary>
    private void updateToolbarPin() {
        toolbar.IsPinned = toolbarEvades && isControlDown;
    }

    /// <summary>
    /// Ein schneller Zeiger springt über den Rand direkt in die Leiste (die Fläche bekommt dann keine Mausbewegung mehr):
    /// trotzdem ausweichen. Wird nur beim Hineinfahren geprüft – wechselt man über die Leiste zu „Bereich“, bleibt sie
    /// unter der Maus stehen; ebenso, solange ein Menü offen ist.
    /// </summary>
    private void onToolbarMouseEnter() {
        if(!IsLoaded || !viewInitialized || closed || toolbar.Visibility != Visibility.Visible) return;
        if(viewModel.PreviewSelection.HasValue || viewModel.HasSelection || toolbar.IsPopupOpen || toolbar.IsDraggingTool) return;
        placeToolbar(null, null);
    }

    /// <summary>
    /// Werkzeug in der Leiste umgezogen: Layout ändern (die Knöpfe bauen sich neu auf), sofort speichern (nicht im
    /// Testmodus) und die Leiste – deren Breite sich ändern kann – im Monitor halten.
    /// </summary>
    private void onToolDropped(object? sender, ToolDropEventArgs e) {
        if(closed || !viewModel.DropTool(e.Key, e.Target)) return;
        saveToolLayout();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(keepToolbarOnMonitor));
    }

    private void saveToolLayout() {
        if(testMode || warmUp || !AppServices.IsInitialized) return;
        try {
            if(viewModel.SaveToolLayout(AppServices.Settings)) Log.Info("Werkzeugleiste gespeichert");
        } catch(Exception ex) {
            Log.Error(ex, "Werkzeugleiste konnte nicht gespeichert werden");
        }
    }

    /// <summary>
    /// Einstellungen wurden gespeichert: ein von außen geändertes Layout („Werkzeugleiste zurücksetzen“, Umziehen in
    /// einem anderen Editor) übernehmen.
    /// </summary>
    private void onAppSettingsChanged(object? sender, EventArgs e) {
        if(closed || warmUp) return;
        if(!viewModel.ApplyStoredToolLayout(AppServices.Settings.Settings)) return;
        toolbar.CancelToolDrag();
        toolbar.CloseToolFlyout();
        Log.Info("Werkzeugleiste aus den Einstellungen übernommen");
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(keepToolbarOnMonitor));
    }

    /// <summary>
    /// Nach einer Änderung der Leistenbreite: Wird die Leiste gerade bedient (Maus darüber), bleibt ihre linke Kante stehen
    /// und sie wird nur in den Monitor geschoben (nichts springt unter der Maus weg); sonst normal platzieren.
    /// </summary>
    private void keepToolbarOnMonitor() {
        if(closed || !IsLoaded || !viewInitialized || toolbar.Visibility != Visibility.Visible) return;
        if(!toolbar.IsInUse) {
            updateOverlay();
            return;
        }
        toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Rect bounds = getMonitorView(getToolbarMonitor(viewModel.DisplayedSelection));
        Point current = new Point(Canvas.GetLeft(toolbar), Canvas.GetTop(toolbar));
        if(double.IsNaN(current.X) || double.IsNaN(current.Y)) return;
        setOverlayPosition(toolbar, MagnifierPlacement.ClampInto(current, toolbar.DesiredSize, bounds));
    }

    private int getToolbarMonitor(PixelRect? displayed) {
        return displayed.HasValue
            ? SelectionGeometry.FindMonitorIndex(document.Monitors, displayed.Value)
            : SelectionGeometry.FindPrimaryMonitorIndex(document.Monitors);
    }

    private void updateMagnifier() {
        PixelPoint? focus = viewModel.MagnifierFocus;
        bool pointerHere = viewport.IsMouseOver || viewport.IsMouseCaptured || viewModel.IsKeyboardSelecting;
        if(!focus.HasValue || !pointerHere || isPanning) {
            magnifier.Visibility = Visibility.Collapsed;
            crosshairOverlay.Update(null, deviceScale);
            return;
        }
        // Hilfslinien durch die Mitte des Zielpixels, immer zusammen mit der Lupe
        crosshairOverlay.Update(transform.ToView(focus.Value.X + 0.5, focus.Value.Y + 0.5), deviceScale);
        magnifier.Show(focus.Value, viewModel.DisplayedSelection);
        magnifier.Visibility = Visibility.Visible;
        magnifier.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int monitor = SelectionGeometry.FindMonitorIndex(document.Monitors, viewModel.CursorPixel);
        Point position = MagnifierPlacement.Place(getMouseInViewport(), magnifier.DesiredSize, getMonitorView(monitor), magnifierGap);
        setOverlayPosition(magnifier, position);
    }

    /// <summary>
    /// Werkzeug „Bereich“ ohne Bereich: das Fenster unter der Maus hervorheben, das ein Klick nehmen würde – nur solange die
    /// Maus über der Fläche ist (nicht über der Leiste) und die Ansicht nicht verschoben wird.
    /// </summary>
    private void updateWindowTarget() {
        bool pointerHere = (viewport.IsMouseOver || viewport.IsMouseCaptured) && !isPanning && !(spaceHeld && mode == EditorMode.Windowed);
        PixelRect? target = pointerHere ? viewModel.WindowTarget : null;
        selectionOverlay.UpdateWindow(target.HasValue ? transform.ToView(target.Value) : null, target);
    }

    /// <summary>
    /// Vollbild ohne angezeigten Bereich (also auch nicht beim Aufziehen): blauer Rahmen innen an jedem Monitor.
    /// </summary>
    private void updateMonitorFrames(PixelRect? displayed) {
        if(mode != EditorMode.Fullscreen || displayed.HasValue) {
            monitorFrameOverlay.Update(Array.Empty<Rect>());
            return;
        }
        IEnumerable<Rect> monitors = document.Monitors.Select(m => transform.ToView(m.Bounds));
        monitorFrameOverlay.Update(MonitorFramePlacement.GetBars(monitors, deviceScale));
    }

    /// <summary>
    /// Vorschau am Zeiger – Nummern-Stempel bzw. Marker-Stift (beide in <c>surface</c>: zoomen mit, nie im Export) – und
    /// der Tastenhinweis dazu. Gleiche Bedingungen für beide: Maus frei über der Fläche, kein Verschieben der Ansicht.
    /// </summary>
    private void updateToolPreview() {
        if(!IsLoaded) return;
        bool pointerFree = viewport.IsMouseOver && !isPanning && !(spaceHeld && mode == EditorMode.Windowed);
        PointerInput input = toolPreviewInput ?? PointerInput.AtPixel(viewModel.CursorPixel, Keyboard.Modifiers);
        StampPreview? stamp = viewModel.GetStampPreview(input, pointerFree);
        MarkerPenPreview? markerPen = viewModel.GetMarkerPenPreview(input, pointerFree);
        updateStampPreview(stamp);
        updateMarkerPenPreview(markerPen);
        updateKeyHint(stamp, markerPen);
    }

    /// <summary>
    /// Vorschau des nächsten Nummern-Stempels am Zeiger (halbtransparent).
    /// Die Zeichnung wird nur bei geänderter Nummer, Farbe oder Größe neu gebaut; die Lage folgt per Transform.
    /// </summary>
    private void updateStampPreview(StampPreview? preview) {
        if(preview == null) {
            stampPreviewHost.Visibility = Visibility.Collapsed;
            return;
        }
        StampPreview look = preview with { Center = new PixelPoint(0, 0) };
        if(look != stampPreviewLook) {
            stampPreviewLook = look;
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open()) {
                RenderService.DrawNumberStamp(dc, new NumberStampAnnotation { Number = look.Number, Color = look.Color, Size = look.Size });
            }
            group.Freeze();
            stampPreviewHost.Drawing = group;
        }
        stampPreviewTransform.X = preview.Center.X;
        stampPreviewTransform.Y = preview.Center.Y;
        stampPreviewHost.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Vorschau des Marker-Stifts am Zeiger: schmaler senkrechter Balken wie ein Textcursor, in Markerfarbe (deckend) mit
    /// dunkler und heller Kontrastkante links und rechts (ersetzt den Systemzeiger), genau so hoch und auf derselben Höhe wie ein Strich an dieser Stelle. Die
    /// Zeichnung wird nur bei geänderter Farbe oder Höhe neu gebaut; die Lage folgt per Transform.
    /// </summary>
    private void updateMarkerPenPreview(MarkerPenPreview? preview) {
        if(preview == null) {
            markerPenPreviewHost.Visibility = Visibility.Collapsed;
            // ohne Balken darf der Systemzeiger nicht ausgeblendet bleiben (siehe updateCursor)
            if(viewport.Cursor == Cursors.None) viewport.Cursor = Cursors.Cross;
            return;
        }
        MarkerPenPreview look = preview with { Bar = new PixelRect(0, 0, 1, preview.Bar.Height) };
        if(look != markerPenPreviewLook) {
            markerPenPreviewLook = look;
            Color color = AnnotationColors.WithAlpha(AnnotationColors.Parse(look.Color), 0xFF);
            double height = look.Bar.Height;
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext dc = group.Open()) {
                double dark = markerPenCaretWidth / 2 + markerPenCaretEdge;
                double light = dark + markerPenCaretEdge;
                dc.DrawRectangle(Brushes.White, null, new Rect(-light, 0, light * 2, height));
                dc.DrawRectangle(Brushes.Black, null, new Rect(-dark, 0, dark * 2, height));
                dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(-markerPenCaretWidth / 2, 0, markerPenCaretWidth, height));
            }
            group.Freeze();
            markerPenPreviewHost.Drawing = group;
        }
        // senkrecht durch die Mitte der Spalte
        // verkleinerte Ansicht (Fenster-Modus): Breite ausgleichen, der Balken ist dort der einzige Zeiger
        markerPenPreviewScale.ScaleX = Math.Max(1, 1 / (transform.Zoom * deviceScale));
        markerPenPreviewTransform.X = preview.Bar.X + 0.5;
        markerPenPreviewTransform.Y = preview.Bar.Y;
        markerPenPreviewHost.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Tastenhinweis unter dem Objekt, das die Tasten +/- gerade ändern: beim Stempel „+/-: Nummer“ am ausgewählten
    /// (z. B. dem gerade gesetzten), sonst an der Vorschau; beim Marker-Stift „+/-: Höhe …“ an dessen Vorschau. Darüber,
    /// wenn unten kein Platz ist. Gehört zur Tastenhilfe und ist mit ihr in den Einstellungen abschaltbar.
    /// </summary>
    private void updateKeyHint(StampPreview? stamp, MarkerPenPreview? markerPen) {
        if(!AppServices.Settings.Settings.ShowMagnifierKeyHints || isPanning) {
            keyHint.Visibility = Visibility.Collapsed;
            return;
        }
        StampHintTarget? target = viewModel.GetStampHintTarget(stamp);
        if(target != null) {
            // an der halbtransparenten Vorschau ist die Nummer schlecht zu lesen: der Hinweis nennt sie
            string text = target.Number.HasValue ? Strings.Format(Strings.StampPreviewKeyHintNumber, target.Number.Value) : Strings.StampPreviewKeyHint;
            showKeyHint(text, target.X, target.Y, Math.Max(4, target.Size) / 2);
            return;
        }
        if(markerPen != null) {
            PixelRect bar = markerPen.Bar;
            showKeyHint(Strings.Format(Strings.MarkerPenPreviewKeyHint, markerPen.Height), bar.X + 0.5, bar.Y + bar.Height / 2.0, bar.Height / 2.0);
            return;
        }
        keyHint.Visibility = Visibility.Collapsed;
    }

    /// <summary>Hinweis mittig unter (bzw. über) einem Objekt mit Mittelpunkt und halber Höhe in Bildpixeln.</summary>
    private void showKeyHint(string text, double x, double y, double halfHeight) {
        keyHintText.Text = text;
        keyHint.Visibility = Visibility.Visible;
        keyHint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Point center = transform.ToView(x, y);
        int monitor = SelectionGeometry.FindMonitorIndex(document.Monitors, new PixelPoint((int)Math.Floor(x), (int)Math.Floor(y)));
        setOverlayPosition(keyHint, StampHintPlacement.Place(center, halfHeight * transform.Zoom, keyHint.DesiredSize, getMonitorView(monitor), keyHintGap));
    }

    /// <summary>
    /// Monitor in Ansichts-DIPs, auf den sichtbaren Teil der Fläche begrenzt (ohne Monitor: die ganze Fläche).
    /// </summary>
    private Rect getMonitorView(int monitorIndex) {
        Rect visible = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight);
        if(monitorIndex < 0 || monitorIndex >= document.Monitors.Count) return visible;
        Rect monitor = transform.ToView(document.Monitors[monitorIndex].Bounds);
        monitor.Intersect(visible);
        return monitor.IsEmpty || monitor.Width < 1 || monitor.Height < 1 ? visible : monitor;
    }

    /// <returns>Ob sich die Lage geändert hat.</returns>
    private bool setOverlayPosition(UIElement element, Point position) {
        // auf Gerätepixel runden, damit Text und Linien scharf bleiben
        double left = Math.Round(position.X * deviceScale) / deviceScale;
        double top = Math.Round(position.Y * deviceScale) / deviceScale;
        bool changed = Canvas.GetLeft(element) != left || Canvas.GetTop(element) != top;
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        return changed;
    }

    /// <summary>
    /// Mausposition relativ zur Fläche (über GetCursorPos, funktioniert auch ohne vorheriges Mausereignis).
    /// </summary>
    private Point getMouseInViewport() {
        if(PresentationSource.FromVisual(viewport) == null) return Mouse.GetPosition(viewport);
        if(!User32.GetCursorPos(out POINT point)) return Mouse.GetPosition(viewport);
        return viewport.PointFromScreen(new Point(point.X, point.Y));
    }
}
