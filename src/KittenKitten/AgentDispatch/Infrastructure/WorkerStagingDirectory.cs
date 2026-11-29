namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>
/// Derives the per-ticket staging directory: the place a worker writes its deliverables.
/// The path is deterministic from the project local path and the ticket, so no database or
/// setting is needed, and the helper itself creates nothing.
/// </summary>
public static class WorkerStagingDirectory
{
    /// <summary>Environment variable that tells the worker where its staging area is.</summary>
    public const string EnvironmentVariable = "KK_STAGING_DIR";

    /// <summary>The MewMew directory name under the project local path.</summary>
    public const string MewMewName = "MewMew";

    /// <summary>The directory name that holds every ticket's staging area.</summary>
    public const string RootName = "Staging";

    /// <summary>Returns the staging directory for the given project local path and ticket, without creating it.</summary>
    public static string For(string localPath, string ticketId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticketId);
        // A ticket ID names one directory: it never reaches outside the staging root.
        if (ticketId.Contains('/', StringComparison.Ordinal) || ticketId.Contains('\\', StringComparison.Ordinal) ||
            ticketId.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException($"Ticket ID '{ticketId}' cannot name a staging directory.", nameof(ticketId));
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localPath));
        return Path.Combine(full, MewMewName, RootName, ticketId);
    }
}
