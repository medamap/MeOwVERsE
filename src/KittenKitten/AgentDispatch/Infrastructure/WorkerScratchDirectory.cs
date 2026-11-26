using System.Security.Cryptography;
using System.Text;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>
/// Derives the per-project scratch directory: the second permitted root for worker permission grants.
/// The path is deterministic from the working directory, so no database or setting is needed.
/// </summary>
public static class WorkerScratchDirectory
{
    /// <summary>Environment variable that tells the worker where its scratch area is.</summary>
    public const string EnvironmentVariable = "KK_SCRATCH_DIR";

    /// <summary>Root name under the OS temporary area that holds every project's scratch directory.</summary>
    public const string RootName = "meowverse-scratch";

    /// <summary>Number of hexadecimal characters of the working-directory hash used as the token.</summary>
    public const int TokenLength = 12;

    /// <summary>Returns the scratch directory for the given working directory, without creating it.</summary>
    public static string For(string workingDirectory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingDirectory));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(full));
        var token = Convert.ToHexStringLower(bytes)[..TokenLength];
        return Path.Combine(Path.GetTempPath(), RootName, token);
    }
}
