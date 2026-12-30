using System.Security.Cryptography;
using System.Text;

namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// A local account of the front (spec 5.5).
/// The account is the first provider of the front authentication: a user name, the hash of the
/// password, the role and the domains the user is responsible for.
/// The account holds no plain password. It holds the hash of the password, and the comparison is
/// made in constant time so that a probe cannot learn the hash by its timing.
/// </summary>
public sealed class LocalAccount
{
    /// <summary>
    /// Creates an account.
    /// </summary>
    /// <param name="userId">The identity of the user inside the tower.</param>
    /// <param name="userName">The name the user logs in with.</param>
    /// <param name="passwordHash">The hash of the password.</param>
    /// <param name="displayName">The name the front shows for the user.</param>
    /// <param name="role">The role of the user.</param>
    /// <param name="domainIds">The domains the user is responsible for.</param>
    /// <param name="stage">The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`,
    /// `'2'` or `'3'`, and null is the stage 1: the account without a stage is the stage 1.</param>
    /// <param name="bio">The self introduction of the user (TOWER-M2 design 5.1). It holds at
    /// most 500 characters, and the empty string is the user without a bio.</param>
    /// <param name="iconId">The icon the user picked (TOWER-M2 design 5.1). It is null until the
    /// user picks one.</param>
    /// <param name="locale">The language tag the user reads the front in (TOWER-M2 design 5.1).
    /// It is `'ja'` until the user changes it.</param>
    /// <param name="createdAt">The time the account was registered (TOWER-M2 design 5.2). It is
    /// null for the accounts that were made before it was kept.</param>
    public LocalAccount(string userId, string userName, string passwordHash, string displayName,
        string role, IReadOnlyList<string>? domainIds = null, string? stage = null, string bio = "",
        string? iconId = null, string locale = "ja", string? createdAt = null)
    {
        UserId = userId;
        UserName = userName;
        PasswordHash = passwordHash;
        DisplayName = displayName;
        Role = role;
        DomainIds = domainIds ?? Array.Empty<string>();
        Stage = stage;
        Bio = bio;
        IconId = iconId;
        Locale = locale;
        CreatedAt = createdAt;
    }

    /// <summary>The identity of the user inside the tower.</summary>
    public string UserId { get; }

    /// <summary>The name the user logs in with.</summary>
    public string UserName { get; }

    /// <summary>The hash of the password.</summary>
    public string PasswordHash { get; }

    /// <summary>The name the front shows for the user.</summary>
    public string DisplayName { get; }

    /// <summary>The role of the user.</summary>
    public string Role { get; }

    /// <summary>The domains the user is responsible for.</summary>
    public IReadOnlyList<string> DomainIds { get; }

    /// <summary>
    /// The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`, `'2'` or `'3'`, and
    /// null is the stage 1: the account without a stage is the stage 1.
    /// </summary>
    public string? Stage { get; }

    /// <summary>
    /// The self introduction of the user (TOWER-M2 design 5.1). It holds at most 500 characters,
    /// and the empty string is the user without a bio.
    /// </summary>
    public string Bio { get; }

    /// <summary>
    /// The icon the user picked (TOWER-M2 design 5.1). It is null until the user picks one.
    /// </summary>
    public string? IconId { get; }

    /// <summary>
    /// The language tag the user reads the front in (TOWER-M2 design 5.1). It is `'ja'` until the
    /// user changes it.
    /// </summary>
    public string Locale { get; }

    /// <summary>
    /// The time the account was registered (TOWER-M2 design 5.2). It is null for the accounts that
    /// were made before it was kept.
    /// </summary>
    public string? CreatedAt { get; }

    /// <summary>
    /// The hash of a password, in the form the accounts store.
    /// The form is a salted digest: the salt is a random value of 16 bytes, and the digest is the
    /// SHA-256 of the salt, the password and the salt again. The salt is stored with the digest,
    /// so that two accounts with the same password do not share a digest.
    /// </summary>
    /// <param name="password">The password.</param>
    public static string HashPassword(string password)
    {
        var salt = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        return salt + ":" + Digest(salt, password);
    }

    /// <summary>
    /// The hash of a password with a salt the caller names.
    /// The seeding of the tower uses it, so that the seeding is idempotent: running it twice does
    /// not change the hash of the password and the account keeps working.
    /// </summary>
    /// <param name="salt">The salt of the digest.</param>
    /// <param name="password">The password.</param>
    public static string HashPasswordWithSalt(string salt, string password) => salt + ":" + Digest(salt, password);

    /// <summary>
    /// Whether the password is the one of the account.
    /// The comparison is in constant time, so that the answer does not depend on how many
    /// characters of the digest matched.
    /// </summary>
    /// <param name="password">The password to check.</param>
    public bool Matches(string password)
    {
        var separator = PasswordHash.IndexOf(':', StringComparison.Ordinal);
        if (separator < 0) return false;
        var salt = PasswordHash[..separator];
        var expected = Digest(salt, password);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(PasswordHash[(separator + 1)..]));
    }

    /// <summary>The digest of a salt and a password, in the form the account stores.</summary>
    private static string Digest(string salt, string password)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(salt + password + salt));
        return Convert.ToHexStringLower(bytes);
    }
}
