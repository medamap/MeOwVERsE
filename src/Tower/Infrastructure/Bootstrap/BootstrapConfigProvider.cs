using MeOwVERsE.Tower.Domain.Bootstrap;

namespace MeOwVERsE.Tower.Infrastructure.Bootstrap;

/// <summary>
/// The finder of the configuration file of the bootstrap (TOWER-M2 design 2.1).
///
/// The file is looked for in this order:
///
/// 1. the environment variable <c>TOWER_BOOTSTRAP_CONFIG</c>, which carries an absolute path,
/// 2. the directory <c>config/</c> next to the web root, which is the sibling of the web root
///    and never below it,
/// 3. the directory <c>tower/</c> of the working directory of the runtime, which is outside the
///    source tree.
///
/// The file is never looked for below the web root, so that the bootstrap credential cannot be
/// served over HTTP (design 2.1 and 8.6).
/// </summary>
public sealed class BootstrapConfigProvider : IBootstrapConfigProvider
{
    /// <summary>The name of the environment variable that carries the path of the configuration file.</summary>
    public const string PathVariable = "TOWER_BOOTSTRAP_CONFIG";

    /// <summary>The name of the directory that holds the configuration file next to the web root.</summary>
    public const string ConfigDirectory = "config";

    /// <summary>The name of the directory that holds the configuration file outside the source tree.</summary>
    public const string RuntimeDirectory = "tower";

    private readonly string _sourceRoot;
    private readonly string _workingDirectory;

    /// <summary>
    /// Creates the provider.
    /// </summary>
    /// <param name="sourceRoot">The root of the source of the tower.</param>
    /// <param name="workingDirectory">The working directory of the runtime.</param>
    public BootstrapConfigProvider(string sourceRoot, string workingDirectory)
    {
        _sourceRoot = sourceRoot;
        _workingDirectory = workingDirectory;
    }

    /// <summary>
    /// The configuration of the bootstrap of the tower.
    ///
    /// A tower that holds no configuration file holds no bootstrap credential at all. The default
    /// of the file (<c>boss</c> / <c>boss</c>) does NOT start working then: a tower that was not
    /// configured must not be open (design 2.1 and 8).
    /// </summary>
    public BootstrapConfig Config()
    {
        var path = Path();
        if (path is null) return BootstrapConfig.Absent();
        return BootstrapConfig.Read(path);
    }

    /// <summary>
    /// The path of the configuration file, or null when no candidate file exists.
    ///
    /// The path itself is never shown to anybody: the screens of the bootstrap say whether the
    /// file exists and whether it is enabled, and nothing more (design 2.4 and 8.4).
    /// </summary>
    public string? Path()
    {
        foreach (var candidate in Candidates())
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// The paths that are looked for, in the order of the lookup.
    /// </summary>
    private IReadOnlyList<string> Candidates()
    {
        var candidates = new List<string>();

        var configured = Environment.GetEnvironmentVariable(PathVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            candidates.Add(configured.Trim());
        }

        candidates.Add(System.IO.Path.Combine(_sourceRoot, ConfigDirectory, BootstrapConfig.FileName));
        candidates.Add(System.IO.Path.Combine(_workingDirectory, RuntimeDirectory, BootstrapConfig.FileName));

        return candidates;
    }
}
