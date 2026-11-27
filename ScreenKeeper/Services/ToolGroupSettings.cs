using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenKeeper.Services;

/// <summary>
/// Eine gespeicherte Werkzeug-Gruppe der Werkzeugleiste (ab 0.17, <see cref="AppSettings.ToolGroups"/>): Werkzeug-Keys in
/// Reihenfolge und das gezeigte Werkzeug. Geprüft und bereinigt wird beim Laden (<see cref="ViewModels.ToolbarLayout.Normalize"/>).
/// </summary>
public sealed class ToolGroupSettings {
    public List<string> Tools { get; set; } = new List<string>();

    /// <summary>Werkzeug, das die Gruppe in der Leiste zeigt; null/ungültig = das erste.</summary>
    public string? Shown { get; set; }

    /// <summary>Tiefe Kopie (null bleibt null).</summary>
    public static List<ToolGroupSettings>? Copy(IReadOnlyList<ToolGroupSettings>? source) {
        return source?.Select(g => new ToolGroupSettings { Tools = g.Tools.ToList(), Shown = g.Shown }).ToList();
    }

    /// <summary>Gleiche Gruppen in gleicher Reihenfolge (null = Standard-Layout, nur gleich zu null)?</summary>
    public static bool AreEqual(IReadOnlyList<ToolGroupSettings>? a, IReadOnlyList<ToolGroupSettings>? b) {
        if(a == null || b == null) return a == null && b == null;
        if(a.Count != b.Count) return false;
        for(int i = 0; i < a.Count; i++) {
            if(a[i].Shown != b[i].Shown || !a[i].Tools.SequenceEqual(b[i].Tools)) return false;
        }
        return true;
    }
}

/// <summary>
/// Liest <see cref="AppSettings.ToolGroups"/> nachsichtig: Was nicht passt (kein Array, Einträge ohne Objekt, Keys ohne
/// Text …), wird übersprungen statt die ganze Einstellungsdatei als kaputt zu verwerfen.
/// </summary>
public sealed class ToolGroupsJsonConverter : JsonConverter<List<ToolGroupSettings>?> {
    public override List<ToolGroupSettings>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        if(reader.TokenType != JsonTokenType.StartArray) {
            reader.Skip();
            return null;
        }
        List<ToolGroupSettings> result = new List<ToolGroupSettings>();
        while(reader.Read() && reader.TokenType != JsonTokenType.EndArray) {
            if(reader.TokenType != JsonTokenType.StartObject) {
                reader.Skip();
                continue;
            }
            result.Add(readGroup(ref reader));
        }
        return result;
    }

    public override void Write(Utf8JsonWriter writer, List<ToolGroupSettings>? value, JsonSerializerOptions options) {
        if(value == null) {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartArray();
        foreach(ToolGroupSettings group in value) {
            writer.WriteStartObject();
            writer.WritePropertyName("tools");
            writer.WriteStartArray();
            foreach(string tool in group.Tools) writer.WriteStringValue(tool);
            writer.WriteEndArray();
            if(group.Shown != null) writer.WriteString("shown", group.Shown);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static ToolGroupSettings readGroup(ref Utf8JsonReader reader) {
        ToolGroupSettings group = new ToolGroupSettings();
        while(reader.Read() && reader.TokenType != JsonTokenType.EndObject) {
            string name = reader.GetString() ?? "";
            reader.Read();
            if(name.Equals("tools", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.StartArray) {
                while(reader.Read() && reader.TokenType != JsonTokenType.EndArray) {
                    if(reader.TokenType == JsonTokenType.String) {
                        group.Tools.Add(reader.GetString()!);
                    } else {
                        reader.Skip();
                    }
                }
            } else if(name.Equals("shown", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.String) {
                group.Shown = reader.GetString();
            } else {
                reader.Skip();
            }
        }
        return group;
    }
}
