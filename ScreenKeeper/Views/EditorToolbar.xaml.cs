using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenKeeper.Services.Native;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Views;

/// <summary>
/// Schwebende Werkzeugleiste des Editors (DataContext = <see cref="ViewModels.EditorViewModel"/>).
/// Liegt außerhalb der gezoomten Zeichenfläche; Mausereignisse werden hier abgefangen und erreichen die Fläche nicht.
/// Die Knöpfe sind nicht fokussierbar, damit die Tastaturkürzel beim Fenster (bzw. beim Textfeld) bleiben.
/// Auswahlmenüs (Farbe, Strichstärke …) sind Popups; ein Eintrag ruft <see cref="EditorViewModel.ApplyChoice"/> auf.
/// Werkzeug-Gruppen (ab 0.17) klappen beim Überfahren eine Spalte aus (ebenfalls ein Popup, ohne Mausfang); sie zählt wie
/// ein offenes Menü als „Leiste wird bedient“. Werkzeug-Knöpfe lassen sich per Gedrückthalten umziehen
/// (<c>EditorToolbar.ToolDrag.cs</c>); auch das zählt als „wird bedient“.
/// Einzige Ausnahme ist die Eingabe einer eigenen Schriftgröße: danach gibt <see cref="FocusReturnRequested"/> den
/// Fokus zurück (an das Textfeld bzw. das Fenster).
/// </summary>
public partial class EditorToolbar : UserControl {
    /// <summary>
    /// Feste Breite des Platzes für die Optionen neben „Objekt löschen“: mindestens so breit wie die breiteste
    /// Kombination (Text, siehe Test <c>ToolbarLayoutTests</c>). So ist die Leiste immer gleich breit und kein Knopf
    /// außerhalb wandert, wenn Optionen erscheinen oder verschwinden.
    /// </summary>
    public const double OptionsSlotWidth = 230;

    /// <summary>So lange muss die Maus über einem Gruppen-Knopf bleiben, bis seine Spalte ausklappt (ms).</summary>
    public const int FlyoutOpenDelay = 150;

    /// <summary>Toleranz nach dem Verlassen von Knopf und Spalte, bevor die Spalte schließt (ms).</summary>
    public const int FlyoutCloseDelay = 300;

    private static readonly Brush normalFrameBrush = createBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
    private static readonly Brush pinnedFrameBrush = createBrush(Color.FromRgb(0x1E, 0x88, 0xE5));

    private readonly Popup[] popups;
    private readonly DispatcherTimer flyoutOpenTimer;
    private readonly DispatcherTimer flyoutCloseTimer;
    private bool pinned;
    // Gruppen-Knopf, über dem die Maus gerade wartet (Spalte öffnet nach FlyoutOpenDelay), und der Knopf der offenen Spalte
    private Button? flyoutPending;
    private Button? flyoutOwner;
    private Window? hostWindow;

    public EditorToolbar() {
        InitializeComponent();
        popups = new[] { colorPopup, thicknessPopup, fillPopup, startCapPopup, endCapPopup, fontSizePopup, alignmentPopup, blockSizePopup, blurPopup, stampSizePopup, cursorKindPopup };
        MouseDown += (s, e) => e.Handled = true;
        MouseUp += (s, e) => e.Handled = true;
        MouseWheel += (s, e) => e.Handled = true;
        MouseLeave += (s, e) => raiseUseEnded();
        foreach(Popup popup in popups) popup.Closed += (s, e) => raiseUseEnded();

        flyoutOpenTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(FlyoutOpenDelay) };
        flyoutOpenTimer.Tick += onFlyoutOpenTick;
        flyoutCloseTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(FlyoutCloseDelay) };
        flyoutCloseTimer.Tick += onFlyoutCloseTick;
        // die Spalte ist ein eigenes Fenster: Mausereignisse dort ebenfalls verbrauchen (nichts erreicht die Zeichenfläche)
        toolFlyoutPanel.MouseDown += (s, e) => e.Handled = true;
        toolFlyoutPanel.MouseUp += (s, e) => e.Handled = true;
        toolFlyoutPanel.MouseWheel += (s, e) => e.Handled = true;
        toolFlyout.Closed += (s, e) => {
            flyoutOwner = null;
            flyoutCloseTimer.Stop();
            raiseUseEnded();
        };
        // versteckt (z. B. beim Bereich-Aufziehen) oder Editor nicht mehr aktiv: Spalte zu
        IsVisibleChanged += (s, e) => {
            if(!IsVisible) {
                CancelToolDrag();
                CloseToolFlyout();
            }
        };
        Loaded += (s, e) => attachHostWindow();
        attachToolDrag();
    }

    /// <summary>Das Menü der Schriftgröße (mit Eingabefeld) wurde geschlossen: Tastaturfokus zurückgeben.</summary>
    public event EventHandler? FocusReturnRequested;

    /// <summary>Die Maus hat die Leiste verlassen bzw. das letzte Menü wurde geschlossen: die Leiste darf neu platziert werden.</summary>
    public event EventHandler? UseEnded;

    /// <summary>
    /// Wird die Leiste gerade bedient (Maus darüber oder ein Menü offen)? Dann bleibt sie stehen, damit kein Knopf unter
    /// der Maus wegrutscht (z. B. wenn „Rückgängig“ den Bereich ändert).
    /// </summary>
    public bool IsInUse => IsMouseOver || IsPopupOpen || IsDraggingTool;

    /// <summary>Ist gerade ein Auswahlmenü oder die Spalte einer Werkzeug-Gruppe offen?</summary>
    public bool IsPopupOpen => popups.Any(p => p.IsOpen) || toolFlyout.IsOpen;

    /// <summary>Ist gerade die Spalte einer Werkzeug-Gruppe ausgeklappt?</summary>
    public bool IsToolFlyoutOpen => toolFlyout.IsOpen;

    /// <summary>
    /// Mit Strg festgehalten (weicht dem Zeiger nicht aus): blauer, doppelt so dicker Rahmen. Der Innenabstand gleicht die
    /// Rahmenstärke aus, die Leiste bleibt also gleich groß.
    /// </summary>
    public bool IsPinned {
        get => pinned;
        set {
            if(pinned == value) return;
            pinned = value;
            toolbarFrame.BorderBrush = value ? pinnedFrameBrush : normalFrameBrush;
            toolbarFrame.BorderThickness = new Thickness(value ? 2 : 1);
            toolbarFrame.Padding = new Thickness(value ? 3 : 4);
        }
    }

    /// <summary>Alle Auswahlmenüs und die Werkzeug-Spalte schließen (z. B. wenn die Leiste versteckt wird).</summary>
    public void ClosePopups() {
        CancelToolDrag();
        foreach(Popup popup in popups) popup.IsOpen = false;
        CloseToolFlyout();
    }

    /// <summary>Ausgeklappte Werkzeug-Spalte schließen (auch eine, die gerade erst öffnen will).</summary>
    public void CloseToolFlyout() {
        flyoutOpenTimer.Stop();
        flyoutCloseTimer.Stop();
        flyoutPending = null;
        if(toolFlyout.IsOpen) toolFlyout.IsOpen = false;
        flyoutOwner = null;
    }

    // ---------- Werkzeug-Gruppen: Ausklappen beim Überfahren ----------
    // Gruppen-Knopf (DataContext = ToolGroupItem) und Spalten-Knopf (DataContext = ToolItem) sind getrennte Vorlagen mit
    // eigenen Handlern, damit Mausgesten (Gedrückthalten → Ziehen zum Umziehen) an beide gehängt werden können.

    private void onGroupButtonMouseEnter(object sender, MouseEventArgs e) {
        if(IsDraggingTool) return;
        if(sender is not Button button) return;
        if(ReferenceEquals(button, flyoutOwner)) {
            flyoutCloseTimer.Stop();
            return;
        }
        flyoutOpenTimer.Stop();
        flyoutPending = null;
        if(button.DataContext is ToolGroupItem group && group.HasFlyout) {
            flyoutPending = button;
            flyoutOpenTimer.Start();
        }
    }

    private void onGroupButtonMouseLeave(object sender, MouseEventArgs e) {
        if(IsDraggingTool) return;
        if(ReferenceEquals(sender, flyoutPending)) {
            flyoutOpenTimer.Stop();
            flyoutPending = null;
        }
        if(ReferenceEquals(sender, flyoutOwner)) restartCloseTimer();
    }

    private void onFlyoutMouseEnter(object sender, MouseEventArgs e) {
        if(IsDraggingTool) return;
        flyoutCloseTimer.Stop();
    }

    private void onFlyoutMouseLeave(object sender, MouseEventArgs e) {
        if(IsDraggingTool) return;
        if(toolFlyout.IsOpen) restartCloseTimer();
    }

    private void restartCloseTimer() {
        flyoutCloseTimer.Stop();
        flyoutCloseTimer.Start();
    }

    private void onFlyoutOpenTick(object? sender, EventArgs e) {
        flyoutOpenTimer.Stop();
        if(IsDraggingTool) {
            onDragFlyoutOpenTick();
            return;
        }
        Button? button = flyoutPending;
        flyoutPending = null;
        // nicht, während eine Maustaste gedrückt ist (Klick bzw. später Ziehen) oder die Leiste nicht zu sehen ist
        if(button == null || !button.IsMouseOver || !IsVisible || Mouse.LeftButton == MouseButtonState.Pressed) return;
        if(button.DataContext is ToolGroupItem group && group.HasFlyout) openToolFlyout(button, group);
    }

    private void onFlyoutCloseTick(object? sender, EventArgs e) {
        flyoutCloseTimer.Stop();
        if(IsDraggingTool) {
            onDragFlyoutCloseTick();
            return;
        }
        if(flyoutOwner?.IsMouseOver == true || toolFlyoutPanel.IsMouseOver) return;
        CloseToolFlyout();
    }

    /// <summary>
    /// Spalte unter (bzw. ohne Platz am Monitor: über) dem Knopf öffnen, ohne Lücke zum Knopf und mit den Spalten-Knöpfen
    /// genau unter ihm. Immer nur eine Spalte: eine andere offene wird vorher geschlossen.
    /// </summary>
    private void openToolFlyout(Button owner, ToolGroupItem group) {
        CloseToolFlyout();
        toolFlyoutItems.ItemsSource = group.FlyoutTools;
        toolFlyout.PlacementTarget = owner;
        toolFlyout.Placement = flyoutOpensDown(owner, group.FlyoutTools.Count) ? PlacementMode.Bottom : PlacementMode.Top;
        // Rahmen (1) + Innenabstand (4) + Rand des Knopfs (1) der Spalte: ihre Knöpfe stehen genau unter dem Gruppen-Knopf
        toolFlyout.HorizontalOffset = -(toolFlyoutPanel.BorderThickness.Left + toolFlyoutPanel.Padding.Left + 1);
        toolFlyout.VerticalOffset = 0;
        flyoutOwner = owner;
        toolFlyout.IsOpen = true;
    }

    /// <summary>Passt die Spalte unter den Knopf (Monitor des Knopfs, physische Pixel)?</summary>
    private bool flyoutOpensDown(Button owner, int count) {
        if(PresentationSource.FromVisual(owner) == null) return true;
        toolFlyoutPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double height = toolFlyoutPanel.DesiredSize.Height;
        // vor dem ersten Öffnen sind die Einträge evtl. noch nicht erzeugt: aus den festen Maßen rechnen
        if(height < 1) height = count * (owner.ActualHeight + 2) + 2 * (toolFlyoutPanel.BorderThickness.Top + toolFlyoutPanel.Padding.Top);
        Point top = owner.PointToScreen(new Point(0, 0));
        Point bottom = owner.PointToScreen(new Point(owner.ActualWidth, owner.ActualHeight));
        double scale = VisualTreeHelper.GetDpi(owner).DpiScaleY;
        POINT center = new POINT { X = (int)Math.Round((top.X + bottom.X) / 2), Y = (int)Math.Round((top.Y + bottom.Y) / 2) };
        IntPtr monitor = User32.MonitorFromPoint(center, User32.MONITOR_DEFAULTTONEAREST);
        MONITORINFOEX info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if(monitor == IntPtr.Zero || !User32.GetMonitorInfo(monitor, ref info)) return true;
        return ToolbarPlacement.FlyoutOpensDown(top.Y, bottom.Y, height * scale, info.rcMonitor.Top, info.rcMonitor.Bottom);
    }

    private void onFlyoutToolClick(object sender, RoutedEventArgs e) {
        if(sender is not FrameworkElement element || element.DataContext is not ToolItem item) return;
        CloseToolFlyout();
        // wird aktiv und damit das gezeigte Werkzeug der Gruppe (rückt in die Leiste)
        if(DataContext is EditorViewModel viewModel) viewModel.SelectTool(item.Tool);
    }

    private void attachHostWindow() {
        Window? window = Window.GetWindow(this);
        if(window == null || ReferenceEquals(window, hostWindow)) return;
        if(hostWindow != null) hostWindow.Deactivated -= onHostWindowDeactivated;
        hostWindow = window;
        hostWindow.Deactivated += onHostWindowDeactivated;
    }

    private void onHostWindowDeactivated(object? sender, EventArgs e) {
        CancelToolDrag();
        CloseToolFlyout();
    }

    private static Brush createBrush(Color color) {
        SolidColorBrush brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void raiseUseEnded() {
        if(!IsInUse) UseEnded?.Invoke(this, EventArgs.Empty);
    }

    private void onChoiceClick(object sender, RoutedEventArgs e) {
        if(sender is FrameworkElement element && element.DataContext is OptionChoice choice && DataContext is EditorViewModel viewModel) {
            viewModel.ApplyChoice(choice);
        }
        ClosePopups();
    }

    private void onFontSizePopupOpened(object? sender, EventArgs e) {
        if(DataContext is EditorViewModel viewModel) fontSizeInput.Text = viewModel.CurrentFontSizeValueText;
        fontSizeInput.SelectAll();
    }

    private void onFontSizePopupClosed(object? sender, EventArgs e) {
        // nur wenn der Fokus im Eingabefeld lag (bzw. mit dem Menü verloren ging); Klicks auf Einträge lassen ihn, wo er ist
        if(fontSizeInput.IsKeyboardFocusWithin || Keyboard.FocusedElement == null) {
            FocusReturnRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Enter übernimmt die eigene Größe (ungültige Eingabe: Feld bleibt offen, Text markiert), Esc schließt.</summary>
    private void onFontSizeInputKeyDown(object sender, KeyEventArgs e) {
        if(e.Key == Key.Escape) {
            e.Handled = true;
            ClosePopups();
            return;
        }
        if(e.Key != Key.Enter) return;
        e.Handled = true;
        if(DataContext is EditorViewModel viewModel && viewModel.ApplyFontSizeInput(fontSizeInput.Text)) {
            ClosePopups();
            return;
        }
        fontSizeInput.SelectAll();
    }
}
