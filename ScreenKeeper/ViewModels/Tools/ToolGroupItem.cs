using System.Windows.Media;
using ScreenKeeper.Resources;

namespace ScreenKeeper.ViewModels.Tools;

/// <summary>
/// Ein Knopf im Abschnitt „tools“ der Werkzeugleiste (ab 0.17): eine Werkzeug-Gruppe aus <see cref="ToolbarLayout"/>.
/// Zeigt Symbol und Tooltip des gezeigten Werkzeugs; hat die Gruppe mehr als ein Werkzeug, klappt beim Überfahren eine
/// Spalte mit den übrigen aus (<see cref="FlyoutTools"/>).
/// </summary>
public sealed class ToolGroupItem : ViewModelBase {
    private ToolItem shown;
    private bool isActive;

    public ToolGroupItem(int layoutIndex, IReadOnlyList<ToolItem> tools, ToolItem shown) {
        LayoutIndex = layoutIndex;
        Tools = tools;
        this.shown = shown;
    }

    /// <summary>Index der Gruppe in <see cref="ToolbarLayout.Groups"/> (für das Umziehen per Maus).</summary>
    public int LayoutIndex { get; }

    public IReadOnlyList<ToolItem> Tools { get; }

    public ToolItem Shown {
        get => shown;
        set {
            if(!SetProperty(ref shown, value)) return;
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(ToolTip));
            OnPropertyChanged(nameof(FlyoutTools));
        }
    }

    public Geometry Icon => shown.Icon;

    /// <summary>Tooltip des gezeigten Werkzeugs; bei Gruppen mit Spalte zusätzlich der Hinweis zum Umziehen.</summary>
    public string ToolTip => HasFlyout ? $"{shown.ToolTip}\n{Strings.ToolGroupDragHint}" : shown.ToolTip;

    /// <summary>Mehr als ein Werkzeug: Dreieck in der Ecke, Spalte beim Überfahren.</summary>
    public bool HasFlyout => Tools.Count > 1;

    /// <summary>Inhalt der Spalte: alle Werkzeuge der Gruppe außer dem gezeigten, in Gruppenreihenfolge.</summary>
    public IReadOnlyList<ToolItem> FlyoutTools => Tools.Where(t => !ReferenceEquals(t, shown)).ToList();

    /// <summary>Liegt das aktive Werkzeug in der Gruppe? (Es ist dann auch das gezeigte.)</summary>
    public bool IsActive {
        get => isActive;
        set => SetProperty(ref isActive, value);
    }
}
