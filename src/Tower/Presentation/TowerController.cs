using System.Text.Json;
using MeOwVERsE.Tower.Application.Auth;
using MeOwVERsE.Tower.Application.Bootstrap;
using MeOwVERsE.Tower.Application.Dequeue;
using MeOwVERsE.Tower.Application.Front;
using MeOwVERsE.Tower.Application.Leases;
using MeOwVERsE.Tower.Application.Pull;
using MeOwVERsE.Tower.Application.Push;
using MeOwVERsE.Tower.Application.Queue;
using MeOwVERsE.Tower.Domain.Bootstrap;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Time;
using MeOwVERsE.Tower.Domain.Visibility;

namespace MeOwVERsE.Tower.Presentation;

/// <summary>
/// The HTTP API of the tower (spec 3).
/// The controller is the entry point of the presentation layer. It reads the request, calls the
/// application layer and writes the answer. It holds no rule of its own: every decision belongs
/// to the application layer or to the domain.
/// </summary>
public sealed class TowerController
{
    /// <summary>The protocol version the tower speaks.</summary>
    public const string ProtocolVersion = "v1";

    /// <summary>The operation that registers the first administrator of the tower.</summary>
    public const string BootstrapRegister = "bootstrap/register";

    /// <summary>The operation that answers whether the tower may still be initialized.</summary>
    public const string BootstrapStatus = "bootstrap/status";

    /// <summary>The operation that registers a user of the front.</summary>
    public const string Users = "users";

    private readonly IRepositoryRegistry _repositories;
    private readonly AuthenticationService _authentication;
    private readonly PullService _pull;
    private readonly PushService _push;
    private readonly QueueService _queue;
    private readonly DequeueService _dequeue;
    private readonly LeaseExtendService _leaseExtend;
    private readonly IClock _clock;
    private readonly BootstrapService? _bootstrap;
    private readonly IBootstrapConfigProvider? _bootstrapConfig;
    private readonly UserRegistrationService? _users;
    private readonly FrontAuthenticationService? _frontAuthentication;

    /// <summary>
    /// Creates the controller.
    /// </summary>
    public TowerController(IRepositoryRegistry repositories, AuthenticationService authentication,
        PullService pull, PushService push, QueueService queue, DequeueService dequeue,
        LeaseExtendService leaseExtend, IClock clock,
        BootstrapService? bootstrap = null, IBootstrapConfigProvider? bootstrapConfig = null,
        UserRegistrationService? users = null, FrontAuthenticationService? frontAuthentication = null)
    {
        _repositories = repositories;
        _authentication = authentication;
        _pull = pull;
        _push = push;
        _queue = queue;
        _dequeue = dequeue;
        _leaseExtend = leaseExtend;
        _clock = clock;
        _bootstrap = bootstrap;
        _bootstrapConfig = bootstrapConfig;
        _users = users;
        _frontAuthentication = frontAuthentication;
    }

    /// <summary>
    /// Answers a request.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="path">The path of the request.</param>
    /// <param name="query">The query parameters of the request.</param>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    /// <param name="body">The raw body of the request.</param>
    public TowerResponse Handle(string method, string path, IReadOnlyDictionary<string, string> query,
        string? bearer, string body)
    {
        var route = Route.Parse(path);
        if (route is null)
        {
            return WithVersion(TowerResponse.Error(404, "not_found",
                "The path does not address the tower API."));
        }

        if (route.Version != ProtocolVersion)
        {
            return WithVersion(TowerResponse.Error(400, "invalid_request",
                $"The protocol version {route.Version} is not supported."));
        }

        return WithVersion(Dispatch(route, method, query, bearer, body));
    }

    /// <summary>
    /// Calls the operation the route names.
    /// </summary>
    private TowerResponse Dispatch(Route route, string method, IReadOnlyDictionary<string, string> query,
        string? bearer, string body)
    {
        // The operations of the bootstrap are pre-authenticated (design 3.1). The credential of
        // the bootstrap is not a credential of the machine plane: it opens the registration of the
        // first administrator and nothing else, so the actor authentication does not apply to it.
        // The service of the bootstrap decides on its own whether the credential may be used, and
        // it decides that before it reads the credential (design 8.2).
        if (route.Operation == BootstrapRegister || route.Operation == BootstrapStatus)
        {
            return HandleBootstrap(route, method, body);
        }

        // The operations on the users open with the two credential planes of the design 8.3: the
        // session of a human user and the token of an actor. They are tried in turn, and the one
        // that went through is recorded. The permission itself is always decided by the role
        // (design 3.3.1).
        //
        // The branch is BEFORE the authentication of the machine plane: the operations on the
        // users are not the operations of the machine plane, and the actor token is one of the
        // two credentials of the design 8.3.
        if (route.Operation == Users || route.Operation.StartsWith(Users + "/", StringComparison.Ordinal))
        {
            return HandleUsers(route, method, bearer, body);
        }

        Domain.Auth.AuthenticatedCaller caller;
        try
        {
            caller = _authentication.Authenticate(bearer);
        }
        catch (AuthenticationException failure)
        {
            return TowerResponse.Error(401, "unauthorized", failure.Message);
        }

        return route.Operation switch
        {
            "pull" => HandlePull(route, method, query, caller),
            "push" => HandlePush(route, method, body, caller),
            "queue" => HandleQueue(route, method, body, caller),
            "dequeue" => HandleDequeue(route, method, body, caller),
            "lease-extend" => HandleLeaseExtend(route, method, body, caller),
            "visibility" => HandleVisibility(route, method, query, caller),
            "test/expire-leases" => HandleExpireLeases(route),
            _ => TowerResponse.Error(404, "not_found", "The operation is not known.")
        };
    }

    /// <summary>
    /// The operations on the users of the front (TOWER-M2 design 3.3).
    ///
    /// The operations are four: the registration, the list, the detail and the change of a user.
    /// They share one shape: the credential of the request is resolved into a caller first, and
    /// the service of the users decides what the caller may do.
    ///
    /// The credential is resolved out of the two planes of the design 8.3: the session of a human
    /// user and the token of an actor. A request that carries no credential at all is refused
    /// with a 401, and a request that carries a credential that is not the one of an
    /// administrator is refused with a 403 `permission_denied`: the difference between the two is
    /// the difference between an authentication and an authorization (design 3.3.1 and 3.6).
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    /// <param name="body">The raw body of the request.</param>
    private TowerResponse HandleUsers(Route route, string method, string? bearer, string body)
    {
        if (_users is null)
        {
            return TowerResponse.Error(404, "not_found", "The operation is not known.");
        }

        var operator_ = OperatorOf(bearer);
        if (operator_ is null)
        {
            return TowerResponse.Error(401, "unauthorized",
                "The request carries no credential of a user.");
        }

        var segments = route.Operation.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var userName = segments.Length > 1 ? segments[1] : string.Empty;

        if (userName.Length == 0)
        {
            if (method == "GET")
            {
                return HandleUserList(operator_);
            }
            if (method == "POST")
            {
                return HandleUserRegister(method, body, operator_);
            }
            return TowerResponse.Error(405, "method_not_allowed", "The operation is not known.");
        }

        if (method == "GET")
        {
            return HandleUserDetail(operator_, userName);
        }
        if (method == "PATCH")
        {
            return HandleUserUpdate(method, body, operator_, userName);
        }
        if (method == "DELETE")
        {
            return HandleUserDelete(operator_, userName);
        }
        return TowerResponse.Error(405, "method_not_allowed", "The operation is not known.");
    }

    /// <summary>
    /// The caller of a request on the users (TOWER-M2 design 8.3).
    ///
    /// The two credential planes are tried in turn and the one that went through is recorded. A
    /// request that carries no credential at all, or one that carries a credential that neither
    /// plane knows, is refused with a 401.
    /// </summary>
    /// <param name="bearer">The value of the authorization header, without the scheme.</param>
    private UserOperator? OperatorOf(string? bearer)
    {
        if (bearer is null || bearer.Trim().Length == 0)
        {
            return null;
        }
        var credential = bearer.Trim();

        // The session of a human user comes first: it is the credential of the front, and the
        // role of the account decides the permission (design 8.3).
        if (_frontAuthentication is not null)
        {
            var user = _frontAuthentication.Authenticate(credential);
            if (user is not null)
            {
                return UserOperator.OfUser(user);
            }
        }

        // The token of an actor of the machine plane comes second. An actor token carries no
        // role, so only a boss actor may administer the users (design 8.3).
        Domain.Auth.AuthenticatedCaller caller;
        try
        {
            caller = _authentication.Authenticate(credential);
        }
        catch (AuthenticationException)
        {
            return null;
        }
        return UserOperator.OfActor(caller.ActorId);
    }

    /// <summary>
    /// The registration of a user of the front (TOWER-M2 design 3.3.1).
    ///
    /// The answer carries no session token: the user that was registered signs in on its own
    /// (design 3.3.1).
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    /// <param name="operator_">The caller of the request.</param>
    private TowerResponse HandleUserRegister(string method, string body, UserOperator operator_)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The registration is a POST request.");

        var members = Members(body);
        if (members is null)
        {
            return TowerResponse.Error(400, "invalid_request", "The registration carries a JSON object.");
        }

        var outcome = _users!.Register(operator_, members);
        if (outcome.Succeeded() && outcome.User is not null)
        {
            return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["status"] = "ok",
                ["user_id"] = outcome.User.UserId,
                ["user_name"] = outcome.User.UserName,
                ["role"] = outcome.User.Role,
                ["display_name"] = outcome.User.DisplayName
            });
        }
        return UserError(outcome);
    }

    /// <summary>
    /// The list of the users of the front (TOWER-M2 design 3.3.2).
    ///
    /// Only an administrator reads the list. The answer holds no hash of a password and no
    /// session (design 3.3.2).
    /// </summary>
    /// <param name="operator_">The caller of the request.</param>
    private TowerResponse HandleUserList(UserOperator operator_)
    {
        var outcome = _users!.List(operator_);
        if (!outcome.Succeeded())
        {
            return UserError(outcome);
        }
        var users = outcome.Users.Select(summary => summary.ToWire()).ToArray();
        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["status"] = "ok",
            ["users"] = users,
            ["count"] = users.Length
        });
    }

    /// <summary>
    /// The detail of one user of the front (TOWER-M2 design 3.3.3).
    /// </summary>
    /// <param name="operator_">The caller of the request.</param>
    /// <param name="userName">The name of the user.</param>
    private TowerResponse HandleUserDetail(UserOperator operator_, string userName)
    {
        var outcome = _users!.Detail(operator_, userName);
        if (outcome.Succeeded() && outcome.User is not null)
        {
            var wire = outcome.User.ToWire();
            wire["status"] = "ok";
            return TowerResponse.Ok(wire);
        }
        return UserError(outcome);
    }

    /// <summary>
    /// The change of a user of the front (TOWER-M2 design 3.3.4).
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    /// <param name="operator_">The caller of the request.</param>
    /// <param name="userName">The name of the user.</param>
    private TowerResponse HandleUserUpdate(string method, string body, UserOperator operator_, string userName)
    {
        if (method != "PATCH")
            return TowerResponse.Error(405, "method_not_allowed", "The change is a PATCH request.");

        var members = Members(body);
        if (members is null)
        {
            return TowerResponse.Error(400, "invalid_request", "The change carries a JSON object.");
        }
        var outcome = _users!.Update(operator_, userName, members);
        if (outcome.Succeeded() && outcome.User is not null)
        {
            var wire = outcome.User.ToWire();
            wire["status"] = "ok";
            return TowerResponse.Ok(wire);
        }
        return UserError(outcome);
    }

    /// <summary>
    /// The deletion of a user of the front (TOWER-M2 design 3.3.5).
    /// </summary>
    /// <param name="operator_">The caller of the request.</param>
    /// <param name="userName">The name of the user.</param>
    private TowerResponse HandleUserDelete(UserOperator operator_, string userName)
    {
        var outcome = _users!.Delete(operator_, userName);
        if (outcome.Succeeded())
        {
            return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["status"] = "ok",
                ["deleted"] = outcome.Deleted
            });
        }
        return UserError(outcome);
    }

    /// <summary>
    /// The error answer of an operation on the users (TOWER-M2 design 3.6).
    ///
    /// The envelope is the one of the conformance rule `tower-error-envelope-v1`: the body carries
    /// a code, a detail and the status "error".
    /// </summary>
    /// <param name="outcome">The outcome of the operation.</param>
    private static TowerResponse UserError(UserOperationOutcome outcome) =>
        TowerResponse.Error(outcome.Status(), outcome.Reason, outcome.Detail);

    /// <summary>
    /// The members of a JSON object body, or null when the body is not a JSON object.
    /// </summary>
    /// <param name="body">The raw body of the request.</param>
    private static Dictionary<string, JsonElement>? Members(string body)
    {
        var decoded = JsonBody(body);
        if (decoded.ValueKind != JsonValueKind.Object) return null;
        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var member in decoded.EnumerateObject())
        {
            members[member.Name] = member.Value.Clone();
        }
        return members;
    }

    /// <summary>
    /// The operations of the bootstrap of the tower (TOWER-M2 design 3.2).
    /// The tower that holds no service of the bootstrap answers the operations as unknown.
    /// </summary>
    /// <param name="route">The route the request carries.</param>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    private TowerResponse HandleBootstrap(Route route, string method, string body)
    {
        if (_bootstrap is null || _bootstrapConfig is null)
        {
            return TowerResponse.Error(404, "not_found", "The operation is not known.");
        }

        var config = _bootstrapConfig.Config();
        if (route.Operation == BootstrapStatus)
        {
            return HandleBootstrapStatus(method, config);
        }
        return HandleBootstrapRegister(method, body, config);
    }

    /// <summary>
    /// The registration of the first administrator of the tower (TOWER-M2 design 3.2.1).
    ///
    /// The credential of the bootstrap travels in the body of the request as two members, and not
    /// in an authorization header: the request is self contained, so that a curl call reproduces
    /// it exactly.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="body">The raw body of the request.</param>
    /// <param name="config">The configuration of the bootstrap.</param>
    private TowerResponse HandleBootstrapRegister(string method, string body, BootstrapConfig config)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The registration is a POST request.");

        var decoded = JsonBody(body);
        if (decoded.ValueKind != JsonValueKind.Object)
        {
            return TowerResponse.Error(400, "invalid_request", "The registration carries a JSON object.");
        }

        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var member in decoded.EnumerateObject())
        {
            members[member.Name] = member.Value.Clone();
        }

        var outcome = _bootstrap!.Register(config, members);

        if (outcome.Succeeded())
        {
            return TowerResponse.Ok(outcome.ToWire());
        }
        return outcome.Outcome switch
        {
            BootstrapRegistration.OutcomeAdministratorExists => TowerResponse.Error(409,
                outcome.Reason, outcome.Detail),
            BootstrapRegistration.OutcomeUnavailable => TowerResponse.Error(401,
                outcome.Reason, outcome.Detail),
            _ => TowerResponse.Error(400, outcome.Reason, outcome.Detail)
        };
    }

    /// <summary>
    /// The status of the bootstrap of the tower (TOWER-M2 design 3.2.2).
    ///
    /// The status needs no credential. It holds no password and no path of the configuration
    /// file: it says whether the tower may be initialized and whether an administrator was
    /// registered already.
    /// </summary>
    /// <param name="method">The HTTP method of the request.</param>
    /// <param name="config">The configuration of the bootstrap.</param>
    private TowerResponse HandleBootstrapStatus(string method, BootstrapConfig config)
    {
        if (method != "GET")
            return TowerResponse.Error(405, "method_not_allowed", "The status is a GET request.");

        var status = _bootstrap!.Status(config);
        return TowerResponse.Ok(status.ToWire());
    }

    /// <summary>
    /// The pull of the entries the caller may see (spec 3.2).
    /// </summary>
    private TowerResponse HandlePull(Route route, string method, IReadOnlyDictionary<string, string> query,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "GET")
            return TowerResponse.Error(405, "method_not_allowed", "The pull is a GET request.");

        var since = query.TryGetValue("since", out var declared) ? declared : "0";
        if (!long.TryParse(since, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var sinceValue) || sinceValue < 0)
        {
            return TowerResponse.Error(400, "invalid_request",
                "The since watermark must be a non negative integer.");
        }

        var repository = _repositories.Open(route.Repository);
        var result = _pull.Pull(repository, caller, (int)sinceValue);

        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["entries"] = result.Entries.Select(entry => entry.ToWire()).ToArray(),
            ["head_watermark"] = result.HeadWatermark
        });
    }

    /// <summary>
    /// The push of the entries of the request (spec 3.3).
    /// </summary>
    private TowerResponse HandlePush(Route route, string method, string body,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The push is a POST request.");

        var decoded = JsonBody(body);
        if (decoded.ValueKind != JsonValueKind.Object || !decoded.TryGetProperty("entries", out var declared)
            || declared.ValueKind != JsonValueKind.Array)
        {
            return TowerResponse.Error(400, "invalid_request", "The push carries a list of entries.");
        }

        var entries = new List<Entry>();
        foreach (var wire in declared.EnumerateArray())
        {
            if (wire.ValueKind != JsonValueKind.Object)
            {
                return TowerResponse.Error(400, "invalid_request",
                    "Every entry of a push must be a JSON object.");
            }
            entries.Add(Entry.FromWire(wire));
        }

        var repository = _repositories.Open(route.Repository);
        var results = _push.Push(repository, caller, entries);

        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["results"] = results.Select(result => result.ToWire()).ToArray(),
            ["head_watermark"] = repository.HeadWatermark()
        });
    }

    /// <summary>
    /// The queue of a work item (spec 3.4).
    /// </summary>
    private TowerResponse HandleQueue(Route route, string method, string body,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The queue is a POST request.");

        var decoded = JsonBody(body);

        QueueResult result;
        try
        {
            result = _queue.Queue(
                _repositories.Open(route.Repository),
                caller,
                Text(decoded, "entry_id"),
                Text(decoded, "ticket_id"),
                Text(decoded, "target_role"),
                Text(decoded, "target_actor_pool"),
                Text(decoded, "body"));
        }
        catch (InvalidQueueRequestException failure)
        {
            return TowerResponse.Error(400, "invalid_request", failure.Message);
        }

        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["results"] = result.Results.Select(item => item.ToWire()).ToArray(),
            ["head_watermark"] = result.HeadWatermark
        });
    }

    /// <summary>
    /// The dequeue of a work item (spec 3.5).
    /// </summary>
    private TowerResponse HandleDequeue(Route route, string method, string body,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The dequeue is a POST request.");

        var decoded = JsonBody(body);

        var result = _dequeue.Dequeue(
            _repositories.Open(route.Repository),
            caller,
            Text(decoded, "target_role"),
            Text(decoded, "target_actor_pool"));

        var lease = result.Lease;
        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["item"] = result.Item?.ToWire(),
            ["lease"] = lease is null ? null : new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["queue_item_id"] = lease.QueueItemId,
                ["claimed_by"] = lease.ClaimedBy,
                ["claim_epoch"] = lease.ClaimEpoch,
                ["expires_at"] = Timestamps.Format(lease.ExpiresAt),
                ["duration_seconds"] = Lease.DurationSeconds
            },
            ["claim"] = result.Claim?.ToWire(),
            ["head_watermark"] = result.HeadWatermark
        });
    }

    /// <summary>
    /// The extension of a lease (spec 3.5).
    /// The extension is a dedicated operation. It moves the deadline of the lease forward and
    /// keeps the claim epoch of the lease, so the reports of the holder keep the epoch they
    /// carried before the extension.
    /// </summary>
    private TowerResponse HandleLeaseExtend(Route route, string method, string body,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "POST")
            return TowerResponse.Error(405, "method_not_allowed", "The lease extension is a POST request.");

        var decoded = JsonBody(body);

        var queueItemId = Text(decoded, "queue_item_id");
        if (string.IsNullOrEmpty(queueItemId))
        {
            return TowerResponse.Error(400, "invalid_request",
                "The lease extension names the queue item it extends.");
        }
        var claimEpoch = Integer(decoded, "claim_epoch");

        LeaseExtensionResult result;
        try
        {
            result = _leaseExtend.Extend(
                _repositories.Open(route.Repository),
                caller,
                queueItemId,
                claimEpoch);
        }
        catch (LeaseExtensionRefusedException failure)
        {
            return TowerResponse.Error(409, failure.Reason, failure.Message);
        }

        var extension = result.Extension;
        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["lease"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["queue_item_id"] = extension.QueueItemId,
                ["claimed_by"] = extension.ClaimedBy,
                ["claim_epoch"] = extension.ClaimEpoch,
                ["expires_at"] = Timestamps.Format(extension.ExpiresAt),
                ["duration_seconds"] = Lease.DurationSeconds
            },
            ["previous_expires_at"] = Timestamps.Format(extension.PreviousExpiresAt),
            ["extended_seconds"] = extension.ExtendedSeconds(),
            ["head_watermark"] = result.HeadWatermark
        });
    }

    /// <summary>
    /// The evaluation of the visibility rules (spec 9.3).
    /// The probe carries the rules it must be evaluated against and the subject of the
    /// evaluation. It lets a client ask the tower how it evaluates a rule set without writing
    /// the rules into the ledger first.
    /// </summary>
    private TowerResponse HandleVisibility(Route route, string method, IReadOnlyDictionary<string, string> query,
        Domain.Auth.AuthenticatedCaller caller)
    {
        if (method != "GET")
            return TowerResponse.Error(405, "method_not_allowed", "The visibility probe is a GET request.");

        var repository = _repositories.Open(route.Repository);
        var tree = repository.DomainTree();

        var rules = new List<VisibilityRule>(repository.VisibilityRules());
        var rawRules = query.TryGetValue("rules", out var declaredRules) ? declaredRules : string.Empty;
        if (rawRules != string.Empty)
        {
            var decodedRules = JsonBody(rawRules);
            if (decodedRules.ValueKind == JsonValueKind.Array)
            {
                foreach (var rule in decodedRules.EnumerateArray())
                {
                    if (rule.ValueKind != JsonValueKind.Object) continue;
                    if (!rule.TryGetProperty("subject", out var subject)
                        || subject.ValueKind != JsonValueKind.Object) continue;
                    if (!rule.TryGetProperty("value", out var value)
                        || value.ValueKind != JsonValueKind.String) continue;
                    var type = subject.TryGetProperty("type", out var declaredType)
                        && declaredType.ValueKind == JsonValueKind.String
                        ? declaredType.GetString() ?? string.Empty
                        : string.Empty;
                    var ruleSubjectValue = subject.TryGetProperty("value", out var declaredSubjectValue)
                        && declaredSubjectValue.ValueKind == JsonValueKind.String
                        ? declaredSubjectValue.GetString() ?? string.Empty
                        : string.Empty;
                    rules.Add(new VisibilityRule(new VisibilitySubject(type, ruleSubjectValue),
                        value.GetString() ?? string.Empty));
                }
            }
        }

        var subjectType = "domain";
        var subjectValue = string.Empty;
        string? domainId = null;
        string? label = null;
        string? milestone = null;

        var rawSubject = query.TryGetValue("subject", out var declaredSubject) ? declaredSubject : string.Empty;
        if (rawSubject != string.Empty)
        {
            var decodedSubject = JsonBody(rawSubject);
            if (decodedSubject.ValueKind == JsonValueKind.Object)
            {
                subjectType = Text(decodedSubject, "type") ?? "domain";
                subjectValue = Text(decodedSubject, "value") ?? string.Empty;
                domainId = Text(decodedSubject, "domain_id");
                label = Text(decodedSubject, "label");
                milestone = Text(decodedSubject, "milestone");
            }
        }
        else
        {
            subjectType = query.TryGetValue("subject_type", out var declaredSubjectType)
                ? declaredSubjectType
                : "domain";
            subjectValue = query.TryGetValue("value", out var declaredValue) ? declaredValue : string.Empty;
        }

        var evaluator = new VisibilityEvaluator(subjectType, subjectValue, domainId, label, milestone);
        var outcome = evaluator.Evaluate(rules, tree);

        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["value"] = outcome.Value,
            ["visible"] = outcome.Visible
        });
    }

    /// <summary>
    /// The test hook that expires the leases of a repository.
    /// The tower clock decides the expiry of a lease (spec 4.3). The hook lets a test move the
    /// clock forward instead of waiting for the real time to pass.
    /// </summary>
    private TowerResponse HandleExpireLeases(Route route)
    {
        var repository = _repositories.Open(route.Repository);
        var expired = repository.ExpireLeases(_clock.Now());
        return TowerResponse.Ok(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["expired"] = expired > 0,
            ["repository"] = route.RepositoryFullName()
        });
    }

    /// <summary>
    /// Adds the protocol version header to the response.
    /// </summary>
    private static TowerResponse WithVersion(TowerResponse response) => response.WithHeader(
        Route.VersionHeader, ProtocolVersion);

    /// <summary>
    /// The decoded JSON body. A body that is empty or is not a JSON object decodes into the
    /// undefined value, which carries no member.
    /// </summary>
    private static JsonElement JsonBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return default;
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    /// <summary>
    /// Reads a text member of the request body.
    /// </summary>
    private static string? Text(JsonElement body, string name)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        if (!body.TryGetProperty(name, out var declared)) return null;
        return declared.ValueKind == JsonValueKind.String ? declared.GetString() : null;
    }

    /// <summary>
    /// Reads an integer member of the request body.
    /// A member that is present but is not an integer is read as absent: the caller decides what
    /// an absent member means, and the shape of the request is checked there.
    /// </summary>
    private static int? Integer(JsonElement body, string name)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        if (!body.TryGetProperty(name, out var declared)) return null;
        if (declared.ValueKind != JsonValueKind.Number) return null;
        return declared.TryGetInt32(out var value) ? value : null;
    }
}

/// <summary>
/// One HTTP response the tower sends.
/// The envelope of the error responses is fixed: the body carries a code, a detail and the
/// status "error". The code is snake case.
/// </summary>
public sealed class TowerResponse
{
    /// <summary>
    /// Creates the response.
    /// </summary>
    /// <param name="status">The HTTP status code.</param>
    /// <param name="body">The body of the response.</param>
    /// <param name="headers">The headers of the response.</param>
    /// <param name="cookies">The values of the Set-Cookie headers of the response. A response may
    /// set more than one cookie, and the header is written once per value.</param>
    public TowerResponse(int status, object body, IReadOnlyDictionary<string, string>? headers = null,
        IReadOnlyList<string>? cookies = null)
    {
        Status = status;
        Body = body;
        Headers = headers ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Cookies = cookies ?? Array.Empty<string>();
    }

    /// <summary>The HTTP status code.</summary>
    public int Status { get; }

    /// <summary>The body of the response.</summary>
    public object Body { get; }

    /// <summary>The headers of the response.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>
    /// The values of the Set-Cookie headers of the response. The header is written once per value.
    /// </summary>
    public IReadOnlyList<string> Cookies { get; }

    /// <summary>
    /// The response of a request that answered with bytes of its own.
    ///
    /// The body of the answer is not a document and not a JSON object, but the bytes of a static
    /// asset. The bytes travel under the member `binary`, and the host writes them as they are.
    /// </summary>
    /// <param name="status">The HTTP status code.</param>
    /// <param name="content">The bytes of the answer.</param>
    /// <param name="headers">The headers of the response.</param>
    public static TowerResponse Binary(int status, byte[] content,
        IReadOnlyDictionary<string, string>? headers = null) =>
        new(status, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["binary"] = content
        }, headers);

    /// <summary>
    /// The response of a request that succeeded.
    /// </summary>
    public static TowerResponse Ok(Dictionary<string, object?> body) =>
        new(200, body);

    /// <summary>
    /// The response that sends the browser somewhere else.
    ///
    /// The body is empty, because the address of the answer is in the Location header.
    /// </summary>
    /// <param name="location">The address the browser is sent to.</param>
    /// <param name="headers">The headers of the response.</param>
    /// <param name="cookies">The values of the Set-Cookie headers of the response.</param>
    public static TowerResponse Redirect(string location, IReadOnlyDictionary<string, string>? headers = null,
        IReadOnlyList<string>? cookies = null)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (headers is not null)
        {
            foreach (var header in headers) merged[header.Key] = header.Value;
        }
        merged["Location"] = location;
        return new TowerResponse(302, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["html"] = string.Empty
        }, merged, cookies);
    }

    /// <summary>
    /// The response of a request the tower refused.
    /// </summary>
    /// <param name="status">The HTTP status code.</param>
    /// <param name="code">The machine readable reason code.</param>
    /// <param name="detail">The human readable detail.</param>
    public static TowerResponse Error(int status, string code, string detail) => new(status,
        new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["detail"] = detail,
            ["status"] = "error"
        });

    /// <summary>
    /// Adds a header to the response.
    /// </summary>
    public TowerResponse WithHeader(string name, string value)
    {
        var headers = new Dictionary<string, string>(Headers, StringComparer.Ordinal)
        {
            [name] = value
        };
        return new TowerResponse(Status, Body, headers, Cookies);
    }

    /// <summary>
    /// Adds the cookies of the answer to the response.
    /// </summary>
    /// <param name="cookies">The values of the Set-Cookie headers of the response.</param>
    public TowerResponse WithCookies(IReadOnlyList<string> cookies)
    {
        if (cookies.Count == 0) return this;
        var merged = new List<string>(Cookies);
        merged.AddRange(cookies);
        return new TowerResponse(Status, Body, Headers, merged);
    }
}
