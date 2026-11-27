using ScreenKeeper.Models;
using ScreenKeeper.Services;

namespace ScreenKeeper.ViewModels.Tools;

/// <summary>
/// Gemeinsamer Ablauf der beiden Text-Werkzeuge („Fixe Schriftgröße“ <see cref="TextTool"/> und „Fixe Textbox“
/// <see cref="TextBoxTool"/>, ab 0.17): Klick ohne Ziehen auf einen vorhandenen Text öffnet dessen Bearbeitung (egal,
/// ob freier Text oder Feld), sonst legt <see cref="CreateAtClick"/> einen neuen Text an. Aufziehen zeigt einen
/// Vorschau-Rahmen (<see cref="EditorViewModel.ToolPreviewRect"/>, von <see cref="GetDragRect"/>) und legt beim
/// Loslassen <see cref="CreateFromDrag"/> an; ein Rahmen unter <see cref="MinFieldSize"/> gilt als Klick. Danach startet
/// die Inline-Bearbeitung (<see cref="EditorViewModel.BeginTextEdit"/>). Über vorhandenem Text zeigen beide den
/// Text-Cursor.
/// </summary>
public abstract class TextToolBase : IAnnotationTool {
    /// <summary>
    /// Mindestgröße eines aufgezogenen Rahmens in Bildpixeln; kleinere Rahmen (versehentliches Ziehen beim Klicken)
    /// gelten als Klick.
    /// </summary>
    public const int MinFieldSize = 10;

    private enum State {
        None,
        Pending,
        Dragging
    }

    private State state;
    private PointerInput downInput;
    private PixelPoint start;

    protected TextToolBase(EditorViewModel editor) {
        Editor = editor;
    }

    protected EditorViewModel Editor { get; }

    public abstract string Key { get; }

    public abstract string ToolTip { get; }

    public abstract string IconData { get; }

    /// <summary>Legt das Werkzeug feste Textfelder an (true) oder freien Text (false)?</summary>
    public abstract bool CreatesField { get; }

    public string AnnotationType => AnnotationTypes.Text;

    public bool IsGestureActive => state != State.None;

    public PixelPoint? MagnifierFocus => null;

    public void Activate() {
    }

    public void Deactivate() {
        CancelGesture();
    }

    public void PointerDown(PointerInput input) {
        CancelGesture();
        downInput = input;
        start = SelectionGeometry.ClampPoint(input.Pixel, Editor.ImageBounds);
        state = State.Pending;
    }

    public void PointerMove(PointerInput input) {
        if(state == State.None) return;
        PixelPoint pixel = SelectionGeometry.ClampPoint(input.Pixel, Editor.ImageBounds);
        if(state == State.Pending) {
            if(pixel == start) return;
            state = State.Dragging;
        }
        Editor.ToolPreviewRect = GetDragRect(start, pixel, input.Shift);
        Editor.NotifyOverlayChanged();
    }

    public void PointerUp(PointerInput input) {
        if(state == State.None) return;
        PixelRect? box = null;
        if(state == State.Dragging) {
            PointerMove(input);
            box = Editor.ToolPreviewRect;
        }
        CancelGesture();
        if(box.HasValue && IsLargeEnough(box.Value)) {
            Editor.BeginTextEdit(CreateFromDrag(box.Value), true);
            return;
        }
        // Klick (bzw. zu kleiner Rahmen): vorhandenen Text bearbeiten, sonst neuen Text an der Klickstelle
        if(Editor.HitTestAnnotation(downInput) is TextAnnotation existing) {
            Editor.BeginTextEdit(existing, false);
            return;
        }
        Editor.BeginTextEdit(CreateAtClick(start), true);
    }

    public void CancelGesture() {
        if(state == State.None) return;
        state = State.None;
        if(Editor.ToolPreviewRect.HasValue) {
            Editor.ToolPreviewRect = null;
            Editor.NotifyOverlayChanged();
        }
    }

    public EditorCursor GetCursor(PointerInput input) {
        if(state == State.Dragging) return GetIdleCursor();
        // über vorhandenem Text: Klick bearbeitet ihn
        if(state == State.None && Editor.HitTestAnnotation(input) is TextAnnotation) return EditorCursor.IBeam;
        return GetIdleCursor();
    }

    /// <summary>Neuer (noch leerer) Text für einen Klick auf <paramref name="point"/>.</summary>
    public abstract TextAnnotation CreateAtClick(PixelPoint point);

    /// <summary>Neuer (noch leerer) Text für den aufgezogenen Rahmen <paramref name="box"/>.</summary>
    public abstract TextAnnotation CreateFromDrag(PixelRect box);

    /// <summary>Vorschau-Rahmen beim Ziehen von <paramref name="start"/> nach <paramref name="current"/>.</summary>
    protected abstract PixelRect GetDragRect(PixelPoint start, PixelPoint current, bool shift);

    /// <summary>Ist der aufgezogene Rahmen groß genug (sonst gilt er als Klick)?</summary>
    protected abstract bool IsLargeEnough(PixelRect box);

    /// <summary>Mauszeiger des Werkzeugs (nicht über einem vorhandenen Text).</summary>
    protected abstract EditorCursor GetIdleCursor();

    /// <summary>Neuer leerer Text mit Farbe, Hintergrund und Ausrichtung aus den Optionen.</summary>
    protected TextAnnotation CreateBase(double fontSize) {
        ToolOptions options = Editor.Options;
        return new TextAnnotation {
            FontFamily = TextLayout.DefaultFontFamily,
            FontSize = fontSize,
            Foreground = options.Color,
            Background = options.TextBackground ? AnnotationColors.GetTextBackground(options.Color) : null,
            Alignment = options.TextAlignment
        };
    }
}
