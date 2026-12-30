namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The state of the bootstrap of a tower (TOWER-M2 design 2.5).
///
/// The state is one row of the table <c>tower_bootstrap_state</c>. It holds the instant the first
/// administrator was registered, and the instant the bootstrap credential was used. The two are
/// the same instant, because the bootstrap credential exists for the registration of the first
/// administrator and for nothing else.
///
/// The row is the memory of the tower: it says that an administrator was registered once, even
/// after that administrator was deleted. The bootstrap credential never comes back (design 2.2).
/// </summary>
public sealed class BootstrapState
{
    /// <summary>
    /// Creates the state.
    /// </summary>
    /// <param name="administratorRegisteredAt">The instant the first administrator was registered,
    /// or null when no administrator was registered yet.</param>
    /// <param name="bootstrapUsedAt">The instant the bootstrap credential was used, or null when
    /// it was never used.</param>
    public BootstrapState(string? administratorRegisteredAt = null, string? bootstrapUsedAt = null)
    {
        AdministratorRegisteredAt = administratorRegisteredAt;
        BootstrapUsedAt = bootstrapUsedAt;
    }

    /// <summary>The instant the first administrator was registered, or null when there was none.</summary>
    public string? AdministratorRegisteredAt { get; }

    /// <summary>The instant the bootstrap credential was used, or null when it was never used.</summary>
    public string? BootstrapUsedAt { get; }

    /// <summary>Whether an administrator was registered already.</summary>
    public bool AdministratorRegistered() => AdministratorRegisteredAt is not null;

    /// <summary>Whether the bootstrap credential was used already.</summary>
    public bool BootstrapUsed() => BootstrapUsedAt is not null;
}
