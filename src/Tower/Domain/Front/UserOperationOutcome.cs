namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// The outcome of an operation on the users of the front (TOWER-M2 design 3.3).
/// The outcome is one of the answers of the design 3.6, and the reason codes are the ones the
/// design fixes:
/// - `ok` — the operation succeeded. The answer carries the summary of the user.
/// - `unauthorized` — there is no credential at all. The answer is a 401.
/// - `permission_denied` — the credential went through, but the caller is not allowed to do this.
///   The answer is a 403, and it is not a 401: the difference between the two is the difference
///   between an authentication and an authorization (design 3.3.1 and 3.6).
/// - `invalid_request` — the shape of the request is wrong. The reason tells which part of it
///   was wrong.
/// - `user_name_taken` — the user name is taken already. The answer is a 400.
/// - `invalid_role` — the role is one the tower does not know. The answer is a 400.
/// - `invalid_stage` — the stage is one the tower does not know. The answer is a 400
///   (TOWER-11-DISCLOSURE-STAGES design 3.5).
/// - `not_found` — the user is not in the tower. The answer is a 404.
/// - `last_administrator` — the operation would take the last administrator away. The answer is a
///   409.
/// - `self_delete_forbidden` — the administrator tried to delete itself. The answer is a 400.
/// </summary>
public sealed class UserOperationOutcome
{
    /// <summary>The outcome of an operation that succeeded.</summary>
    public const string OutcomeOk = "ok";

    /// <summary>The outcome of an operation whose request carried no credential at all.</summary>
    public const string OutcomeUnauthorized = "unauthorized";

    /// <summary>The outcome of an operation the caller is not allowed to do.</summary>
    public const string OutcomePermissionDenied = "permission_denied";

    /// <summary>The outcome of an operation whose request is malformed.</summary>
    public const string OutcomeInvalidRequest = "invalid_request";

    /// <summary>The outcome of an operation whose user name is taken already.</summary>
    public const string OutcomeUserNameTaken = "user_name_taken";

    /// <summary>The outcome of an operation whose role is unknown.</summary>
    public const string OutcomeInvalidRole = "invalid_role";

    /// <summary>The outcome of an operation whose stage is unknown.</summary>
    public const string OutcomeInvalidStage = "invalid_stage";

    /// <summary>The outcome of an operation whose user is not in the tower.</summary>
    public const string OutcomeNotFound = "not_found";

    /// <summary>The outcome of an operation that would take the last administrator away.</summary>
    public const string OutcomeLastAdministrator = "last_administrator";

    /// <summary>The outcome of an operation that tried to delete the administrator itself.</summary>
    public const string OutcomeSelfDeleteForbidden = "self_delete_forbidden";

    private UserOperationOutcome(string outcome, string reason = "", string detail = "",
        UserSummary? user = null, string deleted = "", IReadOnlyList<UserSummary>? users = null)
    {
        Outcome = outcome;
        Reason = reason;
        Detail = detail;
        User = user;
        Deleted = deleted;
        Users = users ?? Array.Empty<UserSummary>();
    }

    /// <summary>The outcome of the operation. It is one of the OUTCOME_* constants.</summary>
    public string Outcome { get; }

    /// <summary>The reason code of the refusal, or an empty string when the operation succeeded.</summary>
    public string Reason { get; }

    /// <summary>The message of the refusal, or an empty string.</summary>
    public string Detail { get; }

    /// <summary>
    /// The summary of the user the operation was about, or null when the operation was refused
    /// before the user was read.
    /// </summary>
    public UserSummary? User { get; }

    /// <summary>The identity of the user that was deleted, or an empty string.</summary>
    public string Deleted { get; }

    /// <summary>
    /// The summaries of the users the operation was about, or an empty list.
    /// </summary>
    public IReadOnlyList<UserSummary> Users { get; }

    /// <summary>
    /// The outcome of an operation that succeeded.
    /// </summary>
    /// <param name="user">The summary of the user.</param>
    public static UserOperationOutcome Ok(UserSummary user) =>
        new(OutcomeOk, "", "", user);

    /// <summary>
    /// The outcome of an operation that read a list of users.
    /// </summary>
    /// <param name="users">The summaries of the users.</param>
    public static UserOperationOutcome ListOf(IReadOnlyList<UserSummary> users) =>
        new(OutcomeOk, "", "", null, "", users);

    /// <summary>
    /// The outcome of an operation that deleted a user.
    /// </summary>
    /// <param name="userId">The identity of the user that was deleted.</param>
    public static UserOperationOutcome DeletedUser(string userId) =>
        new(OutcomeOk, "", "", null, userId);

    /// <summary>
    /// The outcome of an operation whose request carried no credential at all.
    /// </summary>
    public static UserOperationOutcome Unauthorized() =>
        new(OutcomeUnauthorized, "unauthorized", "The request carries no credential of a user.");

    /// <summary>
    /// The outcome of an operation the caller is not allowed to do.
    /// </summary>
    /// <param name="detail">The message of the refusal.</param>
    public static UserOperationOutcome PermissionDenied(string detail) =>
        new(OutcomePermissionDenied, "permission_denied", detail);

    /// <summary>
    /// The outcome of an operation whose request is malformed.
    /// </summary>
    /// <param name="reason">The reason code of the refusal.</param>
    /// <param name="detail">The message of the refusal.</param>
    public static UserOperationOutcome InvalidRequest(string reason, string detail) =>
        new(OutcomeInvalidRequest, reason, detail);

    /// <summary>
    /// The outcome of an operation whose user name is taken already.
    /// </summary>
    public static UserOperationOutcome UserNameTaken() =>
        new(OutcomeUserNameTaken, "user_name_taken", "The user name is taken already.");

    /// <summary>
    /// The outcome of an operation whose role is unknown.
    /// </summary>
    public static UserOperationOutcome InvalidRole() =>
        new(OutcomeInvalidRole, "invalid_role", "The role is not one the tower knows.");

    /// <summary>
    /// The outcome of an operation whose stage is unknown.
    /// </summary>
    public static UserOperationOutcome InvalidStage() =>
        new(OutcomeInvalidStage, "invalid_stage", "The stage is not one the tower knows.");

    /// <summary>
    /// The outcome of an operation whose user is not in the tower.
    /// </summary>
    public static UserOperationOutcome NotFound() =>
        new(OutcomeNotFound, "not_found", "The tower holds no user of that name.");

    /// <summary>
    /// The outcome of an operation that would take the last administrator away.
    /// </summary>
    public static UserOperationOutcome LastAdministrator() =>
        new(OutcomeLastAdministrator, "last_administrator", "The tower must hold an administrator.");

    /// <summary>
    /// The outcome of an operation that tried to delete the administrator itself.
    /// </summary>
    public static UserOperationOutcome SelfDeleteForbidden() =>
        new(OutcomeSelfDeleteForbidden, "self_delete_forbidden", "A user may not delete itself.");

    /// <summary>Whether the operation succeeded.</summary>
    public bool Succeeded() => Outcome == OutcomeOk;

    /// <summary>
    /// The HTTP status the outcome answers with.
    /// </summary>
    public int Status() => Outcome switch
    {
        OutcomeOk => 200,
        OutcomeUnauthorized => 401,
        OutcomePermissionDenied => 403,
        OutcomeNotFound => 404,
        OutcomeLastAdministrator => 409,
        _ => 400
    };
}
