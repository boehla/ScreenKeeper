using ScreenKeeper.Models;
using ScreenKeeper.Resources;

namespace ScreenKeeper.ViewModels.Tools;

/// <summary>
/// Werkzeug „Fixe Textbox“ (festes Textfeld, ab 0.17): Aufziehen legt wie beim Rechteck ein Feld in Breite und Höhe fest
/// (Shift: Quadrat), ein Klick ohne Ziehen ein Feld in der Standardgröße <see cref="DefaultWidth"/> ×
/// <see cref="DefaultHeight"/> mit der linken oberen Ecke am Klickpunkt (im Bild gehalten). Schriftgröße nach
/// <see cref="ToolOptions.TextBoxAutoFontSize"/> bzw. <see cref="ToolOptions.TextBoxFontSize"/> (Standard „Auto“).
/// </summary>
public sealed class TextBoxTool : TextToolBase {
    public const string ToolKey = "textbox";

    /// <summary>Größe eines per Klick angelegten Felds in Bildpixeln.</summary>
    public const int DefaultWidth = 240;

    public const int DefaultHeight = 80;

    /// <summary>Symbol „T“ im Rahmen (auch am Wechsel-Knopf, wenn er zur Textbox wechselt).</summary>
    public const string Icon = "M2.5,3.5 H17.5 V16.5 H2.5 Z M6.5,7.5 V6.5 H13.5 V7.5 M10,6.5 V13.5 M8.5,13.5 H11.5";

    public TextBoxTool(EditorViewModel editor)
        : base(editor) {
    }

    public override string Key => ToolKey;

    public override string ToolTip => Strings.ToolTextBox;

    public override string IconData => Icon;

    public override bool CreatesField => true;

    /// <summary>Feld in Standardgröße ab dem Klickpunkt, ins Bild geschoben (bei kleinen Bildern auch verkleinert).</summary>
    public override TextAnnotation CreateAtClick(PixelPoint point) {
        PixelRect box = SelectionGeometry.MoveWithin(new PixelRect(point.X, point.Y, DefaultWidth, DefaultHeight), 0, 0, Editor.ImageBounds);
        return CreateFromDrag(box);
    }

    /// <summary>Feld genau im Rahmen.</summary>
    public override TextAnnotation CreateFromDrag(PixelRect box) {
        ToolOptions options = Editor.Options;
        TextAnnotation text = CreateBase(options.TextBoxFontSize);
        text.X = box.X;
        text.Y = box.Y;
        text.Width = box.Width;
        text.Height = box.Height;
        text.AutoFontSize = options.TextBoxAutoFontSize;
        return text;
    }

    protected override PixelRect GetDragRect(PixelPoint start, PixelPoint current, bool shift) {
        return DrawingToolBase.GetRect(start, current, shift);
    }

    protected override bool IsLargeEnough(PixelRect box) {
        return box.Width >= MinFieldSize && box.Height >= MinFieldSize;
    }

    protected override EditorCursor GetIdleCursor() {
        return EditorCursor.Cross;
    }
}
