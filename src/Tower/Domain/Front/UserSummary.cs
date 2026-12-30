namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The summary of a user of the front (TOWER-M2 design 3.3.2).
/// The summary is the shape the API of the users answers with. It holds the identity of the user,
/// the role, the domains the user is responsible for and the number of the actors the user owns.
/// The summary holds no hash of a password and no session. The hash of the password is a secret
/// of the account and it never leaves the store of the accounts (design 3.3.2 and 8.1).
/// </summary>
public sealed class UserSummary
{
    /// <summary>
    /// Creates a summary.
    /// </summary>
    /// <param name="userId">The identity of the user inside the tower.</param>
    /// <param name="userName">The name the user logs in with.</param>
    /// <param name="displayName">The name the front shows for the user.</param>
    /// <param name="role">The role of the user.</param>
    /// <param name="domainIds">The domains the user is responsible for. An empty list means the
    /// whole repository.</param>
    /// <param name="actorCount">The number of the actors the user owns.</param>
    /// <param name="stage">The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`,
    /// `'2'` or `'3'`, and null is the stage 1.</param>
    /// <param name="bio">The self introduction of the user (TOWER-M2 design 5.1). It holds at most
    /// 500 characters, and the empty string is the user without a bio.</param>
    public UserSummary(string userId, string userName, string displayName, string role,
        IReadOnlyList<string>? domainIds = null, int actorCount = 0, string? stage = null,
        string bio = "")
    {
        UserId = userId;
        UserName = userName;
        DisplayName = displayName;
        Role = role;
        DomainIds = domainIds ?? Array.Empty<string>();
        ActorCount = actorCount;
        Stage = stage;
        Bio = bio;
    }

    /// <summary>The identity of the user inside the tower.</summary>
    public string UserId { get; }

    /// <summary>The name the user logs in with.</summary>
    public string UserName { get; }

    /// <summary>The name the front shows for the user.</summary>
    public string DisplayName { get; }

    /// <summary>The role of the user.</summary>
    public string Role { get; }

    /// <summary>The domains the user is responsible for. An empty list means the whole
    /// repository.</summary>
    public IReadOnlyList<string> DomainIds { get; }

    /// <summary>The number of the actors the user owns.</summary>
    public int ActorCount { get; }

    /// <summary>
    /// The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`, `'2'` or `'3'`, and
    /// null is the stage 1.
    /// </summary>
    public string? Stage { get; }

    /// <summary>
    /// The self introduction of the user (TOWER-M2 design 5.1). It holds at most 500 characters,
    /// and the empty string is the user without a bio.
    /// </summary>
    public string Bio { get; }

    /// <summary>
    /// The wire form of the summary.
    /// </summary>
    public Dictionary<string, object?> ToWire() => new(StringComparer.Ordinal)
    {
        ["user_id"] = UserId,
        ["user_name"] = UserName,
        ["display_name"] = DisplayName,
        ["role"] = Role,
        ["domain_ids"] = DomainIds.ToArray(),
        ["has_actors"] = ActorCount,
        ["stage"] = Stage,
        ["bio"] = Bio
    };
}
