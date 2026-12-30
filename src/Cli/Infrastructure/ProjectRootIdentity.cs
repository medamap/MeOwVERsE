using System.Text.Json;

namespace MeOwVERsE.Cli.Infrastructure;

public static class ProjectRootIdentity
{
    private static string MarkerPath(string root) => Path.Combine(Path.GetFullPath(root), ".meowverse", "project.json");

    private static string Read(string path)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("project_id", out var id) || id.ValueKind != JsonValueKind.String ||
                !Guid.TryParse(id.GetString(), out var parsed) || parsed == Guid.Empty)
                throw new ArgumentException("project_id must be a non-empty UUID.");
            return parsed.ToString("D");
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or IOException or UnauthorizedAccessException)
        { throw new ArgumentException($"Invalid project root marker '{path}': {ex.Message}", ex); }
    }

    public static (string Root, string ProjectId)? Discover(string cwd)
    {
        for (var directory = new DirectoryInfo(cwd); directory is not null; directory = directory.Parent)
        {
            var path = MarkerPath(directory.FullName);
            if (File.Exists(path) || Directory.Exists(path)) return (directory.FullName, Read(path));
        }
        return null;
    }

    /// <summary>The project id the root marker of a directory names, or null when there is none.</summary>
    public static string? ProjectIdOf(string root)
    {
        var path = MarkerPath(root);
        return File.Exists(path) ? Read(path) : null;
    }

    public static string Write(string root, string projectId, bool force = false)
    {
        if (!Guid.TryParse(projectId, out var id) || id == Guid.Empty)
            throw new ArgumentException("project_id must be a non-empty UUID.");
        var path = MarkerPath(root);
        if (File.Exists(path))
        {
            if (Read(path) == id.ToString("D")) return path;
            if (!force) throw new ArgumentException($"Project root marker '{path}' names a different project. Pass --force to overwrite.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new { project_id = id.ToString("D") }));
        return path;
    }
}
