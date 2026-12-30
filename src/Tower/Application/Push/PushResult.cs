namespace MeOwVERsE.Tower.Application.Push;

/// <summary>
/// The outcome of one entry of a push.
/// The acceptance and the rejection are reported per entry (spec 3.3). A rejected entry does not
/// stop the batch.
/// </summary>
public sealed class PushResult
{
    public const string StatusAccepted = "accepted";
    public const string StatusDuplicate = "duplicate";
    public const string StatusRejected = "rejected";

    /// <summary>
    /// Creates the outcome.
    /// </summary>
    /// <param name="id">The id of the entry.</param>
    /// <param name="status">The outcome: accepted, duplicate or rejected.</param>
    /// <param name="sha256">The sha256 the tower recorded for the entry.</param>
    /// <param name="watermark">The watermark of the entry. It is present when the entry was
    /// accepted and when the entry was a duplicate.</param>
    /// <param name="reason">The rejection reason code.</param>
    /// <param name="detail">The human readable detail of the rejection.</param>
    /// <param name="authorityRepository">The repository that holds the authority.</param>
    /// <param name="expectedVersion">The version the client believed to be current.</param>
    /// <param name="currentVersion">The version the tower holds.</param>
    public PushResult(string id, string status, string sha256, int? watermark = null, string? reason = null,
        string? detail = null, string? authorityRepository = null, int? expectedVersion = null,
        int? currentVersion = null)
    {
        Id = id;
        Status = status;
        Sha256 = sha256;
        Watermark = watermark;
        Reason = reason;
        Detail = detail;
        AuthorityRepository = authorityRepository;
        ExpectedVersion = expectedVersion;
        CurrentVersion = currentVersion;
    }

    /// <summary>The id of the entry.</summary>
    public string Id { get; }

    /// <summary>The outcome: accepted, duplicate or rejected.</summary>
    public string Status { get; }

    /// <summary>The sha256 the tower recorded for the entry.</summary>
    public string Sha256 { get; }

    /// <summary>The watermark of the entry.</summary>
    public int? Watermark { get; }

    /// <summary>The rejection reason code.</summary>
    public string? Reason { get; }

    /// <summary>The human readable detail of the rejection.</summary>
    public string? Detail { get; }

    /// <summary>The repository that holds the authority.</summary>
    public string? AuthorityRepository { get; }

    /// <summary>The version the client believed to be current.</summary>
    public int? ExpectedVersion { get; }

    /// <summary>The version the tower holds.</summary>
    public int? CurrentVersion { get; }

    /// <summary>The wire form of the result.</summary>
    public Dictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = Id,
            ["status"] = Status,
            ["sha256"] = Sha256
        };
        if (Watermark is not null) wire["watermark"] = Watermark.Value;
        if (Reason is not null)
        {
            wire["reason"] = Reason;
            wire["detail"] = Detail ?? string.Empty;
        }
        if (AuthorityRepository is not null) wire["authority_repository"] = AuthorityRepository;
        if (ExpectedVersion is not null)
        {
            wire["expected_version"] = ExpectedVersion.Value;
            wire["current_version"] = CurrentVersion;
        }
        return wire;
    }

    /// <summary>The result of an accepted entry.</summary>
    public static PushResult Accepted(Domain.Entries.Entry entry, int watermark) =>
        new(entry.Id, StatusAccepted, entry.Sha256, watermark);

    /// <summary>The result of a duplicate entry. The watermark is the one of the first acceptance.</summary>
    public static PushResult Duplicate(Domain.Entries.Entry entry, int watermark) =>
        new(entry.Id, StatusDuplicate, entry.Sha256, watermark);

    /// <summary>The result of a rejected entry.</summary>
    public static PushResult Rejected(Domain.Entries.Entry entry, string reason, string detail,
        string? authorityRepository = null, int? expectedVersion = null, int? currentVersion = null) =>
        new(entry.Id, StatusRejected, entry.Sha256, null, reason, detail, authorityRepository,
            expectedVersion, currentVersion);
}
