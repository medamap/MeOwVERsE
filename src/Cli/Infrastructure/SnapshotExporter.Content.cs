using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;

namespace MeOwVERsE.Cli.Infrastructure;

public sealed partial class SnapshotExporter
{
    private const int SummaryCap = 300;
    private const int InstructionCap = 1_048_576;
    private static readonly string[] SecretNames = ["secret", "password", "passwd", "pwd", "passphrase", "credential", "token", "key", "auth", "bearer", "cookie", "connectionstring"];

    private (string? Text, bool Truncated) Instruction(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return (null, false);
        try
        {
            // Match kk prompt's current ticket reference, never a proposal draft or an old capture.
            using var reader = File.OpenText(DocumentSnapshotStore.FilePath(mewMew, reference));
            var buffer = new char[InstructionCap + 1];
            var length = reader.ReadBlock(buffer, 0, buffer.Length);
            var text = new string(buffer, 0, length);
            return (Bound(text, InstructionCap), length > InstructionCap);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return (null, false); }
    }

    private static string Bound(string text, int cap)
    {
        if (text.Length <= cap) return text;
        // Avoid emitting half a surrogate pair at either cap.
        if (char.IsHighSurrogate(text[cap - 1])) cap--;
        return text[..cap];
    }

    private static bool SecretField(string name)
    {
        var normalized = new string(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return SecretNames.Any(normalized.Contains);
    }

    private static JsonElement Field(JsonElement payload, string name) =>
        !SecretField(name) && payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value) ? value : default;

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };

    private static string? State(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) &&
        Enum.IsDefined((TicketStatus)number) ? ((TicketStatus)number).ToWireName() : Scalar(value);

    private static string EventSummary(string kind, JsonElement payload, IReadOnlyDictionary<string, string> decisions)
    {
        string? Text(string name) => Scalar(Field(payload, name));
        var reason = Text("Reason");
        string? summary = null;
        if (kind is "status_changed" or "force_applied")
        {
            var from = State(Field(payload, "From"));
            var to = State(Field(payload, "To"));
            if (from is not null || to is not null)
                summary = $"{from ?? "?"} -> {to ?? "?"}" + (reason is null ? "" : $": {reason}");
        }
        else if (kind == "progress_reported")
        {
            var progress = Field(payload, "Progress");
            var percent = Scalar(Field(progress, "Percent"));
            var note = Scalar(Field(progress, "Note"));
            if (percent is not null || note is not null)
                summary = (percent is null ? "" : percent + "%") + (note is null ? "" : " " + note);
        }
        else if (kind is "verdict_registered" or "verdict_reversed" or "verdict_escalation_warning")
        {
            var id = Text("VerdictId");
            var verdict = id is null ? null : decisions.GetValueOrDefault(id);
            verdict ??= Text("Verdict") ?? Text("Decision");
            if (verdict is not null) summary = verdict + (reason is null ? "" : $": {reason}");
        }
        else if (kind == "milestone_progress_note_updated")
            summary = Scalar(Field(Field(payload, "Guidance"), "Body"));

        // Only one identifying scalar, never serialize an object/array. Secret-named
        // fields (including whole nested subtrees) are skipped at every level.
        summary ??= Identifying(payload, 0) ?? kind;
        return Bound(summary, SummaryCap);
    }

    private static string? Identifying(JsonElement payload, int depth)
    {
        if (payload.ValueKind != JsonValueKind.Object || depth > 8) return null;
        foreach (var name in new[] { "Reason", "Note", "Title", "Name", "Body", "Result", "BossDecision", "Detail", "Operation", "ReportId", "VerdictId", "ArchiveId", "MilestoneId", "RelationTo", "SessionRef" })
            if (Scalar(Field(payload, name)) is { Length: > 0 } text) return $"{name}: {text}";
        foreach (var property in payload.EnumerateObject())
        {
            if (SecretField(property.Name)) continue;
            if (property.Value.ValueKind == JsonValueKind.Object && Identifying(property.Value, depth + 1) is { } nested) return nested;
            if (Scalar(property.Value) is { Length: > 0 } text) return $"{property.Name}: {text}";
        }
        return null;
    }
}
