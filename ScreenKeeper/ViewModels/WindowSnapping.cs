using ScreenKeeper.Models;
using ScreenKeeper.Services;

namespace ScreenKeeper.ViewModels;

/// <summary>
/// Einrasten auf Fenster (ab 0.18): welches Fenster liegt bei der Aufnahme an einem Bildpixel? UI-frei, aus den im
/// Dokument gespeicherten Fensterdaten – funktioniert daher auch bei älteren Aufnahmen aus der History. Nur innerhalb von
/// Remotedesktop-Fenstern kommen die im Bild erkannten Fenster dazu (<see cref="RemoteWindowScanner"/>).
/// </summary>
public static class WindowSnapping {
    /// <summary>
    /// Sichtbar schmaler oder niedriger (Bildpixel) zählt nicht: unsichtbare Rand- und Schattenfenster mancher Programme.
    /// </summary>
    public const int MinimumSize = 16;

    /// <summary>
    /// Bereich des obersten Fensters an <paramref name="point"/>, auf das Bild begrenzt (auch wenn andere Fenster es teilweise
    /// verdecken). Über dem Desktop oder neben allen Fenstern der Monitor; null ohne gespeicherte Fensterdaten oder
    /// außerhalb des Bildes.
    /// </summary>
    /// <param name="remoteContents">im Bild erkannte Fenster innerhalb von Remotedesktop-Fenstern; ohne Treffer dort gilt das
    /// ganze Remotedesktop-Fenster</param>
    public static PixelRect? FindRegion(CaptureDocument document, PixelPoint point, PixelRect imageBounds, IReadOnlyList<RemoteWindowContent>? remoteContents = null) {
        if(document.Windows.Count == 0 || !imageBounds.Contains(point.X, point.Y)) return null;
        foreach(WindowInfo window in document.Windows.OrderBy(w => w.Z)) {
            if(!window.Bounds.Contains(point.X, point.Y)) continue;
            // der Desktop reicht über alle Monitore: dort zählt nur der Monitor
            if(CaptureDescription.IsDesktopWindow(window)) break;
            PixelRect visible = window.Bounds.Intersect(imageBounds);
            if(visible.Width < MinimumSize || visible.Height < MinimumSize) continue;
            return findRemoteRegion(remoteContents, window, point) ?? visible;
        }
        int monitor = SelectionGeometry.FindMonitorIndex(document.Monitors, point);
        return monitor < 0 ? null : SelectionGeometry.ClampRect(document.Monitors[monitor].Bounds, imageBounds);
    }

    private static PixelRect? findRemoteRegion(IReadOnlyList<RemoteWindowContent>? contents, WindowInfo window, PixelPoint point) {
        RemoteWindowContent? content = contents?.FirstOrDefault(c => ReferenceEquals(c.Window, window));
        if(content == null) return null;
        // von vorne nach hinten sortiert: das erste passende liegt oben
        foreach(PixelRect region in content.Regions) {
            if(region.Contains(point.X, point.Y)) return region;
        }
        return null;
    }
}
