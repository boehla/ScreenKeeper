using System.Windows;
using System.Windows.Media;
using ScreenKeeper.Models;

namespace ScreenKeeper.Services;

/// <summary>
/// Form eines freien Marker-Stift-Strichs (<see cref="HighlightAnnotation.IsStroke"/>, ab 0.17): Die senkrechte
/// Stiftspitze (1 px breit, <see cref="HighlightAnnotation.PenHeight"/> hoch) wird von Punkt zu Punkt geführt; jedes
/// Segment überstreicht die konvexe Hülle der beiden Spitzen. Alle Hüllen haben denselben Umlaufsinn, mit der Füllregel
/// „Nonzero“ ergibt ihre Summe also genau die Vereinigung – ohne Löcher, auch wo sich der Strich selbst überschneidet.
/// Für Anzeige, Export (Clip über eine einmal multiplizierte Fläche) und Treffertest.
/// </summary>
public static class HighlightStroke {
    /// <summary>Spitze am Punkt: [x, x + 1] × [y − h/2, y + h/2].</summary>
    public static Rect GetTip(PixelPoint point, double penHeight) {
        return new Rect(point.X, point.Y - penHeight / 2, 1, penHeight);
    }

    /// <summary>
    /// Die konvexen Vielecke des Strichs (eins je Segment, bei nur einem Punkt die Spitze), alle im selben Umlaufsinn.
    /// Leer, wenn das Objekt kein Strich ist.
    /// </summary>
    public static List<Point[]> GetPolygons(HighlightAnnotation annotation) {
        List<Point[]> result = new List<Point[]>();
        if(!annotation.IsStroke) return result;
        List<PixelPoint> points = annotation.Points!;
        double height = annotation.PenHeight!.Value;
        if(points.Count == 1) {
            result.Add(hull(corners(GetTip(points[0], height), Rect.Empty)));
            return result;
        }
        for(int i = 1; i < points.Count; i++) {
            if(points[i] == points[i - 1] && i > 1) continue;
            result.Add(hull(corners(GetTip(points[i - 1], height), GetTip(points[i], height))));
        }
        return result;
    }

    /// <summary>Geometrie der Form (Füllregel Nonzero, eingefroren); null, wenn das Objekt kein Strich ist.</summary>
    public static Geometry? BuildGeometry(HighlightAnnotation annotation) {
        List<Point[]> polygons = GetPolygons(annotation);
        if(polygons.Count == 0) return null;
        StreamGeometry geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (StreamGeometryContext context = geometry.Open()) {
            foreach(Point[] polygon in polygons) {
                context.BeginFigure(polygon[0], true, true);
                context.PolyLineTo(polygon.Skip(1).ToList(), true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Liegt der Punkt in der Form oder höchstens <paramref name="tolerance"/> daneben?</summary>
    public static bool HitTest(HighlightAnnotation annotation, double x, double y, double tolerance) {
        foreach(Point[] polygon in GetPolygons(annotation)) {
            if(AnnotationGeometry.IsInConvexPolygon(x, y, polygon)) return true;
            for(int i = 0; i < polygon.Length; i++) {
                if(AnnotationGeometry.DistanceToSegment(x, y, polygon[i], polygon[(i + 1) % polygon.Length]) <= tolerance) return true;
            }
        }
        return false;
    }

    private static List<Point> corners(Rect a, Rect b) {
        List<Point> result = new List<Point> { a.TopLeft, a.TopRight, a.BottomRight, a.BottomLeft };
        if(!b.IsEmpty) result.AddRange(new[] { b.TopLeft, b.TopRight, b.BottomRight, b.BottomLeft });
        return result;
    }

    /// <summary>Konvexe Hülle (Andrew), immer im selben Umlaufsinn (im Bild im Uhrzeigersinn), ohne kollineare Punkte.</summary>
    private static Point[] hull(List<Point> points) {
        List<Point> sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if(sorted.Count < 3) return sorted.ToArray();
        List<Point> lower = new List<Point>();
        foreach(Point point in sorted) {
            while(lower.Count >= 2 && cross(lower[lower.Count - 2], lower[lower.Count - 1], point) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(point);
        }
        List<Point> upper = new List<Point>();
        for(int i = sorted.Count - 1; i >= 0; i--) {
            Point point = sorted[i];
            while(upper.Count >= 2 && cross(upper[upper.Count - 2], upper[upper.Count - 1], point) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(point);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower.ToArray();
    }

    private static double cross(Point o, Point a, Point b) {
        return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
    }
}
