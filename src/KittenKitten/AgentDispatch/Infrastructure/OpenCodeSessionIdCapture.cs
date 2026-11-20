using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Only top-level sessionID fields on typed OpenCode JSON events establish identity.</summary>
public sealed class OpenCodeSessionIdCapture
{
    public string? SessionId { get; private set; }
    public bool Invalid { get; private set; }

    public void Observe(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(type.GetString()) ||
                !root.TryGetProperty("sessionID", out var id)) return;
            if (id.ValueKind != JsonValueKind.String || !IsValid(id.GetString())) { Invalid = true; return; }
            var value = id.GetString()!;
            if (SessionId is not null && SessionId != value) Invalid = true;
            else SessionId = value;
        }
        catch (JsonException) { /* Diagnostic text cannot establish identity. */ }
    }

    public static bool IsValid(string? value) => value is not null &&
        Regex.IsMatch(value, @"\Ases_[A-Za-z0-9]{26}\z", RegexOptions.CultureInvariant);
}
