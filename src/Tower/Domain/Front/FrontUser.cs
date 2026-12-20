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
    /// The role of a delegate owner. It owns its own actors (TOWER-M2 design 3.4).
    /// The role is the one the design adds to the existing ones: it sits on top of the worker, so
    /// a delegate owner may do everything a worker may do, and it manages its own actors.
    /// </summary>
    public const string RoleDelegateOwner = "delegate-owner";

    /// <summary>
    /// Every role the tower knows, in the order of the permission table of the design 3.5.
    /// The list is the whole set of the roles. The `boss` role is in the table of the permission,
    /// but it is not a role a registration may create: the second administrator is made by a
    /// promotion of a PATCH, not by a registration (design 3.3.1 and 3.4). The roles a
    /// registration may name are the ones of RegisterableRoles.
    /// </summary>
    public static readonly IReadOnlyList<string> Roles = new[]
    {
        RoleBoss,
        RoleTopAuditor,
        RoleDelegateOwner,
        RoleAuditor,
        RoleOperator,
        RoleWorker,
        RoleViewer
    };

    /// <summary>
    /// The roles a registration of a user may name.
    /// The list is the roles of the permission table of the design 3.5 without the `boss`: a
    /// registration never makes a second administrator (design 3.3.1 and 3.4).
    /// </summary>
    public static readonly IReadOnlyList<string> RegisterableRoles = new[]
    {
        RoleTopAuditor,
        RoleDelegateOwner,
        RoleAuditor,
        RoleOperator,
        RoleWorker,
        RoleViewer
    };

    /// <summary>
    /// The stages of the accounts of the front (TOWER-11-DISCLOSURE-STAGES design 3.1).
    /// The stage is the attribute of the account that says how much of the work the viewer may
    /// see. It is a text: the values are the strings `'1'`, `'2'` and `'3'`, and an account without
    /// a stage is the stage 1.
    /// </summary>
    public const string StageOne = "1";

    /// <summary>The stage 2 of an account.</summary>
    public const string StageTwo = "2";

    /// <summary>The stage 3 of an account.</summary>
    public const string StageThree = "3";

    /// <summary>
    /// Every stage the tower knows.
    /// </summary>
    public static readonly IReadOnlyList<string> Stages = new[] { StageOne, StageTwo, StageThree };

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
    /// <param name="stage">The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`,
    /// `'2'` or `'3'`, and null is the stage 1.</param>
    /// <param name="iconId">The identification of the icon of the account (TOWER-M2 design 5.1 and
    /// 5.4). It is null when the account has no icon, and the front draws the initial of the
    /// viewer in that case (design 5.6).</param>
    public FrontUser(string userId, string displayName, string role,
        IReadOnlyList<string>? domainIds = null, IReadOnlyDictionary<string, string>? attributes = null,
        string? stage = null, string? iconId = null)
    {
        UserId = userId;
        DisplayName = displayName;
        Role = role;
        DomainIds = domainIds ?? Array.Empty<string>();
        Attributes = attributes ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Stage = stage;
        IconId = iconId;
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
    /// The stage of the account (TOWER-11-DISCLOSURE-STAGES). It is `'1'`, `'2'` or `'3'`, and null
    /// is the stage 1.
    /// </summary>
    public string? Stage { get; }

    /// <summary>
    /// The identification of the icon of the account (TOWER-M2 design 5.1 and 5.4). It is null when
    /// the account has no icon.
    /// </summary>
    public string? IconId { get; }

    /// <summary>
    /// Whether the user may set the visibility (spec 4.2 and 9.3).
    /// Only the boss and the top audit may set the visibility rules and the publication flag.
    /// </summary>
    public bool MaySetVisibility() => Role == RoleBoss || Role == RoleTopAuditor;

    /// <summary>Whether the user may administer the tower (the registration of the nodes and the tokens).</summary>
    public bool MayAdminister() => MaySetVisibility();

    /// <summary>
    /// Whether the user is an administrator of the tower (TOWER-M2 design 3.3).
    /// The administrator is the boss. The registration of the users and the list of the users are
    /// the doors of the administrator, and the other roles are refused with a 403
    /// `permission_denied` (design 3.3.1 and 3.5).
    /// </summary>
    public bool IsAdministrator() => Role == RoleBoss;

    /// <summary>
    /// Whether a role is one the tower knows.
    /// </summary>
    /// <param name="role">The name of the role.</param>
    public static bool IsKnownRole(string role) => Roles.Contains(role, StringComparer.Ordinal);

    /// <summary>
    /// Whether a role is one a registration of a user may name.
    /// The `boss` role is not one of them: a registration never makes an administrator
    /// (design 3.3.1 and 3.4).
    /// </summary>
    /// <param name="role">The name of the role.</param>
    public static bool IsRegisterableRole(string role) =>
        RegisterableRoles.Contains(role, StringComparer.Ordinal);

    /// <summary>
    /// Whether a stage is one the tower knows.
    /// The stages are the three of the design 3.1: `'1'`, `'2'` and `'3'`. A stage the tower does
    /// not know is a stage the tower refuses (design 3.5: the reason code `invalid_stage`).
    /// </summary>
    /// <param name="stage">The stage.</param>
    public static bool IsKnownStage(string stage) => Stages.Contains(stage, StringComparer.Ordinal);

    /// <summary>
    /// Whether the role of the user is outside the stages.
    /// The roles of the administrators are outside the stages (design 3.2): the boss and the top
    /// audit see the node at its own level, whatever the stage of the account says. The stage of
    /// such an account is not a cap.
    /// </summary>
    /// <param name="role">The name of the role.</param>
    public static bool IsOutsideTheStages(string role) =>
        role == RoleBoss || role == RoleTopAuditor;

    /// <summary>
    /// The stage of the account that caps the view of the user, or null when nothing caps it.
    /// The role decides first: the roles of the administrators are outside the stages, and their
    /// stage caps nothing. An account without a stage is the stage 1 (design 3.1).
    /// </summary>
    /// <param name="role">The name of the role.</param>
    /// <param name="stage">The stage of the account.</param>
    public static string? StageCapOf(string role, string? stage)
    {
        if (IsOutsideTheStages(role)) return null;
        var value = stage is null ? string.Empty : stage.Trim();
        if (value.Length == 0 || value == StageOne) return StageOne;
        if (value == StageTwo || value == StageThree) return value;
        // A stage the tower does not know fails closed to the stage 1: an unknown stage shows no
        // more than the stage 1 shows.
        return StageOne;
    }
}
