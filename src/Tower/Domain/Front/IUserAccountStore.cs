namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The boundary the accounts of the front are read and written through (TOWER-M2 design 3.3).
///
/// The port is the whole boundary the service of the users goes through, so that the rules of the
/// registration and of the administration do not depend on how the accounts are kept.
///
/// The hash of the password crosses the boundary as it is: the store keeps the hash and never the
/// password itself (design 3.3.2 and 8.1).
/// </summary>
public interface IUserAccountStore
{
    /// <summary>
    /// The accounts of the tower, keyed by their user name.
    /// </summary>
    IReadOnlyDictionary<string, LocalAccount> All();

    /// <summary>
    /// The account of a user name, or null when the tower does not hold it.
    /// </summary>
    /// <param name="userName">The name the user logs in with.</param>
    LocalAccount? Find(string userName);

    /// <summary>
    /// Adds an account, or replaces the one that carries the same user name.
    /// </summary>
    /// <param name="account">The account.</param>
    void Save(LocalAccount account);

    /// <summary>
    /// Deletes an account and takes its sessions away with it.
    ///
    /// The sessions of a deleted user are all lost: there is no way back. A user that is
    /// registered again is a different user (TOWER-M2 design 3.3.5 and 8.7).
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    void Delete(string userId);
}
