using System.Text;
using System.Text.Json;

namespace MeOwVERsE.Conformance.Domain;

/// <summary>
/// Canonical JSON form used as the sha256 preimage of an entry payload.
/// The rules are fixed by tests/conformance/v1/entries.canonical.json and by docs/tower/conformance.md.
/// This type depends on nothing outside the BCL and the standard library, so both the C# and the
/// PHP implementation can reproduce it independently.
/// </summary>
public static class CanonicalJson
{
    /// <summary>Serializes a JSON value into its canonical form.</summary>
    public static string Serialize(JsonElement value) => Write(value);

    /// <summary>Parses JSON text into a canonical form string.</summary>
    public static string Canonicalize(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Write(document.RootElement);
    }

    /// <summary>Computes the lowercase hexadecimal sha256 of the canonical form of the value.</summary>
    public static string Sha256(JsonElement value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Write(value))));

    /// <summary>Computes the lowercase hexadecimal sha256 of the canonical form of the given JSON text.</summary>
    public static string Sha256(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Sha256(document.RootElement);
    }

    private static string Write(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => WriteObject(value),
        JsonValueKind.Array => WriteArray(value),
        JsonValueKind.String => WriteString(value.GetString() ?? string.Empty),
        JsonValueKind.Number => WriteNumber(value),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => "null",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value.ValueKind, "Unsupported JSON value kind.")
    };

    private static string WriteObject(JsonElement value)
    {
        // Members are sorted by name in ascending Unicode code point order. The comparison is
        // ordinal over UTF-16 code units, which differs from code point order only for
        // supplementary characters; the fixture grammar keeps member names ASCII.
        var members = value.EnumerateObject()
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .ToArray();
        return "{" + string.Join(",", members.Select(member => WriteString(member.Name) + ":" + Write(member.Value))) + "}";
    }

    private static string WriteArray(JsonElement value) =>
        "[" + string.Join(",", value.EnumerateArray().Select(Write)) + "]";

    private static string WriteString(string value)
    {
        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');
        foreach (var character in value)
        {
            switch (character)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (character < ' ')
                        builder.Append("\\u").Append(((int)character).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    else
                        builder.Append(character);
                    break;
            }
        }
        builder.Append('"');
        return builder.ToString();
    }

    private static string WriteNumber(JsonElement value)
    {
        // Integers only. A fraction or an exponent is not representable in the canonical form.
        var text = value.GetRawText();
        if (text.Contains('.') || text.Contains('e') || text.Contains('E'))
            throw new FormatException($"The canonical form supports integers only: {text}.");
        return text;
    }
}
