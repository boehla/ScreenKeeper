using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenKeeper.Models;

/// <summary>
/// Textmarker, im Modus „Multiplizieren“ auf den Untergrund gelegt (Text bleibt dunkel). Zwei Formen:
/// Rechteck (<see cref="Rect"/>, Werkzeug „Textmarker“ und gerade Striche des Marker-Stifts mit Shift) oder ab 0.17 ein
/// freier Strich des Marker-Stifts (<see cref="Points"/> + <see cref="PenHeight"/>): eine senkrechte Stiftspitze
/// (<see cref="PenHeight"/> hoch, 1 px breit, um den Punkt zentriert) entlang der Punkte geführt; markiert ist die
/// Vereinigung der überstrichenen Flächen. <see cref="Rect"/> ist dann immer das umschließende Rechteck (ältere Versionen
/// zeichnen es als Rechteck-Textmarker).
/// </summary>
public sealed class HighlightAnnotation : Annotation {
    [JsonIgnore]
    public override string Type => AnnotationTypes.Highlight;

    public PixelRect Rect { get; set; }

    /// <summary>Farbe als #AARRGGBB (Standard Gelb); der Alpha-Wert ist die Stärke des Markers.</summary>
    public string Color { get; set; } = "#FFFFEB3B";

    /// <summary>Weg der Stiftspitze (Bildpixel); null beim Rechteck. Beim Lesen nachsichtig (Unlesbares entfällt).</summary>
    [JsonConverter(typeof(LenientPointListConverter))]
    public List<PixelPoint>? Points { get; set; }

    /// <summary>Höhe der Stiftspitze in Bildpixeln; null beim Rechteck. Beim Lesen nachsichtig (keine Zahl → null).</summary>
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double? PenHeight { get; set; }

    /// <summary>Ist es ein freier Strich (Punkte und eine gültige Stifthöhe)? Sonst gilt <see cref="Rect"/>.</summary>
    [JsonIgnore]
    public bool IsStroke => Points != null && Points.Count > 0 && PenHeight is double height && height > 0 && double.IsFinite(height);

    /// <summary>Wirksame Stifthöhe eines Strichs (0 beim Rechteck).</summary>
    [JsonIgnore]
    public double EffectivePenHeight => IsStroke ? PenHeight!.Value : 0;

    /// <summary>Umschließendes Rechteck der tatsächlichen Form: beim Strich aus Punkten und Höhe berechnet, sonst <see cref="Rect"/>.</summary>
    public PixelRect GetShapeBounds() {
        if(!IsStroke) return Rect;
        return GetStrokeBounds(Points!, PenHeight!.Value);
    }

    /// <summary>Beim Strich <see cref="Rect"/> auf das umschließende Rechteck der Form setzen.</summary>
    public void UpdateRect() {
        if(IsStroke) Rect = GetShapeBounds();
    }

    /// <summary>
    /// Umschließendes Rechteck eines Strichs: je Punkt die Spitze [x, x + 1] × [y − h/2, y + h/2], nach außen auf ganze
    /// Pixel gerundet.
    /// </summary>
    public static PixelRect GetStrokeBounds(IReadOnlyList<PixelPoint> points, double penHeight) {
        if(points.Count == 0) return default;
        int left = int.MaxValue;
        int right = int.MinValue;
        int top = int.MaxValue;
        int bottom = int.MinValue;
        foreach(PixelPoint point in points) {
            left = Math.Min(left, point.X);
            right = Math.Max(right, point.X + 1);
            top = Math.Min(top, point.Y);
            bottom = Math.Max(bottom, point.Y);
        }
        int y = (int)Math.Floor(top - penHeight / 2);
        int yEnd = (int)Math.Ceiling(bottom + penHeight / 2);
        return new PixelRect(left, y, right - left, yEnd - y);
    }
}

/// <summary>
/// Liest eine Punktliste nachsichtig: kein Array → null, Einträge, die kein Punkt (<c>[x, y]</c> bzw. <c>{ "x", "y" }</c>)
/// sind, werden übersprungen. Geschrieben wird wie sonst (<c>[[x, y], …]</c>).
/// </summary>
public sealed class LenientPointListConverter : JsonConverter<List<PixelPoint>?> {
    public override List<PixelPoint>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        using (JsonDocument document = JsonDocument.ParseValue(ref reader)) {
            JsonElement root = document.RootElement;
            if(root.ValueKind != JsonValueKind.Array) return null;
            List<PixelPoint> result = new List<PixelPoint>();
            foreach(JsonElement element in root.EnumerateArray()) {
                if(tryReadPoint(element, out PixelPoint point)) result.Add(point);
            }
            return result;
        }
    }

    public override void Write(Utf8JsonWriter writer, List<PixelPoint>? value, JsonSerializerOptions options) {
        if(value == null) {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartArray();
        foreach(PixelPoint point in value) {
            writer.WriteStartArray();
            writer.WriteNumberValue(point.X);
            writer.WriteNumberValue(point.Y);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }

    private static bool tryReadPoint(JsonElement element, out PixelPoint point) {
        point = default;
        if(element.ValueKind == JsonValueKind.Array && element.GetArrayLength() >= 2) {
            if(!tryReadInt(element[0], out int x) || !tryReadInt(element[1], out int y)) return false;
            point = new PixelPoint(x, y);
            return true;
        }
        if(element.ValueKind == JsonValueKind.Object) {
            int? x = null;
            int? y = null;
            foreach(JsonProperty property in element.EnumerateObject()) {
                if(!tryReadInt(property.Value, out int value)) continue;
                if(string.Equals(property.Name, "x", StringComparison.OrdinalIgnoreCase)) x = value;
                if(string.Equals(property.Name, "y", StringComparison.OrdinalIgnoreCase)) y = value;
            }
            if(!x.HasValue || !y.HasValue) return false;
            point = new PixelPoint(x.Value, y.Value);
            return true;
        }
        return false;
    }

    private static bool tryReadInt(JsonElement element, out int value) {
        value = 0;
        if(element.ValueKind != JsonValueKind.Number || !element.TryGetDouble(out double number) || !double.IsFinite(number)) return false;
        if(number < int.MinValue || number > int.MaxValue) return false;
        value = (int)Math.Round(number);
        return true;
    }
}

/// <summary>Liest eine Zahl nachsichtig: alles andere (Text, Objekt, …) wird zu null statt die Datei zu verwerfen.</summary>
public sealed class LenientDoubleConverter : JsonConverter<double?> {
    public override double? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if(reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out double value)) return value;
        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, double? value, JsonSerializerOptions options) {
        if(value.HasValue) {
            writer.WriteNumberValue(value.Value);
        } else {
            writer.WriteNullValue();
        }
    }
}
