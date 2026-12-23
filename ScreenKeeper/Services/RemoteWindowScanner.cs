using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenKeeper.Models;

namespace ScreenKeeper.Services;

/// <summary>In einem Remotedesktop- oder TeamViewer-Fenster erkannte Fenster (Bildpixel der Aufnahme, von vorne nach hinten).</summary>
public sealed record RemoteWindowContent(WindowInfo Window, IReadOnlyList<PixelRect> Regions);

/// <summary>
/// Sucht Fenster innerhalb der Remotedesktop-Fenster (ab 0.18) und TeamViewer-Sitzungen (ab 0.18.1) einer Aufnahme. Nur dort: Für alle anderen Fenster gelten
/// die exakten Daten von Windows. Das Ergebnis gilt nur für die Anzeige und wird nicht gespeichert.
/// </summary>
public static class RemoteWindowScanner {
    private const int marginTolerance = 2;
    private const int minimumMargin = 4;

    /// <summary>Gibt es in der Aufnahme überhaupt ein Fenster mit einer Remotesitzung?</summary>
    public static bool IsNeeded(CaptureDocument document, IReadOnlyList<string> remoteClasses) {
        return document.Windows.Any(w => isRemote(w, remoteClasses));
    }

    /// <param name="original">eingefrorenes Original (darf in einem Hintergrund-Thread gelesen werden)</param>
    /// <param name="remoteClasses">Fensterklassen von Remotedesktop-Programmen (Einstellung)</param>
    public static IReadOnlyList<RemoteWindowContent> Scan(BitmapSource original, CaptureDocument document, IReadOnlyList<string> remoteClasses, CancellationToken cancellation = default) {
        List<RemoteWindowContent> result = new List<RemoteWindowContent>();
        PixelRect image = new PixelRect(0, 0, original.PixelWidth, original.PixelHeight);
        List<WindowInfo> windows = document.Windows.OrderBy(w => w.Z).ToList();
        for(int i = 0; i < windows.Count; i++) {
            WindowInfo window = windows[i];
            if(!isRemote(window, remoteClasses)) continue;
            PixelRect area = (window.ClientBounds ?? window.Bounds).Intersect(image);
            if(area.IsEmpty) continue;
            // lokale Fenster vor dem Remotedesktop gehören nicht zu dessen Inhalt
            List<PixelRect> covered = windows.Take(i).Select(w => w.Bounds.Intersect(area)).Where(r => !r.IsEmpty).Select(r => r.Offset(-area.X, -area.Y)).ToList();
            byte[] pixels = copyPixels(original, area);
            if(RemoteSession.IsTeamViewerWindow(window)) {
                PixelRect picture = FindPicture(pixels, area.Width, area.Height, covered);
                if(picture.Width != area.Width || picture.Height != area.Height) {
                    covered = covered.Select(r => r.Intersect(picture)).Where(r => !r.IsEmpty).Select(r => r.Offset(-picture.X, -picture.Y)).ToList();
                    area = picture.Offset(area.X, area.Y);
                    pixels = copyPixels(original, area);
                }
            }
            List<PixelRect> found = ImageWindowDetector.Find(pixels, area.Width, area.Height, covered, cancellation);
            result.Add(new RemoteWindowContent(window, found.Select(r => r.Offset(area.X, area.Y)).ToList()));
        }
        return result;
    }

    /// <summary>
    /// Bild der Gegenseite in einem TeamViewer-Fenster: Es liegt unter der Werkzeugleiste mittig auf einem einfarbigen
    /// Hintergrund. Ohne eindeutigen Rand (z. B. Bild füllt das Fenster) die ganze Fläche.
    /// </summary>
    /// <param name="covered">Flächen anderer Fenster davor, z. B. die lokale Taskleiste</param>
    public static PixelRect FindPicture(byte[] pixels, int width, int height, IReadOnlyList<PixelRect> covered) {
        PixelRect all = new PixelRect(0, 0, width, height);
        if(width < 100 || height < 100) return all;
        // unten kann die lokale Taskleiste über dem Fenster liegen
        int end = covered.Where(r => r.Bottom >= height && r.Width >= 0.9 * width).Select(r => r.Y).DefaultIfEmpty(height).Min();
        if(end < height / 2) return all;
        int background = (end / 2 * width + minimumMargin / 2) * 4;
        bool matches(int x, int y) {
            int at = (y * width + x) * 4;
            for(int i = 0; i < 3; i++) {
                if(Math.Abs(pixels[at + i] - pixels[background + i]) > marginTolerance) return false;
            }
            return true;
        }
        // einzelne Bedienelemente am Fensterrand (Griffe, Seitenleisten) dürfen den Rand unterbrechen
        bool columnIsMargin(int x) => share(height / 6, end, y => matches(x, y)) >= 0.9;
        bool rowIsMargin(int y, int from, int to) => share(from, to, x => matches(x, y)) >= 0.98;

        int left = 0;
        while(left < width / 2 && columnIsMargin(left)) left++;
        int right = width;
        while(right > width / 2 && columnIsMargin(right - 1)) right--;
        if(left >= width / 2 || right <= width / 2) return all;
        // links und rechts gleich breit, sonst ist es kein Rand um ein zentriertes Bild
        if(Math.Abs(left - (width - right)) > 2) return all;
        bool hasSides = left >= minimumMargin;
        if(!hasSides) {
            // das Bild reicht über die ganze Breite: höchstens oben und unten ist ein Rand
            left = 0;
            right = width;
            background = ((end - 1 - minimumMargin / 2) * width + width / 2) * 4;
            if(!rowIsMargin(end - 1 - minimumMargin / 2, 0, width)) return all;
        }

        // Unterkante der Werkzeugleiste: ab hier ist der Rand links (bzw. ohne Seitenrand die ganze Zeile) einfarbig
        int top = 0;
        int probe = hasSides ? left : width;
        while(top < end / 2 && !rowIsMargin(top, 0, probe)) top++;
        if(top >= end / 2) return all;
        while(top < end / 2 && rowIsMargin(top, left, right)) top++;
        int bottom = end;
        while(bottom > end / 2 && rowIsMargin(bottom - 1, left, right)) bottom--;
        if(top >= end / 2 || bottom <= end / 2) return all;
        return new PixelRect(left, top, right - left, bottom - top);
    }

    private static double share(int from, int to, Func<int, bool> matches) {
        int count = 0;
        for(int i = from; i < to; i++) {
            if(matches(i)) count++;
        }
        return count / (double)Math.Max(1, to - from);
    }

    private static bool isRemote(WindowInfo window, IReadOnlyList<string> remoteClasses) {
        return RemoteSession.IsRemoteWindowClass(window.ClassName, remoteClasses) || RemoteSession.IsTeamViewerWindow(window);
    }

    private static byte[] copyPixels(BitmapSource original, PixelRect rect) {
        BitmapSource source = original.Format.BitsPerPixel == 32 ? original : new FormatConvertedBitmap(original, PixelFormats.Bgra32, null, 0);
        int stride = rect.Width * 4;
        byte[] pixels = new byte[stride * rect.Height];
        source.CopyPixels(new Int32Rect(rect.X, rect.Y, rect.Width, rect.Height), pixels, stride, 0);
        return pixels;
    }
}
