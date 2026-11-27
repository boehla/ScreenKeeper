using System.Windows;

namespace ScreenKeeper.ViewModels;

/// <summary>Was das Loslassen eines gezogenen Werkzeugs bewirkt (ab 0.17, siehe <see cref="ToolDragTargeting"/>).</summary>
public enum ToolDropKind {
    /// <summary>Kein Ziel: Loslassen bricht ab, nichts ändert sich.</summary>
    None,
    /// <summary>In die Gruppe <see cref="ToolDropTarget.GroupIndex"/> an <see cref="ToolDropTarget.IndexInGroup"/>.</summary>
    Group,
    /// <summary>Lücke zwischen zwei Knöpfen (bzw. Rand): eigener Einzel-Knopf an <see cref="ToolDropTarget.ToolbarIndex"/>.</summary>
    Gap,
    /// <summary>Ins Freie aus einer Gruppe: eigener Einzel-Knopf direkt rechts neben der alten Gruppe.</summary>
    Free
}

/// <summary>
/// Ziel eines gezogenen Werkzeugs. Indizes beziehen sich auf das Layout vor dem Ablegen (wie bei
/// <see cref="ToolbarLayout.MoveToGroup"/>/<see cref="ToolbarLayout.MoveToOwnGroup"/>).
/// </summary>
public sealed record ToolDropTarget(ToolDropKind Kind, int GroupIndex = -1, int IndexInGroup = -1, int ToolbarIndex = -1) {
    public static readonly ToolDropTarget None = new ToolDropTarget(ToolDropKind.None);

    /// <summary>Gruppen-Knopf, dessen Mitte unter dem Zeiger liegt (dessen Spalte klappt aus); -1 = keiner.</summary>
    public int HoverGroup { get; init; } = -1;

    /// <summary>Einfügestelle in der ausgeklappten Spalte (0 … Anzahl Spalten-Einträge) für den waagrechten Strich; -1 = keine.</summary>
    public int FlyoutInsertIndex { get; init; } = -1;
}

/// <summary>
/// Lage der Knöpfe beim Ziehen, alle Rechtecke im selben Koordinatensystem wie der Zeiger.
/// </summary>
/// <param name="Buttons">Ein Rechteck je Gruppen-Knopf der Leiste, in Layout-Reihenfolge (links nach rechts).</param>
/// <param name="ToolsArea">Werkzeugbereich der Leiste (Knöpfe samt Rand bis zur Leistenkante); nur hier gibt es Lücken.</param>
/// <param name="FlyoutGroup">Gruppe der ausgeklappten Spalte; -1 = keine Spalte offen.</param>
/// <param name="FlyoutItems">Knöpfe der Spalte in Reihenfolge (= <see cref="ToolbarGroup.FlyoutTools"/>).</param>
/// <param name="FlyoutPanel">Ganze Spalte (mit Rand); leer = keine Spalte.</param>
public sealed record ToolDragGeometry(IReadOnlyList<Rect> Buttons, Rect ToolsArea, int FlyoutGroup, IReadOnlyList<Rect> FlyoutItems, Rect FlyoutPanel);

/// <summary>
/// UI-freie Zieh-Entscheidung beim Umziehen von Werkzeugen (ab 0.17): Zeiger und Knopf-Rechtecke rein, Ziel raus.
/// <list type="bullet">
/// <item>In der ausgeklappten Spalte: Einfügestelle nach der Höhe (über/unter der Mitte der Einträge).</item>
/// <item>Im Werkzeugbereich: mittlere Hälfte eines Knopfs = in diese Gruppe (ans Ende); äußere
/// <see cref="GapZoneFraction"/> je Seite, Zwischenräume und Ränder = Lücke (eigener Einzel-Knopf).</item>
/// <item>Sonst (auch über Aktions-Knöpfen und Optionen): ins Freie – aus einer Gruppe eigener Knopf rechts daneben, ein
/// Einzel-Knopf bleibt (Abbruch).</item>
/// </list>
/// Ziele, die nichts ändern würden (eigener Knopf, Lücke direkt neben dem eigenen Einzel-Knopf, Stelle direkt neben sich
/// in der eigenen Spalte), sind <see cref="ToolDropKind.None"/>.
/// </summary>
public static class ToolDragTargeting {
    /// <summary>Anteil der Knopfbreite je Seite, der als Lücke zählt.</summary>
    public const double GapZoneFraction = 0.25;

    public static ToolDropTarget Find(IReadOnlyList<ToolbarGroup> groups, string key, Point pointer, ToolDragGeometry geometry) {
        int source = indexOfGroup(groups, key);
        if(source < 0 || geometry.Buttons.Count != groups.Count) return ToolDropTarget.None;
        int flyoutGroup = geometry.FlyoutGroup;
        if(flyoutGroup >= 0 && flyoutGroup < groups.Count && !geometry.FlyoutPanel.IsEmpty && geometry.FlyoutPanel.Contains(pointer)) {
            return findInFlyout(groups, key, pointer, geometry, flyoutGroup);
        }
        if(!geometry.ToolsArea.IsEmpty && geometry.ToolsArea.Contains(pointer)) {
            for(int i = 0; i < geometry.Buttons.Count; i++) {
                Rect button = geometry.Buttons[i];
                if(pointer.X < button.Left) return gap(groups, key, i);
                if(pointer.X > button.Right) continue;
                double zone = button.Width * GapZoneFraction;
                if(pointer.X < button.Left + zone) return gap(groups, key, i);
                if(pointer.X > button.Right - zone) return gap(groups, key, i + 1);
                // auf den eigenen Knopf: nichts (seine Spalte darf aber zum Umsortieren ausklappen)
                if(i == source) return ToolDropTarget.None with { HoverGroup = i };
                return new ToolDropTarget(ToolDropKind.Group, i, groups[i].Tools.Count) { HoverGroup = i };
            }
            return gap(groups, key, geometry.Buttons.Count);
        }
        if(groups[source].IsSingle) return ToolDropTarget.None;
        return new ToolDropTarget(ToolDropKind.Free, ToolbarIndex: source + 1);
    }

    /// <summary>
    /// Einfügestelle in der Spalte → Stelle in der Gruppe: Die Spalte enthält das gezeigte Werkzeug nicht; eingefügt wird
    /// vor dem Spalten-Eintrag an der Stelle (bzw. hinter dem letzten).
    /// </summary>
    public static int FlyoutToGroupIndex(ToolbarGroup group, int flyoutIndex) {
        IReadOnlyList<string> flyout = group.FlyoutTools;
        if(flyout.Count == 0) return group.Tools.Count;
        if(flyoutIndex < flyout.Count) return group.Tools.ToList().IndexOf(flyout[Math.Max(0, flyoutIndex)]);
        return group.Tools.ToList().IndexOf(flyout[flyout.Count - 1]) + 1;
    }

    private static ToolDropTarget findInFlyout(IReadOnlyList<ToolbarGroup> groups, string key, Point pointer, ToolDragGeometry geometry, int flyoutGroup) {
        int count = Math.Min(geometry.FlyoutItems.Count, groups[flyoutGroup].FlyoutTools.Count);
        int position = 0;
        while(position < count && pointer.Y > centerY(geometry.FlyoutItems[position])) position++;
        ToolDropTarget target = new ToolDropTarget(ToolDropKind.Group, flyoutGroup, FlyoutToGroupIndex(groups[flyoutGroup], position)) {
            HoverGroup = -1,
            FlyoutInsertIndex = position
        };
        return changes(groups, key, target) ? target : ToolDropTarget.None;
    }

    private static ToolDropTarget gap(IReadOnlyList<ToolbarGroup> groups, string key, int toolbarIndex) {
        ToolDropTarget target = new ToolDropTarget(ToolDropKind.Gap, ToolbarIndex: toolbarIndex);
        return changes(groups, key, target) ? target : ToolDropTarget.None;
    }

    private static bool changes(IReadOnlyList<ToolbarGroup> groups, string key, ToolDropTarget target) {
        return ToolbarLayout.FromGroups(groups).Drop(key, target);
    }

    private static double centerY(Rect rect) => rect.Top + rect.Height / 2;

    private static int indexOfGroup(IReadOnlyList<ToolbarGroup> groups, string key) {
        for(int i = 0; i < groups.Count; i++) {
            if(groups[i].Contains(key)) return i;
        }
        return -1;
    }
}
