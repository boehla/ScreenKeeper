using ScreenKeeper.Models;

namespace ScreenKeeper.Services;

/// <summary>
/// Erkennt Programmfenster allein aus Bildpixeln (ab 0.18) – für Remotedesktop-Fenster, deren Inhalt für Windows nur ein
/// Bild ist. Rein rechnerisch, kein Win32/WPF.
/// <para>
/// Ablauf: gerade Kanten (Farbsprung zum Nachbarpixel) und Schließen-Kreuze suchen; je Kreuz den Rahmen mit den am
/// besten durchgehenden vier Kanten bestimmen. Von vorne nach hinten: Das erste vollständige Fenster wird übernommen, seine
/// Fläche gilt danach als verdeckt (zählt weder für noch gegen einen Rahmen), dann wird dahinter weitergesucht. Echte
/// Fensterecken enden dort – läuft eine Linie weiter, gehört sie zu einem anderen Fenster.
/// </para>
/// Es bleibt eine Schätzung: Fenster mit verdecktem Kreuz, ohne sichtbaren Rand oder in stark komprimierten Bildern fehlen.
/// </summary>
public static class ImageWindowDetector {
    private const int edgeThreshold = 6;
    private const int crossContrast = 25;
    private const int crossFlatness = 16;
    private const int padding = 26;
    // so viele Pixel neben einer Ecke zählen nicht (runde Ecken)
    private const int corner = 10;
    private const int maxWindows = 14;
    private const int maxLeftEdges = 60;
    // Abstand (von/bis) neben der Ecke, in dem eine Linie nicht weiterlaufen darf
    private const int outsideFrom = 5;
    private const int outsideTo = 26;
    private static readonly int[] crossSizes = { 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20 };

    /// <summary>Schließen-Kreuz: Mitte und Kantenlänge in Pixeln.</summary>
    private readonly record struct Cross(double X, double Y, int Size);

    /// <summary>Bester Rahmen zu einem Kreuz; <c>Value</c> = Güte, <c>Coverage</c> = Anteil sichtbarer Kante, <c>Joints</c> = durchlaufende Linien.</summary>
    private readonly record struct Frame(PixelRect Rect, double Value, double Coverage, int Joints) {
        public long Area => (long)Rect.Width * Rect.Height;
    }

    /// <summary>
    /// Fenster im Bild, von vorne nach hinten.
    /// </summary>
    /// <param name="pixels">32 Bit je Pixel (B, G, R, beliebig), ohne Zeilenabstand</param>
    /// <param name="covered">verdeckte Flächen (Bildpixel), z. B. andere Fenster vor dem Remotedesktop</param>
    public static List<PixelRect> Find(byte[] pixels, int width, int height, IReadOnlyList<PixelRect> covered, CancellationToken cancellation = default) {
        List<PixelRect> result = new List<PixelRect>();
        if(width < 100 || height < 100 || width > ushort.MaxValue || height > ushort.MaxValue) return result;
        EdgeMap map = new EdgeMap(pixels, width, height);
        foreach(PixelRect rect in covered) map.Cover(rect, false);
        cancellation.ThrowIfCancellationRequested();

        List<Cross> all = findCrosses(pixels, width, map.Height, cancellation).Where(c => !covered.Any(r => r.Contains((int)c.X, (int)c.Y))).ToList();
        List<Cross> open = new List<Cross>(all);
        while(open.Count > 0 && result.Count < maxWindows) {
            cancellation.ThrowIfCancellationRequested();
            map.Sum();
            Frame?[] frames = new Frame?[open.Count];
            Parallel.For(0, open.Count, new ParallelOptions { CancellationToken = cancellation }, i => frames[i] = findFrame(map, open[i], all));
            int best = chooseFront(frames);
            if(best < 0) break;
            PixelRect found = frames[best]!.Value.Rect;
            result.Add(found);
            map.Cover(found, found.Y <= 1);
            Cross used = open[best];
            open.RemoveAll(c => c == used || (c.X >= found.X && c.X < found.Right && c.Y >= found.Y && c.Y < found.Bottom));
        }
        return result;
    }

    /// <summary>
    /// Vorderstes Fenster: das kleinste mit vollständigem Rahmen (läge es hinten, wäre er unterbrochen), sonst der beste
    /// Rahmen, wenn er gut genug ist; -1 = keins.
    /// </summary>
    private static int chooseFront(Frame?[] frames) {
        int best = -1;
        for(int i = 0; i < frames.Length; i++) {
            if(!(frames[i] is Frame frame) || frame.Joints != 0 || frame.Coverage < 0.92 || frame.Value < 0.84) continue;
            if(best < 0 || frame.Area < frames[best]!.Value.Area) best = i;
        }
        if(best >= 0) return best;
        for(int i = 0; i < frames.Length; i++) {
            if(!(frames[i] is Frame frame) || frame.Value < 0.84) continue;
            if(best < 0 || frame.Value > frames[best]!.Value.Value) best = i;
        }
        return best;
    }

    // ---------- Schließen-Kreuz ----------

    /// <summary>
    /// Kreuze: beide Diagonalen heben sich durchgehend und in dieselbe Richtung von einem gleichmäßigen Hintergrund ab.
    /// </summary>
    private static List<Cross> findCrosses(byte[] pixels, int width, int height, CancellationToken cancellation) {
        int stride = width + 2 * padding;
        short[] gray = new short[stride * (height + 2 * padding)];
        for(int y = 0; y < height + 2 * padding; y++) {
            int sourceY = Math.Clamp(y - padding, 0, height - 1);
            for(int x = 0; x < stride; x++) {
                int source = (sourceY * width + Math.Clamp(x - padding, 0, width - 1)) * 4;
                gray[y * stride + x] = (short)((pixels[source] + pixels[source + 1] + pixels[source + 2]) / 3);
            }
        }
        List<Cross>[] found = new List<Cross>[crossSizes.Length];
        Parallel.For(0, crossSizes.Length, new ParallelOptions { CancellationToken = cancellation }, i => found[i] = findCrosses(gray, stride, width, height, crossSizes[i]));

        List<Cross> result = new List<Cross>();
        foreach(Cross cross in found.SelectMany(f => f).OrderByDescending(c => c.Size)) {
            if(!result.Any(c => Math.Abs(c.X - cross.X) <= 4 && Math.Abs(c.Y - cross.Y) <= 4)) result.Add(cross);
        }
        return result;
    }

    private static List<Cross> findCrosses(short[] gray, int stride, int width, int height, int size) {
        List<Cross> result = new List<Cross>();
        int middle = size / 2;
        int last = size - 2;
        int[] background = new[] { (1, middle), (last, middle), (middle, 1), (middle, last), (-3, middle), (size + 2, middle), (middle, -3), (middle, size + 2), (-3, -3), (size + 2, size + 2), (-3, size + 2), (size + 2, -3) }
            .Select(p => p.Item1 * stride + p.Item2).ToArray();
        for(int y = 0; y < height; y++) {
            int row = (y + padding) * stride + padding;
            for(int x = 0; x < width; x++) {
                int at = row + x;
                int reference = gray[at + background[0]];
                // schnelle Vorauswahl: die vier Enden müssen sich abheben
                if(Math.Abs(gray[at + stride + 1] - reference) <= crossContrast) continue;
                if(Math.Abs(gray[at + stride + last] - reference) <= crossContrast) continue;
                if(Math.Abs(gray[at + last * stride + 1] - reference) <= crossContrast) continue;
                if(Math.Abs(gray[at + last * stride + last] - reference) <= crossContrast) continue;
                if(isCross(gray, stride, at, size, background)) result.Add(new Cross(x + size / 2.0, y + size / 2.0, size));
            }
        }
        return result;
    }

    private static bool isCross(short[] gray, int stride, int at, int size, int[] background) {
        int low = int.MaxValue;
        int high = int.MinValue;
        int sum = 0;
        foreach(int offset in background) {
            int value = gray[at + offset];
            low = Math.Min(low, value);
            high = Math.Max(high, value);
            sum += value;
        }
        if(high - low >= crossFlatness) return false;
        double mean = sum / (double)background.Length;
        bool brighter = true;
        bool darker = true;
        for(int i = 1; i < size - 1; i++) {
            double first = gray[at + i * stride + i] - mean;
            double second = gray[at + i * stride + size - 1 - i] - mean;
            brighter &= first > crossContrast && second > crossContrast;
            darker &= first < -crossContrast && second < -crossContrast;
            if(!brighter && !darker) return false;
        }
        return true;
    }

    // ---------- Rahmen ----------

    /// <summary>
    /// Bester Rahmen, dessen rechte obere Ecke zum Kreuz passt; null = keiner.
    /// </summary>
    private static Frame? findFrame(EdgeMap map, Cross cross, List<Cross> all) {
        int width = map.Width;
        int height = map.Height;
        int size = cross.Size;
        int crossX = (int)cross.X;
        int crossY = (int)cross.Y;

        // oben und rechts: gleich neben dem Kreuz durchgehende Kanten
        List<int> tops = new List<int>();
        for(int y = Math.Max(0, (int)(cross.Y - 3.2 * size)); y < Math.Max(1, (int)(cross.Y - 0.6 * size)); y++) {
            if(map.Horizontal(y, Math.Max(0, crossX - 10 * size), crossX).Ratio >= 0.8) tops.Add(y);
        }
        List<int> rights = new List<int>();
        for(int x = (int)(cross.X + 0.7 * size); x <= Math.Min(width, (int)(cross.X + 4.2 * size)); x++) {
            EdgeShare share = map.Vertical(x, crossY, Math.Min(height, crossY + 4 * size));
            if(share.Ratio >= 0.8 && share.Visible > 5) rights.Add(x);
        }
        if(tops.Count == 0 || rights.Count == 0) return null;

        Frame? best = null;
        foreach(int top in tops) {
            int sideStart = Math.Min(height - 1, top + corner);
            List<int> lefts = new List<int>();
            for(int x = 0; x < Math.Max(1, (int)(cross.X - 9 * size)); x++) {
                EdgeShare share = map.Vertical(x, sideStart, Math.Min(height, sideStart + 3 * size));
                if(share.Ratio >= 0.75 || share.Visible < 5) lefts.Add(x);
            }
            foreach(int right in rights) {
                foreach(int left in limitLefts(map, lefts, cross, all, top, right)) {
                    Frame? frame = findBottom(map, left, top, right, sideStart, size);
                    if(frame.HasValue && (!best.HasValue || isBetter(frame.Value, best.Value))) best = frame;
                }
            }
        }
        return best;
    }

    private static bool isBetter(Frame frame, Frame than) {
        double value = Math.Round(frame.Value, 2);
        double other = Math.Round(than.Value, 2);
        return value > other || (value == other && frame.Area > than.Area);
    }

    private static IEnumerable<int> limitLefts(EdgeMap map, List<int> lefts, Cross cross, List<Cross> all, int top, int right) {
        IEnumerable<int> candidates = lefts;
        if(right >= map.Width && top <= 0) {
            // oben und rechts am Rand: maximiert (dann reicht es bis ganz links, eine Seitenleiste ist kein Fensterrand) oder
            // angedockt – dann steht links neben der Kante das Kreuz des Nachbarn
            candidates = lefts.Where(x => x == 0 || all.Any(c => c != cross && x - c.X >= 0.7 * c.Size && x - c.X <= 4.2 * c.Size && Math.Abs(c.Y - cross.Y) <= cross.Size));
        }
        int end = right - corner;
        List<(int X, double Ratio)> usable = new List<(int X, double Ratio)>();
        foreach(int x in candidates) {
            int start = Math.Min(x + corner, end);
            EdgeShare edge = map.Horizontal(top, start, end);
            if(edge.Ratio < 0.8 || edge.Visible < 25) continue;
            // die Oberkante muss bis zur linken Ecke reichen
            EdgeShare near = map.Horizontal(top, start, Math.Min(start + 40, end));
            if(near.Ratio < 0.8 && near.Visible >= 5) continue;
            usable.Add((x, edge.Ratio));
        }
        if(usable.Count > maxLeftEdges) usable = usable.OrderByDescending(u => u.Ratio).Take(maxLeftEdges).ToList();
        return usable.Select(u => u.X);
    }

    /// <summary>Beste Unterkante zu fester linker, oberer und rechter Kante; null = keine.</summary>
    private static Frame? findBottom(EdgeMap map, int left, int top, int right, int sideStart, int size) {
        int width = map.Width;
        int height = map.Height;
        int start = left + corner;
        int end = right - corner;
        double topRatio = map.Horizontal(top, start, end).Ratio;
        bool maximized = left <= 0 && right >= width && top <= 0;
        int sideJoints = joints(map, left, top, right, false);
        Frame? best = null;
        for(int bottom = maximized ? height : Math.Min(height, top + 6 * size); bottom <= height; bottom++) {
            EdgeShare lower = map.Horizontal(bottom, start, end);
            if(lower.Ratio < 0.65) continue;
            int sideEnd = Math.Max(bottom - corner, sideStart);
            EdgeShare leftSide = map.Vertical(left, sideStart, sideEnd);
            EdgeShare rightSide = map.Vertical(right, sideStart, sideEnd);
            if(leftSide.Ratio < 0.65 || rightSide.Ratio < 0.65) continue;
            double coverage = (topRatio + leftSide.Ratio + rightSide.Ratio + lower.Ratio) / 4;
            if(coverage < 0.85) continue;
            double sideLength = Math.Max(1, sideEnd - sideStart);
            // von jeder Seite muss ein Teil zu sehen sein
            double visible = Math.Min(Math.Min(leftSide.Visible / sideLength, rightSide.Visible / sideLength), lower.Visible / (double)Math.Max(1, end - start));
            if(visible < 0.1) continue;
            int count = sideJoints + (bottom < height ? joints(map, left, bottom, right, true) : 0);
            // der Bildrand ist immer „Kante“ und damit ein schwächeres Indiz als eine echte
            int atBorder = (left <= 0 ? 1 : 0) + (right >= width ? 1 : 0) + (top <= 0 ? 1 : 0) + (bottom >= height ? 1 : 0);
            double value = coverage - 0.08 * count + 0.04 * Math.Min(1, visible * 2) - 0.02 * atBorder;
            // ein 1 Pixel breiter Rahmen hat zwei gleich gute Kanten: die äußere nehmen
            bool outer = best.HasValue && bottom - best.Value.Rect.Bottom <= 2 && value >= best.Value.Value - 0.005;
            if(!best.HasValue || value > best.Value.Value || outer) best = new Frame(new PixelRect(left, top, right - left, bottom - top), value, coverage, count);
        }
        return best;
    }

    /// <summary>Wie viele Linien laufen an den beiden Ecken der Kante <paramref name="y"/> nach außen weiter?</summary>
    private static int joints(EdgeMap map, int left, int y, int right, bool below) {
        int count = 0;
        int from = below ? y + outsideFrom : y - outsideTo;
        int to = below ? y + outsideTo : y - outsideFrom;
        if(left > 0 && left < map.Width && map.IsVerticalLine(left, from, to)) count++;
        if(right > 0 && right < map.Width && map.IsVerticalLine(right, from, to)) count++;
        if(y <= 0) return count;
        if(map.IsHorizontalLine(y, left - outsideTo, left - outsideFrom)) count++;
        if(map.IsHorizontalLine(y, right + outsideFrom, right + outsideTo)) count++;
        return count;
    }

    // ---------- Kanten ----------

    /// <summary>Anteil Kante an der sichtbaren Länge eines Abschnitts.</summary>
    private readonly record struct EdgeShare(double Ratio, int Visible) {
        public bool IsLine => Visible >= 10 && Ratio >= 0.6;
    }

    /// <summary>
    /// Kanten zwischen den Pixeln: senkrechte links von Spalte x, waagrechte über Zeile y (0 … Breite bzw. Höhe, der Bildrand
    /// zählt als Kante). Summen je Spalte bzw. Zeile, damit jeder Abschnitt sofort auswertbar ist.
    /// </summary>
    private sealed class EdgeMap {
        private const byte edge = 1;
        private const byte hidden = 2;
        // so viele Farbwechsel entlang der 21 geprüften Pixel hat eine echte Linie höchstens
        private const int maxChanges = 4;

        private readonly int columns;
        private readonly byte[] vertical;
        private readonly byte[] horizontal;
        // untere 16 Bit: sichtbare Kantenpixel, obere 16 Bit: sichtbare Pixel – jeweils ab Zeile bzw. Spalte 0
        private readonly uint[] verticalSum;
        private readonly uint[] horizontalSum;

        public EdgeMap(byte[] pixels, int width, int height) {
            Width = width;
            columns = width + 1;
            vertical = new byte[columns * height];
            horizontal = new byte[columns * (height + 1)];
            Parallel.For(0, height, y => {
                int row = y * columns;
                int source = y * width * 4;
                for(int x = 1; x < width; x++) {
                    if(differs(pixels, source + x * 4, source + (x - 1) * 4)) vertical[row + x] = edge;
                }
                vertical[row] = edge;
                vertical[row + width] = edge;
                if(y == 0) return;
                for(int x = 0; x < width; x++) {
                    if(differs(pixels, source + x * 4, source + (x - width) * 4)) horizontal[row + x] = edge;
                }
            });
            Height = findWorkArea(height);
            for(int x = 0; x < width; x++) {
                horizontal[x] = edge;
                horizontal[Height * columns + x] = edge;
            }
            verticalSum = new uint[columns * (Height + 1)];
            horizontalSum = new uint[columns * (Height + 1)];
        }

        public int Width { get; }

        /// <summary>Höhe ohne Taskleiste.</summary>
        public int Height { get; }

        /// <summary>Fläche eines Fensters samt Rand ab jetzt als verdeckt behandeln.</summary>
        /// <param name="keepSides">Seitenränder sichtbar lassen (oben angedockte Fenster teilen sich den Rand)</param>
        public void Cover(PixelRect rect, bool keepSides) {
            int left = keepSides ? rect.X + 2 : rect.X - 2;
            int right = keepSides ? rect.Right - 1 : rect.Right + 3;
            hide(vertical, left, right, rect.Y - 2, Math.Min(Height, rect.Bottom + 2));
            hide(horizontal, rect.X - 2, Math.Min(Width, rect.Right + 2), rect.Y - 2, Math.Min(Height + 1, rect.Bottom + 3));
        }

        public void Sum() {
            const int block = 256;
            Parallel.For(0, (columns + block - 1) / block, i => {
                int end = Math.Min(columns, (i + 1) * block);
                for(int y = 0; y < Height; y++) {
                    int row = y * columns;
                    for(int x = i * block; x < end; x++) verticalSum[row + columns + x] = verticalSum[row + x] + weight(vertical[row + x]);
                }
            });
            Parallel.For(0, Height + 1, y => {
                int row = y * columns;
                for(int x = 0; x < Width; x++) horizontalSum[row + x + 1] = horizontalSum[row + x] + weight(horizontal[row + x]);
            });
        }

        public EdgeShare Vertical(int x, int from, int to) {
            from = Math.Clamp(from, 0, Height);
            to = Math.Clamp(to, 0, Height);
            return to <= from ? default : share(verticalSum[to * columns + x] - verticalSum[from * columns + x]);
        }

        public EdgeShare Horizontal(int y, int from, int to) {
            from = Math.Clamp(from, 0, Width);
            to = Math.Clamp(to, 0, Width);
            return to <= from ? default : share(horizontalSum[y * columns + to] - horizontalSum[y * columns + from]);
        }

        /// <summary>
        /// Gerade Linie statt zufällig gleich hoher Schrift: Mindestens eine der beiden Pixelspalten neben der Kante ist (fast)
        /// einfarbig, bei Text wechseln beide ständig die Farbe.
        /// </summary>
        public bool IsVerticalLine(int x, int from, int to) {
            from = Math.Clamp(from, 0, Height);
            to = Math.Clamp(to, 0, Height);
            if(!Vertical(x, from, to).IsLine) return false;
            return Math.Min(changesInColumn(x - 1, from, to), changesInColumn(x, from, to)) <= maxChanges;
        }

        public bool IsHorizontalLine(int y, int from, int to) {
            from = Math.Clamp(from, 0, Width);
            to = Math.Clamp(to, 0, Width);
            if(!Horizontal(y, from, to).IsLine) return false;
            return Math.Min(changesInRow(y - 1, from, to), changesInRow(y, from, to)) <= maxChanges;
        }

        private int changesInColumn(int x, int from, int to) {
            if(x < 0 || x >= Width) return 0;
            int count = 0;
            for(int y = from + 1; y < to; y++) count += horizontal[y * columns + x] & edge;
            return count;
        }

        private int changesInRow(int y, int from, int to) {
            if(y < 0 || y >= Height) return 0;
            int count = 0;
            for(int x = from + 1; x < to; x++) count += vertical[y * columns + x] & edge;
            return count;
        }

        private static EdgeShare share(uint sum) {
            int visible = (int)(sum >> 16);
            return new EdgeShare((sum & 0xFFFF) / (double)Math.Max(1, visible), visible);
        }

        private static uint weight(byte value) {
            return (value & hidden) != 0 ? 0u : 0x10000u | value;
        }

        private static bool differs(byte[] pixels, int a, int b) {
            return Math.Abs(pixels[a] - pixels[b]) >= edgeThreshold || Math.Abs(pixels[a + 1] - pixels[b + 1]) >= edgeThreshold || Math.Abs(pixels[a + 2] - pixels[b + 2]) >= edgeThreshold;
        }

        private void hide(byte[] map, int left, int right, int top, int bottom) {
            for(int y = Math.Max(0, top); y < bottom; y++) {
                for(int x = Math.Max(0, left); x < Math.Min(columns, right); x++) map[y * columns + x] |= hidden;
            }
        }

        /// <summary>
        /// Oberkante der Taskleiste: die letzte fast durchgehende waagrechte Linie knapp über dem unteren Bildrand; ohne
        /// Taskleiste die ganze Höhe.
        /// </summary>
        private int findWorkArea(int height) {
            for(int y = height - 37; y >= Math.Max(1, height - 90); y--) {
                int count = 0;
                for(int x = 0; x < Width; x++) count += horizontal[y * columns + x];
                if(count >= 0.9 * Width) return y;
            }
            return height;
        }
    }
}
