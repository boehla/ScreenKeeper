using System.Windows;
using ScreenKeeper.Models;
using ScreenKeeper.Resources;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.17.0, Schritt 3: Werkzeuge per Maus umziehen. Die Ziel-Entscheidung (<see cref="ToolDragTargeting"/>) ist UI-frei:
/// Knopf-Rechtecke und Zeiger rein, Ziel raus; abgelegt wird über <see cref="ToolbarLayout.Drop"/>. Das Layout wird nach
/// jedem Umziehen sofort gespeichert, „Werkzeugleiste zurücksetzen“ in den Einstellungen stellt den Standard her.
/// </summary>
public class Version0170ToolDragTests {
    // Leiste wie im Editor: Knöpfe 34 breit mit 1 px Rand je Seite, ab x = 5 (Rahmen + Innenabstand); Spalte darunter
    private const double buttonSize = 34;
    private const double step = 36;
    private const double left = 5;
    private const double top = 5;

    private static Rect button(int index) => new Rect(left + 1 + index * step, top, buttonSize, buttonSize);

    private static Point center(int index) => new Point(button(index).Left + buttonSize / 2, top + buttonSize / 2);

    private static Rect flyoutItem(int group, int index) => new Rect(button(group).Left, top + buttonSize + 6 + index * step, buttonSize, buttonSize);

    private static ToolDragGeometry geometry(IReadOnlyList<ToolbarGroup> groups, int flyoutGroup = -1) {
        List<Rect> buttons = Enumerable.Range(0, groups.Count).Select(button).ToList();
        Rect area = new Rect(0, 0, buttons[^1].Right + 1, buttonSize + 2 * top);
        if(flyoutGroup < 0) return new ToolDragGeometry(buttons, area, -1, new List<Rect>(), Rect.Empty);
        int count = groups[flyoutGroup].FlyoutTools.Count;
        List<Rect> items = Enumerable.Range(0, count).Select(i => flyoutItem(flyoutGroup, i)).ToList();
        Rect panel = new Rect(items[0].Left - 6, top + buttonSize, buttonSize + 12, count * step + 10);
        return new ToolDragGeometry(buttons, area, flyoutGroup, items, panel);
    }

    private static ToolDropTarget find(ToolbarLayout layout, string key, Point pointer, int flyoutGroup = -1) {
        return ToolDragTargeting.Find(layout.Groups, key, pointer, geometry(layout.Groups, flyoutGroup));
    }

    private static string[][] keys(IReadOnlyList<ToolbarGroup> groups) => groups.Select(g => g.Tools.ToArray()).ToArray();

    private static EditorViewModel create(AppSettings? settings = null) {
        CaptureDocument document = new CaptureDocument {
            VirtualScreen = new PixelRect(0, 0, 400, 300),
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = new PixelRect(0, 0, 400, 300), Primary = true } }
        };
        return new EditorViewModel(document, TestImages.CreatePattern(400, 300), new TestEditorHost(), settings ?? new AppSettings());
    }

    // ---------- Ziel-Ermittlung in der Leiste ----------

    [Fact]
    public void OnButtonCenter_TargetIsThatGroup_AtTheEnd() {
        ToolbarLayout layout = new ToolbarLayout();
        ToolDropTarget target = find(layout, HighlightTool.ToolKey, center(2));
        Assert.Equal(ToolDropKind.Group, target.Kind);
        Assert.Equal(2, target.GroupIndex);
        Assert.Equal(2, target.IndexInGroup);
        Assert.Equal(2, target.HoverGroup);
        Assert.Equal(-1, target.FlyoutInsertIndex);
        // auch ein Einzel-Knopf („Auswahl“) ist ein Ziel (wird zur Gruppe); mittlere Hälfte des Knopfs zählt
        ToolDropTarget onSingle = find(layout, EllipseTool.ToolKey, new Point(button(1).Left + buttonSize * 0.26, 20));
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 1, 1) { HoverGroup = 1 }, onSingle);

        Assert.True(layout.Drop(HighlightTool.ToolKey, target));
        Assert.Equal(new[] { "rectangle", "ellipse", "highlight" }, layout.Groups[2].Tools);
        // der Marker-Stift bleibt in der alten Gruppe zurück
        Assert.Equal(new[] { "markerPen" }, layout.Groups[4].Tools);
        Assert.Equal(9, layout.Groups.Count);
    }

    [Fact]
    public void GapZones_LeftRightOfButtons_BetweenAndAtTheEdges() {
        ToolbarLayout layout = new ToolbarLayout();
        string key = EllipseTool.ToolKey;
        Rect b3 = button(3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 3), find(layout, key, new Point(b3.Left + buttonSize * 0.2, 20)));
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 4), find(layout, key, new Point(b3.Right - buttonSize * 0.2, 20)));
        // im Rand zwischen zwei Knöpfen
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 4), find(layout, key, new Point(b3.Right + 1, 20)));
        // linker Rand der Leiste und hinter dem letzten Werkzeug-Knopf
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 0), find(layout, key, new Point(1, 20)));
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 9), find(layout, key, new Point(button(8).Right + 0.5, 20)));
        // auch im Innenabstand oberhalb der Knöpfe
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 0), find(layout, key, new Point(button(0).Left + 2, 1)));

        Assert.True(layout.Drop(key, find(layout, key, new Point(1, 20))));
        Assert.Equal(new[] { "ellipse" }, layout.Groups[0].Tools);
        Assert.Equal(new[] { "rectangle" }, layout.Groups[3].Tools);
        Assert.Equal(10, layout.Groups.Count);
    }

    [Fact]
    public void OwnButton_AndGapsBesideOwnSingleButton_AreNoTarget() {
        ToolbarLayout layout = new ToolbarLayout();
        // „Auswahl“ (Einzel-Knopf, Index 1; ab dem Marker-Stift ist der Textmarker kein Einzel-Knopf mehr)
        string key = ObjectSelectTool.ToolKey;
        // eigener Knopf: kein Ziel, seine Spalte (hier keine) dürfte aber ausklappen
        ToolDropTarget own = find(layout, key, center(1));
        Assert.Equal(ToolDropKind.None, own.Kind);
        Assert.Equal(1, own.HoverGroup);
        Assert.Equal(ToolDropKind.None, find(layout, key, new Point(button(1).Left + 2, 20)).Kind);
        Assert.Equal(ToolDropKind.None, find(layout, key, new Point(button(1).Right - 2, 20)).Kind);
        Assert.Equal(ToolDropKind.None, find(layout, key, new Point(button(0).Right - 2, 20)).Kind);
        // eine Lücke weiter verschiebt den Knopf
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 3), find(layout, key, new Point(button(2).Right - 2, 20)));
        // eigene Gruppe mit mehreren Werkzeugen: auf den Knopf = nichts, in die Lücke daneben = herauslösen
        Assert.Equal(ToolDropKind.None, find(layout, ArrowTool.ToolKey, center(3)).Kind);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 3), find(layout, LineTool.ToolKey, new Point(button(3).Left + 2, 20)));
    }

    [Fact]
    public void OutsideToolbar_FromGroup_OwnButtonRightOfOldGroup_SingleCancels() {
        ToolbarLayout layout = new ToolbarLayout();
        Point below = new Point(center(2).X, 300);
        ToolDropTarget free = find(layout, EllipseTool.ToolKey, below);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Free, ToolbarIndex: 3), free);
        // Optionsbereich und Aktions-Knöpfe rechts vom Werkzeugbereich sind kein Ziel: zählt wie „ins Freie“
        Point options = new Point(button(8).Right + 60, 20);
        Assert.Equal(free, find(layout, EllipseTool.ToolKey, options));
        Assert.Equal(ToolDropTarget.None, find(layout, ObjectSelectTool.ToolKey, below));
        Assert.Equal(ToolDropTarget.None, find(layout, ObjectSelectTool.ToolKey, options));

        Assert.True(layout.Drop(EllipseTool.ToolKey, free));
        Assert.Equal(new[] { "rectangle" }, layout.Groups[2].Tools);
        Assert.Equal(new[] { "ellipse" }, layout.Groups[3].Tools);
        Assert.Equal(new[] { "arrow", "line", "freehand" }, layout.Groups[4].Tools);
        // das gezeigte Werkzeug aus der Gruppe gezogen: die Gruppe zeigt danach ihr erstes übriges
        Assert.True(layout.Drop(ArrowTool.ToolKey, find(layout, ArrowTool.ToolKey, below)));
        Assert.Equal("line", layout.Groups[4].Shown);
        Assert.Equal(new[] { "arrow" }, layout.Groups[5].Tools);
    }

    [Fact]
    public void UnknownToolOrMismatchedButtons_NoTarget_NoneDropChangesNothing() {
        ToolbarLayout layout = new ToolbarLayout();
        Assert.Equal(ToolDropTarget.None, find(layout, "nix", center(2)));
        ToolDragGeometry short1 = new ToolDragGeometry(new List<Rect> { button(0) }, new Rect(0, 0, 400, 44), -1, new List<Rect>(), Rect.Empty);
        Assert.Equal(ToolDropTarget.None, ToolDragTargeting.Find(layout.Groups, EllipseTool.ToolKey, center(0), short1));
        int changed = 0;
        layout.Changed += (s, e) => changed++;
        Assert.False(layout.Drop(EllipseTool.ToolKey, ToolDropTarget.None));
        Assert.Equal(0, changed);
    }

    // ---------- Spalte ----------

    [Fact]
    public void FlyoutIndex_MapsToGroupIndex_WithoutTheShownTool() {
        ToolbarGroup lines = new ToolbarGroup(new[] { "arrow", "line", "freehand" });
        // Spalte: line, freehand
        Assert.Equal(1, ToolDragTargeting.FlyoutToGroupIndex(lines, 0));
        Assert.Equal(2, ToolDragTargeting.FlyoutToGroupIndex(lines, 1));
        Assert.Equal(3, ToolDragTargeting.FlyoutToGroupIndex(lines, 2));
        ToolbarGroup middle = new ToolbarGroup(new[] { "arrow", "line", "freehand" }, "line");
        // Spalte: arrow, freehand
        Assert.Equal(0, ToolDragTargeting.FlyoutToGroupIndex(middle, 0));
        Assert.Equal(2, ToolDragTargeting.FlyoutToGroupIndex(middle, 1));
        Assert.Equal(3, ToolDragTargeting.FlyoutToGroupIndex(middle, 2));
    }

    [Fact]
    public void InFlyout_InsertLineByHeight_OtherTool() {
        ToolbarLayout layout = new ToolbarLayout();
        layout.Show(LineTool.ToolKey);
        // Spalte der Striche: arrow, freehand
        double x = center(3).X;
        // gezogen wird „Auswahl“ (Einzel-Knopf)
        string key = ObjectSelectTool.ToolKey;
        ToolDropTarget above = find(layout, key, new Point(x, flyoutItem(3, 0).Top + 5), 3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 3, 0) { FlyoutInsertIndex = 0 }, above);
        ToolDropTarget between = find(layout, key, new Point(x, flyoutItem(3, 0).Bottom - 5), 3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 3, 2) { FlyoutInsertIndex = 1 }, between);
        ToolDropTarget last = find(layout, key, new Point(x, flyoutItem(3, 1).Bottom + 2), 3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 3, 3) { FlyoutInsertIndex = 2 }, last);
        // die Spalte hat Vorrang vor der Leiste, wo sie über ihr liegt (unterer Innenabstand)
        Assert.Equal(0, find(layout, key, new Point(x, top + buttonSize + 2), 3).FlyoutInsertIndex);
        // ohne offene Spalte zählt dieselbe Stelle unterhalb der Leiste als „ins Freie“ (Einzel-Knopf: kein Ziel)
        Assert.Equal(ToolDropTarget.None, find(layout, key, new Point(x, flyoutItem(3, 1).Top)));
        // ein Werkzeug aus einer Gruppe mit mehreren (Textmarker) wird dort zum eigenen Knopf
        Assert.Equal(ToolDropKind.Free, find(layout, HighlightTool.ToolKey, new Point(x, flyoutItem(3, 1).Top)).Kind);

        Assert.True(layout.Drop(key, between));
        Assert.Equal(new[] { "arrow", "line", "object", "freehand" }, layout.Groups[2].Tools);
        // die Zielgruppe zeigt weiter ihr Werkzeug
        Assert.Equal("line", layout.Groups[2].Shown);
    }

    [Fact]
    public void InOwnFlyout_Reorders_PlacesBesideItselfAreNoTarget() {
        ToolbarLayout layout = new ToolbarLayout();
        double x = center(3).X;
        // Spalte: line, freehand; „freehand“ (aus der Spalte) ganz nach oben
        ToolDropTarget up = find(layout, FreehandTool.ToolKey, new Point(x, flyoutItem(3, 0).Top + 2), 3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 3, 1) { FlyoutInsertIndex = 0 }, up);
        Assert.Equal(ToolDropTarget.None, find(layout, FreehandTool.ToolKey, new Point(x, flyoutItem(3, 1).Top + 2), 3));
        Assert.Equal(ToolDropTarget.None, find(layout, FreehandTool.ToolKey, new Point(x, flyoutItem(3, 1).Bottom), 3));
        Assert.True(layout.Drop(FreehandTool.ToolKey, up));
        Assert.Equal(new[] { "arrow", "freehand", "line" }, layout.Groups[3].Tools);

        // das gezeigte Werkzeug (vom Leisten-Knopf) in die eigene Spalte ans Ende: bleibt gezeigt
        ToolDropTarget end = find(layout, ArrowTool.ToolKey, new Point(x, flyoutItem(3, 1).Bottom + 2), 3);
        Assert.Equal(new ToolDropTarget(ToolDropKind.Group, 3, 3) { FlyoutInsertIndex = 2 }, end);
        Assert.True(layout.Drop(ArrowTool.ToolKey, end));
        Assert.Equal(new[] { "freehand", "line", "arrow" }, layout.Groups[3].Tools);
        Assert.Equal("arrow", layout.Groups[3].Shown);
    }

    // ---------- Editor: aktives Werkzeug, Tooltip ----------

    [Fact]
    public void Drop_ActiveToolStaysActiveAndShown_DraggedToolNotActivated() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.SelectToolByKey(EllipseTool.ToolKey));
            // aktives „ellipse“ zum Textmarker: wird dort gezeigt und bleibt aktiv
            ToolDropTarget target = ToolDragTargeting.Find(vm.ToolLayout.Groups, EllipseTool.ToolKey, center(4), geometry(vm.ToolLayout.Groups));
            Assert.True(vm.DropTool(EllipseTool.ToolKey, target));
            Assert.Equal(EllipseTool.ToolKey, vm.ActiveTool.Key);
            ToolGroupItem marker = vm.FindToolGroup(EllipseTool.ToolKey)!;
            Assert.Equal(new[] { "highlight", "markerPen", "ellipse" }, marker.Tools.Select(t => t.Tool.Key));
            Assert.Equal(EllipseTool.ToolKey, marker.Shown.Tool.Key);
            Assert.True(marker.IsActive);
            Assert.Single(vm.ToolGroups, g => g.IsActive);
            Assert.Equal(9, vm.ToolGroups.Count);
            // die Knöpfe passen wieder zum Layout
            Assert.Equal(keys(vm.ToolLayout.Groups), vm.ToolGroups.Select(g => g.Tools.Select(t => t.Tool.Key).ToArray()).ToArray());
            Assert.Equal(Enumerable.Range(0, 9), vm.ToolGroups.Select(g => g.LayoutIndex));

            // ein anderes Werkzeug ziehen: es wird nicht aktiv
            target = ToolDragTargeting.Find(vm.ToolLayout.Groups, LineTool.ToolKey, new Point(1, 20), geometry(vm.ToolLayout.Groups));
            Assert.True(vm.DropTool(LineTool.ToolKey, target));
            Assert.Equal(EllipseTool.ToolKey, vm.ActiveTool.Key);
            Assert.Equal(new[] { "line" }, vm.ToolGroups[0].Tools.Select(t => t.Tool.Key));
            Assert.False(vm.ToolGroups[0].IsActive);
            Assert.False(vm.DropTool(LineTool.ToolKey, ToolDropTarget.None));
        });
    }

    [Fact]
    public void ToolTip_GroupsWithFlyout_HaveDragHint_SinglesAndFlyoutItemsNot() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            ToolGroupItem lines = vm.FindToolGroup(ArrowTool.ToolKey)!;
            Assert.Equal($"{lines.Shown.ToolTip}\n{Strings.ToolGroupDragHint}", lines.ToolTip);
            Assert.Equal(vm.FindTool(ArrowTool.ToolKey)!.ToolTip, vm.Tools.First(t => t.Tool.Key == ArrowTool.ToolKey).ToolTip);
            Assert.DoesNotContain(Strings.ToolGroupDragHint, vm.Tools.First(t => t.Tool.Key == LineTool.ToolKey).ToolTip);
            ToolGroupItem single = vm.FindToolGroup(TextSelectTool.ToolKey)!;
            Assert.Equal(single.Shown.ToolTip, single.ToolTip);
            // Textmarker und Marker-Stift bilden ab 0.17 eine Gruppe mit Spalte
            ToolGroupItem marker = vm.FindToolGroup(HighlightTool.ToolKey)!;
            Assert.Equal($"{marker.Shown.ToolTip}\n{Strings.ToolGroupDragHint}", marker.ToolTip);
            // wird eine Gruppe zum Einzel-Knopf, fällt der Hinweis weg
            vm.DropTool(EllipseTool.ToolKey, new ToolDropTarget(ToolDropKind.Free, ToolbarIndex: 3));
            ToolGroupItem rectangle = vm.FindToolGroup(RectangleTool.ToolKey)!;
            Assert.False(rectangle.HasFlyout);
            Assert.Equal(rectangle.Shown.ToolTip, rectangle.ToolTip);
            Assert.False(string.IsNullOrWhiteSpace(Strings.ToolGroupDragHint));
        });
    }

    // ---------- Sofort speichern, Zurücksetzen ----------

    [Fact]
    public void SaveToolLayout_WritesLayoutImmediately_OtherEditorOptionsOnlyOnClose() {
        using (TempFolder temp = new TempFolder()) {
            string path = Path.Combine(temp.Path, "settings.json");
            SettingsService service = new SettingsService(path);
            service.Load();
            string color = service.Settings.DefaultColor;
            Sta.Run(() => {
                EditorViewModel vm = create(service.Settings);
                // Option geändert, aber noch nicht gespeichert (das passiert erst beim Schließen)
                vm.Options.Color = color == AnnotationColors.Red ? "#FF00FF00" : AnnotationColors.Red;
                int saves = 0;
                service.Changed += (s, e) => saves++;
                Assert.False(vm.SaveToolLayout(service));
                Assert.Equal(0, saves);
                Assert.True(vm.DropTool(HighlightTool.ToolKey, new ToolDropTarget(ToolDropKind.Group, 2, 0)));
                Assert.True(vm.SaveToolLayout(service));
                Assert.Equal(1, saves);
                // nichts geändert: kein weiteres Schreiben
                Assert.False(vm.SaveToolLayout(service));
                Assert.Equal(1, saves);
                // das eigene Speichern wird nicht als fremde Änderung übernommen
                Assert.False(vm.ApplyStoredToolLayout(service.Settings));
            });
            SettingsService reloaded = new SettingsService(path);
            reloaded.Load();
            Assert.NotNull(reloaded.Settings.ToolGroups);
            Assert.Equal(new[] { "highlight", "rectangle", "ellipse" }, reloaded.Settings.ToolGroups![2].Tools);
            Assert.Equal(color, reloaded.Settings.DefaultColor);
        }
    }

    [Fact]
    public void ResetToolbar_InSettings_SavesDefault_OpenEditorTakesItOver() {
        using (TempFolder temp = new TempFolder()) {
            string path = Path.Combine(temp.Path, "settings.json");
            SettingsService service = new SettingsService(path);
            service.Load();
            Sta.Run(() => {
                SettingsViewModel settings = new SettingsViewModel(service, new FakeAutostart(), new FakeElevatedAutostart(), null, () => false);
                Assert.False(settings.CanResetToolbar);
                Assert.False(settings.ResetToolbarCommand.CanExecute(null));
                Assert.False(settings.ResetToolbar());

                EditorViewModel vm = create(service.Settings);
                Assert.True(vm.SelectToolByKey(BlurTool.ToolKey));
                Assert.True(vm.DropTool(BlurTool.ToolKey, new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: 0)));
                Assert.True(vm.SaveToolLayout(service));
                Assert.True(settings.CanResetToolbar);

                // ein Speichern ohne Layout-Änderung (z. B. Lupe) ändert die Leiste nicht – auch nicht das gezeigte Werkzeug
                Assert.True(vm.SelectToolByKey(EllipseTool.ToolKey));
                service.Settings.MagnifierZoom = service.Settings.MagnifierZoom == 8 ? 10 : 8;
                service.Save();
                Assert.False(vm.ApplyStoredToolLayout(service.Settings));
                Assert.Equal(EllipseTool.ToolKey, vm.FindToolGroup(RectangleTool.ToolKey)!.Shown.Tool.Key);

                int changed = 0;
                service.Changed += (s, e) => {
                    changed++;
                    vm.ApplyStoredToolLayout(service.Settings);
                };
                Assert.True(settings.ResetToolbar());
                Assert.Equal(1, changed);
                Assert.Equal(Strings.SettingsToolbarResetDone, settings.SavedMessage);
                Assert.Null(service.Settings.ToolGroups);
                Assert.False(settings.CanResetToolbar);
                // offener Editor: Standard-Aufteilung, das aktive Werkzeug bleibt aktiv und gezeigt
                Assert.Equal(9, vm.ToolGroups.Count);
                Assert.Equal(new[] { "region" }, vm.ToolGroups[0].Tools.Select(t => t.Tool.Key));
                Assert.Equal(EllipseTool.ToolKey, vm.ActiveTool.Key);
                Assert.Equal(EllipseTool.ToolKey, vm.FindToolGroup(EllipseTool.ToolKey)!.Shown.Tool.Key);
                Assert.True(vm.FindToolGroup(EllipseTool.ToolKey)!.IsActive);
            });
            Assert.DoesNotContain("toolGroups", File.ReadAllText(path));
        }
    }

    private sealed class FakeAutostart : IAutostartService {
        public bool IsEnabled { get; set; }

        public void SetEnabled(bool enabled) {
            IsEnabled = enabled;
        }
    }
}
