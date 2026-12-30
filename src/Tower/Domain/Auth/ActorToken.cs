namespace MeOwVERsE.Tower.Domain.Auth;

/// <summary>
/// An actor token of a node (spec 5.2).
/// The token is 256 bit and opaque. The tower holds only the SHA-256 hash of the token and never
/// the value itself. The token expires after 90 days.
/// </summary>
public sealed class ActorToken
{
    /// <summary>The number of days a token stays valid.</summary>
    public const int ValidityDays = 90;

    /// <summary>The number of bytes of the random part of a token. 32 bytes are 256 bit.</summary>
    public const int EntropyBytes = 32;

    /// <summary>
    /// Creates a token record.
    /// </summary>
    /// <param name="actorId">The actor the token belongs to.</param>
    /// <param name="tokenHash">The lowercase hexadecimal SHA-256 hash of the token.</param>
    /// <param name="nodeId">The node the token belongs to.</param>
    /// <param name="expiresAt">The instant the token expires at.</param>
    /// <param name="revoked">Whether the token was revoked.</param>
    public ActorToken(string actorId, string tokenHash, string nodeId, DateTimeOffset expiresAt, bool revoked = false)
    {
        ActorId = actorId;
        TokenHash = tokenHash;
        NodeId = nodeId;
        ExpiresAt = expiresAt;
        Revoked = revoked;
    }

    /// <summary>The actor the token belongs to.</summary>
    public string ActorId { get; }

    /// <summary>The lowercase hexadecimal SHA-256 hash of the token.</summary>
    public string TokenHash { get; }

    /// <summary>The node the token belongs to.</summary>
    public string NodeId { get; }

    /// <summary>The instant the token expires at.</summary>
    public DateTimeOffset ExpiresAt { get; }

    /// <summary>Whether the token was revoked.</summary>
    public bool Revoked { get; }

    /// <summary>
    /// Issues a token: the value is returned to the caller once, and only its hash is kept.
    /// </summary>
    /// <param name="actorId">The actor the token belongs to.</param>
    /// <param name="nodeId">The node the token belongs to.</param>
    /// <param name="now">The instant the token is issued at.</param>
    public static (ActorToken Token, string Value) Issue(string actorId, string nodeId, DateTimeOffset now)
    {
        var value = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(EntropyBytes));
        var token = new ActorToken(actorId, HashOf(value), nodeId, now.AddDays(ValidityDays));
        return (token, value);
    }

    /// <summary>Whether the token is usable at the given instant.</summary>
    public bool IsUsableAt(DateTimeOffset now) => !Revoked && now < ExpiresAt;

    /// <summary>
    /// The hash of a token value. The tower compares hashes, never values.
    /// </summary>
    public static string HashOf(string value) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(value)));
}
