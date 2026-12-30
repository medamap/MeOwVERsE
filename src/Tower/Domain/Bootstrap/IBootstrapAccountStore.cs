namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The boundary the accounts of the tower are read and written through during the registration of
/// the first administrator (TOWER-M2 design 2.2 and 3.2.1).
///
/// The registration of the first administrator writes one row of the accounts of the front: the
/// account whose role is <c>boss</c>. The port is the whole boundary the service goes through, so
/// that the rules of the registration do not depend on how the accounts are kept.
/// The password of the administrator crosses the boundary as it is, and the store hashes it: the
/// tower never keeps a plain password of an account (spec 5.5).
/// </summary>
public interface IBootstrapAccountStore
{
    /// <summary>
    /// Whether an administrator is in the tower right now.
    /// The administrator is the account whose role is <c>boss</c> (design 2.2).
    /// </summary>
    bool AdministratorExists();

    /// <summary>
    /// Whether the user name is taken already.
    /// </summary>
    /// <param name="userName">The name the administrator wants to use.</param>
    bool UserNameTaken(string userName);

    /// <summary>
    /// Writes the account of the first administrator.
    /// The store hashes the password and keeps the hash, never the password itself.
    /// </summary>
    /// <param name="userId">The identity of the administrator inside the tower.</param>
    /// <param name="userName">The name the administrator logs in with.</param>
    /// <param name="password">The password of the administrator.</param>
    /// <param name="displayName">The name the front shows for the administrator.</param>
    /// <param name="role">The role of the administrator.</param>
    /// <param name="domainIds">The domains the administrator is responsible for.</param>
    void SaveAdministrator(string userId, string userName, string password, string displayName,
        string role, IReadOnlyList<string> domainIds);

    /// <summary>
    /// Opens a session for a user and returns the token of the session.
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    /// <param name="now">The instant the session starts at.</param>
    /// <param name="lifetimeSeconds">How long the session stays valid.</param>
    string OpenSession(string userId, DateTimeOffset now, int lifetimeSeconds);
}
