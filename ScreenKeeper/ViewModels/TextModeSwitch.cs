using System.Windows;
using System.Windows.Media;
using ScreenKeeper.Models;
using ScreenKeeper.Services;
using ScreenKeeper.ViewModels.Tools;

namespace ScreenKeeper.ViewModels;

/// <summary>
/// Wechsel eines Texts zwischen freiem Text („Fixe Schriftgröße“) und festem Feld („Fixe Textbox“, ab 0.17). Der Wechsel
/// ist optisch neutral: Schriftgröße, Umbruch und Lage der Zeilen bleiben (bis auf das 0,5-px-Raster der automatischen
/// Größe) gleich. Ändert nur die übergebene Arbeitskopie; der Rückgängig-Schritt entsteht beim Aufrufer.
/// </summary>
public static class TextModeSwitch {
    // so viele Pixel darf das neue Feld wachsen, falls die Textmessung beim Rückweg knapp nicht passt
    private const int maxFieldGrowth = 4;

    /// <summary>Freier Text → Feld, Feld → freier Text.</summary>
    public static void Toggle(TextAnnotation text) {
        if(TextLayout.IsField(text)) {
            ToFree(text);
        } else {
            ToField(text);
        }
    }

    /// <summary>
    /// Feld → freier Text: die wirksame Schriftgröße (bei „Auto“ die berechnete) wird fest, die Innenbreite des Felds wird
    /// zur Umbruchbreite (beim freien Text zählt <see cref="TextAnnotation.Width"/> ohne Innenabstand), die Höhe entfällt.
    /// Die erste Zeile bleibt, wo sie war (auch bei vertikaler Ausrichtung im Feld).
    /// </summary>
    public static void ToFree(TextAnnotation text) {
        if(!TextLayout.IsField(text)) return;
        TextArrangement layout = TextLayout.Arrange(text, Brushes.Black);
        int padding = (int)layout.Padding;
        text.Y += (int)Math.Round(layout.Origin.Y - text.Y - layout.Padding);
        text.Width = Math.Max(1, text.Width!.Value - 2 * padding);
        text.Height = null;
        text.FontSize = layout.FontSize;
        text.AutoFontSize = false;
    }

    /// <summary>
    /// Freier Text → Feld mit automatischer Schriftgröße: das Feld bekommt die gemessenen Maße des Texts (leerer Text: eine
    /// Zeile, dreimal so breit wie hoch). Würde „Auto“ wegen Rundung der Textmessung kleiner rechnen als die bisherige
    /// Größe, wächst das Feld um wenige Pixel; reicht das nicht (Wort breiter als die Umbruchbreite), bleibt die
    /// Schriftgröße fest (<see cref="TextAnnotation.AutoFontSize"/> aus). Die feste Größe bleibt in
    /// <see cref="TextAnnotation.FontSize"/> erhalten.
    /// </summary>
    public static void ToField(TextAnnotation text) {
        if(TextLayout.IsField(text)) return;
        double fontSize = TextLayout.GetEffectiveFontSize(text);
        Rect bounds = TextLayout.GetBounds(text);
        int width = (int)Math.Ceiling(bounds.Width);
        int height = (int)Math.Ceiling(bounds.Height);
        if(string.IsNullOrEmpty(text.Text)) width = Math.Max(width, 3 * height);
        width = Math.Max(TextToolBase.MinFieldSize, width);
        height = Math.Max(TextToolBase.MinFieldSize, height);
        text.Width = width;
        text.Height = height;
        text.AutoFontSize = true;
        for(int i = 0; i < maxFieldGrowth && TextLayout.FindAutoFontSize(text) < fontSize; i++) {
            text.Width++;
            text.Height++;
        }
        if(TextLayout.FindAutoFontSize(text) >= fontSize) return;
        // passt bei der bisherigen Größe trotzdem nicht (z. B. ein Wort breiter als die Umbruchbreite, das „Auto“ nie
        // trennt): feste Schriftgröße behalten, sonst würde der Text sichtbar kleiner. Das Feld (Innenbreite = Umbruchbreite,
        // Höhe = gemessene Höhe) bricht das Wort dann genauso um wie der freie Text, nichts wird abgeschnitten
        text.Width = width;
        text.Height = height;
        text.AutoFontSize = false;
    }
}
