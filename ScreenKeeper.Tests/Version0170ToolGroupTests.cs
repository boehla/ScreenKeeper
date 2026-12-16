using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ScreenKeeper.Models;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.Tests;

/// <summary>
/// 0.17.0: Werkzeug-Gruppen in der Werkzeugleiste. Ein UI-freies Layout (<see cref="ToolbarLayout"/>) ordnet die Werkzeuge
/// in Gruppen; jede Gruppe zeigt ein Werkzeug in der Leiste, die übrigen klappen beim Überfahren als Spalte aus. Das aktive
/// Werkzeug ist immer das gezeigte seiner Gruppe. Das Layout wird in <c>settings.json</c> (<c>toolGroups</c>) gemerkt
/// und beim Laden nachsichtig bereinigt; Umziehen und Zurücksetzen sind Operationen des Modells.
/// </summary>
public class Version0170ToolGroupTests {
    private static readonly string[][] expectedDefault = {
        new[] { "region" },
        new[] { "object" },
        new[] { "rectangle", "ellipse" },
        new[] { "arrow", "line", "freehand" },
        new[] { "highlight", "markerPen" },
        new[] { "text", "textbox" },
        new[] { "pixelate", "blur" },
        new[] { "number", "cursor" },
        new[] { "textselect" }
    };

    private static EditorViewModel create(AppSettings? settings = null) {
        CaptureDocument document = new CaptureDocument {
            VirtualScreen = new PixelRect(0, 0, 400, 300),
            Monitors = new List<MonitorInfo> { new MonitorInfo { Bounds = new PixelRect(0, 0, 400, 300), Primary = true } }
        };
        return new EditorViewModel(document, TestImages.CreatePattern(400, 300), new TestEditorHost(), settings ?? new AppSettings());
    }

    private static ToolGroupSettings group(string? shown, params string[] tools) {
        return new ToolGroupSettings { Tools = tools.ToList(), Shown = shown };
    }

    private static string[][] keys(IReadOnlyList<ToolbarGroup> groups) {
        return groups.Select(g => g.Tools.ToArray()).ToArray();
    }

    private static string[] shown(IReadOnlyList<ToolbarGroup> groups) {
        return groups.Select(g => g.Shown).ToArray();
    }

    private static Size measure(FrameworkElement element) {
        DispatcherFrame frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize;
    }

    // ---------- Standard-Layout ----------

    [Fact]
    public void DefaultLayout_NineButtons_FirstShown_AllToolsOnce() {
        ToolbarLayout layout = new ToolbarLayout();
        Assert.Equal(expectedDefault, keys(layout.Groups));
        Assert.Equal(expectedDefault.Select(g => g[0]).ToArray(), shown(layout.Groups));
        Assert.True(layout.IsDefault);
        Assert.Null(layout.ToSettings());
        // jedes Werkzeug genau einmal, und es sind genau die Werkzeuge des Editors
        Assert.Equal(16, ToolbarLayout.AllToolKeys.Count);
        Assert.Equal(16, ToolbarLayout.AllToolKeys.Distinct().Count());
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.Equal(vm.Tools.Select(t => t.Tool.Key).OrderBy(k => k), ToolbarLayout.AllToolKeys.OrderBy(k => k));
            Assert.Equal(9, vm.ToolGroups.Count);
            Assert.Equal(expectedDefault, vm.ToolGroups.Select(g => g.Tools.Select(t => t.Tool.Key).ToArray()).ToArray());
            // Dreieck nur bei Gruppen mit mehreren Werkzeugen (ab dem Marker-Stift auch beim Textmarker)
            Assert.Equal(new[] { false, false, true, true, true, true, true, true, false }, vm.ToolGroups.Select(g => g.HasFlyout).ToArray());
            // am Anfang ist „Bereich“ aktiv: nur dessen Knopf hervorgehoben
            Assert.Single(vm.ToolGroups, g => g.IsActive);
            Assert.True(vm.ToolGroups[0].IsActive);
        });
    }

    [Fact]
    public void GroupButton_ShowsIconAndToolTipOfShownTool_FlyoutHasTheOthers() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            ToolGroupItem lines = vm.FindToolGroup(ArrowTool.ToolKey)!;
            Assert.Same(lines, vm.FindToolGroup(FreehandTool.ToolKey));
            Assert.Equal(ArrowTool.ToolKey, lines.Shown.Tool.Key);
            Assert.Same(lines.Shown.Icon, lines.Icon);
            Assert.StartsWith(lines.Shown.ToolTip, lines.ToolTip);
            Assert.Equal(new[] { LineTool.ToolKey, FreehandTool.ToolKey }, lines.FlyoutTools.Select(t => t.Tool.Key));

            List<string> changed = new List<string>();
            lines.PropertyChanged += (s, e) => changed.Add(e.PropertyName!);
            Assert.True(vm.SelectToolByKey(FreehandTool.ToolKey));
            Assert.Equal(FreehandTool.ToolKey, lines.Shown.Tool.Key);
            Assert.Same(vm.FindTool(FreehandTool.ToolKey), lines.Shown.Tool);
            Assert.StartsWith(lines.Shown.ToolTip, lines.ToolTip);
            // Spalte in Gruppenreihenfolge, ohne das gezeigte
            Assert.Equal(new[] { ArrowTool.ToolKey, LineTool.ToolKey }, lines.FlyoutTools.Select(t => t.Tool.Key));
            Assert.Contains(nameof(ToolGroupItem.Icon), changed);
            Assert.Contains(nameof(ToolGroupItem.ToolTip), changed);
            Assert.Contains(nameof(ToolGroupItem.FlyoutTools), changed);
            Assert.Contains(nameof(ToolGroupItem.IsActive), changed);
            // Einzel-Knöpfe haben keine Spalte
            Assert.Empty(vm.FindToolGroup(TextSelectTool.ToolKey)!.FlyoutTools);
        });
    }

    // ---------- Gezeigtes Werkzeug folgt der Aktivierung ----------

    [Fact]
    public void ShownTool_FollowsActivation_ByButtonFlyoutShortcutAndGestures() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            ToolGroupItem shapes = vm.FindToolGroup(RectangleTool.ToolKey)!;

            // Klick auf den Gruppen-Knopf: sofort das gezeigte Werkzeug
            vm.SelectToolCommand.Execute(shapes);
            Assert.IsType<RectangleTool>(vm.ActiveTool);
            Assert.True(shapes.IsActive);
            Assert.Single(vm.ToolGroups, g => g.IsActive);

            // Klick in der Spalte (wie onFlyoutToolClick): wird aktiv und gezeigt, rückt in die Leiste
            ToolItem ellipse = shapes.FlyoutTools.Single();
            vm.SelectTool(ellipse.Tool);
            Assert.IsType<EllipseTool>(vm.ActiveTool);
            Assert.Same(ellipse, shapes.Shown);
            Assert.Equal(EllipseTool.ToolKey, vm.ToolLayout.FindGroup(EllipseTool.ToolKey)!.Shown);
            vm.SelectToolCommand.Execute(shapes);
            Assert.IsType<EllipseTool>(vm.ActiveTool);

            // anderes Werkzeug: Gruppe nicht mehr hervorgehoben, zeigt aber weiter die Ellipse
            Assert.True(vm.SelectToolForShortcut(ToolShortcuts.GetToolKey(Key.B)!));
            Assert.False(shapes.IsActive);
            Assert.Equal(EllipseTool.ToolKey, shapes.Shown.Tool.Key);
            Assert.Equal(BlurTool.ToolKey, vm.FindToolGroup(BlurTool.ToolKey)!.Shown.Tool.Key);

            // Kürzel R wirkt direkt auf das Rechteck, egal was die Gruppe zeigt
            Assert.True(vm.SelectToolForShortcut(ToolShortcuts.GetToolKey(Key.R)!));
            Assert.Equal(RectangleTool.ToolKey, shapes.Shown.Tool.Key);
            Assert.True(shapes.IsActive);

            // T schaltet zwischen den Text-Werkzeugen, beide rücken jeweils in die Leiste
            ToolGroupItem text = vm.FindToolGroup(TextTool.ToolKey)!;
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.Equal(TextTool.ToolKey, text.Shown.Tool.Key);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextBoxTool>(vm.ActiveTool);
            Assert.Equal(TextBoxTool.ToolKey, text.Shown.Tool.Key);
            Assert.True(text.IsActive);

            // Esc von einem Zeichenwerkzeug → „Auswahl“; Rechtsklick bei „Bereich“ → „Auswahl“
            Assert.Equal(EscapeResult.SwitchedToSelect, vm.Escape());
            Assert.True(vm.FindToolGroup(ObjectSelectTool.ToolKey)!.IsActive);
            Assert.True(vm.SelectToolByKey(SelectionTool.ToolKey));
            Assert.Equal(RightClickResult.SwitchedToSelect, vm.RightClick(false));
            Assert.True(vm.FindToolGroup(ObjectSelectTool.ToolKey)!.IsActive);
            Assert.Single(vm.ToolGroups, g => g.IsActive);

            // die Leiste behält ihre Knöpfe (nur das gezeigte wechselt)
            Assert.Same(shapes, vm.FindToolGroup(EllipseTool.ToolKey));
            Assert.Equal(9, vm.ToolGroups.Count);
        });
    }

    [Fact]
    public void ShortcutT_TogglesTextTools_EvenInDifferentGroups() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.ToolLayout.MoveToOwnGroup(TextBoxTool.ToolKey, 0));
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextTool>(vm.ActiveTool);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextBoxTool>(vm.ActiveTool);
            Assert.True(vm.ToolGroups[0].IsActive);
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.IsType<TextTool>(vm.ActiveTool);
        });
    }

    // ---------- Normalisierung ----------

    [Fact]
    public void Normalize_IgnoresUnknown_KeepsFirstOfDuplicates_AddsMissing() {
        List<ToolGroupSettings?> stored = new List<ToolGroupSettings?> {
            group("ellipse", "ellipse", "rectangle", "zauberstab"),
            null,
            new ToolGroupSettings { Tools = null! },
            group(null, "unbekannt"),
            group("rectangle", "rectangle", " Line ", "arrow"),
            group("blur", "region")
        };
        IReadOnlyList<ToolbarGroup> result = ToolbarLayout.Normalize(stored);
        // doppeltes Rechteck nur in der ersten Gruppe; „Line“ mit Leerzeichen/Großschreibung erkannt; leere Gruppen weg
        Assert.Equal(new[] { "ellipse", "rectangle" }, result[0].Tools);
        Assert.Equal("ellipse", result[0].Shown);
        // (Freihand kommt als fehlendes Werkzeug hinter die Linie, siehe unten)
        Assert.Equal(new[] { "line", "freehand", "arrow" }, result[1].Tools);
        // gezeigtes Werkzeug nicht (mehr) in der Gruppe → erstes
        Assert.Equal("line", result[1].Shown);
        Assert.Equal(new[] { "region" }, result[2].Tools);
        Assert.Equal("region", result[2].Shown);
        // fehlende Werkzeuge (ab 0.17.0 mit dem Marker-Stift): zu ihren Geschwistern aus dem Standard-Layout – Freihand hinter
        // die Linie –, sonst hinten in Standard-Reihenfolge, wobei fehlende Geschwister wieder zusammenfinden
        string[][] expected = {
            new[] { "ellipse", "rectangle" },
            new[] { "line", "freehand", "arrow" },
            new[] { "region" },
            new[] { "object" },
            new[] { "highlight", "markerPen" },
            new[] { "text", "textbox" },
            new[] { "pixelate", "blur" },
            new[] { "number", "cursor" },
            new[] { "textselect" }
        };
        Assert.Equal(expected, keys(result));
        Assert.Equal("line", result[1].Shown);
        Assert.Equal(ToolbarLayout.AllToolKeys.OrderBy(k => k), result.SelectMany(g => g.Tools).OrderBy(k => k));
    }

    [Fact]
    public void Normalize_MissingEmptyOrUseless_GivesDefault() {
        Assert.Equal(expectedDefault, keys(ToolbarLayout.Normalize(null)));
        Assert.Equal(expectedDefault, keys(ToolbarLayout.Normalize(new List<ToolGroupSettings?>())));
        Assert.Equal(expectedDefault, keys(ToolbarLayout.Normalize(new List<ToolGroupSettings?> { null, group(null), group("x", "x", "y") })));
        // auch für die Einstellungen: nichts Brauchbares bzw. Standard → null (Feld wird nicht geschrieben)
        Assert.Null(ToolbarLayout.NormalizeSettings(new List<ToolGroupSettings>()));
        Assert.Null(ToolbarLayout.NormalizeSettings(expectedDefault.Select(g => group(g[0], g)).ToList()));
        Assert.Null(ToolbarLayout.NormalizeSettings(null));
    }

    [Fact]
    public void AppSettingsNormalize_CleansStoredLayout() {
        AppSettings settings = new AppSettings {
            ToolGroups = new List<ToolGroupSettings> { group("nix", "blur", "pixelate", "blur", "neu") }
        };
        settings.Normalize();
        Assert.NotNull(settings.ToolGroups);
        Assert.Equal(new[] { "blur", "pixelate" }, settings.ToolGroups![0].Tools);
        Assert.Equal("blur", settings.ToolGroups[0].Shown);
        // die übrigen kommen in ihren Standard-Gruppen dazu (8 Knöpfe)
        Assert.Equal(1 + 8, settings.ToolGroups.Count);
    }

    // ---------- Einstellungen ----------

    [Fact]
    public void Settings_Roundtrip_WithShownTools_DefaultNotWritten() {
        using (TempFolder temp = new TempFolder()) {
            string path = Path.Combine(temp.Path, "settings.json");
            SettingsService service = new SettingsService(path);
            service.Load();
            Assert.Null(service.Settings.ToolGroups);
            service.Save();
            Assert.DoesNotContain("toolGroups", File.ReadAllText(path));

            ToolbarLayout layout = new ToolbarLayout();
            Assert.True(layout.Show(FreehandTool.ToolKey));
            Assert.True(layout.MoveToGroup(HighlightTool.ToolKey, 2, 0));
            service.Settings.ToolGroups = layout.ToSettings();
            service.Save();
            string json = File.ReadAllText(path);
            Assert.Contains("\"toolGroups\"", json);
            Assert.Contains("\"shown\": \"freehand\"", json);
            Assert.Contains("\"tools\"", json);

            SettingsService reloaded = new SettingsService(path);
            reloaded.Load();
            ToolbarLayout restored = new ToolbarLayout();
            restored.Load(reloaded.Settings.ToolGroups);
            Assert.Equal(keys(layout.Groups), keys(restored.Groups));
            Assert.Equal(shown(layout.Groups), shown(restored.Groups));
            Assert.Equal(new[] { "highlight", "rectangle", "ellipse" }, restored.Groups[2].Tools);
            // der Marker-Stift bleibt als Einzel-Knopf zurück
            Assert.Equal(new[] { "markerPen" }, restored.Groups[4].Tools);
            Assert.Equal(9, restored.Groups.Count);
        }
    }

    [Fact]
    public void Settings_BrokenToolGroups_DoNotBreakTheFile() {
        using (TempFolder temp = new TempFolder()) {
            string path = Path.Combine(temp.Path, "settings.json");
            foreach(string broken in new[] { "5", "\"text\"", "{ \"tools\": [\"region\"] }", "[1, null, \"x\", [2]]" }) {
                File.WriteAllText(path, $$"""{ "magnifierZoom": 12, "toolGroups": {{broken}}, "notifyOnSaveOnly": false }""");
                SettingsService service = new SettingsService(path);
                service.Load();
                Assert.Equal(12, service.Settings.MagnifierZoom);
                Assert.False(service.Settings.NotifyOnSaveOnly);
                Assert.Null(service.Settings.ToolGroups);
                Assert.False(File.Exists(path + ".broken"), broken);
            }
            File.WriteAllText(path, """
                { "magnifierZoom": 12, "toolGroups": [
                    { "tools": "rectangle" },
                    { "tools": [1, "Ellipse", { "a": [1] }, null, "rectangle"], "shown": 3, "extra": { "b": 2 } },
                    { "shown": "blur" }
                ] }
                """);
            SettingsService mixed = new SettingsService(path);
            mixed.Load();
            Assert.Equal(12, mixed.Settings.MagnifierZoom);
            Assert.NotNull(mixed.Settings.ToolGroups);
            Assert.Equal(new[] { "ellipse", "rectangle" }, mixed.Settings.ToolGroups![0].Tools);
            Assert.Equal("ellipse", mixed.Settings.ToolGroups[0].Shown);
            Assert.Equal(1 + 8, mixed.Settings.ToolGroups.Count);
        }
    }

    [Fact]
    public void Editor_LoadsAndStoresLayout_ActiveToolShownAtStart() {
        Sta.Run(() => {
            AppSettings settings = new AppSettings {
                ToolGroups = new List<ToolGroupSettings> {
                    group("object", "object", "region"),
                    group("ellipse", "rectangle", "ellipse")
                }
            };
            settings.Normalize();
            EditorViewModel vm = create(settings);
            // „Bereich“ ist beim Öffnen aktiv und damit das gezeigte seiner Gruppe
            Assert.Equal(SelectionTool.ToolKey, vm.ToolGroups[0].Shown.Tool.Key);
            Assert.True(vm.ToolGroups[0].IsActive);
            Assert.Equal(EllipseTool.ToolKey, vm.ToolGroups[1].Shown.Tool.Key);
            // fehlende Werkzeuge in ihren Standard-Gruppen (6 Knöpfe)
            Assert.Equal(2 + 6, vm.ToolGroups.Count);

            Assert.True(vm.StoreOptions(settings));
            Assert.Equal("region", settings.ToolGroups![0].Shown);
            Assert.False(vm.StoreToolLayout(settings));

            // zurücksetzen → Standard → Feld entfällt
            Assert.True(vm.ToolLayout.Reset());
            Assert.Equal(9, vm.ToolGroups.Count);
            Assert.True(vm.StoreToolLayout(settings));
            Assert.Null(settings.ToolGroups);
            Assert.False(vm.ToolLayout.Reset());

            // gezeigtes Werkzeug allein reicht zum Speichern
            Assert.True(vm.SelectToolByKey(CursorTool.ToolKey));
            Assert.True(vm.StoreToolLayout(settings));
            Assert.Equal("cursor", settings.ToolGroups!.Single(g => g.Tools.Contains("cursor")).Shown);
            EditorViewModel reopened = create(settings);
            Assert.Equal(CursorTool.ToolKey, reopened.FindToolGroup(NumberStampTool.ToolKey)!.Shown.Tool.Key);
        });
    }

    // ---------- Modell-Operationen (für das Umziehen per Maus) ----------

    [Fact]
    public void MoveToGroup_OtherGroup_InsertsAtPosition_RemovesEmptyGroup() {
        ToolbarLayout layout = new ToolbarLayout();
        int changes = 0;
        layout.Changed += (s, e) => changes++;

        // „Text auswählen“ (Einzel-Knopf, Index 8) in die Formen (Index 2) an Position 1: seine Gruppe verschwindet
        Assert.True(layout.MoveToGroup(TextSelectTool.ToolKey, 2, 1));
        Assert.Equal(1, changes);
        Assert.Equal(8, layout.Groups.Count);
        Assert.Equal(new[] { "rectangle", "textselect", "ellipse" }, layout.Groups[2].Tools);
        Assert.Equal("rectangle", layout.Groups[2].Shown);
        Assert.Equal(new[] { "number", "cursor" }, layout.Groups[^1].Tools);
        // ein Werkzeug aus einer Gruppe mit mehreren: die Gruppe bleibt
        Assert.True(layout.MoveToGroup(HighlightTool.ToolKey, 2, 3));
        Assert.Equal(new[] { "rectangle", "textselect", "ellipse", "highlight" }, layout.Groups[2].Tools);
        Assert.Equal(new[] { "markerPen" }, layout.Groups[4].Tools);
        Assert.Equal(8, layout.Groups.Count);

        // in eine Gruppe hinter der leer werdenden: Index bezieht sich auf das Layout vor dem Umzug
        Assert.True(layout.MoveToGroup(SelectionTool.ToolKey, 6, 99));
        Assert.Equal(new[] { "pixelate", "blur", "region" }, layout.Groups[5].Tools);
        Assert.Equal(7, layout.Groups.Count);

        // das gezeigte Werkzeug zieht um: die alte Gruppe zeigt ihr erstes, die neue behält ihr gezeigtes
        Assert.True(layout.Show(LineTool.ToolKey));
        Assert.True(layout.MoveToGroup(LineTool.ToolKey, 0, 0));
        Assert.Equal(new[] { "line", "object" }, layout.Groups[0].Tools);
        Assert.Equal("object", layout.Groups[0].Shown);
        Assert.Equal(new[] { "arrow", "freehand" }, layout.Groups[2].Tools);
        Assert.Equal("arrow", layout.Groups[2].Shown);
        Assert.Equal(ToolbarLayout.AllToolKeys.OrderBy(k => k), layout.Groups.SelectMany(g => g.Tools).OrderBy(k => k));
    }

    [Fact]
    public void MoveToGroup_SameGroup_Reorders_NoChangeIsFalse() {
        ToolbarLayout layout = new ToolbarLayout();
        int changes = 0;
        layout.Changed += (s, e) => changes++;
        // Einfügestellen 0 … 3 in „arrow, line, freehand“
        Assert.False(layout.MoveToGroup(ArrowTool.ToolKey, 3, 0));
        Assert.False(layout.MoveToGroup(ArrowTool.ToolKey, 3, 1));
        Assert.True(layout.MoveToGroup(ArrowTool.ToolKey, 3, 3));
        Assert.Equal(new[] { "line", "freehand", "arrow" }, layout.Groups[3].Tools);
        Assert.True(layout.MoveToGroup(ArrowTool.ToolKey, 3, 1));
        Assert.Equal(new[] { "line", "arrow", "freehand" }, layout.Groups[3].Tools);
        Assert.Equal("arrow", layout.Groups[3].Shown);
        Assert.Equal(2, changes);
        // Einzel-Knopf in seine eigene Gruppe: nichts
        Assert.False(layout.MoveToGroup(SelectionTool.ToolKey, 0, 0));
        // ungültige Angaben
        Assert.False(layout.MoveToGroup("unbekannt", 0, 0));
        Assert.False(layout.MoveToGroup(ArrowTool.ToolKey, -1, 0));
        Assert.False(layout.MoveToGroup(ArrowTool.ToolKey, 9, 0));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void MoveToOwnGroup_SplitsOrMovesButtons() {
        ToolbarLayout layout = new ToolbarLayout();
        // Ellipse als eigener Knopf ganz vorne
        Assert.True(layout.MoveToOwnGroup(EllipseTool.ToolKey, 0));
        Assert.Equal(10, layout.Groups.Count);
        Assert.Equal(new[] { "ellipse" }, layout.Groups[0].Tools);
        Assert.Equal(new[] { "rectangle" }, layout.Groups[3].Tools);
        // ganz hinten (Index wird begrenzt)
        Assert.True(layout.MoveToOwnGroup(FreehandTool.ToolKey, 100));
        Assert.Equal(new[] { "freehand" }, layout.Groups[^1].Tools);
        Assert.Equal(new[] { "arrow", "line" }, layout.Groups[4].Tools);
        // Einzel-Knopf verschieben: Einfügestellen vor bzw. hinter ihm ändern nichts
        int region = layout.IndexOfGroup(SelectionTool.ToolKey);
        Assert.Equal(1, region);
        Assert.False(layout.MoveToOwnGroup(SelectionTool.ToolKey, 1));
        Assert.False(layout.MoveToOwnGroup(SelectionTool.ToolKey, 2));
        Assert.True(layout.MoveToOwnGroup(SelectionTool.ToolKey, 4));
        Assert.Equal(3, layout.IndexOfGroup(SelectionTool.ToolKey));
        Assert.True(layout.MoveToOwnGroup(SelectionTool.ToolKey, 0));
        Assert.Equal(0, layout.IndexOfGroup(SelectionTool.ToolKey));
        Assert.Equal(11, layout.Groups.Count);
        Assert.False(layout.MoveToOwnGroup("unbekannt", 0));

        Assert.False(layout.IsDefault);
        Assert.True(layout.Reset());
        Assert.True(layout.IsDefault);
        Assert.Equal(expectedDefault, keys(layout.Groups));
    }

    [Fact]
    public void Editor_LayoutChange_RebuildsButtons_ActiveStaysShown() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Assert.True(vm.SelectToolByKey(LineTool.ToolKey));
            // „Linie“ (aktiv, gezeigt) in die Formen: dort wird sie gezeigt, die Striche zeigen den Pfeil
            Assert.True(vm.ToolLayout.MoveToGroup(LineTool.ToolKey, 2, 2));
            ToolGroupItem shapes = vm.FindToolGroup(LineTool.ToolKey)!;
            Assert.Equal(new[] { "rectangle", "ellipse", "line" }, shapes.Tools.Select(t => t.Tool.Key));
            Assert.Equal(LineTool.ToolKey, shapes.Shown.Tool.Key);
            Assert.Equal(LineTool.ToolKey, vm.ToolLayout.FindGroup(LineTool.ToolKey)!.Shown);
            Assert.True(shapes.IsActive);
            Assert.Single(vm.ToolGroups, g => g.IsActive);
            Assert.Equal(ArrowTool.ToolKey, vm.FindToolGroup(ArrowTool.ToolKey)!.Shown.Tool.Key);
            Assert.Equal(new[] { RectangleTool.ToolKey, EllipseTool.ToolKey }, shapes.FlyoutTools.Select(t => t.Tool.Key));
            Assert.Equal(Enumerable.Range(0, vm.ToolGroups.Count), vm.ToolGroups.Select(g => g.LayoutIndex));
        });
    }

    // ---------- Breite und Spalte ----------

    [Fact]
    public void ToolbarWidth_ConstantWhileSwitchingTools_DependsOnlyOnGroupCount() {
        Sta.Run(() => {
            EditorViewModel vm = create();
            Views.EditorToolbar toolbar = new Views.EditorToolbar { DataContext = vm };
            Size expected = measure(toolbar);
            foreach(string key in ToolbarLayout.AllToolKeys) {
                Assert.True(vm.SelectToolForShortcut(key));
                Assert.True(expected == measure(toolbar), $"{key}: Leiste {toolbar.DesiredSize} statt {expected}");
            }
            // T-Umschalter und Klick auf Gruppen-Knöpfe
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            Assert.True(vm.SelectToolForShortcut(TextTool.ToolKey));
            foreach(ToolGroupItem group in vm.ToolGroups.ToList()) vm.SelectToolCommand.Execute(group);
            Assert.True(expected == measure(toolbar));

            // ein Knopf mehr (eigene Gruppe) → genau eine Knopfbreite (34 + Rand 2) breiter; zurück → wie vorher
            Assert.True(vm.ToolLayout.MoveToOwnGroup(BlurTool.ToolKey, 0));
            Size wider = measure(toolbar);
            Assert.Equal(expected.Width + 36, wider.Width, 3);
            Assert.Equal(expected.Height, wider.Height);
            Assert.True(vm.ToolLayout.MoveToGroup(EllipseTool.ToolKey, 0, 1));
            Assert.Equal(expected.Width + 36, measure(toolbar).Width, 3);
            Assert.True(vm.ToolLayout.Reset());
            Assert.True(expected == measure(toolbar));
        });
    }

    [Fact]
    public void Flyout_OpensDown_UnlessNoRoomBelow() {
        // Monitor 0 … 1080 (physische Pixel), Knopf 1020 … 1054, Spalte 80 hoch
        Assert.True(ToolbarPlacement.FlyoutOpensDown(100, 134, 80, 0, 1080));
        Assert.True(ToolbarPlacement.FlyoutOpensDown(966, 1000, 80, 0, 1080));
        Assert.False(ToolbarPlacement.FlyoutOpensDown(1020, 1054, 80, 0, 1080));
        // zweiter Monitor darunter bzw. darüber (eigene Grenzen)
        Assert.False(ToolbarPlacement.FlyoutOpensDown(2140, 2174, 80, 1080, 2160));
        Assert.True(ToolbarPlacement.FlyoutOpensDown(-1060, -1026, 80, -1080, 0));
        // passt nirgends: zur Seite mit mehr Platz
        Assert.True(ToolbarPlacement.FlyoutOpensDown(30, 64, 200, 0, 250));
        Assert.False(ToolbarPlacement.FlyoutOpensDown(180, 214, 200, 0, 250));
    }
}
