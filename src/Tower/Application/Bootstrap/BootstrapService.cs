using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.Tower.Domain.Bootstrap;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Application.Bootstrap;

/// <summary>
/// The service of the bootstrap of a tower (TOWER-M2 design 2.2 and 3.2).
///
/// The service holds the rules of the initialization:
///
/// - the bootstrap credential works only while the tower holds no administrator (design 2.2),
/// - the credential dies the moment the first administrator is registered, and it never comes
///   back, not even when the administrator is deleted (design 2.2 and 2.5),
/// - the credential is stored nowhere: it lives in the configuration file and nowhere else
///   (design 8.2),
/// - the credential opens one door only: the registration of the first administrator
///   (design 2.2 and 3.5).
///
/// The service holds no rule of the HTTP: it answers in values, and the controller turns them
/// into responses.
/// </summary>
public sealed partial class BootstrapService
{
    /// <summary>The reason code of a user name that is taken already.</summary>
    public const string ReasonUserNameTaken = BootstrapRegistration.ReasonUserNameTaken;

    /// <summary>The least number of characters a password of an administrator holds.</summary>
    public const int PasswordMinimum = 8;

    /// <summary>The most number of characters a password of an administrator holds.</summary>
    public const int PasswordMaximum = 128;

    /// <summary>The least number of characters a user name of an administrator holds.</summary>
    public const int UserNameMinimum = 3;

    /// <summary>The most number of characters a user name of an administrator holds.</summary>
    public const int UserNameMaximum = 32;

    /// <summary>The number of seconds the session of the registered administrator stays valid.</summary>
    public const int SessionSeconds = 43200;

    private readonly IBootstrapStateStore _state;
    private readonly IBootstrapAccountStore _accounts;
    private readonly IClock _clock;

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="state">The store of the state of the bootstrap.</param>
    /// <param name="accounts">The store of the accounts of the front.</param>
    /// <param name="clock">The clock of the tower.</param>
    public BootstrapService(IBootstrapStateStore state, IBootstrapAccountStore accounts, IClock clock)
    {
        _state = state;
        _accounts = accounts;
        _clock = clock;
    }

    /// <summary>
    /// The status of the bootstrap of the tower.
    ///
    /// The status holds two facts and nothing else (design 3.2.2).
    ///
    /// <c>bootstrap_available</c> says whether the bootstrap credential may be used. That is the
    /// case when the configuration file exists, it is enabled and the tower holds no administrator
    /// (design 3.2.2 and 2.2). The credential is dead for good once an administrator was
    /// registered, so the answer is false from then on (design 2.5).
    ///
    /// <c>administrator_registered</c> says whether an administrator was registered already. It
    /// is the memory of the tower, and it stays true even when that administrator was deleted
    /// (design 2.5).
    /// </summary>
    /// <param name="config">The configuration of the bootstrap.</param>
    public BootstrapStatus Status(BootstrapConfig config)
    {
        var registered = AdministratorRegistered();
        var available = config.HoldsCredential() && !registered && !AdministratorExists();
        return new BootstrapStatus(available, registered);
    }

    /// <summary>
    /// Whether an administrator was registered already.
    ///
    /// The state of the tower decides it, and not the configuration file: an operator who writes
    /// <c>bootstrap_enabled = true</c> back into the file after the first registration does not
    /// bring the credential back (design 2.2 and 8.2).
    /// </summary>
    public bool AdministratorRegistered() => _state.State().AdministratorRegistered();

    /// <summary>
    /// Whether an administrator is in the tower right now.
    ///
    /// The tower holds the administrators in its accounts, and the administrator is the account
    /// whose role is <c>boss</c> (design 2.2). This is the state the answer of a 409 speaks
    /// about: the administrator is there, so the registration of another one is refused.
    /// </summary>
    public bool AdministratorExists() => _accounts.AdministratorExists();

    /// <summary>
    /// The state of the bootstrap of the tower.
    /// </summary>
    public BootstrapState State() => _state.State();

    /// <summary>
    /// Registers the first administrator of the tower.
    ///
    /// The order of the decisions is the rule of the design (design 3.2.1 and 8.2):
    ///
    /// 1. the administrator is looked for FIRST, and the answer is a 409 without any reading of
    ///    the credential. A request that found an administrator learns nothing about the
    ///    credential, so the fact that a credential was right never leaks.
    /// 2. the credential is compared in constant time. A missing user name still runs a
    ///    comparison, so that a probe cannot tell the two apart by its timing.
    /// 3. the shape of the request is checked, and the user name must not be taken.
    /// 4. the account is written, the session is opened and the state of the tower records the
    ///    registration.
    /// </summary>
    /// <param name="config">The configuration of the bootstrap.</param>
    /// <param name="request">The body of the request.</param>
    public BootstrapRegistration Register(BootstrapConfig config, IReadOnlyDictionary<string, JsonElement> request)
    {
        // The administrator is decided before the credential is read.
        if (AdministratorExists())
        {
            return BootstrapRegistration.AdministratorExists();
        }

        // The credential of the request is compared in constant time. A comparison runs even
        // when the request carries no user name, so that the timing of the answer does not tell
        // whether the user name was right.
        if (!CredentialMatches(config, request))
        {
            return BootstrapRegistration.Unavailable();
        }

        var userName = Text(request, "user_name");
        var password = Text(request, "password");
        var displayName = Text(request, "display_name");
        var domainIds = TextList(request, "domain_ids");

        if (userName is null || !IsValidUserName(userName))
        {
            return BootstrapRegistration.InvalidRequest(
                "invalid_request",
                "The user name holds 3 to 32 characters of lowercase letters, digits, hyphens and underscores.");
        }
        if (password is null || !IsValidPassword(password))
        {
            return BootstrapRegistration.InvalidRequest(
                "invalid_request",
                "The password holds 8 to 128 characters.");
        }
        if (displayName is not null && displayName.Trim().Length == 0)
        {
            displayName = null;
        }
        if (displayName is null)
        {
            displayName = userName;
        }

        if (_accounts.UserNameTaken(userName))
        {
            return BootstrapRegistration.InvalidRequest(
                ReasonUserNameTaken,
                "The user name is taken already.");
        }

        var userId = "user:" + userName;
        _accounts.SaveAdministrator(userId, userName, password, displayName, FrontUser.RoleBoss, domainIds);
        var sessionToken = _accounts.OpenSession(userId, _clock.Now(), SessionSeconds);

        // The tower remembers that an administrator was registered. The row is never deleted,
        // so the credential never comes back (design 2.5).
        _state.RecordRegistration(Now());

        return BootstrapRegistration.Registered(userId, userName, displayName, sessionToken, domainIds);
    }

    /// <summary>
    /// Whether the credential of the request is the bootstrap credential.
    ///
    /// The comparison is in constant time, and it runs even when the request carries no user
    /// name: a missing user name and a wrong password take the same time (design 2.2).
    ///
    /// The credential is dead when the configuration file is missing or turned off, and it is
    /// dead for good once an administrator was registered: the state of the tower remembers that
    /// an administrator was there, even after that administrator was deleted (design 2.2 and
    /// 2.5). There is no path that brings it back.
    /// </summary>
    /// <param name="config">The configuration of the bootstrap.</param>
    /// <param name="request">The body of the request.</param>
    private bool CredentialMatches(BootstrapConfig config, IReadOnlyDictionary<string, JsonElement> request)
    {
        if (!config.HoldsCredential())
        {
            // A tower without a usable configuration file holds no credential at all. The
            // default of the file is NOT a credential that works without the file (design 2.1).
            return false;
        }
        if (AdministratorRegistered())
        {
            // The credential died with the registration of the first administrator. It does not
            // come back, not even when the file is written again (design 2.2 and 2.5).
            return false;
        }

        var user = Text(request, "bootstrap_user");
        var password = Text(request, "bootstrap_password");

        var userMatches = FixedTimeEquals(config.User, user ?? string.Empty);
        var passwordMatches = FixedTimeEquals(config.Password, password ?? string.Empty);
        return userMatches && passwordMatches;
    }

    /// <summary>
    /// The comparison of two texts in constant time.
    /// The comparison runs even when one of the two is empty, so that the timing of the answer
    /// does not tell whether the member was there at all.
    /// </summary>
    /// <param name="expected">The text the tower holds.</param>
    /// <param name="observed">The text the request carries.</param>
    private static bool FixedTimeEquals(string expected, string observed)
    {
        var left = Encoding.UTF8.GetBytes(expected);
        var right = Encoding.UTF8.GetBytes(observed);
        // The comparison is over a buffer of the length of the longer one, so that the cost of the
        // comparison does not depend on the length of the observed text.
        var length = Math.Max(left.Length, right.Length);
        var paddedLeft = new byte[length];
        var paddedRight = new byte[length];
        left.CopyTo(paddedLeft, 0);
        right.CopyTo(paddedRight, 0);
        return CryptographicOperations.FixedTimeEquals(paddedLeft, paddedRight);
    }

    /// <summary>
    /// Whether a user name holds the grammar of a user name.
    ///
    /// The grammar is the one the design fixes (design 3.2.1): lowercase letters, digits, hyphens
    /// and underscores, 3 to 32 characters, and the plain id without the <c>user:</c> prefix.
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
    /// The instant of the tower, in the shape the state table holds.
    /// </summary>
    private string Now() =>
        _clock.Now().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads a text member of the request body.
    ///
    /// A member that is present but is not a text is read as absent: the caller decides what an
    /// absent member means.
    /// </summary>
    /// <param name="body">The body of the request.</param>
    /// <param name="name">The name of the member.</param>
    private static string? Text(IReadOnlyDictionary<string, JsonElement> body, string name)
    {
        if (!body.TryGetValue(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Reads a list of texts out of the request body.
    ///
    /// A member that is present but is not a list of texts is read as an empty list: the domains
    /// of an administrator are a narrowing, and an unclear list is no narrowing.
    /// </summary>
    /// <param name="body">The body of the request.</param>
    /// <param name="name">The name of the member.</param>
    private static IReadOnlyList<string> TextList(IReadOnlyDictionary<string, JsonElement> body, string name)
    {
        if (!body.TryGetValue(name, out var value)) return Array.Empty<string>();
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
