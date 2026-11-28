using System.Text.Json;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Allows only concrete paths wholly inside the OpenCode run directory or the worker scratch directory.</summary>
public static class OpenCodePermissionPolicy
{
    /// <summary>Rejected marks a decision that does not grant the tool call: a reject option or no grantable option at all.</summary>
    public sealed record Decision(string? OptionId, string LogLine, IReadOnlyList<string> Paths, bool Rejected = false);

    public static Decision Decide(JsonElement toolCall, JsonElement options, string workingDirectory, string? scratchDirectory = null)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingDirectory));
        // The scratch area is a second permitted root; without it the decision is exactly the single-root one.
        var scratch = scratchDirectory is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(scratchDirectory));
        var paths = new List<string>();
        if (toolCall.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
            foreach (var location in locations.EnumerateArray()) Add(location, "path");
        if (toolCall.TryGetProperty("rawInput", out var raw) && raw.ValueKind == JsonValueKind.Object)
        {
            if (raw.TryGetProperty("directories", out var dirs) && dirs.ValueKind == JsonValueKind.Array)
                foreach (var dir in dirs.EnumerateArray()) if (dir.ValueKind == JsonValueKind.String) paths.Add(dir.GetString()!);
            Add(raw, "filePath"); Add(raw, "path");
        }
        var inside = paths.Count > 0 && paths.All(path => IsInside(path, root) || (scratch is not null && IsInside(path, scratch)));
        var kind = inside ? "allow_once" : "reject_once";
        string? optionId = null;
        if (options.ValueKind == JsonValueKind.Array)
            optionId = options.EnumerateArray().FirstOrDefault(option => option.TryGetProperty("kind", out var k) && k.GetString() == kind)
                .TryGetProperty("optionId", out var id) == true ? id.GetString() : null;
        var decision = inside ? "allow" : "reject";
        // A decision that grants nothing — a reject option, or no option at all — is a rejection.
        var rejected = !inside || optionId is null;
        var callId = toolCall.TryGetProperty("toolCallId", out var tc) ? tc.GetString() : null;
        return new(optionId, $"[permission] {callId ?? ""} {decision} [{string.Join(", ", paths)}]", paths, rejected);

        void Add(JsonElement element, string property = "")
        {
            var value = property.Length == 0 ? element : element.TryGetProperty(property, out var child) ? child : default;
            if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())) paths.Add(value.GetString()!);
        }
    }

    private static bool IsInside(string candidate, string root)
    {
        try
        {
            var path = Path.GetFullPath(candidate);
            return path == root || path.StartsWith(root == "/" ? root : root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }
}
