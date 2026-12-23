using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenKeeper.Models;

namespace ScreenKeeper.Services;

/// <summary>In einem Remotedesktop-Fenster erkannte Fenster (Bildpixel der Aufnahme, von vorne nach hinten).</summary>
public sealed record RemoteWindowContent(WindowInfo Window, IReadOnlyList<PixelRect> Regions);

/// <summary>
/// Sucht Fenster innerhalb der Remotedesktop-Fenster einer Aufnahme (ab 0.18). Nur dort: Für alle anderen Fenster gelten
/// die exakten Daten von Windows. Das Ergebnis gilt nur für die Anzeige und wird nicht gespeichert.
/// </summary>
public static class RemoteWindowScanner {
    /// <summary>Gibt es in der Aufnahme überhaupt ein Remotedesktop-Fenster?</summary>
    public static bool IsNeeded(CaptureDocument document, IReadOnlyList<string> remoteClasses) {
        return document.Windows.Any(w => RemoteSession.IsRemoteWindowClass(w.ClassName, remoteClasses));
    }

    /// <param name="original">eingefrorenes Original (darf in einem Hintergrund-Thread gelesen werden)</param>
    /// <param name="remoteClasses">Fensterklassen von Remotedesktop-Programmen (Einstellung)</param>
    public static IReadOnlyList<RemoteWindowContent> Scan(BitmapSource original, CaptureDocument document, IReadOnlyList<string> remoteClasses, CancellationToken cancellation = default) {
        List<RemoteWindowContent> result = new List<RemoteWindowContent>();
        PixelRect image = new PixelRect(0, 0, original.PixelWidth, original.PixelHeight);
        List<WindowInfo> windows = document.Windows.OrderBy(w => w.Z).ToList();
        for(int i = 0; i < windows.Count; i++) {
            WindowInfo window = windows[i];
            if(!RemoteSession.IsRemoteWindowClass(window.ClassName, remoteClasses)) continue;
            PixelRect area = (window.ClientBounds ?? window.Bounds).Intersect(image);
            if(area.IsEmpty) continue;
            // lokale Fenster vor dem Remotedesktop gehören nicht zu dessen Inhalt
            List<PixelRect> covered = windows.Take(i).Select(w => w.Bounds.Intersect(area)).Where(r => !r.IsEmpty).Select(r => r.Offset(-area.X, -area.Y)).ToList();
            List<PixelRect> found = ImageWindowDetector.Find(copyPixels(original, area), area.Width, area.Height, covered, cancellation);
            result.Add(new RemoteWindowContent(window, found.Select(r => r.Offset(area.X, area.Y)).ToList()));
        }
        return result;
    }

    private static byte[] copyPixels(BitmapSource original, PixelRect rect) {
        BitmapSource source = original.Format.BitsPerPixel == 32 ? original : new FormatConvertedBitmap(original, PixelFormats.Bgra32, null, 0);
        int stride = rect.Width * 4;
        byte[] pixels = new byte[stride * rect.Height];
        source.CopyPixels(new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height), pixels, stride, 0);
        return pixels;
    }
}
