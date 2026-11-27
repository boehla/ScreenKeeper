using ScreenKeeper.Models;
using ScreenKeeper.Resources;
using ScreenKeeper.Services;

namespace ScreenKeeper.ViewModels.Tools;

/// <summary>
/// Werkzeug „Fixe Schriftgröße“ (freier Text, ab 0.17; bis 0.16 Teil des einen Text-Werkzeugs): Klick setzt die
/// Position eines freien Texts (der Text beginnt am Klickpunkt und wächst in Breite und Höhe mit dem Inhalt). Aufziehen
/// legt nur die Umbruchbreite fest (<see cref="TextAnnotation.Width"/>, die Höhe wächst weiter mit dem Text; senkrechte
/// Bewegung zählt nicht). Schriftgröße immer fest (<see cref="ToolOptions.FontSize"/>, kein „Auto“).
/// </summary>
public sealed class TextTool : TextToolBase {
    public const string ToolKey = "text";

    /// <summary>Symbol „T“ (auch am Wechsel-Knopf, wenn er zu freiem Text wechselt).</summary>
    public const string Icon = "M4,5.5 V3 H16 V5.5 M10,3 V17 M7.5,17 H12.5";

    public TextTool(EditorViewModel editor)
        : base(editor) {
    }

    public override string Key => ToolKey;

    public override string ToolTip => Strings.ToolText;

    public override string IconData => Icon;

    public override bool CreatesField => false;

    /// <summary>Freier Text, dessen erste Zeile am Klickpunkt beginnt (Innenabstand davor).</summary>
    public override TextAnnotation CreateAtClick(PixelPoint point) {
        TextAnnotation text = CreateBase(Editor.Options.FontSize);
        double padding = TextLayout.GetPadding(text.FontSize);
        text.X = point.X - (int)padding;
        text.Y = point.Y - (int)padding;
        return text;
    }

    /// <summary>
    /// Freier Text mit Umbruchbreite: das Textfeld (inklusive Innenabstand) ist so breit wie der Rahmen, mindestens aber
    /// eine Schriftgröße. Nachträglich hat freier Text keine Anfasser (ab 0.17); die Umbruchbreite ändert man über den
    /// Wechsel zur Textbox.
    /// </summary>
    public override TextAnnotation CreateFromDrag(PixelRect box) {
        TextAnnotation text = CreateBase(Editor.Options.FontSize);
        double padding = TextLayout.GetPadding(text.FontSize);
        text.X = box.X;
        text.Y = box.Y;
        text.Width = (int)Math.Max(Math.Ceiling(text.FontSize), box.Width - 2 * padding);
        return text;
    }

    /// <summary>Nur die Breite folgt der Maus; die Höhe zeigt eine leere Zeile in der aktuellen Schriftgröße.</summary>
    protected override PixelRect GetDragRect(PixelPoint start, PixelPoint current, bool shift) {
        int left = Math.Min(start.X, current.X);
        int width = Math.Abs(current.X - start.X) + 1;
        TextAnnotation line = CreateBase(Editor.Options.FontSize);
        int height = (int)Math.Ceiling(TextLayout.GetBounds(line).Height);
        height = Math.Max(1, Math.Min(height, Editor.ImageBounds.Bottom - start.Y));
        return new PixelRect(left, start.Y, width, height);
    }

    protected override bool IsLargeEnough(PixelRect box) {
        return box.Width >= MinFieldSize;
    }

    protected override EditorCursor GetIdleCursor() {
        return EditorCursor.IBeam;
    }
}
