using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Restricts permission grants to absolute paths within the worker directory or the worker scratch directory.</summary>
public static class AgyPermissionPolicy
{
    public sealed record Decision(string? OptionId, string LogLine);

    public static Decision Decide(JsonElement toolCall, JsonElement options, string workingDirectory, string? scratchDirectory = null)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingDirectory));
        // The scratch area is a second permitted root; without it the decision is exactly the single-root one.
        var scratch = scratchDirectory is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(scratchDirectory));
        var allow = true;
        foreach (var value in Strings(toolCall))
        foreach (var candidate in Paths(value, root))
        {
            try
            {
                var path = Path.GetFullPath(candidate);
                if (!IsInside(path, root) && !(scratch is not null && IsInside(path, scratch))) allow = false;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { allow = false; }
        }
        var candidates = options.EnumerateArray().Where(o =>
            o.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String).ToArray();
        var selected = allow
            ? candidates.FirstOrDefault(o => o.GetProperty("kind").GetString() == "allow_once")
            : default;
        if (selected.ValueKind == JsonValueKind.Undefined)
            selected = candidates.FirstOrDefault(o => o.GetProperty("kind").GetString()!.StartsWith(allow ? "allow" : "reject", StringComparison.Ordinal));
        var title = toolCall.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : "";
        return new(selected.ValueKind != JsonValueKind.Undefined && selected.TryGetProperty("optionId", out var id)
            ? id.GetString() : null, $"[permission] {(allow ? "allow" : "deny")} {title}");
    }

    private static bool IsInside(string path, string root) =>
        path == root || path.StartsWith(root == "/" ? root : root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static IEnumerable<string> Paths(string value, string root)
    {
        // A raw path field may contain spaces. Quoted paths in command/title strings may too.
        if (value.StartsWith('/')) yield return value;
        var pattern = "[\"'](?<path>/[^\"']*)[\"']|(?<![A-Za-z0-9_])(?<path>(?:" +
            Regex.Escape(root) + @"(?=/|$)|/)[^\s""'`<>|;,(){}\[\]]*)";
        foreach (Match match in Regex.Matches(value, pattern)) yield return match.Groups["path"].Value;
    }

    private static IEnumerable<string> Strings(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String) yield return element.GetString()!;
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            foreach (var value in Strings(property.Value)) yield return value;
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
            foreach (var value in Strings(item)) yield return value;
    }
}
