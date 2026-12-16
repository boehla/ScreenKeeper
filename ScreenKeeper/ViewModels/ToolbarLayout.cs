using ScreenKeeper.Services;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.ViewModels;

/// <summary>
/// Eine Werkzeug-Gruppe der Werkzeugleiste (unveränderlich): Werkzeug-Keys in Reihenfolge, nie leer, und das gezeigte
/// Werkzeug (immer eins der Gruppe). Eine Gruppe mit einem Werkzeug ist ein normaler Einzel-Knopf.
/// </summary>
public sealed class ToolbarGroup {
    public ToolbarGroup(IEnumerable<string> tools, string? shown = null) {
        List<string> list = tools.ToList();
        if(list.Count == 0) throw new ArgumentException("Eine Werkzeug-Gruppe braucht mindestens ein Werkzeug.", nameof(tools));
        Tools = list;
        Shown = shown != null && list.Contains(shown) ? shown : list[0];
    }

    public IReadOnlyList<string> Tools { get; }

    /// <summary>Das Werkzeug, das der Knopf in der Leiste zeigt.</summary>
    public string Shown { get; }

    public bool IsSingle => Tools.Count == 1;

    /// <summary>Inhalt der ausgeklappten Spalte: die anderen Werkzeuge in Gruppenreihenfolge (ohne das gezeigte).</summary>
    public IReadOnlyList<string> FlyoutTools => Tools.Where(t => t != Shown).ToList();

    public bool Contains(string key) => Tools.Contains(key);

    public bool IsSameAs(ToolbarGroup other) {
        return Shown == other.Shown && Tools.SequenceEqual(other.Tools);
    }
}

/// <summary>
/// UI-freies Layout der Werkzeuge in der Werkzeugleiste (ab 0.17): geordnete Liste von <see cref="ToolbarGroup"/>s, jedes
/// bekannte Werkzeug genau einmal. Alle Änderungen laufen über die Methoden hier (Werkzeug zeigen, in eine andere Gruppe
/// bzw. als eigene Gruppe umziehen, zurücksetzen); leere Gruppen verschwinden dabei von selbst. Jede wirksame Änderung
/// ersetzt <see cref="Groups"/> durch eine neue Liste und löst <see cref="Changed"/> aus.
/// Indizes beziehen sich immer auf das Layout vor der Änderung (so, wie es die Leiste gerade zeigt).
/// </summary>
public sealed class ToolbarLayout {
    private static readonly string[][] defaultGroups = {
        new[] { SelectionTool.ToolKey },
        new[] { ObjectSelectTool.ToolKey },
        new[] { RectangleTool.ToolKey, EllipseTool.ToolKey },
        new[] { ArrowTool.ToolKey, LineTool.ToolKey, FreehandTool.ToolKey },
        new[] { HighlightTool.ToolKey, MarkerPenTool.ToolKey },
        new[] { TextTool.ToolKey, TextBoxTool.ToolKey },
        new[] { PixelateTool.ToolKey, BlurTool.ToolKey },
        new[] { NumberStampTool.ToolKey, CursorTool.ToolKey },
        new[] { TextSelectTool.ToolKey }
    };

    private static readonly IReadOnlyList<string> allToolKeys = defaultGroups.SelectMany(g => g).ToList();

    private IReadOnlyList<ToolbarGroup> groups;

    public ToolbarLayout() {
        groups = CreateDefaultGroups();
    }

    /// <summary>
    /// Unabhängige Kopie mit den gegebenen Gruppen (ohne Prüfung; z. B. zum Durchspielen eines Ablegens in
    /// <see cref="ToolDragTargeting"/>).
    /// </summary>
    public static ToolbarLayout FromGroups(IEnumerable<ToolbarGroup> groups) {
        ToolbarLayout layout = new ToolbarLayout();
        layout.groups = groups.ToList();
        return layout;
    }

    /// <summary>Alle Werkzeuge, die ein Layout enthalten muss (in der Reihenfolge des Standard-Layouts).</summary>
    public static IReadOnlyList<string> AllToolKeys => allToolKeys;

    /// <summary>Wird nach jeder wirksamen Änderung ausgelöst.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<ToolbarGroup> Groups => groups;

    /// <summary>Entspricht das Layout dem Standard (Gruppen und gezeigte Werkzeuge = jeweils das erste)?</summary>
    public bool IsDefault => isDefault(groups);

    /// <summary>Standard-Layout: neun Knöpfe (ab 0.17 mit dem Marker-Stift beim Textmarker), je Gruppe ist anfangs das erste Werkzeug gezeigt.</summary>
    public static IReadOnlyList<ToolbarGroup> CreateDefaultGroups() {
        return defaultGroups.Select(g => new ToolbarGroup(g)).ToList();
    }

    /// <summary>Index der Gruppe, die das Werkzeug enthält; -1 = unbekanntes Werkzeug.</summary>
    public int IndexOfGroup(string key) {
        for(int i = 0; i < groups.Count; i++) {
            if(groups[i].Contains(key)) return i;
        }
        return -1;
    }

    public ToolbarGroup? FindGroup(string key) {
        int index = IndexOfGroup(key);
        return index < 0 ? null : groups[index];
    }

    /// <summary>Werkzeug zum gezeigten seiner Gruppe machen; false, wenn es das schon ist (oder unbekannt).</summary>
    public bool Show(string key) {
        int index = IndexOfGroup(key);
        if(index < 0 || groups[index].Shown == key) return false;
        List<ToolbarGroup> result = groups.ToList();
        result[index] = new ToolbarGroup(groups[index].Tools, key);
        return apply(result);
    }

    /// <summary>
    /// Werkzeug in die Gruppe <paramref name="groupIndex"/> an die Einfügestelle <paramref name="indexInGroup"/>
    /// (0 … Anzahl, wird begrenzt) verschieben – auch innerhalb der eigenen Gruppe. Das gezeigte Werkzeug der Zielgruppe
    /// bleibt; war das Werkzeug in seiner alten Gruppe das gezeigte, zeigt sie danach ihr erstes. Wird die alte Gruppe
    /// leer, verschwindet sie. False, wenn sich nichts ändert oder die Angaben nicht passen.
    /// </summary>
    public bool MoveToGroup(string key, int groupIndex, int indexInGroup) {
        int source = IndexOfGroup(key);
        if(source < 0 || groupIndex < 0 || groupIndex >= groups.Count) return false;
        List<ToolbarGroup> result = groups.ToList();
        List<string> target = groups[groupIndex].Tools.ToList();
        indexInGroup = Math.Clamp(indexInGroup, 0, target.Count);
        if(source == groupIndex) {
            int current = target.IndexOf(key);
            if(indexInGroup > current) indexInGroup--;
            target.RemoveAt(current);
            target.Insert(indexInGroup, key);
            result[source] = new ToolbarGroup(target, groups[source].Shown);
            return apply(result);
        }
        target.Insert(indexInGroup, key);
        result[groupIndex] = new ToolbarGroup(target, groups[groupIndex].Shown);
        removeTool(result, source, key);
        return apply(result);
    }

    /// <summary>
    /// Werkzeug als eigene Gruppe (Einzel-Knopf) an die Einfügestelle <paramref name="toolbarIndex"/> der Leiste
    /// (0 … Anzahl Gruppen, wird begrenzt) setzen. Die alte Gruppe verhält sich wie bei <see cref="MoveToGroup"/>.
    /// Ein Einzel-Knopf wird so einfach verschoben.
    /// </summary>
    public bool MoveToOwnGroup(string key, int toolbarIndex) {
        int source = IndexOfGroup(key);
        if(source < 0) return false;
        toolbarIndex = Math.Clamp(toolbarIndex, 0, groups.Count);
        List<ToolbarGroup> result = groups.ToList();
        result.Insert(toolbarIndex, new ToolbarGroup(new[] { key }));
        removeTool(result, toolbarIndex <= source ? source + 1 : source, key);
        return apply(result);
    }

    /// <summary>
    /// Ein per Maus gezogenes Werkzeug ablegen (Ziel aus <see cref="ToolDragTargeting.Find"/>): Gruppe →
    /// <see cref="MoveToGroup"/>, Lücke bzw. ins Freie → <see cref="MoveToOwnGroup"/>, kein Ziel → nichts.
    /// </summary>
    public bool Drop(string key, ToolDropTarget target) {
        switch(target.Kind) {
            case ToolDropKind.Group: return MoveToGroup(key, target.GroupIndex, target.IndexInGroup);
            case ToolDropKind.Gap:
            case ToolDropKind.Free: return MoveToOwnGroup(key, target.ToolbarIndex);
        }
        return false;
    }

    /// <summary>Zurück zum Standard-Layout; false, wenn es das schon ist.</summary>
    public bool Reset() {
        return apply(CreateDefaultGroups().ToList());
    }

    /// <summary>Gespeichertes Layout übernehmen (bereinigt, siehe <see cref="Normalize"/>).</summary>
    public bool Load(IEnumerable<ToolGroupSettings?>? stored) {
        return apply(Normalize(stored).ToList());
    }

    /// <summary>Zum Speichern: null beim Standard-Layout, sonst alle Gruppen samt gezeigtem Werkzeug.</summary>
    public List<ToolGroupSettings>? ToSettings() {
        return toSettings(groups);
    }

    /// <summary>
    /// Gespeichertes Layout bereinigen: unbekannte Keys ignorieren (Groß-/Kleinschreibung und Leerzeichen egal), doppelte
    /// nur beim ersten Vorkommen behalten, leere Gruppen weglassen, ungültiges „gezeigt“ → erstes der Gruppe. Fehlende
    /// (z. B. neue) Werkzeuge kommen zu ihren Geschwistern aus dem Standard-Layout (siehe <see cref="insertMissing"/>,
    /// z. B. der Marker-Stift ab 0.17 in die Gruppe, in der der Textmarker gerade steckt); ohne Geschwister als
    /// Einzel-Knöpfe hinten angehängt. Fehlt das Layout oder bleibt nichts übrig: Standard.
    /// </summary>
    public static IReadOnlyList<ToolbarGroup> Normalize(IEnumerable<ToolGroupSettings?>? stored) {
        if(stored == null) return CreateDefaultGroups();
        HashSet<string> seen = new HashSet<string>();
        List<ToolbarGroup> result = new List<ToolbarGroup>();
        foreach(ToolGroupSettings? group in stored) {
            if(group?.Tools == null) continue;
            List<string> keys = new List<string>();
            foreach(string? tool in group.Tools) {
                string? key = normalizeKey(tool);
                if(key != null && seen.Add(key)) keys.Add(key);
            }
            if(keys.Count > 0) result.Add(new ToolbarGroup(keys, normalizeKey(group.Shown)));
        }
        if(result.Count == 0) return CreateDefaultGroups();
        foreach(string key in allToolKeys) {
            if(seen.Add(key)) insertMissing(result, key);
        }
        return result;
    }

    /// <summary>
    /// Ein im gespeicherten Layout fehlendes Werkzeug einfügen: in die Gruppe seines nächsten Geschwisters aus der
    /// Standard-Gruppe – direkt hinter das nächste vorangehende bzw. sonst vor das nächste folgende, das vorhanden ist. Das
    /// gezeigte Werkzeug der Gruppe bleibt. Ohne vorhandenes Geschwister: eigener Knopf hinten.
    /// </summary>
    private static void insertMissing(List<ToolbarGroup> result, string key) {
        string[] siblings = defaultGroups.First(g => g.Contains(key));
        int own = Array.IndexOf(siblings, key);
        IEnumerable<(string Key, bool After)> candidates = siblings.Take(own).Reverse().Select(s => (s, true))
            .Concat(siblings.Skip(own + 1).Select(s => (s, false)));
        foreach((string sibling, bool after) in candidates) {
            int groupIndex = result.FindIndex(g => g.Contains(sibling));
            if(groupIndex < 0) continue;
            List<string> tools = result[groupIndex].Tools.ToList();
            tools.Insert(tools.IndexOf(sibling) + (after ? 1 : 0), key);
            result[groupIndex] = new ToolbarGroup(tools, result[groupIndex].Shown);
            return;
        }
        result.Add(new ToolbarGroup(new[] { key }));
    }

    /// <summary>Für <see cref="AppSettings.Normalize"/>: bereinigtes Layout, null beim Standard-Layout.</summary>
    public static List<ToolGroupSettings>? NormalizeSettings(List<ToolGroupSettings>? stored) {
        return stored == null ? null : toSettings(Normalize(stored));
    }

    private static string? normalizeKey(string? key) {
        if(key == null) return null;
        // Schreibweise egal, Ergebnis ist immer der Key des Werkzeugs (z. B. „markerPen“)
        string trimmed = key.Trim();
        return allToolKeys.FirstOrDefault(k => string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Werkzeug aus der Gruppe an <paramref name="index"/> nehmen; leere Gruppe entfernen.</summary>
    private static void removeTool(List<ToolbarGroup> result, int index, string key) {
        ToolbarGroup group = result[index];
        List<string> remaining = group.Tools.Where(t => t != key).ToList();
        if(remaining.Count == 0) {
            result.RemoveAt(index);
        } else {
            result[index] = new ToolbarGroup(remaining, group.Shown == key ? null : group.Shown);
        }
    }

    private bool apply(List<ToolbarGroup> result) {
        if(result.Count == groups.Count && result.Zip(groups).All(p => p.First.IsSameAs(p.Second))) return false;
        groups = result;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static bool isDefault(IReadOnlyList<ToolbarGroup> layout) {
        if(layout.Count != defaultGroups.Length) return false;
        for(int i = 0; i < layout.Count; i++) {
            if(!layout[i].Tools.SequenceEqual(defaultGroups[i]) || layout[i].Shown != defaultGroups[i][0]) return false;
        }
        return true;
    }

    private static List<ToolGroupSettings>? toSettings(IReadOnlyList<ToolbarGroup> layout) {
        if(isDefault(layout)) return null;
        return layout.Select(g => new ToolGroupSettings { Tools = g.Tools.ToList(), Shown = g.Shown }).ToList();
    }
}
