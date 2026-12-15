namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The identity of a human front user (spec 5.5).
/// The identity is the result of an authentication. It says who the user is and what the user may
/// do in the front. The tower never sees a password: the identity comes out of an authentication
/// provider, whichever provider it is.
/// The roles are the ones the permission table of the spec 4.2 uses. Only the boss and the top
/// audit may set the visibility (spec 9.3), so the identity has to carry the role.
/// </summary>
public sealed class FrontUser
{
    /// <summary>The role of the boss. It takes the final decisions.</summary>
    public const string RoleBoss = "boss";

    /// <summary>The role of the top auditor. It is the auditor of the whole repository.</summary>
    public const string RoleTopAuditor = "top-auditor";

    /// <summary>The role of an auditor of a domain.</summary>
    public const string RoleAuditor = "auditor";

    /// <summary>The role of an operator. It runs the work.</summary>
    public const string RoleOperator = "operator";

    /// <summary>The role of a worker. It does the work.</summary>
    public const string RoleWorker = "worker";

    /// <summary>The role of a viewer. It reads the front.</summary>
    public const string RoleViewer = "viewer";

    /// <summary>
    /// Creates an identity.
    /// </summary>
    /// <param name="userId">The identity of the user inside the tower.</param>
    /// <param name="displayName">The name the front shows for the user.</param>
    /// <param name="role">The role of the user.</param>
    /// <param name="domainIds">The domains the user is responsible for. An empty list means the
    /// whole repository.</param>
    /// <param name="attributes">The attributes the provider handed over. The tower does not
    /// interpret them; it keeps them so that the front can show them.</param>
    public FrontUser(string userId, string displayName, string role,
        IReadOnlyList<string>? domainIds = null, IReadOnlyDictionary<string, string>? attributes = null)
    {
        UserId = userId;
        DisplayName = displayName;
        Role = role;
        DomainIds = domainIds ?? Array.Empty<string>();
        Attributes = attributes ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>The identity of the user inside the tower.</summary>
    public string UserId { get; }

    /// <summary>The name the front shows for the user.</summary>
    public string DisplayName { get; }

    /// <summary>The role of the user.</summary>
    public string Role { get; }

    /// <summary>The domains the user is responsible for.</summary>
    public IReadOnlyList<string> DomainIds { get; }

    /// <summary>The attributes the provider handed over.</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; }

    /// <summary>
    /// Whether the user may set the visibility (spec 4.2 and 9.3).
    /// Only the boss and the top audit may set the visibility rules and the publication flag.
    /// </summary>
    public bool MaySetVisibility() => Role == RoleBoss || Role == RoleTopAuditor;

    /// <summary>Whether the user may administer the tower (the registration of the nodes and the tokens).</summary>
    public bool MayAdminister() => MaySetVisibility();
}
