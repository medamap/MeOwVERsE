namespace MeOwVERsE.KittenKitten.Tower.Domain;

/// <summary>
/// The state a node keeps about one repository of a tower.
/// The state is the client's own bookkeeping: the watermark it has applied up to, the entries it
/// holds for sending and the rejections the tower has answered. It is not part of the tower
/// protocol, so it lives in a sidecar store of its own and never enters the kk schema.
/// </summary>
public sealed record TowerRepositoryState(
    string Repository,
    int Watermark,
    IReadOnlyList<TowerHeldEntry> Held,
    IReadOnlyList<TowerRejection> Rejections);

/// <summary>
/// An entry the node holds for sending.
/// The tower collapses a resend of an entry it has already taken by the id of the entry, so a
/// held entry is resent with the same id and the same sha256 every time.
/// </summary>
/// <param name="Id">The identity of the entry.</param>
/// <param name="Kind">The kind of the entry.</param>
/// <param name="TicketId">The ticket the entry belongs to, when it has one.</param>
/// <param name="PayloadJson">The canonical payload of the entry, as JSON text.</param>
/// <param name="Sha256">The sha256 of the canonical form of the payload.</param>
/// <param name="CreatedAt">The instant the entry was created at the node.</param>
public sealed record TowerHeldEntry(
    string Id,
    string Kind,
    string? TicketId,
    string PayloadJson,
    string Sha256,
    DateTimeOffset CreatedAt);

/// <summary>
/// The answer of the tower to an entry the node pushed, kept so that the operator can see why an
/// entry is still held.
/// </summary>
/// <param name="Id">The identity of the entry.</param>
/// <param name="Reason">The rejection reason code the tower answered.</param>
/// <param name="Detail">The human readable detail the tower answered.</param>
/// <param name="RejectedAt">The instant of the answer.</param>
public sealed record TowerRejection(string Id, string Reason, string Detail, DateTimeOffset RejectedAt);

/// <summary>
/// An entry the local replica of the node holds.
/// The replica is the copy of the tower's ledger the node works against: the node can work while
/// the tower is out of reach, and it knows what it has taken (spec 7.2).
/// </summary>
/// <param name="Id">The identity of the entry.</param>
/// <param name="Watermark">The watermark the tower assigned to the entry.</param>
/// <param name="Kind">The kind of the entry.</param>
/// <param name="TicketId">The ticket the entry belongs to, when it has one.</param>
/// <param name="PayloadJson">The canonical payload of the entry, as JSON text.</param>
/// <param name="Sha256">The sha256 of the canonical form of the payload.</param>
public sealed record TowerReplicaEntry(
    string Id,
    int? Watermark,
    string Kind,
    string? TicketId,
    string PayloadJson,
    string Sha256);

/// <summary>The outcome of one entry of a push.</summary>
/// <param name="Id">The identity of the entry.</param>
/// <param name="Status">The outcome: accepted, duplicate or rejected.</param>
/// <param name="Watermark">The watermark the tower assigned.</param>
/// <param name="Reason">The rejection reason code, when the entry was rejected.</param>
/// <param name="Detail">The human readable detail, when the entry was rejected.</param>
public sealed record TowerPushOutcome(
    string Id,
    string Status,
    int? Watermark,
    string? Reason = null,
    string? Detail = null)
{
    /// <summary>The tower accepted the entry.</summary>
    public const string Accepted = "accepted";

    /// <summary>The tower collapsed the entry into a duplicate.</summary>
    public const string Duplicate = "duplicate";

    /// <summary>The tower refused the entry.</summary>
    public const string Rejected = "rejected";

    /// <summary>Whether the tower took the entry, either as a new entry or as a duplicate.</summary>
    public bool Taken => Status is Accepted or Duplicate;
}

/// <summary>
/// The settings of the connection to a tower.
/// The actor token is read from the environment and is never written to disk, to a log or to a
/// report. The value lives only in the memory of the process that reads it.
/// </summary>
/// <param name="BaseUrl">The base URL of the tower.</param>
/// <param name="Repository">The repository name, without the .mewmew suffix.</param>
/// <param name="Token">The actor token the tower authenticates the node with.</param>
public sealed record TowerConnection(string BaseUrl, string Repository, string Token);
