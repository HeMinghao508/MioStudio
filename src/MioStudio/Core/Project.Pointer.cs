using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MioStudio.Core;

public record PointerTrack(PointerSample[] Samples, ClickEvent[] Clicks, KeyEvent[] Keys)
{
    // Optional on-screen keycap labels for a take recorded with the demonstration switch.
    // Taps remain anonymous and the original shortcuts stay independent of this layer.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public KeyEvent[]? DisplayKeys { get; init; }
    public double[] Taps { get; init; } = [];
    public CursorAsset[] Assets { get; init; } = [];
    public static PointerTrack Empty { get; } = new([], [], []);
}
public record CursorAsset(int Width, int Height, int HotX, int HotY, byte[] Png);
public readonly record struct PointerSample(double Time, float X, float Y,
    [property: JsonConverter(typeof(PointerShapeConverter))] string Shape = "arrow", bool Down = false, int Asset = -1)
{
    // Let System.Text.Json populate the struct directly instead of boxing every
    // constructor argument, while keeping defaults for older sparse records.
    [JsonConstructor]
    public PointerSample() : this(0, 0, 0) { }
}
public readonly record struct ClickEvent(double Time, float X, float Y, int Button = 0);
public record KeyEvent(double Time, string Text);

// A moving pointer can repeat the same shape hundreds of thousands of times.
// Share only known tokens. Never intern names supplied by an external file.
internal sealed class PointerShapeConverter : JsonConverter<string>
{
    private static readonly FrozenSet<string> Shapes = FrozenSet.ToFrozenSet(
        ["arrow", "text", "busy", "cross", "up", "sizenwse", "sizenesw", "sizewe", "sizens",
         "sizeall", "forbidden", "hand", "help", "custom", "hidden"], StringComparer.Ordinal);

    public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        // Even fully escaped stock names are at most nine \uXXXX sequences.
        Span<char> name = stackalloc char[54];
        if (reader.HasValueSequence || reader.ValueSpan.Length > name.Length) return reader.GetString();
        var value = name[..reader.CopyString(name)];
        return Shapes.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(value, out var shape)
            ? shape : new string(value);
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
