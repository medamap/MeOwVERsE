using System.Text.Json;
using System.Text.RegularExpressions;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Restricts permission grants to absolute paths within the worker directory, the worker
/// scratch directory or the run's staging directory.</summary>
public static class AgyPermissionPolicy
{
    /// <summary>The paths the decision was based on: the destinations a write acts on,
    /// the targets a read acts on, or the paths a command names.</summary>
    public sealed record Decision(string? OptionId, string LogLine)
    {
        /// <summary>The paths the decision was based on. A full scan names every path it found.</summary>
        public IReadOnlyList<string> Paths { get; init; } = [];
    }

    /// <summary>What a tool call does, as far as the paths it names are concerned.</summary>
    private enum ToolClass { write, read, execute, unknown }

    public static Decision Decide(JsonElement toolCall, JsonElement options, string workingDirectory,
        string? scratchDirectory = null, string? stagingDirectory = null)
    {
        var root = Root(workingDirectory);
        // The scratch area is a second permitted root; without it the decision is exactly the single-root one.
        var scratch = scratchDirectory is null ? null : Root(scratchDirectory);
        // The staging area is this run's third permitted root: the place the worker writes its deliverables.
        var staging = stagingDirectory is null ? null : Root(stagingDirectory);
        var roots = new List<string> { root };
        if (scratch is not null) roots.Add(scratch);
        if (staging is not null) roots.Add(staging);
        // The decision is based on the paths the tool ACTS ON: what it writes, reads or runs.
        var judged = JudgedPaths(toolCall, root);
        var allow = true;
        foreach (var candidate in judged)
        {
            try
            {
                var path = PathCanonicalizer.Canonicalize(candidate);
                if (!roots.Any(permitted => IsInside(path, permitted))) allow = false;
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
            ? id.GetString() : null, $"[permission] {(allow ? "allow" : "deny")} {title}") { Paths = judged };
    }

    /// <summary>The paths the tool call acts on. A call that names no kind, or names no path at
    /// all, falls back to the full scan: the safe side is to look everywhere.</summary>
    private static IReadOnlyList<string> JudgedPaths(JsonElement toolCall, string root)
    {
        var kind = Kind(toolCall);
        if (kind is null) return Scan(Strings(toolCall), root);
        var tool = Classify(kind);
        if (tool == ToolClass.unknown) return Scan(Strings(toolCall), root);
        var structured = StructuredPaths(toolCall);
        switch (tool)
        {
            // A write acts on its destination: the paths inside the content it writes do not count.
            case ToolClass.write:
            case ToolClass.read:
                return structured.Count > 0 ? structured : Scan(Strings(toolCall), root);
            // A command is the action itself: the paths it names are the paths it touches.
            case ToolClass.execute:
                var command = Command(toolCall);
                return command is null ? Scan(Strings(toolCall), root) : Paths(command, root).ToArray();
            default:
                return Scan(Strings(toolCall), root);
        }
    }

    /// <summary>The tool kind the ACP tool call declares, when it declares one.</summary>
    private static string? Kind(JsonElement toolCall) =>
        toolCall.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
            ? kind.GetString() : null;

    /// <summary>Maps a tool kind onto what the call does to the paths it names. A kind the
    /// policy does not know stays unknown: it is judged by the full scan.</summary>
    private static ToolClass Classify(string kind) => kind.ToLowerInvariant() switch
    {
        "write" or "edit" or "create" or "delete" => ToolClass.write,
        "read" or "view" or "open" => ToolClass.read,
        "execute" or "run" or "terminal" => ToolClass.execute,
        _ => ToolClass.unknown
    };

    /// <summary>The structured path fields of a tool call: where it acts and what it reads.</summary>
    private static List<string> StructuredPaths(JsonElement toolCall)
    {
        var paths = new List<string>();
        if (toolCall.TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
            foreach (var location in locations.EnumerateArray())
                Add(location, paths);
        if (toolCall.TryGetProperty("rawInput", out var raw) && raw.ValueKind == JsonValueKind.Object)
        {
            if (raw.TryGetProperty("directories", out var directories) && directories.ValueKind == JsonValueKind.Array)
                foreach (var directory in directories.EnumerateArray()) Add(directory, paths);
            Add(raw, paths, "path"); Add(raw, paths, "filePath"); Add(raw, paths, "file_path");
        }
        return paths;

        void Add(JsonElement element, List<string> paths, string property = "")
        {
            var value = property.Length == 0 ? element : element.TryGetProperty(property, out var child) ? child : default;
            if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())) paths.Add(value.GetString()!);
        }
    }

    /// <summary>The command a tool call runs, when it names one.</summary>
    private static string? Command(JsonElement toolCall)
    {
        foreach (var name in new[] { "command", "cmd", "script" })
        {
            if (toolCall.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String) return value.GetString();
            if (toolCall.TryGetProperty("rawInput", out var raw) && raw.ValueKind == JsonValueKind.Object &&
                raw.TryGetProperty(name, out var nested) && nested.ValueKind == JsonValueKind.String) return nested.GetString();
        }
        return null;
    }

    /// <summary>Every path in every string of the tool call: the fallback judgement.</summary>
    private static IReadOnlyList<string> Scan(IEnumerable<string> values, string root)
    {
        var paths = new List<string>();
        foreach (var value in values)
        foreach (var candidate in Paths(value, root))
            paths.Add(candidate);
        return paths;
    }

    /// <summary>A permitted root, spelled the way the comparison needs it: absolute, without a
    /// trailing separator, and with every symlinked prefix resolved.</summary>
    private static string Root(string directory) =>
        Path.TrimEndingDirectorySeparator(PathCanonicalizer.Canonicalize(directory));

    /// <summary>Whether the path is the root itself or lies inside it. The root's own name is
    /// never a prefix of a sibling: the separator after it is what separates them.</summary>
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
