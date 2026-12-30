namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The boundary the state of the bootstrap is kept through (TOWER-M2 design 2.5).
///
/// The state is the memory of the tower: it says that an administrator was registered once, even
/// after that administrator was deleted. The bootstrap credential never comes back (design 2.2).
/// The store is behind a boundary, so the persistence of the state may be replaced without
/// touching the rules of the bootstrap.
/// </summary>
public interface IBootstrapStateStore
{
    /// <summary>
    /// The state of the bootstrap of the tower.
    /// A tower that never registered an administrator holds no row yet, and its state is the
    /// empty one.
    /// </summary>
    BootstrapState State();

    /// <summary>
    /// Writes the instants of the registration of the first administrator.
    /// The row is written once. A second call does not move the instants, because the first
    /// registration is the one that matters (design 2.5).
    /// </summary>
    /// <param name="registeredAt">The instant of the registration.</param>
    void RecordRegistration(string registeredAt);
}
