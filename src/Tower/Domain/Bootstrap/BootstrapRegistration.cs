using MeOwVERsE.Tower.Domain.Front;

namespace MeOwVERsE.Tower.Domain.Bootstrap;

/// <summary>
/// The outcome of a registration of the first administrator (TOWER-M2 design 3.2.1).
///
/// The outcome is one of four answers, and the reason codes of the three refusals are the ones
/// the design fixes:
///
/// - <c>registered</c> — the administrator was registered. The answer carries the session token
///   that was opened for it.
/// - <c>administrator_exists</c> — an administrator was registered already. The answer is a 409,
///   and it is decided BEFORE the credential is read, so that a successful credential is never
///   leaked (design 3.2.1 and 8.2).
/// - <c>bootstrap_unavailable</c> — the credential does not match, or the file is missing, or the
///   file is turned off. The answer is a 401, and it does not tell which of the three it was.
/// - <c>invalid_request</c> — the shape of the request is wrong. The reason tells which part of the
///   shape it was.
/// </summary>
public sealed class BootstrapRegistration
{
    /// <summary>The reason code of a registration that succeeded.</summary>
    public const string OutcomeRegistered = "registered";

    /// <summary>The reason code of a registration that found an administrator in the tower already.</summary>
    public const string OutcomeAdministratorExists = "administrator_exists";

    /// <summary>The reason code of a registration whose bootstrap credential may not be used.</summary>
    public const string OutcomeUnavailable = "bootstrap_unavailable";

    /// <summary>The reason code of a registration whose request is malformed.</summary>
    public const string OutcomeInvalidRequest = "invalid_request";

    /// <summary>The reason code of a registration whose user name is taken already.</summary>
    public const string ReasonUserNameTaken = "user_name_taken";

    /// <summary>
    /// Creates an outcome.
    /// </summary>
    /// <param name="outcome">One of the Outcome* constants.</param>
    /// <param name="reason">The reason code of the refusal, or an empty string when the
    /// registration succeeded.</param>
    /// <param name="detail">The message of the refusal, or an empty string.</param>
    /// <param name="userId">The identity of the administrator that was registered.</param>
    /// <param name="userName">The user name of the administrator that was registered.</param>
    /// <param name="displayName">The display name of the administrator that was registered.</param>
    /// <param name="sessionToken">The token of the session that was opened for the administrator.</param>
    /// <param name="domainIds">The domains the administrator is responsible for.</param>
    public BootstrapRegistration(string outcome, string reason = "", string detail = "",
        string userId = "", string userName = "", string displayName = "", string sessionToken = "",
        IReadOnlyList<string>? domainIds = null)
    {
        Outcome = outcome;
        Reason = reason;
        Detail = detail;
        UserId = userId;
        UserName = userName;
        DisplayName = displayName;
        SessionToken = sessionToken;
        DomainIds = domainIds ?? Array.Empty<string>();
    }

    /// <summary>The outcome of the registration.</summary>
    public string Outcome { get; }

    /// <summary>The reason code of the refusal, or an empty string when the registration succeeded.</summary>
    public string Reason { get; }

    /// <summary>The message of the refusal, or an empty string.</summary>
    public string Detail { get; }

    /// <summary>The identity of the administrator that was registered.</summary>
    public string UserId { get; }

    /// <summary>The user name of the administrator that was registered.</summary>
    public string UserName { get; }

    /// <summary>The display name of the administrator that was registered.</summary>
    public string DisplayName { get; }

    /// <summary>The token of the session that was opened for the administrator.</summary>
    public string SessionToken { get; }

    /// <summary>The domains the administrator is responsible for.</summary>
    public IReadOnlyList<string> DomainIds { get; }

    /// <summary>
    /// The outcome of a registration that succeeded.
    /// </summary>
    /// <param name="userId">The identity of the administrator.</param>
    /// <param name="userName">The user name of the administrator.</param>
    /// <param name="displayName">The display name of the administrator.</param>
    /// <param name="sessionToken">The token of the session that was opened for it.</param>
    /// <param name="domainIds">The domains the administrator is responsible for.</param>
    public static BootstrapRegistration Registered(string userId, string userName, string displayName,
        string sessionToken, IReadOnlyList<string>? domainIds = null) =>
        new(OutcomeRegistered, string.Empty, string.Empty, userId, userName, displayName, sessionToken,
            domainIds);

    /// <summary>
    /// The outcome of a registration that found an administrator in the tower already.
    /// </summary>
    public static BootstrapRegistration AdministratorExists() =>
        new(OutcomeAdministratorExists, OutcomeAdministratorExists,
            "The tower holds an administrator already.");

    /// <summary>
    /// The outcome of a registration whose bootstrap credential may not be used.
    ///
    /// The detail never tells whether the file is missing, turned off or mismatched.
    /// </summary>
    public static BootstrapRegistration Unavailable() =>
        new(OutcomeUnavailable, OutcomeUnavailable, "The bootstrap credential is not available.");

    /// <summary>
    /// The outcome of a registration whose request is malformed.
    /// </summary>
    /// <param name="reason">The reason code of the refusal.</param>
    /// <param name="detail">The message of the refusal.</param>
    public static BootstrapRegistration InvalidRequest(string reason, string detail) =>
        new(OutcomeInvalidRequest, reason, detail);

    /// <summary>Whether the registration succeeded.</summary>
    public bool Succeeded() => Outcome == OutcomeRegistered;

    /// <summary>The wire form of a registration that succeeded.</summary>
    public Dictionary<string, object?> ToWire() => new(StringComparer.Ordinal)
    {
        ["status"] = "ok",
        ["user_id"] = UserId,
        ["user_name"] = UserName,
        ["role"] = FrontUser.RoleBoss,
        ["display_name"] = DisplayName,
        ["session_token"] = SessionToken,
        ["bootstrap_consumed"] = true
    };
}
