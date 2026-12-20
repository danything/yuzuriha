using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuzuriha.Collect;

/// <summary>JSON の読み書き。生データは取得元の形をそのまま残す (知らない項目も落とさない)</summary>
public static class Json
{
    /// <summary>JSON.stringify と同じく日本語と &lt; &gt; &amp; はそのまま書く</summary>
    static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>生データとキャッシュはタブで字下げする (Bun 版の JSON.stringify(…, null, "\t") と同じ)</summary>
    public static readonly JsonWriterOptions Pretty = new() { Encoder = Encoder, Indented = true, IndentCharacter = '\t', IndentSize = 1 };

    public static readonly JsonWriterOptions Compact = new() { Encoder = Encoder };

    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = Encoder,
        TypeInfoResolver = CollectJson.Default,
    };

    public static List<JsonElement> ReadList(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? [.. doc.RootElement.EnumerateArray().Select(e => e.Clone())]
            : [];
    }

    /// <summary>書きかけを読まれないよう、隣に書いてから置き換える</summary>
    public static void WriteFile(string path, Action<Utf8JsonWriter> write, JsonWriterOptions options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        try
        {
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, options)) write(writer);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>要素を道 (<c>"title", "rendered"</c>) でたどる。無い・null なら null</summary>
    public static JsonElement? At(this JsonElement element, params ReadOnlySpan<string> path)
    {
        var current = element;
        foreach (var key in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current)) return null;
        }
        return current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : current;
    }

    /// <summary>字のまま (数は JSON の書き方のまま字に)。無い・null なら null</summary>
    public static string? Str(this JsonElement element, params ReadOnlySpan<string> path) =>
        element.At(path) is { } e
            ? e.ValueKind switch
            {
                JsonValueKind.String => e.GetString(),
                JsonValueKind.Number => e.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null,
            }
            : null;

    /// <summary>JavaScript の <c>Number(x)</c>。null は 0、読めない字は NaN</summary>
    public static double Number(this JsonElement element, params ReadOnlySpan<string> path)
    {
        if (element.At(path) is not { } e) return element.TryGetPath(path) ? 0 : double.NaN;
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.GetDouble(),
            JsonValueKind.String => Js.Number(e.GetString()!),
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => double.NaN,
        };
    }

    static bool TryGetPath(this JsonElement element, ReadOnlySpan<string> path)
    {
        var current = element;
        foreach (var key in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(key, out current)) return false;
        }
        return true;
    }

    /// <summary>NaN と無限は JSON.stringify と同じく null にする</summary>
    public static void WriteJsNumber(this Utf8JsonWriter writer, string name, double value)
    {
        if (double.IsFinite(value)) writer.WriteNumber(name, value);
        else writer.WriteNull(name);
    }
}

/// <summary>JSON はソース生成で書く (反射を使わない)。名前は Bun 版と同じ camelCase</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(List<Sources.IeichibaItem>))]
[JsonSerializable(typeof(List<Sources.ZenkokuItem>))]
public sealed partial class CollectJson : JsonSerializerContext;
