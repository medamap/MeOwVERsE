using System.Text.Json;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Shared JSONL capture path for fake and future Codex adapters. Never scans free text.</summary>
public sealed class CodexSessionIdCapture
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
                type.ValueKind != JsonValueKind.String || type.GetString() != "thread.started") return;
            if (!root.TryGetProperty("thread_id", out var id) || id.ValueKind != JsonValueKind.String ||
                !IsValid(id.GetString())) { Invalid = true; return; }
            var value = id.GetString()!;
            if (SessionId is not null && SessionId != value) Invalid = true;
            else SessionId = value;
        }
        catch (JsonException) { /* Non-event diagnostic lines cannot establish an ID. */ }
    }

    public static bool IsValid(string? value) => Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty;
}
