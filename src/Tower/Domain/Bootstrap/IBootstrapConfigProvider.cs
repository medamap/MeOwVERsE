namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The boundary the configuration file of the bootstrap is looked for through
/// (TOWER-M2 design 2.1).
///
/// The tower does not know where the file of the bootstrap lives: the operator decides that. The
/// provider is the one that looks for the file and it hands the configuration over.
/// The interface is the whole boundary. The first implementation is the local finder, and it
/// never looks for the file below the web root, so that the bootstrap credential cannot be
/// served over HTTP (design 2.1 and 8.6).
/// </summary>
public interface IBootstrapConfigProvider
{
    /// <summary>
    /// The configuration of the bootstrap of the tower.
    /// A tower that holds no configuration file holds no bootstrap credential at all.
    /// </summary>
    BootstrapConfig Config();

    /// <summary>
    /// The path of the configuration file, or null when no candidate file exists.
    /// The path itself is never shown to anybody: the screens of the bootstrap say whether the
    /// file exists and whether it is enabled, and nothing more (design 2.4 and 8.4).
    /// </summary>
    string? Path();
}
