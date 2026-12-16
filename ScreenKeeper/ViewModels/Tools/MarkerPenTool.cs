using ScreenKeeper.Models;
using ScreenKeeper.Resources;
using ScreenKeeper.Services;

namespace ScreenKeeper.ViewModels.Tools;

/// <summary>
/// Werkzeug „Marker-Stift“ (ab 0.17): wie mit einem echten Markerstift über Text fahren. Gedrückt ziehen führt eine
/// senkrechte Stiftspitze (<see cref="ToolOptions.MarkerPenHeight"/> hoch, um die Maus zentriert, per +/− änderbar – auch
/// während des Ziehens) frei entlang des Mauswegs; markiert ist die Vereinigung der überstrichenen Flächen
/// (<see cref="HighlightAnnotation.Points"/> + <see cref="HighlightAnnotation.PenHeight"/>, siehe
/// <see cref="HighlightStroke"/>), mehrfach überstrichene Stellen werden nicht dunkler. Mit Shift entsteht stattdessen
/// ein gerader waagrechter Balken auf der Zeile des Startpunkts (ein Rechteck-Textmarker; umschaltbar, sobald sich die
/// Maus bewegt). Ergebnis ist immer ein <see cref="HighlightAnnotation"/> in <see cref="ToolOptions.HighlightColor"/>.
/// </summary>
public sealed class MarkerPenTool : DrawingToolBase {
    public const string ToolKey = "markerPen";

    /// <summary>Stifthöhe in Bildpixeln: Standard, Grenzen und Schritt von +/− (immer gerade, damit waagrechte Kanten scharf sind).</summary>
    public const int DefaultHeight = 24;

    public const int MinHeight = 6;

    public const int MaxHeight = 200;

    public const int HeightStep = 2;

    /// <summary>Abweichung, bis zu der Punkte des fertigen Strichs ausgedünnt werden (wie Freihand).</summary>
    public const double SimplifyTolerance = FreehandTool.SimplifyTolerance;

    // vollständiger Mausweg des laufenden Strichs (bleibt beim Umschalten mit Shift erhalten)
    private List<PixelPoint> path = new List<PixelPoint>();

    public MarkerPenTool(EditorViewModel editor) : base(editor) {
    }

    public override string Key => ToolKey;

    public override string ToolTip => Strings.ToolMarkerPen;

    // markierter Streifen mit einem Textcursor am Ende
    public override string IconData => "M3,7.5 H13 V12.5 H3 Z M16,4.5 V15.5 M14.5,4.5 H17.5 M14.5,15.5 H17.5";

    public override string AnnotationType => AnnotationTypes.Highlight;

    /// <summary>Gültige Stifthöhe: auf <see cref="MinHeight"/> … <see cref="MaxHeight"/> begrenzt, ungerade abgerundet.</summary>
    public static int ClampHeight(int height) {
        int clamped = Math.Clamp(height, MinHeight, MaxHeight);
        return clamped - clamped % 2;
    }

    /// <summary>
    /// Gerader Balken (Shift) von <paramref name="start"/> nach <paramref name="current"/> (beide inklusive und im Bild):
    /// <paramref name="height"/> Pixel hoch, senkrecht um die Zeile des Startpunkts zentriert (die Y-Position der Maus
    /// zählt nicht), waagrecht vom Start bis zur Maus; auf <paramref name="bounds"/> beschnitten.
    /// </summary>
    public static PixelRect GetBar(PixelPoint start, PixelPoint current, int height, PixelRect bounds) {
        int left = Math.Min(start.X, current.X);
        int right = Math.Max(start.X, current.X) + 1;
        int top = start.Y - height / 2;
        int bottom = top + height;
        top = Math.Max(top, bounds.Y);
        bottom = Math.Min(bottom, bounds.Bottom);
        left = Math.Max(left, bounds.X);
        right = Math.Min(right, bounds.Right);
        return new PixelRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    /// <summary>
    /// Wo die Stiftspitze an der Mausposition läge – für die Vorschau am Zeiger: eine Spalte breit, Höhe und Lage genau
    /// wie die Spitze des Strichs (am Bildrand beschnitten); während eines Shift-Strichs auf der Zeile des Startpunkts.
    /// </summary>
    public PixelRect GetCaretBar(PointerInput input) {
        PixelPoint at = SelectionGeometry.ClampPoint(input.Pixel, Editor.ImageBounds);
        PixelPoint row = input.Shift && GestureStart.HasValue ? GestureStart.Value : at;
        PixelPoint point = new PixelPoint(at.X, row.Y);
        return GetBar(point, point, Editor.Options.MarkerPenHeight, Editor.ImageBounds);
    }

    /// <summary>Die Stifthöhe hat sich geändert: der ganze gerade gezeichnete Strich passt sich sofort an.</summary>
    public void OnHeightChanged() {
        RefreshGesture();
    }

    protected override Annotation CreateAnnotation(PixelPoint start) {
        path = new List<PixelPoint> { start };
        HighlightAnnotation annotation = new HighlightAnnotation { Color = Editor.Options.HighlightColor };
        applyStroke(annotation);
        return annotation;
    }

    protected override void UpdateAnnotation(Annotation annotation, PixelPoint start, PixelPoint current, PointerInput input) {
        HighlightAnnotation highlight = (HighlightAnnotation)annotation;
        if(path[path.Count - 1] != current) path.Add(current);
        if(input.Shift) {
            // gerader Balken auf der Startzeile: ein einfaches Rechteck
            highlight.Points = null;
            highlight.PenHeight = null;
            highlight.Rect = GetBar(start, current, Editor.Options.MarkerPenHeight, Editor.ImageBounds);
            return;
        }
        applyStroke(highlight);
    }

    protected override void Complete(Annotation annotation) {
        HighlightAnnotation highlight = (HighlightAnnotation)annotation;
        if(!highlight.IsStroke) return;
        highlight.Points = AnnotationGeometry.Simplify(path, SimplifyTolerance);
        highlight.UpdateRect();
    }

    protected override bool IsValid(Annotation annotation) {
        HighlightAnnotation highlight = (HighlightAnnotation)annotation;
        if(!highlight.IsStroke) return highlight.Rect.Width >= MinSize && highlight.Rect.Height > 0;
        // Ausdehnung des Mauswegs (ohne die Stifthöhe): ein reiner Klick bzw. ein Wackeln um 1–2 px legt nichts an
        PixelRect extent = AnnotationGeometry.GetBounds(highlight.Points!);
        return extent.Width >= MinSize || extent.Height >= MinSize;
    }

    private void applyStroke(HighlightAnnotation highlight) {
        // der laufende Strich nutzt den Weg direkt (beim Loslassen ausgedünnt und als eigene Liste übernommen)
        highlight.Points = path;
        highlight.PenHeight = Editor.Options.MarkerPenHeight;
        highlight.UpdateRect();
    }
}
