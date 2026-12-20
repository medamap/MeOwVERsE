using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Application.Front;

/// <summary>
/// The service of the registration and of the administration of the users of the front
/// (TOWER-M2 design 3.3, 3.4 and 3.5).
///
/// The service holds the rules of the users:
///
/// - only an administrator registers a user, and only an administrator reads the list of the
///   users (design 3.3.1 and 3.3.2),
/// - a registration never makes a second administrator: the second one is made by a promotion
///   with a PATCH (design 3.3.1 and 3.4),
/// - a plain member without a role does not exist: the roles of the design 3.4 are the whole
///   list,
/// - the hash of a password never leaves the store of the accounts (design 3.3.2 and 8.1),
/// - the last administrator is never taken away (design 3.3.4 and 3.3.5),
/// - the deletion of a user takes its sessions away with it (design 3.3.5 and 8.7).
///
/// The service holds no rule of the HTTP: it answers in outcomes, and the controller turns them
/// into responses.
/// </summary>
public sealed partial class UserRegistrationService
{
    /// <summary>The reason code of a user name that is taken already.</summary>
    public const string ReasonUserNameTaken = "user_name_taken";

    /// <summary>The reason code of a role the tower does not know.</summary>
    public const string ReasonInvalidRole = "invalid_role";

    /// <summary>The reason code of a stage the tower does not know (TOWER-11-DISCLOSURE-STAGES).</summary>
    public const string ReasonInvalidStage = "invalid_stage";

    /// <summary>The reason code of a user that may not delete itself.</summary>
    public const string ReasonSelfDeleteForbidden = "self_delete_forbidden";

    /// <summary>The reason code of an operation that would take the last administrator away.</summary>
    public const string ReasonLastAdministrator = "last_administrator";

    /// <summary>The least number of characters a password of a user holds.</summary>
    public const int PasswordMinimum = 8;

    /// <summary>The most number of characters a password of a user holds.</summary>
    public const int PasswordMaximum = 128;

    /// <summary>The least number of characters a user name of a user holds.</summary>
    public const int UserNameMinimum = 3;

    /// <summary>The most number of characters a user name of a user holds.</summary>
    public const int UserNameMaximum = 32;

    /// <summary>The most number of characters a self introduction of a user holds (TOWER-M2 design 5.1).</summary>
    public const int BioMaximum = 500;

    /// <summary>The role a registration names when the request does not name one.</summary>
    public const string DefaultRole = FrontUser.RoleDelegateOwner;

    private readonly IUserAccountStore _accounts;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="accounts">The store of the accounts of the front.</param>
    public UserRegistrationService(IUserAccountStore accounts)
    {
        _accounts = accounts;
    }

    /// <summary>
    /// Registers a user (design 3.3.1).
    ///
    /// The order of the decisions is the rule of the design:
    ///
    /// 1. the caller is asked whether it may register a user at all. A caller that is not an
    ///    administrator is refused with a 403 `permission_denied`, and not with a 401: the
    ///    credential went through, and the difference between the two is the difference between
    ///    an authentication and an authorization (design 3.3.1 and 3.6).
    /// 2. the shape of the request is checked. The role must be one a registration may name, and
    ///    the `boss` role is not one of them (design 3.3.1 and 3.4).
    /// 3. the user name must not be taken. A taken user name is a 400 `user_name_taken` and not a
    ///    409: the 409 is the one of the administrator that is registered already (design 3.3.1).
    /// 4. the account is written and the answer carries no session token: the user that was
    ///    registered signs in on its own (design 3.3.1).
    /// </summary>
    /// <param name="operator">The caller.</param>
    /// <param name="request">The body of the request.</param>
    public UserOperationOutcome Register(UserOperator operator_, IReadOnlyDictionary<string, JsonElement> request)
    {
        if (!operator_.MayAdministerUsers())
        {
            return UserOperationOutcome.PermissionDenied(
                "Only an administrator may register a user.");
        }

        var userName = Text(request, "user_name");
        var password = Text(request, "password");
        var displayName = Text(request, "display_name");
        var role = Text(request, "role");
        var domainIds = TextList(request, "domain_ids") ?? Array.Empty<string>();
        var stage = StageOf(request);
        // The bio is one of the fields of the profile (TOWER-M2 design 5.1): a registration that
        // does not name it registers the user without a bio.
        var bio = Text(request, "bio") ?? string.Empty;

        if (userName is null || !IsValidUserName(userName))
        {
            return UserOperationOutcome.InvalidRequest(
                "invalid_request",
                "The user name holds 3 to 32 characters of lowercase letters, digits, hyphens and underscores.");
        }
        if (password is null || !IsValidPassword(password))
        {
            return UserOperationOutcome.InvalidRequest(
                "invalid_request",
                "The password holds 8 to 128 characters.");
        }
        if (role is null || role.Trim().Length == 0)
        {
            role = DefaultRole;
        }
        if (!FrontUser.IsRegisterableRole(role))
        {
            // The `boss` role is not one of them. A registration never makes an administrator:
            // the second one is made by a promotion with a PATCH (design 3.3.1 and 3.4).
            return UserOperationOutcome.InvalidRole();
        }
        if (stage is InvalidStage)
        {
            // The stage is one the tower does not know (TOWER-11-DISCLOSURE-STAGES design 3.5).
            return UserOperationOutcome.InvalidStage();
        }
        if (Length(bio) > BioMaximum)
        {
            // The bio is one of the fields of the profile (TOWER-M2 design 5.1): it holds at most
            // 500 characters, and a bio that is longer is refused with `invalid_request`.
            return UserOperationOutcome.InvalidRequest(
                "invalid_request",
                "The bio holds at most 500 characters.");
        }
        if (displayName is not null && displayName.Trim().Length == 0)
        {
            displayName = null;
        }
        if (displayName is null)
        {
            displayName = userName;
        }

        if (_accounts.Find(userName) is not null)
        {
            return UserOperationOutcome.UserNameTaken();
        }

        var userId = "user:" + userName;
        _accounts.Save(new LocalAccount(
            userId,
            userName,
            LocalAccount.HashPassword(password),
            displayName,
            role,
            domainIds,
            stage,
            bio,
            null,
            "ja",
            Now()));

        return UserOperationOutcome.Ok(SummaryOf(userName));
    }

    /// <summary>
    /// The list of the users of the tower (design 3.3.2).
    ///
    /// Only an administrator reads the list. The answer holds no hash of a password and no
    /// session (design 3.3.2 and 8.4).
    /// </summary>
    /// <param name="operator_">The caller.</param>
    public UserOperationOutcome List(UserOperator operator_)
    {
        if (!operator_.MayAdministerUsers())
        {
            return UserOperationOutcome.PermissionDenied(
                "Only an administrator may read the list of the users.");
        }
        var summaries = new List<UserSummary>();
        foreach (var account in _accounts.All().Values)
        {
            summaries.Add(SummaryOf(account.UserName));
        }
        return UserOperationOutcome.ListOf(summaries);
    }

    /// <summary>
    /// The detail of one user (design 3.3.3).
    ///
    /// An administrator reads any user, and a user reads itself. A user that asks about somebody
    /// else is refused with a 403 before the tower looks the user up, so that the existence of
    /// another user is never leaked (design 3.3.3 and 3.6).
    /// </summary>
    /// <param name="operator_">The caller.</param>
    /// <param name="userName">The name of the user.</param>
    public UserOperationOutcome Detail(UserOperator operator_, string userName)
    {
        if (!operator_.MayAdministerUsers() && !IsSelf(operator_, userName))
        {
            return UserOperationOutcome.PermissionDenied(
                "Only an administrator may read the detail of another user.");
        }
        if (_accounts.Find(userName) is null)
        {
            return UserOperationOutcome.NotFound();
        }
        return UserOperationOutcome.Ok(SummaryOf(userName));
    }

    /// <summary>
    /// Changes a user (design 3.3.4).
    ///
    /// An administrator changes any user, and a user changes itself. A user that changes itself
    /// may change its own display name and its own password only: the role and the domains are
    /// the business of the administrator (design 3.3.4).
    ///
    /// The role may be taken away from an administrator, but the last administrator keeps its
    /// role: the request is refused with a 409 `last_administrator` (design 3.3.4).
    /// </summary>
    /// <param name="operator_">The caller.</param>
    /// <param name="userName">The name of the user.</param>
    /// <param name="request">The body of the request.</param>
    public UserOperationOutcome Update(UserOperator operator_, string userName,
        IReadOnlyDictionary<string, JsonElement> request)
    {
        var administrator = operator_.MayAdministerUsers();
        var self = IsSelf(operator_, userName);
        if (!administrator && !self)
        {
            // The refusal comes before the user is looked up, so that the existence of another
            // user is never leaked (design 3.3.3 and 3.6).
            return UserOperationOutcome.PermissionDenied(
                "Only an administrator may change another user.");
        }

        var account = _accounts.Find(userName);
        if (account is null)
        {
            return UserOperationOutcome.NotFound();
        }

        var displayName = Text(request, "display_name");
        var password = Text(request, "password");
        var role = Text(request, "role");
        var domainIds = TextList(request, "domain_ids");
        // The stage is a partial change: a request that does not name it at all leaves the stage
        // of the account alone, and a request that names it as null puts it back to the stage 1
        // (TOWER-11-DISCLOSURE-STAGES design 3.5).
        var stageNamed = request.ContainsKey("stage");
        var stage = stageNamed ? StageOf(request) : null;
        // The bio is a partial change: a request that does not name it leaves the bio of the
        // account alone (TOWER-M2 design 5.1 and 5.7).
        var bio = Text(request, "bio");

        if (!administrator)
        {
            // A user that changes itself touches its own display name and its own password only
            // (design 3.3.4).
            if (role is not null || domainIds is not null)
            {
                return UserOperationOutcome.PermissionDenied(
                    "Only an administrator may change the role or the domains of a user.");
            }
            if (stageNamed)
            {
                // The stage of an account is the business of the administrator: the stage says
                // how much the account may see, and a user may not raise its own stage
                // (TOWER-11-DISCLOSURE-STAGES design 3.5).
                return UserOperationOutcome.PermissionDenied(
                    "Only an administrator may change the stage of a user.");
            }
        }

        if (password is not null && !IsValidPassword(password))
        {
            return UserOperationOutcome.InvalidRequest(
                "invalid_request",
                "The password holds 8 to 128 characters.");
        }
        if (role is not null)
        {
            if (!FrontUser.IsKnownRole(role))
            {
                return UserOperationOutcome.InvalidRole();
            }
            if (role != account.Role
                && account.Role == FrontUser.RoleBoss
                && AdministratorCount() <= 1)
            {
                // The last administrator keeps its role (design 3.3.4).
                return UserOperationOutcome.LastAdministrator();
            }
        }
        if (stage is InvalidStage)
        {
            // The stage is one the tower does not know (TOWER-11-DISCLOSURE-STAGES design 3.5).
            return UserOperationOutcome.InvalidStage();
        }
        if (bio is not null && Length(bio) > BioMaximum)
        {
            // The bio is one of the fields of the profile (TOWER-M2 design 5.1): it holds at most
            // 500 characters, and a bio that is longer is refused with `invalid_request`.
            return UserOperationOutcome.InvalidRequest(
                "invalid_request",
                "The bio holds at most 500 characters.");
        }

        var newDisplayName = displayName is not null && displayName.Trim().Length != 0
            ? displayName
            : account.DisplayName;
        var newPasswordHash = password is not null
            ? LocalAccount.HashPassword(password)
            : account.PasswordHash;
        var newRole = role ?? account.Role;
        var newDomainIds = domainIds ?? account.DomainIds;
        // The stage is a partial change: a stage the request does not name is the stage the
        // account keeps, and a stage of null is the stage 1 (TOWER-11-DISCLOSURE-STAGES design
        // 3.5).
        var newStage = stageNamed ? stage : account.Stage;
        // The bio is a partial change: a bio the request does not name is the bio the account
        // keeps (TOWER-M2 design 5.1 and 5.7).
        var newBio = bio ?? account.Bio;

        _accounts.Save(new LocalAccount(
            account.UserId,
            account.UserName,
            newPasswordHash,
            newDisplayName,
            newRole,
            newDomainIds,
            newStage,
            newBio,
            account.IconId,
            account.Locale,
            account.CreatedAt));

        return UserOperationOutcome.Ok(SummaryOf(userName));
    }

    /// <summary>
    /// Deletes a user (design 3.3.5).
    ///
    /// Only an administrator deletes a user. A user never deletes itself, and the last
    /// administrator is never deleted: the request is refused with a 409 `last_administrator`
    /// (design 3.3.5).
    ///
    /// The deletion takes the sessions of the user away with it, and there is no way back: a
    /// user that is registered again is a different user (design 3.3.5 and 8.7).
    /// </summary>
    /// <param name="operator_">The caller.</param>
    /// <param name="userName">The name of the user.</param>
    public UserOperationOutcome Delete(UserOperator operator_, string userName)
    {
        if (!operator_.MayAdministerUsers())
        {
            return UserOperationOutcome.PermissionDenied(
                "Only an administrator may delete a user.");
        }

        var account = _accounts.Find(userName);
        if (account is null)
        {
            return UserOperationOutcome.NotFound();
        }

        if (IsSelf(operator_, userName))
        {
            return UserOperationOutcome.SelfDeleteForbidden();
        }
        if (account.Role == FrontUser.RoleBoss && AdministratorCount() <= 1)
        {
            // The last administrator is never deleted (design 3.3.5).
            return UserOperationOutcome.LastAdministrator();
        }

        _accounts.Delete(account.UserId);

        return UserOperationOutcome.DeletedUser(account.UserId);
    }

    /// <summary>
    /// Whether the caller is the user of that name.
    ///
    /// The identity of the user is compared, and not its name: the identity is `user:{name}`, and
    /// it is the one the session carries (design 3.3.3).
    /// </summary>
    /// <param name="operator_">The caller.</param>
    /// <param name="userName">The name of the user.</param>
    private static bool IsSelf(UserOperator operator_, string userName)
    {
        if (operator_.User is null)
        {
            return false;
        }
        return operator_.User.UserId == "user:" + userName;
    }

    /// <summary>
    /// The number of the administrators the tower holds.
    /// </summary>
    private int AdministratorCount()
    {
        var count = 0;
        foreach (var account in _accounts.All().Values)
        {
            if (account.Role == FrontUser.RoleBoss)
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// The summary of a user of the tower.
    ///
    /// The summary carries no hash of a password and no session (design 3.3.2).
    ///
    /// The number of the actors of the user is the real count of the actors the registry ledger
    /// holds for the user (TOWER-M2-4D, design 3.3.2 and 5.5). The count is zero until the
    /// actor profiles are wired (TOWER-M2-6D).
    /// </summary>
    /// <param name="userName">The name of the user.</param>
    private UserSummary SummaryOf(string userName)
    {
        var account = _accounts.Find(userName);
        if (account is null)
        {
            throw new InvalidOperationException("The tower holds no user of the name " + userName + ".");
        }
        return new UserSummary(
            account.UserId,
            account.UserName,
            account.DisplayName,
            account.Role,
            account.DomainIds,
            ActorCountOf(account.UserId),
            account.Stage,
            account.Bio);
    }

    /// <summary>
    /// The number of the actors the registry ledger holds for a user.
    ///
    /// The count is the number of the distinct identities of the actors of the namespace of the
    /// user across every repository of the registry: one identity in two ledgers is one actor.
    /// The count is zero when the actors are not wired or the user has no namespace.
    /// </summary>
    /// <param name="userId">The identity of the user.</param>
    private static int ActorCountOf(string userId)
    {
        // The actor profiles are not wired yet (TOWER-M2-6D): the count of the actors is zero.
        var namespace_ = ActorNamespace.OfUser(userId);
        if (namespace_.Length == 0)
        {
            return 0;
        }
        return 0;
    }

    /// <summary>
    /// Reads the stage of the request body (TOWER-11-DISCLOSURE-STAGES design 3.5).
    ///
    /// The member is optional: a request that does not name it leaves the stage of the account
    /// alone. A stage of null is the stage 1: it is a change and not an absence. A stage the tower
    /// does not know is the marker of the invalid stage, and the caller refuses the request with
    /// the reason code `invalid_stage`.
    /// </summary>
    /// <param name="body">The decoded request body.</param>
    /// <returns>The stage, null when the request names the stage 1 (or names it as null), and the
    /// marker of the invalid stage when the request names a stage the tower does not know.</returns>
    private static string? StageOf(IReadOnlyDictionary<string, JsonElement> body)
    {
        if (!body.TryGetValue("stage", out var declared)) return null;
        if (declared.ValueKind == JsonValueKind.Null)
        {
            // A stage of null is the stage 1: the account without a stage.
            return null;
        }
        if (declared.ValueKind != JsonValueKind.String) return InvalidStage;
        var value = declared.GetString() ?? string.Empty;
        value = value.Trim();
        if (value.Length == 0) return null;
        if (!FrontUser.IsKnownStage(value)) return InvalidStage;
        return value;
    }

    /// <summary>
    /// The marker of a stage the tower does not know.
    /// </summary>
    private const string InvalidStage = "\u0000invalid-stage";

    /// <summary>
    /// Whether a user name holds the grammar of a user name.
    ///
    /// The grammar is the one the design fixes (design 3.2.1 and 3.3.1): lowercase letters,
    /// digits, hyphens and underscores, 3 to 32 characters, and the plain id without the `user:`
    /// prefix.
    /// </summary>
    /// <param name="userName">The user name.</param>
    public static bool IsValidUserName(string userName)
    {
        var length = userName.Length;
        if (length < UserNameMinimum || length > UserNameMaximum) return false;
        return UserNameGrammar().IsMatch(userName);
    }

    /// <summary>
    /// Whether a password holds the length the design fixes.
    /// </summary>
    /// <param name="password">The password.</param>
    public static bool IsValidPassword(string password)
    {
        var length = password.Length;
        return length >= PasswordMinimum && length <= PasswordMaximum;
    }

    /// <summary>
    /// The instant of the tower, in the shape the account carries.
    /// </summary>
    private static string Now() =>
        DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// The number of the characters of a text.
    ///
    /// The count is the one of the characters and not the one of the code units: a text that
    /// holds a character outside the basic plane counts as one character, and not as two.
    /// </summary>
    /// <param name="text">The text.</param>
    private static int Length(string text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes()) count++;
        return count;
    }

    /// <summary>
    /// Reads a text member of the request body.
    ///
    /// A member that is present but is not a text is read as absent: the caller decides what an
    /// absent member means.
    /// </summary>
    /// <param name="body">The decoded request body.</param>
    /// <param name="name">The name of the member.</param>
    private static string? Text(IReadOnlyDictionary<string, JsonElement> body, string name)
    {
        if (!body.TryGetValue(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Reads a list of texts out of the request body.
    ///
    /// A member that is not there is null, so that the caller can tell an absent list from an
    /// empty one. A member that is present but is not a list of texts is read as an empty list:
    /// the domains of a user are a narrowing, and an unclear list is no narrowing.
    /// </summary>
    /// <param name="body">The decoded request body.</param>
    /// <param name="name">The name of the member.</param>
    /// <returns>The list of the domains, or null when the request does not name the member.</returns>
    private static IReadOnlyList<string>? TextList(IReadOnlyDictionary<string, JsonElement> body, string name)
    {
        if (!body.TryGetValue(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
        var values = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var text = item.GetString();
                if (text is not null) values.Add(text);
            }
        }
        return values;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex UserNameGrammar();
}
