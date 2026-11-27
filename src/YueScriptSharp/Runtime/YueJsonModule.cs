using System.Text.Json;
using YueScriptSharp.Attributes;

namespace YueScriptSharp.Runtime;

/// <summary>
/// Opt-in safe JSON module for YueScript scripts (inspired by <c>ChibiRuby.NIO</c> <c>DefineJson()</c>).
/// Enabled via <c>engine.UseJson()</c> using built-in <see cref="System.Text.Json"/> with zero extra dependencies.
/// </summary>
public sealed class YueJsonModule : IYueExportable
{
    public static YueJsonModule Instance { get; } = new();

    public void BindTo(IYueBinder binder)
    {
        ArgumentNullException.ThrowIfNull(binder);
        binder.BeginType("Json", "StdLib", isReadOnly: true);
        binder.BindMethod("Json", "encode", (Func<object?, string>)Encode);
        binder.BindMethod("Json", "stringify", (Func<object?, string>)Encode);
        binder.BindMethod("Json", "is_valid", (Func<string, bool>)IsValid);
        binder.EndType("Json");
    }

    public static string Encode(object? value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteValue(writer, value, depth: 0);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public static bool IsValid(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using JsonDocument _ = JsonDocument.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value, int depth)
    {
        if (depth > 32)
        {
            throw new InvalidOperationException("Maximum JSON nesting depth (32) exceeded.");
        }

        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case YueValue yv:
                WriteValue(writer, yv.ToObject(), depth);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case sbyte i:
                writer.WriteNumberValue(i);
                break;
            case byte i:
                writer.WriteNumberValue(i);
                break;
            case short i:
                writer.WriteNumberValue(i);
                break;
            case ushort i:
                writer.WriteNumberValue(i);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case uint i:
                writer.WriteNumberValue(i);
                break;
            case long i:
                writer.WriteNumberValue(i);
                break;
            case ulong i:
                writer.WriteNumberValue(i);
                break;
            case float f:
                writer.WriteNumberValue(f);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case decimal m:
                writer.WriteNumberValue(m);
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case YueObject obj:
                WriteYueObject(writer, obj, depth + 1);
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }

    private static void WriteYueObject(Utf8JsonWriter writer, YueObject obj, int depth)
    {
        List<string> keys = obj.GetKeys().ToList();
        if (keys.Count == 0)
        {
            writer.WriteStartObject();
            writer.WriteEndObject();
            return;
        }

        // Detect sequential 1-based Lua array (1..N), independent of hash iteration order.
        var intKeys = new List<int>(keys.Count);
        bool isArray = true;
        foreach (string k in keys)
        {
            if (int.TryParse(k, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int idx) && idx >= 1)
            {
                intKeys.Add(idx);
            }
            else
            {
                isArray = false;
                break;
            }
        }

        if (isArray)
        {
            intKeys.Sort();
            for (int i = 0; i < intKeys.Count; i++)
            {
                if (intKeys[i] != i + 1)
                {
                    isArray = false;
                    break;
                }
            }
        }

        if (isArray)
        {
            writer.WriteStartArray();
            for (int i = 1; i <= intKeys.Count; i++)
            {
                object? item = obj[i.ToString(System.Globalization.CultureInfo.InvariantCulture)];
                try
                {
                    WriteValue(writer, item, depth);
                }
                finally
                {
                    if (item is YueObject nested)
                    {
                        nested.Dispose();
                    }
                }
            }

            writer.WriteEndArray();
            return;
        }

        writer.WriteStartObject();
        foreach (string key in keys)
        {
            writer.WritePropertyName(key);
            object? val = obj[key];
            try
            {
                WriteValue(writer, val, depth);
            }
            finally
            {
                if (val is YueObject nested)
                {
                    nested.Dispose();
                }
            }
        }

        writer.WriteEndObject();
    }
}
