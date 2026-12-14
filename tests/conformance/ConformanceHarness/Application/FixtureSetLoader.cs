using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.Conformance.Domain;

namespace MeOwVERsE.Conformance.Application;

/// <summary>Loads the fixture set from a directory. The loader is the only reader of the fixture files.</summary>
public sealed class FixtureSetLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _root;

    public FixtureSetLoader(string root) => _root = root;

    /// <summary>Resolves the fixture directory. The command line wins, then the copied output, then the repository layout.</summary>
    public static string ResolveRoot(string? explicitRoot)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot)) return Path.GetFullPath(explicitRoot);
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "fixtures"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "conformance", "v1"),
            Path.Combine(Directory.GetCurrentDirectory(), "tests", "conformance", "v1"),
            Path.Combine(Directory.GetCurrentDirectory(), "..", "tests", "conformance", "v1")
        };
        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(Path.Combine(full, "manifest.json"))) return full;
        }
        throw new DirectoryNotFoundException(
            "The conformance fixture directory was not found. Pass --fixtures <dir> or run from the repository root.");
    }

    public string Root => _root;

    public T Load<T>(string fileName) where T : class
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path)) throw new FileNotFoundException($"Fixture file not found: {path}", path);
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, Options)
            ?? throw new InvalidDataException($"Fixture file could not be read: {path}");
    }

    public Manifest? LoadManifest() => LoadOptional<Manifest>("manifest.json");

    public T? LoadOptional<T>(string fileName) where T : class
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    }

    public IReadOnlyList<string> FixtureFiles() => Directory.EnumerateFiles(_root, "*.json")
        .Select(path => Path.GetFileName(path))
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray();
}

/// <summary>The manifest of the fixture set. It pins the version and the digest of every fixture file.</summary>
public sealed record Manifest
{
    [JsonPropertyName("conformance_version")] public string ConformanceVersion { get; init; } = "";
    [JsonPropertyName("fixture_set")] public string FixtureSet { get; init; } = "";
    [JsonPropertyName("spec_refs")] public string[]? SpecRefs { get; init; }
    [JsonPropertyName("files")] public List<ManifestFile> Files { get; init; } = [];
}

/// <summary>One file entry of the manifest.</summary>
public sealed record ManifestFile
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("fixture_id")] public string FixtureId { get; init; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    [JsonPropertyName("cases")] public int Cases { get; init; }
}
