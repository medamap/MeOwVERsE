namespace MeOwVERsE.Tower.Domain.Entries;

/// <summary>
/// The reasons a tower rejects an entry.
/// The reason code is the machine readable name of the decision. The codes are fixed by the
/// conformance fixture (push.golden.json, rejection_reasons) and follow the inspection order of
/// the base specification 3.3 with the scope and authority checks of the domain design 4.2.
/// </summary>
public static class RejectionReason
{
    /// <summary>The declared sha256 does not match the canonical form of the payload.</summary>
    public const string HashMismatch = "hash_mismatch";

    /// <summary>An entry with the same id exists but carries a different sha256.</summary>
    public const string IdConflict = "id_conflict";

    /// <summary>The domain of the entry is outside the writing scope of the issuing node.</summary>
    public const string OutOfScope = "out_of_scope";

    /// <summary>The repository is not the authority for the domain of the entry.</summary>
    public const string NotAuthoritative = "not_authoritative";

    /// <summary>A child domain slug or a milestone slug collides with an existing name.</summary>
    public const string NameConflict = "name_conflict";

    /// <summary>The expected version does not match the current version of the target ticket.</summary>
    public const string VersionMismatch = "version_mismatch";

    /// <summary>A state transition entry carries no expected version at all.</summary>
    public const string MissingExpectedVersion = "missing_expected_version";

    /// <summary>The domain is frozen for a transfer.</summary>
    public const string DomainFrozen = "domain_frozen";

    /// <summary>The domain was delegated and its authority is another repository.</summary>
    public const string MountedElsewhere = "mounted_elsewhere";

    /// <summary>The report carries a claim epoch older than the current epoch of the queue item.</summary>
    public const string StaleClaimEpoch = "stale_claim_epoch";

    /// <summary>The entry itself is malformed.</summary>
    public const string InvalidEntry = "invalid_entry";

    /// <summary>
    /// The actor may not do what the entry asks for.
    /// Only the boss and the top audit may set the visibility rules and the publication flag
    /// (spec 4.2 and 9.3). The rejection is per entry, like every other rejection of a push.
    /// </summary>
    public const string PermissionDenied = "permission_denied";

    /// <summary>
    /// The reasons that name the repository that holds the authority.
    /// </summary>
    public static IReadOnlySet<string> NamingAuthority { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        NotAuthoritative, MountedElsewhere
    };
}
