using System.Collections.ObjectModel;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.ViewModels;

/// <summary>
/// Werkzeug-Gruppen der Werkzeugleiste (ab 0.17): <see cref="ToolLayout"/> ist das Modell (aus den Einstellungen geladen,
/// beim Schließen über <see cref="StoreOptions"/> gespeichert), <see cref="ToolGroups"/> die Knöpfe dazu. Das aktive
/// Werkzeug ist immer das gezeigte seiner Gruppe – egal, auf welchem Weg es aktiv wurde.
/// </summary>
public sealed partial class EditorViewModel {
    /// <summary>Layout der Werkzeug-Gruppen; Änderungen (auch das Umziehen ab Schritt 3) nur über dessen Methoden.</summary>
    public ToolbarLayout ToolLayout { get; } = new ToolbarLayout();

    /// <summary>Knöpfe des Abschnitts „tools“ in der Leiste (eine je Gruppe).</summary>
    public ObservableCollection<ToolGroupItem> ToolGroups { get; } = new ObservableCollection<ToolGroupItem>();

    /// <summary>Gruppen-Knopf, der das Werkzeug enthält; null = keiner.</summary>
    public ToolGroupItem? FindToolGroup(string key) {
        return ToolGroups.FirstOrDefault(g => g.Tools.Any(t => t.Tool.Key == key));
    }

    /// <summary>Layout in die Einstellungen schreiben (null beim Standard); true, wenn sich etwas geändert hat.</summary>
    public bool StoreToolLayout(AppSettings settings) {
        List<ToolGroupSettings>? wanted = ToolLayout.ToSettings();
        if(ToolGroupSettings.AreEqual(settings.ToolGroups, wanted)) return false;
        settings.ToolGroups = wanted;
        return true;
    }

    private void initializeToolGroups(AppSettings source) {
        ToolLayout.Load(source.ToolGroups);
        ToolLayout.Show(activeTool.Key);
        syncToolGroups();
        ToolLayout.Changed += onToolLayoutChanged;
    }

    private void onToolLayoutChanged(object? sender, EventArgs e) {
        // z. B. nach dem Umziehen: das aktive Werkzeug wieder zeigen (löst Changed erneut aus, dort wird abgeglichen)
        if(ToolLayout.Show(activeTool.Key)) return;
        syncToolGroups();
    }

    /// <summary>
    /// Knöpfe an das Layout anpassen: Bei gleicher Aufteilung nur das gezeigte Werkzeug tauschen (die Knöpfe bleiben
    /// stehen), sonst neu aufbauen. Danach die Hervorhebung des aktiven Werkzeugs.
    /// </summary>
    private void syncToolGroups() {
        IReadOnlyList<ToolbarGroup> layout = ToolLayout.Groups;
        if(hasSameGrouping(layout)) {
            for(int i = 0; i < layout.Count; i++) {
                ToolItem? shown = findToolItem(layout[i].Shown);
                if(shown != null) ToolGroups[i].Shown = shown;
            }
        } else {
            ToolGroups.Clear();
            for(int i = 0; i < layout.Count; i++) {
                List<ToolItem> tools = layout[i].Tools.Select(findToolItem).OfType<ToolItem>().ToList();
                if(tools.Count == 0) continue;
                ToolItem shown = findToolItem(layout[i].Shown) ?? tools[0];
                ToolGroups.Add(new ToolGroupItem(i, tools, shown));
            }
        }
        updateToolGroupStates();
    }

    private bool hasSameGrouping(IReadOnlyList<ToolbarGroup> layout) {
        if(ToolGroups.Count != layout.Count) return false;
        for(int i = 0; i < layout.Count; i++) {
            if(ToolGroups[i].LayoutIndex != i || !ToolGroups[i].Tools.Select(t => t.Tool.Key).SequenceEqual(layout[i].Tools)) return false;
        }
        return true;
    }

    private void updateToolGroupStates() {
        foreach(ToolGroupItem group in ToolGroups) group.IsActive = group.Tools.Any(t => ReferenceEquals(t.Tool, activeTool));
    }

    private ToolItem? findToolItem(string key) {
        return Tools.FirstOrDefault(t => t.Tool.Key == key);
    }
}
