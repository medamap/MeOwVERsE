using MeOwVERsE.Tower.Domain.Auth;

namespace MeOwVERsE.Tower.Domain.Repositories;

/// <summary>
/// The registry of the actor tokens (spec 5.2).
/// The tower keeps the SHA-256 hash of the token and never the value. The value is shown once, to
/// the receiver of the token.
/// </summary>
public interface ITokenRegistry
{
    /// <summary>
    /// Finds the token record of a token value.
    /// The lookup is by hash, so the value itself never reaches the storage.
    /// </summary>
    ActorToken? FindByValue(string value);

    /// <summary>Issues a token for an actor and a node.</summary>
    (ActorToken Token, string Value) Issue(string actorId, string nodeId, DateTimeOffset now);

    /// <summary>
    /// Stores the hash of a token value that is already known.
    /// The tower never issues a token value it knows in advance: the value is generated when the
    /// token is issued. The seeding of a test tower is the one exception, because the client of a
    /// seeded tower must know the value beforehand. The tower still keeps only the hash.
    /// </summary>
    void Adopt(string value, string actorId, string nodeId, DateTimeOffset now);

    /// <summary>Revokes the token of a node.</summary>
    void RevokeNode(string nodeId, DateTimeOffset now);

    /// <summary>Every token record the registry holds.</summary>
    IReadOnlyList<ActorToken> All();
}
