namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The answer of the question whether a tower may still be initialized (TOWER-M2 design 3.2.2).
///
/// The status holds two facts and nothing else: whether the bootstrap credential may be used, and
/// whether an administrator was registered already. It holds no password, no path of the
/// configuration file and no part of its content, because the status is readable without a
/// credential (design 3.2.2 and 8.4).
/// </summary>
public sealed class BootstrapStatus
{
    /// <summary>
    /// Creates the status.
    /// </summary>
    /// <param name="bootstrapAvailable">Whether the bootstrap credential is available: the file
    /// exists, it is enabled and no administrator was registered.</param>
    /// <param name="administratorRegistered">Whether an administrator was registered already.</param>
    public BootstrapStatus(bool bootstrapAvailable, bool administratorRegistered)
    {
        BootstrapAvailable = bootstrapAvailable;
        AdministratorRegistered = administratorRegistered;
    }

    /// <summary>Whether the bootstrap credential is available.</summary>
    public bool BootstrapAvailable { get; }

    /// <summary>Whether an administrator was registered already.</summary>
    public bool AdministratorRegistered { get; }

    /// <summary>The wire form of the status.</summary>
    public Dictionary<string, object?> ToWire() => new(StringComparer.Ordinal)
    {
        ["status"] = "ok",
        ["bootstrap_available"] = BootstrapAvailable,
        ["administrator_registered"] = AdministratorRegistered
    };
}
