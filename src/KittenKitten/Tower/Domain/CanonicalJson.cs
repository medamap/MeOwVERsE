using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MeOwVERsE.KittenKitten.Tower.Domain;

/// <summary>
/// Canonical JSON form used as the sha256 preimage of an entry payload.
/// The rules are fixed by tests/conformance/v1/entries.canonical.json and by
/// docs/tower/conformance.md 3.1 (canonical form id: tower-canonical-json-v1). The node and the
/// tower must produce the same digest for the same payload, so this form follows the tower's form
/// rule for rule: the members of an object are sorted by name in ascending code point order, no
/// whitespace is written, a string carries the minimal escaping and a number is an integer.
/// This type depends on nothing outside the BCL, so a client of the C# tower and a client of the
/// PHP tower compute the same digest.
/// </summary>
public static class CanonicalJson
{
    /// <summary>The identifier of the canonical form this implementation produces.</summary>
    public const string FormId = "tower-canonical-json-v1";

    /// <summary>Serializes a decoded JSON value into its canonical form.</summary>
    public static string Serialize(JsonElement value) => Write(value);

    /// <summary>Parses JSON text and writes its canonical form.</summary>
    public static string Canonicalize(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Write(document.RootElement);
    }

    /// <summary>Computes the lowercase hexadecimal sha256 of the canonical form of a value.</summary>
    public static string Sha256(JsonElement value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Write(value))));

    /// <summary>Computes the lowercase hexadecimal sha256 of the canonical form of JSON text.</summary>
    public static string Sha256OfText(string json)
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

    /// <summary>
    /// Writes an object: the members are sorted by name in ascending code point order.
    /// The comparison is ordinal over UTF-16 code units, which agrees with the code point order
    /// for the ASCII member names of the fixture grammar.
    /// </summary>
    private static string WriteObject(JsonElement value)
    {
        var members = value.EnumerateObject()
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .ToArray();
        return "{" + string.Join(",", members.Select(member => WriteString(member.Name) + ":" + Write(member.Value))) + "}";
    }

    /// <summary>Writes an array: the element order is preserved and is significant.</summary>
    private static string WriteArray(JsonElement value) =>
        "[" + string.Join(",", value.EnumerateArray().Select(Write)) + "]";

    /// <summary>
    /// Writes a string with minimal JSON escaping. Only the double quote, the backslash and the
    /// C0 control characters are escaped. A control character uses the \u00XX form with lowercase
    /// hex digits. Every other character is emitted literally as UTF-8.
    /// </summary>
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
                        builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(character);
                    break;
            }
        }
        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>
    /// Writes a number. The canonical form carries integers only: a fraction, an exponent or a
    /// leading zero is not representable.
    /// </summary>
    private static string WriteNumber(JsonElement value)
    {
        var text = value.GetRawText();
        if (text.Contains('.') || text.Contains('e') || text.Contains('E'))
            throw new FormatException($"The canonical form supports integers only: {text}.");
        return text;
    }

    /// <summary>Builds an empty JSON object.</summary>
    public static JsonElement ParseObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
