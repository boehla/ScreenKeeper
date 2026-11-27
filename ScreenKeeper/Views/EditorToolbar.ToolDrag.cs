using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenKeeper.Services;
using ScreenKeeper.Services.Native;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Views;

/// <summary>Ein Werkzeug wurde per Maus auf ein Ziel gezogen und losgelassen (das Fenster wendet es an und speichert).</summary>
public sealed class ToolDropEventArgs : EventArgs {
    public ToolDropEventArgs(string key, ToolDropTarget target) {
        Key = key;
        Target = target;
    }

    public string Key { get; }

    public ToolDropTarget Target { get; }
}

/// <summary>
/// Umziehen von Werkzeugen per Maus (ab 0.17), wie im Android-Launcher: Linke Taste <see cref="ToolDragHoldDelay"/> ms
/// auf einem Werkzeug-Knopf (Leiste oder Spalte) halten, ohne sich mehr als <see cref="holdTolerance"/> zu bewegen →
/// der Knopf „hebt ab“: die Leiste übernimmt den Mausfang (der Knopf verliert ihn und klickt beim Loslassen nicht), ein
/// vergrößertes, halbtransparentes Abbild folgt dem Zeiger, der Ursprungsknopf wird abgedunkelt. Davor bleibt alles ein
/// normaler Klick. Die Ziel-Entscheidung trifft <see cref="ToolDragTargeting"/> aus den Knopf-Rechtecken (in DIPs der
/// Leiste, auch für die Spalte, die ein eigenes Fenster ist). Esc, Rechtsklick, Fensterwechsel oder Verlust des Mausfangs
/// brechen ab.
/// </summary>
public partial class EditorToolbar {
    /// <summary>So lange muss ein Werkzeug-Knopf gedrückt bleiben, bis er sich ziehen lässt (ms).</summary>
    public const int ToolDragHoldDelay = 400;

    /// <summary>Vergrößerung des Abbilds am Zeiger.</summary>
    public const double DragGhostScale = 1.25;

    // so weit (DIPs) darf die Maus beim Gedrückthalten verrutschen, ohne dass das Abheben entfällt
    private const double holdTolerance = 6;
    private const double draggedOpacity = 0.35;

    private DispatcherTimer? holdTimer;
    // gedrückter Werkzeug-Knopf, der auf das Abheben wartet, und die Stelle des Drückens (DIPs im Knopf)
    private Button? holdButton;
    private Point holdStart;
    // gezogenes Werkzeug (null = kein Ziehen), Knopf, von dem es kam, aktuelles Ziel
    private string? dragKey;
    private Button? dragSource;
    private ToolDropTarget dragTarget = ToolDropTarget.None;
    // Gruppe, deren Spalte beim Ziehen nach FlyoutOpenDelay ausklappen soll
    private int dragFlyoutPending = -1;
    private bool releasingDragCapture;

    /// <summary>Wird ein Werkzeug gerade gezogen?</summary>
    public bool IsDraggingTool => dragKey != null;

    /// <summary>Gezogenes Werkzeug auf ein Ziel losgelassen (nur bei einem Ziel, das etwas ändert).</summary>
    public event EventHandler<ToolDropEventArgs>? ToolDropped;

    /// <summary>Laufendes Ziehen (bzw. wartendes Gedrückthalten) abbrechen; nichts ändert sich.</summary>
    public void CancelToolDrag() {
        stopHold();
        if(dragKey != null) endToolDrag(false);
    }

    private void attachToolDrag() {
        holdTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(ToolDragHoldDelay) };
        holdTimer.Tick += onHoldTick;
        // während des Ziehens hat die Leiste den Mausfang: alle Mausereignisse kommen hier an (auch über der Spalte)
        PreviewMouseMove += (s, e) => {
            if(dragKey == null) return;
            e.Handled = true;
            updateToolDrag();
        };
        PreviewMouseLeftButtonUp += (s, e) => {
            if(dragKey == null) return;
            e.Handled = true;
            endToolDrag(true);
        };
        PreviewMouseDown += (s, e) => {
            if(dragKey == null || e.ChangedButton == MouseButton.Left) return;
            // Rechtsklick (oder mittlere Taste) bricht ab
            e.Handled = true;
            endToolDrag(false);
        };
        LostMouseCapture += (s, e) => {
            if(dragKey != null && !releasingDragCapture && ReferenceEquals(e.OriginalSource, this)) endToolDrag(false);
        };
    }

    // ---------- Gedrückthalten (an beiden Knopf-Vorlagen) ----------

    private void onToolButtonPreviewDown(object sender, MouseButtonEventArgs e) {
        if(dragKey != null || sender is not Button button || getToolKey(button) == null) return;
        // nicht behandeln: der Knopf soll wie bisher drücken und klicken, solange nicht abgehoben wird
        holdButton = button;
        holdStart = e.GetPosition(button);
        holdTimer?.Stop();
        holdTimer?.Start();
    }

    private void onToolButtonPreviewMove(object sender, MouseEventArgs e) {
        if(holdButton == null || !ReferenceEquals(sender, holdButton)) return;
        Vector moved = e.GetPosition(holdButton) - holdStart;
        if(Math.Abs(moved.X) > holdTolerance || Math.Abs(moved.Y) > holdTolerance) stopHold();
    }

    private void onToolButtonPreviewUp(object sender, MouseButtonEventArgs e) {
        // vor dem Abheben losgelassen: normaler Klick
        stopHold();
    }

    private void stopHold() {
        holdTimer?.Stop();
        holdButton = null;
    }

    private void onHoldTick(object? sender, EventArgs e) {
        holdTimer?.Stop();
        Button? button = holdButton;
        holdButton = null;
        if(button == null || dragKey != null || Mouse.LeftButton != MouseButtonState.Pressed || !IsVisible) return;
        if(PresentationSource.FromVisual(button) == null) return;
        beginToolDrag(button);
    }

    // ---------- Ziehen ----------

    private void beginToolDrag(Button button) {
        string? key = getToolKey(button);
        if(key == null || DataContext is not EditorViewModel) return;
        dragKey = key;
        dragSource = button;
        dragTarget = ToolDropTarget.None;
        dragFlyoutPending = -1;
        flyoutPending = null;
        flyoutOpenTimer.Stop();
        // Leiste übernimmt den Mausfang: der Knopf verliert ihn (kein Klick beim Loslassen), die Fläche bekommt nichts
        if(!CaptureMouse()) {
            dragKey = null;
            dragSource = null;
            return;
        }
        ToolTipService.SetIsEnabled(button, false);
        if(button.ToolTip is ToolTip tip) tip.IsOpen = false;

        dragGhostIcon.Data = getToolIcon(button);
        dragGhost.PlacementTarget = this;
        showGhostOnTop();
        applyDragDim();
        updateToolDrag();
        Log.Info($"Werkzeugleiste: „{key}“ wird gezogen");
    }

    /// <summary>Ziel zur Mausposition ermitteln, Spalten auf-/zuklappen, Hervorhebung und Abbild nachziehen.</summary>
    private void updateToolDrag() {
        if(dragKey == null || DataContext is not EditorViewModel viewModel) return;
        Point pointer = getPointer();
        ToolDragGeometry geometry = buildDragGeometry();
        dragTarget = ToolDragTargeting.Find(viewModel.ToolLayout.Groups, dragKey, pointer, geometry);
        updateDragFlyout(pointer, geometry, viewModel.ToolLayout.Groups);
        updateDragMarkers(geometry);
        moveGhost(pointer);
    }

    private void endToolDrag(bool drop) {
        if(dragKey == null) return;
        string key = dragKey;
        if(drop) updateToolDrag();
        ToolDropTarget target = drop ? dragTarget : ToolDropTarget.None;
        applyDragDim(false);
        if(dragSource != null) dragSource.ClearValue(ToolTipService.IsEnabledProperty);
        dragKey = null;
        dragSource = null;
        dragTarget = ToolDropTarget.None;
        dragFlyoutPending = -1;
        dragGhost.IsOpen = false;
        hideDragMarkers();
        releasingDragCapture = true;
        try {
            if(IsMouseCaptured) ReleaseMouseCapture();
        } finally {
            releasingDragCapture = false;
        }
        CloseToolFlyout();
        if(target.Kind != ToolDropKind.None) {
            ToolDropped?.Invoke(this, new ToolDropEventArgs(key, target));
        } else {
            Log.Info($"Werkzeugleiste: Ziehen von „{key}“ {(drop ? "ohne Ziel beendet" : "abgebrochen")}");
        }
        raiseUseEnded();
    }

    /// <summary>
    /// Spalten beim Ziehen: Liegt die Mitte eines Gruppen-Knopfs mit Spalte unter dem Zeiger, klappt dessen Spalte nach
    /// <see cref="FlyoutOpenDelay"/> aus (auch die eigene, zum Umsortieren); eine offene bleibt, solange der Zeiger auf
    /// ihrem Knopf oder in ihr ist, sonst schließt sie nach <see cref="FlyoutCloseDelay"/>.
    /// </summary>
    private void updateDragFlyout(Point pointer, ToolDragGeometry geometry, IReadOnlyList<ToolbarGroup> groups) {
        int open = geometry.FlyoutGroup;
        if(open >= 0) {
            bool keep = (open < geometry.Buttons.Count && geometry.Buttons[open].Contains(pointer)) || geometry.FlyoutPanel.Contains(pointer);
            if(keep) {
                flyoutCloseTimer.Stop();
            } else if(!flyoutCloseTimer.IsEnabled) {
                flyoutCloseTimer.Start();
            }
        }
        int hover = dragTarget.HoverGroup;
        bool wanted = hover >= 0 && hover != open && hover < groups.Count && !groups[hover].IsSingle;
        if(!wanted) {
            dragFlyoutPending = -1;
            flyoutOpenTimer.Stop();
            return;
        }
        if(dragFlyoutPending == hover) return;
        dragFlyoutPending = hover;
        flyoutOpenTimer.Stop();
        flyoutOpenTimer.Start();
    }

    /// <summary>Öffnen-Timer beim Ziehen: Spalte der Gruppe unter dem Zeiger ausklappen, wenn er noch dort ist.</summary>
    private void onDragFlyoutOpenTick() {
        int group = dragFlyoutPending;
        dragFlyoutPending = -1;
        if(group < 0 || dragTarget.HoverGroup != group) return;
        Button? owner = getGroupButton(group);
        if(owner?.DataContext is not ToolGroupItem item || !item.HasFlyout) return;
        openToolFlyout(owner, item);
        // erst nach dem Erzeugen der Einträge abdunkeln und messen
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
            if(dragKey == null) return;
            applyDragDim();
            updateToolDrag();
        }));
        // das neue Spalten-Fenster liegt sonst über dem Abbild
        showGhostOnTop();
    }

    /// <summary>Schließen-Timer beim Ziehen: nur schließen, wenn der Zeiger weder auf dem Knopf noch in der Spalte ist.</summary>
    private void onDragFlyoutCloseTick() {
        ToolDragGeometry geometry = buildDragGeometry();
        Point pointer = getPointer();
        int open = geometry.FlyoutGroup;
        if(open >= 0 && ((open < geometry.Buttons.Count && geometry.Buttons[open].Contains(pointer)) || geometry.FlyoutPanel.Contains(pointer))) return;
        CloseToolFlyout();
        updateToolDrag();
    }

    private void showGhostOnTop() {
        dragGhost.IsOpen = false;
        dragGhost.IsOpen = true;
        moveGhost(getPointer());
    }

    /// <summary>Abbild so neben den Zeiger setzen, wie der Knopf gegriffen wurde (vergrößert).</summary>
    private void moveGhost(Point pointer) {
        dragGhost.HorizontalOffset = pointer.X - holdStart.X * DragGhostScale;
        dragGhost.VerticalOffset = pointer.Y - holdStart.Y * DragGhostScale;
    }

    private void updateDragMarkers(ToolDragGeometry geometry) {
        hideDragMarkers();
        ToolDropTarget target = dragTarget;
        // die Rechtecke sind in DIPs der Leiste, der Canvas beginnt an der linken Kante der Werkzeug-Knöpfe
        Point origin = dragMarkers.TransformToAncestor(this).Transform(new Point(0, 0));
        if(target.Kind == ToolDropKind.Group && target.GroupIndex >= 0 && target.GroupIndex < geometry.Buttons.Count) {
            Rect button = geometry.Buttons[target.GroupIndex];
            button.Inflate(1, 1);
            Canvas.SetLeft(dropHighlight, button.Left - origin.X);
            Canvas.SetTop(dropHighlight, button.Top - origin.Y);
            dropHighlight.Width = button.Width;
            dropHighlight.Height = button.Height;
            dropHighlight.Visibility = Visibility.Visible;
            if(target.FlyoutInsertIndex >= 0) showFlyoutInsertMarker(target.FlyoutInsertIndex);
            return;
        }
        if(target.Kind == ToolDropKind.Gap && geometry.Buttons.Count > 0) {
            int index = target.ToolbarIndex;
            IReadOnlyList<Rect> buttons = geometry.Buttons;
            double x;
            if(index <= 0) {
                x = buttons[0].Left - 1;
            } else if(index >= buttons.Count) {
                x = buttons[buttons.Count - 1].Right + 1;
            } else {
                x = (buttons[index - 1].Right + buttons[index].Left) / 2;
            }
            Canvas.SetLeft(dropGapMarker, x - origin.X - dropGapMarker.Width / 2);
            Canvas.SetTop(dropGapMarker, buttons[0].Top - origin.Y);
            dropGapMarker.Height = buttons[0].Height;
            dropGapMarker.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Waagrechter Strich in der Spalte vor dem Eintrag <paramref name="index"/> (bzw. hinter dem letzten).</summary>
    private void showFlyoutInsertMarker(int index) {
        List<Rect> items = getFlyoutButtons().Select(b => b.TransformToAncestor(toolFlyoutContent).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight))).ToList();
        if(items.Count == 0) return;
        double y;
        if(index <= 0) {
            y = items[0].Top - 1;
        } else if(index >= items.Count) {
            y = items[items.Count - 1].Bottom + 1;
        } else {
            y = (items[index - 1].Bottom + items[index].Top) / 2;
        }
        flyoutInsertMarker.Width = items[0].Width;
        Canvas.SetLeft(flyoutInsertMarker, items[0].Left);
        Canvas.SetTop(flyoutInsertMarker, y - flyoutInsertMarker.Height / 2);
        flyoutInsertMarker.Visibility = Visibility.Visible;
    }

    private void hideDragMarkers() {
        dropHighlight.Visibility = Visibility.Collapsed;
        dropGapMarker.Visibility = Visibility.Collapsed;
        flyoutInsertMarker.Visibility = Visibility.Collapsed;
    }

    /// <summary>Knöpfe des gezogenen Werkzeugs (in der Leiste als gezeigtes einer Gruppe bzw. in der Spalte) abdunkeln.</summary>
    private void applyDragDim(bool on = true) {
        foreach(Button button in getGroupButtons().Concat(getFlyoutButtons())) {
            if(on && dragKey != null && getToolKey(button) == dragKey) {
                button.Opacity = draggedOpacity;
            } else {
                button.ClearValue(OpacityProperty);
            }
        }
    }

    /// <summary>Lage aller Knöpfe in DIPs der Leiste (die Spalte über Bildschirmkoordinaten umgerechnet).</summary>
    private ToolDragGeometry buildDragGeometry() {
        List<Rect> buttons = getGroupButtons().Select(b => b.TransformToAncestor(this).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight))).ToList();
        Rect area = Rect.Empty;
        if(buttons.Count > 0) {
            // von der linken Leistenkante bis kurz hinter den letzten Werkzeug-Knopf, über die ganze Höhe der Leiste
            double right = buttons[buttons.Count - 1].Right + 1;
            area = new Rect(0, 0, Math.Max(0, right), ActualHeight);
        }
        int flyoutGroup = -1;
        List<Rect> flyoutItems = new List<Rect>();
        Rect panel = Rect.Empty;
        if(toolFlyout.IsOpen && flyoutOwner?.DataContext is ToolGroupItem owner && PresentationSource.FromVisual(toolFlyoutPanel) != null) {
            flyoutGroup = owner.LayoutIndex;
            flyoutItems = getFlyoutButtons().Select(toToolbarRect).ToList();
            panel = toToolbarRect(toolFlyoutPanel);
        }
        return new ToolDragGeometry(buttons, area, flyoutGroup, flyoutItems, panel);
    }

    private Rect toToolbarRect(FrameworkElement element) {
        Point topLeft = PointFromScreen(element.PointToScreen(new Point(0, 0)));
        Point bottomRight = PointFromScreen(element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
        return new Rect(topLeft, bottomRight);
    }

    /// <summary>Zeiger in DIPs der Leiste (auch außerhalb, über GetCursorPos).</summary>
    private Point getPointer() {
        if(PresentationSource.FromVisual(this) == null || !User32.GetCursorPos(out POINT point)) return Mouse.GetPosition(this);
        return PointFromScreen(new Point(point.X, point.Y));
    }

    private List<Button> getGroupButtons() {
        List<Button> result = new List<Button>();
        for(int i = 0; i < tools.Items.Count; i++) {
            Button? button = getGroupButton(i);
            if(button != null) result.Add(button);
        }
        return result;
    }

    private Button? getGroupButton(int index) {
        return findButton(tools.ItemContainerGenerator.ContainerFromIndex(index));
    }

    private List<Button> getFlyoutButtons() {
        List<Button> result = new List<Button>();
        if(!toolFlyout.IsOpen) return result;
        for(int i = 0; i < toolFlyoutItems.Items.Count; i++) {
            Button? button = findButton(toolFlyoutItems.ItemContainerGenerator.ContainerFromIndex(i));
            if(button != null && PresentationSource.FromVisual(button) != null) result.Add(button);
        }
        return result;
    }

    private static Button? findButton(DependencyObject? container) {
        if(container == null || VisualTreeHelper.GetChildrenCount(container) == 0) return null;
        return VisualTreeHelper.GetChild(container, 0) as Button;
    }

    /// <summary>Werkzeug eines Knopfs: Gruppen-Knopf → sein gezeigtes, Spalten-Knopf → seins.</summary>
    private static string? getToolKey(Button button) {
        if(button.DataContext is ToolGroupItem group) return group.Shown.Tool.Key;
        if(button.DataContext is ToolItem item) return item.Tool.Key;
        return null;
    }

    private static Geometry? getToolIcon(Button button) {
        if(button.DataContext is ToolGroupItem group) return group.Icon;
        if(button.DataContext is ToolItem item) return item.Icon;
        return null;
    }
}
