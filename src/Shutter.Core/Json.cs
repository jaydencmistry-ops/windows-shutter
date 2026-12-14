// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shutter.Core;

/// JSON as the Mac app writes it: camelCase, dates as ISO 8601 UTC with "Z" and whole seconds
/// (Swift's .iso8601), so the files are interchangeable.
public static class Json
{
    public static readonly JsonSerializerOptions Options = Make(false);
    public static readonly JsonSerializerOptions Pretty = Make(true);

    static JsonSerializerOptions Make(bool indented)
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = indented,
            PropertyNameCaseInsensitive = true,
        };
        o.Converters.Add(new IsoDate());
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    sealed class IsoDate : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
            DateTimeOffset.Parse(r.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUniversalTime();
        public override void Write(Utf8JsonWriter w, DateTimeOffset v, JsonSerializerOptions o) =>
            w.WriteStringValue(v.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
    }

    public static T? Read<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options); }
        catch { return null; }
    }

    /// Atomic: written to a temp file next to it, then moved over. A crash never leaves half a file.
    public static void Write<T>(string path, T value, bool pretty = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, pretty ? Pretty : Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    public static string Serialize<T>(T v) => JsonSerializer.Serialize(v, Options);
    public static T? Deserialize<T>(string s) { try { return JsonSerializer.Deserialize<T>(s, Options); } catch { return default; } }
}
