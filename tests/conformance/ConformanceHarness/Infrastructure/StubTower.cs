using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeOwVERsE.Conformance.Domain;

namespace MeOwVERsE.Conformance.Infrastructure;

/// <summary>
/// A reference tower that answers the conformance probes from the fixture semantics.
/// It exists to prove the harness itself: a correct implementation must pass, and a deliberately
/// broken one must be caught. It is not an implementation of the tower.
/// </summary>
public sealed class StubTower : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _prefix;
    private readonly Dictionary<string, Ledger> _ledgers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _scopes = new(StringComparer.Ordinal);

    public StubTower(int port, IReadOnlyDictionary<string, string>? scopeTokens = null, string? defect = null)
    {
        _prefix = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(_prefix);
        _defect = defect;
        if (scopeTokens is not null)
            foreach (var pair in scopeTokens) _scopes[pair.Value] = pair.Key;
    }

    /// <summary>
    /// The defect the reference tower introduces. It exists to prove that the harness detects a
    /// wrong implementation: every defect must turn a passing case into a failing one.
    /// </summary>
    private readonly string? _defect;

    public string Prefix => _prefix;

    /// <summary>The ledger of one repository. Each repository is an independent ledger.</summary>
    private sealed class Ledger
    {
        public List<StubEntry> Entries { get; } = [];
        public Dictionary<string, string> TicketDomains { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> TicketVersions { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> TicketEpochs { get; } = new(StringComparer.Ordinal);
        public List<(string Type, string Value, string Result)> VisibilityRules { get; } = [];
        public Dictionary<string, string> DomainStates { get; } = new(StringComparer.Ordinal);
        /// <summary>The nodes of the domain tree: domain id, parent domain id, slug and name.</summary>
        public List<StubDomain> Domains { get; } = [];
        public long Watermark { get; set; }
        public long ClaimEpoch { get; set; }
        public DateTimeOffset Clock { get; set; } = new(2026, 12, 14, 3, 0, 0, TimeSpan.Zero);
    }

    /// <summary>A node of the domain tree of the reference tower.</summary>
    private sealed record StubDomain(string DomainId, string? ParentDomainId, string Slug, string DisplayName, string Authority);

    private Ledger LedgerFor(string repository) =>
        _ledgers.TryGetValue(repository, out var ledger) ? ledger : _ledgers[repository] = new Ledger();

    public void Start() => _listener.Start();

    public void Stop()
    {
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
    }

    public void Dispose() => Stop();

    /// <summary>Serves requests until the listener is closed.</summary>
    public void Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = _listener.GetContext(); }
            catch (HttpListenerException) { return; }
            catch (ObjectDisposedException) { return; }
            Handle(context);
        }
    }

    /// <summary>Serves requests on a background thread.</summary>
    public Thread ServeInBackground()
    {
        var thread = new Thread(Serve) { IsBackground = true };
        thread.Start();
        return thread;
    }

    private void Handle(HttpListenerContext context)
    {
        var response = context.Response;
        response.Headers.Add("x-tower-protocol-version", "v1");
        try
        {
            var path = context.Request.Url?.AbsolutePath ?? "/";
            var token = context.Request.Headers["Authorization"]?.Replace("Bearer ", "") ?? "";
            var scope = _scopes.TryGetValue(token, out var named) ? named : "full";
            var repository = RepositoryOf(path);
            var ledger = LedgerFor(repository);

            if (string.IsNullOrEmpty(token) || token == "invalid-token")
            {
                Write(response, 401, new JsonObject
                {
                    ["code"] = "unauthorized",
                    ["detail"] = "The actor token is missing, expired or revoked.",
                    ["status"] = "error"
                });
                return;
            }

            if (path.EndsWith("/pull", StringComparison.Ordinal)) { HandlePull(context, scope, ledger); return; }
            if (path.EndsWith("/push", StringComparison.Ordinal)) { HandlePush(context, scope, ledger, repository); return; }
            if (path.EndsWith("/queue", StringComparison.Ordinal)) { HandleQueue(context, scope, ledger); return; }
            if (path.EndsWith("/dequeue", StringComparison.Ordinal)) { HandleDequeue(context, scope, ledger); return; }
            if (path.EndsWith("/lease-extend", StringComparison.Ordinal)) { HandleLeaseExtend(context, scope, ledger); return; }
            if (path.Contains("/visibility", StringComparison.Ordinal)) { HandleVisibility(context, scope, ledger); return; }
            if (path.EndsWith("/test/expire-leases", StringComparison.Ordinal))
            {
                ExpireLeases(repository);
                Write(response, 200, new JsonObject { ["expired"] = true, ["repository"] = repository });
                return;
            }
            if (path.Contains("/api/", StringComparison.Ordinal))
            {
                Write(response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }

            // Everything else below the repository is the front (spec 9.2).
            HandleFront(context, scope, ledger, repository, path);
        }
        catch (Exception exception)
        {
            var payload = new JsonObject { ["code"] = "internal_error", ["detail"] = exception.Message, ["status"] = "error" };
            if (Environment.GetEnvironmentVariable("TOWER_CONFORMANCE_DEBUG") == "1")
                payload["stack"] = exception.ToString();
            Write(response, 500, payload);
        }
    }

    private void HandlePull(HttpListenerContext context, string scope, Ledger ledger)
    {
        var query = context.Request.Url?.Query.TrimStart('?') ?? "";
        var sinceText = query.Split('&')
            .Select(part => part.Split('=', 2))
            .Where(part => part[0] == "since")
            .Select(part => part.Length > 1 ? part[1] : "")
            .FirstOrDefault() ?? "0";
        if (!long.TryParse(sinceText, out var since) || since < 0)
        {
            Write(context.Response, 400, new JsonObject
            {
                ["code"] = "invalid_request",
                ["detail"] = "since must be a non negative integer.",
                ["status"] = "error"
            });
            return;
        }
        var entries = new JsonArray();
        foreach (var entry in ledger.Entries)
        {
            if (entry.Watermark <= since) continue;
            if (!IsVisible(ledger, entry, scope)) continue;
            entries.Add(ToWire(entry));
        }
        Write(context.Response, 200, new JsonObject
        {
            ["entries"] = entries,
            ["head_watermark"] = ledger.Watermark
        });
    }

    private void HandlePush(HttpListenerContext context, string scope, Ledger ledger, string repository)
    {
        var body = ReadBody(context.Request);
        if (body?["entries"] is not JsonArray entries)
        {
            Write(context.Response, 400, new JsonObject { ["code"] = "invalid_request", ["status"] = "error" });
            return;
        }
        var results = new JsonArray();
        foreach (var node in entries)
        {
            if (node is not JsonObject entry) continue;
            var id = entry["id"]?.GetValue<string>() ?? "";
            var kind = entry["kind"]?.GetValue<string>() ?? "";
            var declared = entry["sha256"]?.GetValue<string>() ?? "";
            var payload = entry["payload"];
            var actual = CanonicalDigest(payload);

            // The shape of the entry itself. An entry without an id, without a kind, with a kind
            // the tower does not know or without a sha256 cannot be recorded, so it is refused
            // before it is looked up (spec 2.1 and 2.2).
            var malformation = MalformationOf(id, kind, declared, payload);
            if (malformation is not null)
            {
                results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "invalid_entry", ["detail"] = malformation, ["sha256"] = declared });
                continue;
            }

            var existing = ledger.Entries.FirstOrDefault(candidate => candidate.Id == id);
            if (existing is not null)
            {
                if (!string.Equals(existing.Sha256, declared, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "id_conflict", ["detail"] = "An entry with the same id already exists with a different sha256.", ["sha256"] = declared });
                    continue;
                }
                if (_defect == "idempotency") break;
                results.Add(new JsonObject { ["id"] = id, ["status"] = "duplicate", ["sha256"] = declared, ["watermark"] = existing.Watermark });
                continue;
            }

            if (_defect != "hash" && !string.Equals(actual, declared, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "hash_mismatch", ["detail"] = "The declared sha256 does not match the canonical form of the payload.", ["sha256"] = declared });
                continue;
            }

            var ticketId = entry["ticket_id"]?.GetValue<string>();
            var domain = DomainOf(ledger, kind, payload, ticketId);
            if (_defect != "scope" && domain is not null && !IsInScopeDomain(domain, scope))
            {
                results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "out_of_scope", ["detail"] = "The domain of the entry is outside the writing scope of the issuing node.", ["sha256"] = declared });
                continue;
            }

            var authority = AuthorityOf(domain);
            if (_defect != "authority" && authority is not null &&
                !string.Equals(authority, "cscp.mewmew", StringComparison.Ordinal) &&
                !string.Equals(authority, $"{repository}.mewmew", StringComparison.Ordinal) &&
                kind is not "domain")
            {
                // The domain entry registers the node in the tree. Everything else belongs to the
                // repository that is the authority for the domain.
                results.Add(new JsonObject
                {
                    ["id"] = id,
                    ["status"] = "rejected",
                    ["reason"] = "not_authoritative",
                    ["detail"] = "This repository is not the authority for the domain of the entry.",
                    ["authority_repository"] = authority,
                    ["sha256"] = declared
                });
                continue;
            }

            // The content idempotency: an entry of the same kind, the same identity key and the
            // same content hash is not recorded a second time. The check comes after the scope
            // check and the authority check, so that the tower does not tell an issuer that an
            // entry of this content exists when the issuer may not know of it (spec 3.3).
            if (_defect != "content" && IdentityKeyOf(kind, payload, ticketId) is { } identityKey)
            {
                var same = ledger.Entries.FirstOrDefault(candidate =>
                    candidate.Kind == kind &&
                    string.Equals(candidate.Sha256, declared, StringComparison.OrdinalIgnoreCase) &&
                    IdentityKeyOf(candidate.Kind, candidate.Payload, candidate.TicketId) == identityKey);
                if (same is not null)
                {
                    results.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["status"] = "duplicate",
                        ["sha256"] = declared,
                        ["watermark"] = same.Watermark,
                        ["duplicate_of"] = same.Id
                    });
                    continue;
                }
            }

            // A frozen domain rejects new work. The registration of the tree and of the tickets
            // that already exist is kept, so the tree stays readable.
            if (domain is not null && IsFrozen(ledger, domain) && kind is not ("domain" or "ticket"))
            {
                results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "domain_frozen", ["detail"] = "The domain is frozen for a transfer.", ["sha256"] = declared });
                continue;
            }

            // A boundary offer for a domain whose authority is another repository names that
            // repository so that the client resends the entry there.
            if (kind == "boundary" && payload is JsonObject boundary)
            {
                var target = boundary["target_domain_id"]?.GetValue<string>();
                var targetAuthority = AuthorityOf(target);
                if (targetAuthority is not null && targetAuthority != repository + ".mewmew")
                {
                    results.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["status"] = "rejected",
                        ["reason"] = "mounted_elsewhere",
                        ["detail"] = "The target domain is mounted in another repository. Send the entry there.",
                        ["authority_repository"] = targetAuthority,
                        ["sha256"] = declared
                    });
                    continue;
                }
            }

            if (kind is "domain" or "milestone" && payload is JsonObject map)
            {
                var slug = map["slug"]?.GetValue<string>() ?? "";
                var parent = map["parent_domain_id"]?.GetValue<string>() ?? "";
                if (!string.IsNullOrEmpty(slug) && !SlugGrammar.IsMatch(slug))
                {
                    results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "name_conflict", ["detail"] = $"The slug {slug} does not match the slug grammar.", ["sha256"] = declared });
                    continue;
                }
                if (_defect != "name" && !string.IsNullOrEmpty(slug) &&
                    NameConflicts(ledger, parent, slug, kind, domain))
                {
                    results.Add(new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "name_conflict", ["detail"] = $"The slug {slug} is already used under the same node.", ["sha256"] = declared });
                    continue;
                }
            }

            // Only the boss and the top audit may set the visibility (spec 4.2 and 9.3). The
            // refusal is per entry, like every other refusal of the push.
            if (kind == "visibility-rule" && !MaySetVisibility(ActorOf(context)))
            {
                results.Add(new JsonObject
                {
                    ["id"] = id,
                    ["status"] = "rejected",
                    ["reason"] = "permission_denied",
                    ["detail"] = "Only the boss and the top audit may set the visibility.",
                    ["sha256"] = declared
                });
                continue;
            }

            // The domain of a ticket is remembered so the entries that belong to it inherit it.
            if (kind == "ticket" && ticketId is not null && domain is not null)
                ledger.TicketDomains[ticketId] = domain;

            // The domain entry records the state of the domain. A domain that is frozen rejects
            // the work that arrives after the freeze.
            if (kind == "domain" && payload is JsonObject domainPayload &&
                domainPayload["domain_id"] is { } domainIdValue &&
                domainPayload["state"] is { } stateValue)
                ledger.DomainStates[domainIdValue.GetValue<string>()] = stateValue.GetValue<string>();

            // The domain entry registers the node in the tree, so that the front can walk it.
            if (kind == "domain" && payload is JsonObject treePayload &&
                treePayload["domain_id"] is { } treeDomainId)
            {
                var treeNode = new StubDomain(
                    treeDomainId.GetValue<string>(),
                    treePayload["parent_domain_id"]?.GetValue<string>(),
                    treePayload["slug"]?.GetValue<string>() ?? "",
                    treePayload["display_name"]?.GetValue<string>() ?? "",
                    treePayload["authority_repository"]?.GetValue<string>() ?? "");
                var known = ledger.Domains.FindIndex(candidate => candidate.DomainId == treeNode.DomainId);
                if (known >= 0) ledger.Domains[known] = treeNode;
                else ledger.Domains.Add(treeNode);
            }

            if (kind == "visibility-rule" && payload is JsonObject rule)
            {
                ledger.VisibilityRules.Add((
                    rule["subject"]?["type"]?.GetValue<string>() ?? "",
                    rule["subject"]?["value"]?.GetValue<string>() ?? "",
                    rule["value"]?.GetValue<string>() ?? "private"));
            }

            // A state transition carries the version the client believes to be current. The tower
            // refuses the entry when that belief does not hold, and it never retries and never
            // overwrites on its own (spec 3.6). A transition that carries no expected version at
            // all is refused as well, because the client cannot have seen the current state.
            var advancesVersion = false;
            if (IsStateTransition(kind))
            {
                var expected = payload is JsonObject transition && transition["expected_version"] is { } value
                    ? value.GetValue<long>() : (long?)null;
                if (expected is null)
                {
                    results.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["status"] = "rejected",
                        ["reason"] = "missing_expected_version",
                        ["detail"] = "A state transition entry carries the version the client believes to be current.",
                        ["sha256"] = declared
                    });
                    continue;
                }
                if (ticketId is null)
                {
                    results.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["status"] = "rejected",
                        ["reason"] = "invalid_entry",
                        ["detail"] = "A state transition entry belongs to a ticket.",
                        ["sha256"] = declared
                    });
                    continue;
                }
                var current = ledger.TicketVersions.TryGetValue(ticketId, out var version) ? version : 1;
                if (_defect != "version" && current != expected)
                {
                    results.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["status"] = "rejected",
                        ["reason"] = "version_mismatch",
                        ["detail"] = "The expected version does not match the current version of the ticket.",
                        ["expected_version"] = expected,
                        ["current_version"] = current,
                        ["sha256"] = declared
                    });
                    continue;
                }
                advancesVersion = true;
            }

            // A report that carries a claim epoch older than the current epoch of the queue item
            // is fenced out.
            if (kind == "report" && payload is JsonObject report && ticketId is not null)
            {
                if (report["claim_epoch"] is { } epochValue)
                {
                    var reportEpoch = epochValue.GetValue<long>();
                    var current = ledger.TicketEpochs.TryGetValue(ticketId, out var known) ? known : 0;
                    if (reportEpoch < current)
                    {
                        results.Add(new JsonObject
                        {
                            ["id"] = id,
                            ["status"] = "rejected",
                            ["reason"] = "stale_claim_epoch",
                            ["detail"] = $"The claim epoch {reportEpoch} is older than the current epoch {current} of the queue item.",
                            ["sha256"] = declared
                        });
                        continue;
                    }
                }
            }

            var watermark = ++ledger.Watermark;
            var record = new StubEntry(id, kind, domain, declared, watermark,
                entry["ticket_id"]?.GetValue<string>(), entry["actor_id"]?.GetValue<string>(),
                entry["created_at"]?.GetValue<string>(), payload);
            ledger.Entries.Add(record);
            // The tower is the authority of the state transition (spec 4.1), so the version of the
            // ticket moves when the tower records the transition. The move happens after every
            // check has passed, so a refused entry leaves the version where it was.
            if (advancesVersion && ticketId is not null)
            {
                var current = ledger.TicketVersions.TryGetValue(ticketId, out var version) ? version : 1;
                ledger.TicketVersions[ticketId] = current + 1;
            }
            results.Add(new JsonObject { ["id"] = id, ["status"] = "accepted", ["sha256"] = declared, ["watermark"] = watermark });
        }
        Write(context.Response, 200, new JsonObject { ["results"] = results, ["head_watermark"] = ledger.Watermark });
    }

    private void HandleQueue(HttpListenerContext context, string scope, Ledger ledger)
    {
        var body = ReadBody(context.Request);
        var role = body?["target_role"]?.GetValue<string>();
        var pool = body?["target_actor_pool"]?.GetValue<string>();
        if ((role is null) == (pool is null))
        {
            Write(context.Response, 400, new JsonObject
            {
                ["code"] = "invalid_request",
                ["detail"] = "Exactly one of target_role or target_actor_pool is required.",
                ["status"] = "error"
            });
            return;
        }
        var id = body?["entry_id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("D");
        var existing = ledger.Entries.FirstOrDefault(entry => entry.Id == id);
        if (existing is not null)
        {
            Write(context.Response, 200, new JsonObject
            {
                ["head_watermark"] = ledger.Watermark,
                ["results"] = new JsonArray
                {
                    new JsonObject { ["id"] = id, ["status"] = "duplicate", ["sha256"] = existing.Sha256, ["watermark"] = existing.Watermark }
                }
            });
            return;
        }
        var payload = new JsonObject();
        if (role is not null) payload["target_role"] = role; else payload["target_actor_pool"] = pool;
        var digest = CanonicalDigest(payload);
        var watermark = ++ledger.Watermark;
        var ticketId = body?["ticket_id"]?.GetValue<string>();
        var domain = ticketId is not null && ledger.TicketDomains.TryGetValue(ticketId, out var ticketDomain)
            ? ticketDomain : RootDomain;
        if (domain is not null && !IsInScopeDomain(domain, scope))
        {
            Write(context.Response, 200, new JsonObject
            {
                ["head_watermark"] = ledger.Watermark,
                ["results"] = new JsonArray
                {
                    new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "out_of_scope", ["detail"] = "The domain of the entry is outside the writing scope of the issuing node." }
                }
            });
            return;
        }
        if (domain is not null && FrozenDomains.Contains(domain))
        {
            Write(context.Response, 200, new JsonObject
            {
                ["head_watermark"] = ledger.Watermark,
                ["results"] = new JsonArray
                {
                    new JsonObject { ["id"] = id, ["status"] = "rejected", ["reason"] = "domain_frozen", ["detail"] = "The domain is frozen for a transfer." }
                }
            });
            return;
        }
        var record = new StubEntry(id, "queue-item", domain, digest, watermark,
            ticketId, "actor:operator:kk", "2026-12-14T02:00:00.000Z", payload);
        ledger.Entries.Add(record);
        Write(context.Response, 200, new JsonObject
        {
            ["head_watermark"] = watermark,
            ["results"] = new JsonArray
            {
                new JsonObject { ["id"] = id, ["status"] = "accepted", ["sha256"] = digest, ["watermark"] = watermark }
            }
        });
    }

    private void HandleDequeue(HttpListenerContext context, string scope, Ledger ledger)
    {
        var actor = ActorOf(context);
        var body = ReadBody(context.Request);
        var role = body?["target_role"]?.GetValue<string>();
        var pool = body?["target_actor_pool"]?.GetValue<string>();

        // A lease that has expired returns to the queue automatically.
        ReclaimExpired(ledger);
        // A repeated dequeue by the actor that holds the lease returns the same lease. The lease
        // is only the answer when it carries the destination the request asks for: the
        // destination is part of the request, so the answer has to answer the request.
        var held = _defect == "lease" ? null : ledger.Entries.FirstOrDefault(entry =>
            entry.Kind == "queue-item" && entry.Claim is not null && entry.ClaimActor == actor &&
            IsVisible(ledger, entry, scope) && MatchesDestination(entry, role, pool));
        if (held is not null)
        {
            Write(context.Response, 200, new JsonObject
            {
                ["claim"] = ToWire(held.Claim!),
                ["head_watermark"] = ledger.Watermark,
                ["item"] = ToWire(held),
                ["lease"] = LeaseOf(held)
            });
            return;
        }
        var candidate = ledger.Entries
            .Where(entry => entry.Kind == "queue-item" && entry.Claim is null &&
                IsVisible(ledger, entry, scope) && MatchesDestination(entry, role, pool))
            .OrderBy(entry => entry.Watermark)
            .FirstOrDefault();
        if (candidate is null)
        {
            Write(context.Response, 200, new JsonObject
            {
                ["claim"] = null, ["head_watermark"] = ledger.Watermark, ["item"] = null, ["lease"] = null
            });
            return;
        }
        var epoch = _defect == "epoch" ? ledger.ClaimEpoch : ++ledger.ClaimEpoch;
        var payload = new JsonObject { ["claim_epoch"] = epoch, ["queue_item_id"] = candidate.Id };
        var digest = CanonicalDigest(payload);
        var watermark = ++ledger.Watermark;
        var claim = new StubEntry(Guid.NewGuid().ToString("D"), "claim", candidate.Domain, digest, watermark,
            candidate.TicketId, actor, "2026-12-14T03:00:00.000Z", payload) { ClaimEpoch = epoch };
        ledger.Entries.Add(claim);
        candidate.Claim = claim;
        candidate.ClaimActor = actor;
        if (candidate.TicketId is not null) ledger.TicketEpochs[candidate.TicketId] = epoch;
        candidate.LeaseExpiresAt = ledger.Clock.AddSeconds(LeaseSeconds);
        Write(context.Response, 200, new JsonObject
        {
            ["claim"] = ToWire(claim),
            ["head_watermark"] = watermark,
            ["item"] = ToWire(candidate),
            ["lease"] = LeaseOf(candidate)
        });
    }

    /// <summary>
    /// Whether the queue item carries the destination the request asks for.
    ///
    /// The destination of a queue item is its address: a role or an actor pool (spec 3.4). The
    /// request may name one of them, and the item must carry the same one.
    /// </summary>
    private bool MatchesDestination(StubEntry entry, string? role, string? pool)
    {
        // The defect "addressing" drops the filter, so that the suite can prove that it detects a
        // tower that hands out a work item of another destination.
        if (_defect == "addressing") return true;
        if (role is not null)
            return entry.Payload is JsonObject payload && payload["target_role"]?.GetValue<string>() == role;
        if (pool is not null)
            return entry.Payload is JsonObject payload && payload["target_actor_pool"]?.GetValue<string>() == pool;
        return true;
    }

    /// <summary>
    /// The extension of a lease (spec 3.5).
    ///
    /// The extension moves the deadline of the lease forward and keeps the claim epoch of the
    /// lease. It is fenced by the epoch: a holder that lost the item to a later claim may not
    /// extend the lease it no longer holds.
    /// </summary>
    private void HandleLeaseExtend(HttpListenerContext context, string scope, Ledger ledger)
    {
        var actor = ActorOf(context);
        var body = ReadBody(context.Request);
        var queueItemId = body?["queue_item_id"]?.GetValue<string>();
        if (string.IsNullOrEmpty(queueItemId))
        {
            Write(context.Response, 400, new JsonObject
            {
                ["code"] = "invalid_request",
                ["detail"] = "The lease extension names the queue item it extends.",
                ["status"] = "error"
            });
            return;
        }

        ReclaimExpired(ledger);
        var item = ledger.Entries.FirstOrDefault(entry =>
            entry.Kind == "queue-item" && entry.Id == queueItemId && entry.Claim is not null);
        if (item is null)
        {
            Write(context.Response, 409, new JsonObject
            {
                ["code"] = "lease_not_found",
                ["detail"] = "The queue item holds no lease that is still valid.",
                ["status"] = "error"
            });
            return;
        }
        if (item.ClaimActor != actor)
        {
            Write(context.Response, 409, new JsonObject
            {
                ["code"] = "lease_not_held",
                ["detail"] = "The lease of the queue item is held by another actor.",
                ["status"] = "error"
            });
            return;
        }
        if (body?["claim_epoch"] is not { } epochValue)
        {
            Write(context.Response, 409, new JsonObject
            {
                ["code"] = "lease_epoch_required",
                ["detail"] = "A lease extension carries the claim epoch the client believes to be current.",
                ["status"] = "error"
            });
            return;
        }
        if (epochValue.GetValue<long>() != item.Claim!.ClaimEpoch)
        {
            Write(context.Response, 409, new JsonObject
            {
                ["code"] = "stale_claim_epoch",
                ["detail"] = "The claim epoch is not the epoch of the lease of the queue item.",
                ["status"] = "error"
            });
            return;
        }

        // The extension moves the deadline forward: the new deadline is the later of the deadline
        // the lease has and the deadline that the tower clock would give a fresh claim, plus the
        // duration of a lease. The deadline therefore moves forward by at least the duration of a
        // lease, and it never moves backward.
        var previous = item.LeaseExpiresAt!.Value;
        var from = previous > ledger.Clock ? previous : ledger.Clock;
        item.LeaseExpiresAt = _defect == "extend"
            ? ledger.Clock.AddSeconds(LeaseSeconds)
            : from.AddSeconds(LeaseSeconds);
        Write(context.Response, 200, new JsonObject
        {
            ["extended_seconds"] = (long)(item.LeaseExpiresAt.Value - previous).TotalSeconds,
            ["head_watermark"] = ledger.Watermark,
            ["lease"] = LeaseOf(item),
            ["previous_expires_at"] = previous.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
        });
    }

    /// <summary>
    /// The reason the entry itself is malformed, or null when the entry is well formed.
    /// The entry carries an id, a kind the tower knows, a sha256 and a payload that is a JSON
    /// object (spec 2.1 and 2.2).
    /// </summary>
    private static string? MalformationOf(string id, string kind, string sha256, JsonNode? payload)
    {
        if (string.IsNullOrWhiteSpace(id)) return "The entry carries no id.";
        if (string.IsNullOrWhiteSpace(kind)) return "The entry carries no kind.";
        if (!KnownKinds.Contains(kind)) return $"The kind {kind} is not one the tower knows.";
        if (string.IsNullOrWhiteSpace(sha256)) return "The entry carries no sha256.";
        if (payload is not JsonObject) return "The payload of the entry must be a JSON object.";
        return null;
    }

    /// <summary>
    /// The identity key of an entry: the key of the object the entry speaks of.
    ///
    /// The key is defined per kind (spec 2.3): a milestone is the pair of its domain id and its
    /// slug, a ticket is its ticket id and a domain is the domain id of its payload. A kind
    /// without a key has no key at all, so every entry of it is a new entry.
    /// </summary>
    private static string? IdentityKeyOf(string kind, JsonNode? payload, string? ticketId)
    {
        switch (kind)
        {
            case "milestone":
                {
                    if (payload is not JsonObject map) return null;
                    var domainId = map["domain_id"]?.GetValue<string>() ?? "";
                    var slug = map["slug"]?.GetValue<string>() ?? "";
                    if (domainId.Length == 0 || slug.Length == 0) return null;
                    return domainId + "\0" + slug;
                }
            case "ticket":
                return string.IsNullOrEmpty(ticketId) ? null : "ticket\0" + ticketId;
            case "domain":
                {
                    if (payload is not JsonObject map) return null;
                    var domainId = map["domain_id"]?.GetValue<string>() ?? "";
                    return domainId.Length == 0 ? null : "domain\0" + domainId;
                }
            default:
                return null;
        }
    }

    /// <summary>Whether the kind carries a state transition (spec 3.6 and 4.1).</summary>
    private static bool IsStateTransition(string kind) => kind == "verdict";

    /// <summary>The kinds the tower knows (spec 2.2 and domain design 2.1 and 7.1).</summary>
    private static readonly HashSet<string> KnownKinds = new(StringComparer.Ordinal)
    {
        "domain", "milestone", "ticket", "instruction", "queue-item", "claim", "report",
        "claim-evidence", "verdict", "event", "node", "boundary", "mount",
        "transfer-request", "transfer-approval", "visibility-rule"
    };

    /// <summary>Returns the leases that have expired to the queue.</summary>
    private static void ReclaimExpired(Ledger ledger)
    {
        foreach (var entry in ledger.Entries.Where(entry => entry.Kind == "queue-item" && entry.Claim is not null))
        {
            if (entry.LeaseExpiresAt is not { } expiry || expiry > ledger.Clock) continue;
            entry.Claim = null;
            entry.ClaimActor = null;
            entry.LeaseExpiresAt = null;
        }
    }

    private JsonObject LeaseOf(StubEntry entry) => new()
    {
        ["claim_epoch"] = entry.Claim?.ClaimEpoch ?? 0,
        ["claimed_by"] = entry.ClaimActor ?? "",
        ["duration_seconds"] = LeaseSeconds,
        ["expires_at"] = entry.LeaseExpiresAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "",
        ["queue_item_id"] = entry.Id
    };

    /// <summary>The actor the request is made with. The token names the actor in the reference tower.</summary>
    private static string ActorOf(HttpListenerContext context)
    {
        var token = context.Request.Headers["Authorization"]?.Replace("Bearer ", "") ?? "";
        return token switch
        {
            "token-emulator" => "actor:worker:mc",
            "token-sound" => "actor:worker:cue",
            "token-external" => "actor:worker:tetra",
            "token-boss" => "actor:boss",
            "token-auditor" => "actor:auditor:top",
            _ => "actor:worker:mc"
        };
    }

    /// <summary>
    /// Whether the actor may set the visibility (spec 4.2 and 9.3).
    ///
    /// The actor identity of the tower has the form actor:{role}:{name}, so the role is the
    /// second part of it.
    /// </summary>
    private static bool MaySetVisibility(string actorId)
    {
        if (!actorId.StartsWith("actor:", StringComparison.Ordinal)) return false;
        var role = actorId["actor:".Length..].Split(':', 2)[0];
        return role is "boss" or "top-auditor" or "top_auditor";
    }

    /// <summary>Expires the leases of a repository. It is the test hook the lease expiry case needs.</summary>
    internal void ExpireLeases(string repository)
    {
        var ledger = LedgerFor(repository);
        // The hook stands in for the passage of the time: it expires every lease the repository
        // holds, as if the clock had moved forward far enough for all of them to have expired. A
        // lease that has been extended reaches further into the future, and the hook has to be
        // able to expire that one as well.
        foreach (var entry in ledger.Entries.Where(entry => entry.Kind == "queue-item" && entry.Claim is not null))
        {
            entry.Claim = null;
            entry.ClaimActor = null;
            entry.LeaseExpiresAt = null;
        }
    }

    /// <summary>
    /// Answers a request that addresses the front of a repository (spec 9.2).
    ///
    /// The front of the reference tower answers the same shape of the view as the tower under
    /// test: the repository top, a domain or a milestone, cut by the visibility rules when the
    /// request carries no credential of the human front.
    /// </summary>
    private void HandleFront(HttpListenerContext context, string scope, Ledger ledger, string repository, string path)
    {
        var segments = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return;
        var name = segments[0];
        if (!name.EndsWith(".mewmew", StringComparison.Ordinal)) return;
        var repositoryName = name[..^".mewmew".Length];
        var below = segments.Skip(1).ToArray();

        // The resolution of the path: the tree is walked greedily and a milestone resolves as the
        // last segment only (domain design 3.2).
        var target = ResolveTarget(ledger, repositoryName, below);
        if (target is null)
        {
            Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
            return;
        }

        // The credential of the human front decides whether the answer is the public projection
        // or the full view. The reference tower knows one session token per stage.
        var token = context.Request.Headers["Authorization"]?.Replace("Bearer ", "") ?? "";
        var viewer = ViewerOf(token);

        // The level of the target: the level of the domain or the milestone it addresses, and the
        // most open level among the members for the top of the repository.
        var targetLevel = TargetLevel(ledger, target, viewer);

        // A ticket below `summary_open` has no page: a path that addresses it directly answers a
        // 404.
        if (target.Kind == "ticket" && target.TicketId is not null)
        {
            var entry = ledger.Entries.FirstOrDefault(candidate =>
                candidate.Kind == "ticket" && candidate.TicketId == target.TicketId);
            if (entry is null)
            {
                Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }
            // A ticket whose milestone is deleted has no page either: the tower does not tell
            // that it exists (spec 9.1).
            if (IsTicketDeleted(ledger, target.TicketId))
            {
                Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }
            var ticketDomain = entry.Payload?["domain_id"]?.GetValue<string>()
                ?? (ledger.TicketDomains.TryGetValue(target.TicketId, out var known) ? known : null);
            var labels = LabelsOf(ledger, target.TicketId);
            var milestone = MilestoneOf(ledger, target.TicketId);
            var raw = RawLevel(ledger, ticketDomain, target.TicketId, labels, milestone);
            var effective = EffectiveLevel(raw, viewer.Authenticated, StageOf(viewer));
            if (!ShowsLists(effective))
            {
                Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }
        }

        // A milestone that is deleted has no page either: a node that is not published is
        // answered with a 404 and not with a 403, because the front must not tell that the node
        // exists (spec 9.1).
        if (target.Kind == "milestone" && target.DomainId is not null && target.Milestone is not null &&
            IsMilestoneDeleted(ledger, target.DomainId, target.Milestone))
        {
            Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
            return;
        }

        // A milestone below `summary_open` has no page: the page of a milestone carries the list
        // of its tickets and its note, and the viewers whose cap is below the lists reach neither.
        // The front must not tell that the milestone exists.
        if (target.Kind == "milestone")
        {
            var milestoneRaw = RawLevel(ledger, target.DomainId, null, null, target.Milestone);
            var milestoneLevel = EffectiveLevel(milestoneRaw, viewer.Authenticated, StageOf(viewer));
            if (!ShowsLists(milestoneLevel))
            {
                Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }
        }

        // `private` is the cut of the visibility: the node does not appear at all, and no stage
        // exceeds it. The administrators are outside the stages and see the whole repository, so
        // the private node answers them the full view.
        //
        // The rule applies to the targets a path addressed with a sigil (a milestone and a
        // ticket). The bare route of a domain keeps the behaviour the conformance suite locks: the
        // view of a domain that is not published answers with the published part of the subtree
        // below it.
        if (!viewer.Administrator && target.Kind is "milestone" or "ticket")
        {
            var privateRaw = target.Kind switch
            {
                "milestone" => RawLevel(ledger, target.DomainId, null, null, target.Milestone),
                "ticket" => RawLevel(ledger, target.DomainId, target.TicketId,
                    LabelsOf(ledger, target.TicketId!), MilestoneOf(ledger, target.TicketId!)),
                _ => "full_open"
            };
            if (privateRaw == "private")
            {
                Write(context.Response, 404, new JsonObject { ["code"] = "not_found", ["status"] = "error" });
                return;
            }
        }

        var projection = new JsonObject
        {
            ["repository"] = repositoryName,
            ["target"] = new JsonObject
            {
                ["kind"] = target.Kind,
                ["path"] = target.Path,
                ["domain_id"] = target.DomainId,
                ["domain_path"] = target.DomainPath,
                ["milestone"] = target.Milestone,
                ["level"] = targetLevel
            },
            ["complete"] = false,
            ["domains"] = new JsonArray(),
            ["milestones"] = new JsonArray(),
            ["items"] = new JsonArray()
        };

        if (target.Kind == "ticket" && target.TicketId is not null)
        {
            projection["target"]!["ticket_id"] = target.TicketId;
            projection["target"]!["ticket_number"] = target.TicketNumber;
        }

        var domains = (JsonArray)projection["domains"]!;
        var milestones = (JsonArray)projection["milestones"]!;
        var items = (JsonArray)projection["items"]!;

        var withheld = false;

        // The vitals name no node: the tree of the domains carries the names of the domains, so it
        // is empty for the viewers whose cap shows no name (the anonymous viewer and the stage 1
        // and 2 alike).
        foreach (var node in ledger.Domains)
        {
            if (!IsBelowTarget(ledger, node, target)) continue;
            var raw = RawLevel(ledger, node.DomainId, null, null, null);
            var level = EffectiveLevel(raw, viewer.Authenticated, StageOf(viewer));
            if (IsWithheld(raw, level, viewer.Authenticated)) withheld = true;
            if (level == "private") continue;
            if (!ShowsNames(level)) continue;
            var wire = new JsonObject
            {
                ["domain_id"] = node.DomainId,
                ["slug"] = node.Slug,
                ["display_name"] = node.DisplayName,
                ["path"] = PathOf(ledger, node),
                ["state"] = ledger.DomainStates.TryGetValue(node.DomainId, out var state) ? state : "active",
                ["level"] = level
            };
            if (node.ParentDomainId is not null) wire["parent_domain_id"] = node.ParentDomainId;
            if (ledger.DomainStates.TryGetValue(node.DomainId, out var nodeState) && nodeState == "mounted")
                wire["mount_repository"] = node.Authority;
            domains.Add(wire);
        }

        foreach (var identity in MilestoneIdentities(ledger))
        {
            var domainId = identity.DomainId ?? "";
            var slug = identity.Slug ?? "";
            if (slug.Length == 0) continue;
            // A milestone that is deleted has no card: the deletion hides the object itself, not
            // only its content (spec 9.1).
            if (identity.BoolOf("deleted")) continue;
            var node = ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == domainId);
            if (node is null || !IsBelowTarget(ledger, node, target)) continue;
            if (target.Kind == "milestone" && (slug != target.Milestone || domainId != target.DomainId)) continue;
            var raw = RawLevel(ledger, domainId, null, null, slug);
            var level = EffectiveLevel(raw, viewer.Authenticated, StageOf(viewer));
            if (IsWithheld(raw, level, viewer.Authenticated)) withheld = true;
            if (level == "private") continue;
            // The card of a milestone carries the name of the milestone. The vitals and the stage 2
            // show no name, so the card is empty for them. The rate of the milestone is carried by
            // the aggregates instead (the `by_milestone` group).
            if (!ShowsNames(level)) continue;
            var wire = new JsonObject
            {
                ["slug"] = slug,
                ["display_name"] = identity.TextOf("display_name") ?? slug,
                ["domain_id"] = domainId,
                ["path"] = PathOf(ledger, node) + "/" + slug,
                ["level"] = level
            };
            if (identity.TextOf("title") is { } milestoneTitle) wire["title"] = milestoneTitle;
            // The note belongs to the page of the milestone itself. A list of milestones carries
            // no note, on no level. The note itself is the one of the newest entry of the
            // milestone that carries one.
            if (target.Kind == "milestone" && slug == target.Milestone
                && viewer.Authenticated && level == "full_open" && identity.TextOf("note") is { } note)
                wire["note"] = note;
            milestones.Add(wire);
        }

        foreach (var identity in TicketIdentities(ledger))
        {
            var ticketId = identity.TicketId;
            if (ticketId is null) continue;
            var domainId = identity.DomainId
                ?? (ledger.TicketDomains.TryGetValue(ticketId, out var ticketDomain) ? ticketDomain : null);
            var node = domainId is null ? null : ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == domainId);

            // The page of a ticket is about the one ticket: the item is the addressed ticket
            // itself, whatever the chain the path addressed. The root address of a ticket names
            // no domain at all, so the chain would hold nothing (TOWER-8-UNASSIGNED).
            var addressed = target.Kind == "ticket" && ticketId == target.TicketId;
            if (!addressed)
            {
                if (node is null) continue;
                if (!IsBelowTarget(ledger, node, target)) continue;
            }

            // A ticket whose milestone is deleted is hidden as well: the parent disappears and
            // the child must not float (spec 9.1).
            if (IsTicketDeleted(ledger, ticketId)) continue;

            var labels = LabelsOf(ledger, ticketId);
            var milestone = MilestoneOf(ledger, ticketId);
            var raw = RawLevel(ledger, domainId, ticketId, labels, milestone);
            var level = EffectiveLevel(raw, viewer.Authenticated, StageOf(viewer));
            if (IsWithheld(raw, level, viewer.Authenticated)) withheld = true;
            if (level == "private") continue;
            if (!ShowsLists(level)) continue;
            if (target.Kind == "milestone" && milestone != target.Milestone) continue;

            var wire = new JsonObject
            {
                ["id"] = identity.Oldest()?.Id ?? "",
                ["kind"] = identity.Oldest()?.Kind ?? "ticket",
                ["title"] = identity.TextOf("title") ?? "",
                ["watermark"] = identity.Newest()?.Watermark ?? 0,
                ["ticket_id"] = ticketId,
                ["level"] = level
            };
            if (domainId is not null) wire["domain_id"] = domainId;
            if (node is not null) wire["domain_path"] = PathOf(ledger, node);
            if (milestone is not null) wire["milestone"] = milestone;
            if (identity.CreatedAt is not null) wire["created_at"] = identity.CreatedAt;
            var state = StateOf(ledger, ticketId);
            if (state.Length > 0) wire["state"] = state;
            if (labels.Count > 0) wire["labels"] = new JsonArray(labels.Select(label => (JsonNode)label!).ToArray());
            // The instruction belongs to the page of the ticket itself. A list of tickets carries
            // no instruction, on no level. The instruction itself is the one of the newest entry
            // of the ticket that carries it, the carried-field semantics of the state.
            if (target.Kind == "ticket" && ticketId == target.TicketId
                && viewer.Authenticated && level == "full_open"
                && InstructionOf(ledger, ticketId) is { } instruction)
                wire["instruction"] = instruction;
            items.Add(wire);
        }

        // The tickets whose current milestone binding is null are carried beside the lists of the
        // root of the repository and of the root domain (TOWER-8-UNASSIGNED). They belong to no
        // milestone, so there is no milestone list that could hold them.
        if (ShowsLists(targetLevel) && IsRootOfRepository(ledger, target))
        {
            var unassigned = new JsonArray();
            foreach (var identity in TicketIdentities(ledger))
            {
                var ticketId = identity.TicketId;
                if (ticketId is null) continue;
                var domainId = identity.DomainId
                    ?? (ledger.TicketDomains.TryGetValue(ticketId, out var ticketDomain) ? ticketDomain : null);
                var node = domainId is null ? null : ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == domainId);
                if (node is not null && !IsBelowTarget(ledger, node, target)) continue;
                // The ticket carries a milestone: it belongs to the list of that milestone.
                if (MilestoneOf(ledger, ticketId) is not null) continue;

                var labels = LabelsOf(ledger, ticketId);
                var raw = RawLevel(ledger, domainId, ticketId, labels, null);
                var level = EffectiveLevel(raw, viewer.Authenticated, StageOf(viewer));
                if (level == "private") continue;
                if (!ShowsLists(level)) continue;

                var wire = new JsonObject
                {
                    ["id"] = identity.Oldest()?.Id ?? "",
                    ["kind"] = identity.Oldest()?.Kind ?? "ticket",
                    ["title"] = identity.TextOf("title") ?? "",
                    ["watermark"] = identity.Newest()?.Watermark ?? 0,
                    ["ticket_id"] = ticketId,
                    ["level"] = level
                };
                if (domainId is not null) wire["domain_id"] = domainId;
                if (node is not null) wire["domain_path"] = PathOf(ledger, node);
                if (identity.CreatedAt is not null) wire["created_at"] = identity.CreatedAt;
                var state = StateOf(ledger, ticketId);
                if (state.Length > 0) wire["state"] = state;
                if (labels.Count > 0) wire["labels"] = new JsonArray(labels.Select(label => (JsonNode)label!).ToArray());
                unassigned.Add(wire);
            }
            if (unassigned.Count > 0) projection["unassigned"] = unassigned;
        }

        // The aggregates of the subtree of the target. The counts are computed over the whole
        // subtree, whatever the levels below it are, and the private tickets are excluded from
        // the aggregates of the viewers who may not see them. The counts follow the identities:
        // a ticket that was published again is counted once.
        //
        // The aggregates are computed in full and cut afterwards, so that nothing is missed: the
        // vitals carry the four numbers only (the total, the completed count, the cancelled count
        // and the clear rate), and the breakdown by status, by milestone and by domain is cut away
        // (TOWER-11-DISCLOSURE-STAGES).
        var total = 0;
        var completed = 0;
        var cancelled = 0;
        var byStatus = new Dictionary<string, int>(StringComparer.Ordinal);
        var byMilestone = new Dictionary<string, int[]>(StringComparer.Ordinal);
        var byDomain = new Dictionary<string, int[]>(StringComparer.Ordinal);
        foreach (var identity in TicketIdentities(ledger))
        {
            var ticketId = identity.TicketId;
            if (ticketId is null) continue;
            var domainId = identity.DomainId
                ?? (ledger.TicketDomains.TryGetValue(ticketId, out var known) ? known : null);
            var node = domainId is null ? null : ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == domainId);
            if (node is not null && !IsBelowTarget(ledger, node, target)) continue;
            if (target.Kind == "milestone" && MilestoneOf(ledger, ticketId) != target.Milestone) continue;
            // A ticket of a deleted milestone is not counted: the aggregates follow the objects
            // that are shown (spec 9.1).
            if (IsTicketDeleted(ledger, ticketId)) continue;

            var labels = LabelsOf(ledger, ticketId);
            var milestone = MilestoneOf(ledger, ticketId);
            var raw = RawLevel(ledger, domainId, ticketId, labels, milestone);
            if (raw == "private" && !viewer.Authenticated) continue;

            total++;
            var state = StateOf(ledger, ticketId);
            if (state == "accepted") completed++;
            if (state == "cancelled") cancelled++;

            var statusKey = state.Length > 0 ? state : "unknown";
            byStatus[statusKey] = byStatus.TryGetValue(statusKey, out var statusCount) ? statusCount + 1 : 1;

            // The group of the milestone. The tickets that carry no milestone belong to no
            // milestone, so they are in no group of `by_milestone`.
            if (milestone is not null)
            {
                if (!byMilestone.TryGetValue(milestone, out var milestoneCounts))
                {
                    milestoneCounts = new int[3];
                    byMilestone[milestone] = milestoneCounts;
                }
                milestoneCounts[0]++;
                if (state == "accepted") milestoneCounts[1]++;
                if (state == "cancelled") milestoneCounts[2]++;
            }

            var domainKey = domainId ?? "";
            if (!byDomain.TryGetValue(domainKey, out var domainCounts))
            {
                domainCounts = new int[3];
                byDomain[domainKey] = domainCounts;
            }
            domainCounts[0]++;
            if (state == "accepted") domainCounts[1]++;
            if (state == "cancelled") domainCounts[2]++;
        }

        var totals = new JsonObject
        {
            ["total"] = total,
            ["completed"] = completed,
            ["cancelled"] = cancelled
        };

        // The clear rate is part of the vitals: it is the number the reader of the public view
        // comes for (the definition of the house: the completed count divided by the total count
        // minus the cancelled count).
        totals["clear_rate"] = ClearRate(total, completed, cancelled);

        // The breakdown is carried by the viewers whose cap shows the content of the node. The
        // stage 2 sees the rate of every milestone (that is the reason it exists) and nothing else:
        // the counts by status and the counts by domain are content, not rates. The stage 3 and the
        // administrators see the whole breakdown.
        var seesBreakdown = ShowsNames(targetLevel);
        var seesMilestoneRates = ShowsRates(targetLevel);
        if (seesBreakdown)
        {
            var statusGroups = new JsonObject();
            foreach (var group in byStatus.OrderBy(group => group.Key, StringComparer.Ordinal))
                statusGroups[group.Key] = group.Value;
            totals["by_status"] = statusGroups;

            var domainGroups = new JsonObject();
            foreach (var group in byDomain.OrderBy(group => group.Key, StringComparer.Ordinal))
                domainGroups[group.Key] = GroupOf(group.Value, seesMilestoneRates);
            totals["by_domain"] = domainGroups;
        }
        if (seesBreakdown || seesMilestoneRates)
        {
            var milestoneGroups = new JsonObject();
            foreach (var group in byMilestone.OrderBy(group => group.Key, StringComparer.Ordinal))
                milestoneGroups[group.Key] = GroupOf(group.Value, seesMilestoneRates);
            totals["by_milestone"] = milestoneGroups;
        }

        projection["totals"] = totals;

        projection["complete"] = !withheld;
        Write(context.Response, 200, projection);
    }

    /// <summary>
    /// The group of the aggregates: the total, the completed count, the cancelled count and, when
    /// the viewer sees the rates, the clear rate of the group.
    /// </summary>
    private static JsonObject GroupOf(int[] counts, bool withRate) =>
        withRate
            ? new JsonObject
            {
                ["total"] = counts[0],
                ["completed"] = counts[1],
                ["cancelled"] = counts[2],
                ["clear_rate"] = ClearRate(counts[0], counts[1], counts[2])
            }
            : new JsonObject
            {
                ["total"] = counts[0],
                ["completed"] = counts[1],
                ["cancelled"] = counts[2]
            };

    /// <summary>
    /// The level of the target of the front request. The top of the repository takes the most
    /// open level among the members it holds.
    /// </summary>
    private string TargetLevel(Ledger ledger, FrontTarget target, FrontViewer viewer)
    {
        var stage = StageOf(viewer);
        if (target.Kind == "domain" && target.DomainId is not null)
            return EffectiveLevel(RawLevel(ledger, target.DomainId, null, null, null), viewer.Authenticated, stage);
        if (target.Kind == "milestone" && target.DomainId is not null && target.Milestone is not null)
            return EffectiveLevel(RawLevel(ledger, target.DomainId, null, null, target.Milestone), viewer.Authenticated, stage);
        if (target.Kind == "ticket" && target.TicketId is not null)
        {
            var entry = ledger.Entries.FirstOrDefault(candidate =>
                candidate.Kind == "ticket" && candidate.TicketId == target.TicketId);
            var domainId = entry?.Payload?["domain_id"]?.GetValue<string>()
                ?? (ledger.TicketDomains.TryGetValue(target.TicketId, out var known) ? known : null);
            var labels = LabelsOf(ledger, target.TicketId);
            var milestone = MilestoneOf(ledger, target.TicketId);
            return EffectiveLevel(RawLevel(ledger, domainId, target.TicketId, labels, milestone), viewer.Authenticated, stage);
        }

        var mostOpen = "private";
        foreach (var node in ledger.Domains)
        {
            var level = EffectiveLevel(RawLevel(ledger, node.DomainId, null, null, null), viewer.Authenticated, stage);
            if (Array.IndexOf(DisclosureLadder, level) > Array.IndexOf(DisclosureLadder, mostOpen)) mostOpen = level;
        }
        return mostOpen;
    }

    /// <summary>The level the rules declare for a subject of the reference tower.</summary>
    private string RawLevel(Ledger ledger, string? domainId, string? ticketId, List<string>? labels, string? milestone)
    {
        // The defect "front" ignores the rules and publishes everything, so that the suite can
        // prove that it detects a tower that cuts nothing out of the public view.
        if (_defect == "front") return "summary_open";
        return EvaluateLevel(
            ticketId is null ? "domain" : "ticket", ticketId ?? domainId ?? "",
            domainId, labels is { Count: > 0 } ? labels[0] : null, milestone,
            ledger.VisibilityRules, null).Level;
    }

    /// <summary>Whether the level shows the lists of the nodes.</summary>
    private static bool ShowsLists(string level) => Array.IndexOf(DisclosureLadder, level) >= Array.IndexOf(DisclosureLadder, "summary_open");

    /// <summary>
    /// Whether a node is withheld from the viewer in part or in whole.
    ///
    /// The cap of the vitals withholds the lists and the rates from the viewer, so the view is
    /// never complete for the anonymous viewer and for the account of stage 1.
    /// </summary>
    private static bool IsWithheld(string raw, string level, bool authenticated)
    {
        if (level == "private") return !authenticated;
        if (!ShowsLists(level)) return true;
        if (!ShowsRates(level)) return true;
        if (!authenticated && raw == "full_open") return true;
        return false;
    }

    /// <summary>The token of the session of the human front that the reference tower knows.</summary>
    private const string FrontSessionToken = "front-session-boss";

    /// <summary>
    /// The viewer of a front request: the stage of the account and whether it is an
    /// administrator.
    ///
    /// The stage is an attribute of the front account (TOWER-11-DISCLOSURE-STAGES). The roles of
    /// the administrators are outside the stages: the boss and the top audit see the node at its
    /// own level, whatever the stage of the account says.
    /// </summary>
    private sealed record FrontViewer(bool Authenticated, string? Stage, bool Administrator);

    /// <summary>
    /// The viewer the session token of the request names.
    ///
    /// The reference tower knows one session token per stage. A token it does not know is the
    /// anonymous viewer, exactly as a request without a credential is.
    /// </summary>
    private static FrontViewer ViewerOf(string token) => token switch
    {
        FrontSessionToken => new FrontViewer(true, null, true),
        "front-session-stage-one" => new FrontViewer(true, "1", false),
        "front-session-stage-two" => new FrontViewer(true, "2", false),
        "front-session-stage-three" => new FrontViewer(true, "3", false),
        _ => new FrontViewer(false, null, false)
    };

    /// <summary>
    /// The stage of the account of the viewer, or null when the viewer is outside the stages.
    ///
    /// The administrator roles are outside the stages, so their stage is null and no cap of the
    /// stage applies to them.
    /// </summary>
    private static string? StageOf(FrontViewer viewer) => viewer.Administrator ? null : viewer.Stage;

    /// <summary>The resolved target of a front request.</summary>
    private sealed record FrontTarget(string Kind, string Repository, string Path, string? DomainId,
        string? DomainPath, string? Milestone, string? TicketId = null, int? TicketNumber = null)
    {
        /// <summary>
        /// Whether the path addressed the ticket by the ROOT address (TOWER-8-UNASSIGNED): the
        /// form that names no domain and no milestone.
        /// </summary>
        public bool RootTicket { get; init; }
    }

    /// <summary>
    /// Resolves a path into a target, walking the registered tree greedily (domain design 3.2).
    ///
    /// The last segment of a path may carry the sigils of the URI grammar of the boss
    /// (2026-12-15): a milestone behind `@` and a ticket behind `!`. The sigils name the
    /// milestone and the ticket, and the position of a part never decides its type.
    /// </summary>
    private FrontTarget? ResolveTarget(Ledger ledger, string repository, string[] segments)
    {
        if (segments.Length == 0) return new FrontTarget("repository", repository, "", null, null, null);
        if (segments[0] == "api") return null;

        var root = ledger.Domains.FirstOrDefault(node => node.ParentDomainId is null);
        if (root is null) return null;

        // The reading of the last segment: the domain part, the milestone and the ticket.
        var last = segments[^1];
        var milestoneAt = last.IndexOf('@');
        var ticketAt = last.IndexOf('!');
        string? milestoneSlug = null;
        int? ticketNumber = null;
        var domainPart = last;
        if (milestoneAt >= 0)
        {
            var end = ticketAt > milestoneAt ? ticketAt : last.Length;
            milestoneSlug = last[(milestoneAt + 1)..end];
            domainPart = last[..milestoneAt];
        }
        if (ticketAt >= 0)
        {
            var digits = last[(ticketAt + 1)..];
            if (digits.Length == 0 || !digits.All(char.IsDigit)) return null;
            ticketNumber = int.Parse(digits);
            if (milestoneAt < 0) domainPart = last[..ticketAt];
        }

        var chain = segments.ToList();
        chain[^1] = domainPart;

        if (milestoneSlug is not null || ticketNumber is not null)
        {
            var resolved = ResolveSigil(ledger, repository, chain, milestoneSlug, ticketNumber);
            if (resolved is null) return null;
            return resolved;
        }

        var node = root;
        var path = new List<string>();
        var remaining = chain.ToList();
        while (remaining.Count > 0)
        {
            var segment = remaining[0];
            remaining.RemoveAt(0);

            var child = ledger.Domains.FirstOrDefault(candidate =>
                candidate.ParentDomainId == node.DomainId && candidate.Slug == segment);
            if (child is not null)
            {
                node = child;
                path.Add(segment);
                continue;
            }

            if (remaining.Count == 0)
            {
                var milestone = ledger.Entries.FirstOrDefault(entry =>
                    entry.Kind == "milestone" &&
                    entry.Payload?["domain_id"]?.GetValue<string>() == node.DomainId &&
                    entry.Payload?["slug"]?.GetValue<string>() == segment);
                if (milestone is not null)
                    return new FrontTarget("milestone", repository,
                        string.Join('/', path.Append(segment)), node.DomainId, string.Join('/', path), segment);
            }
            // The defect "routing" resolves a milestone even when the path continues below it,
            // so that the suite can prove that it detects a tower that hangs a domain below a
            // milestone.
            if (_defect == "routing" && remaining.Count > 0)
            {
                var milestone = ledger.Entries.FirstOrDefault(entry =>
                    entry.Kind == "milestone" &&
                    entry.Payload?["domain_id"]?.GetValue<string>() == node.DomainId &&
                    entry.Payload?["slug"]?.GetValue<string>() == segment);
                if (milestone is not null)
                    return new FrontTarget("milestone", repository,
                        string.Join('/', path.Append(segment)), node.DomainId, string.Join('/', path), segment);
            }
            return null;
        }
        return new FrontTarget("domain", repository, string.Join('/', path), node.DomainId, string.Join('/', path), null);
    }

    /// <summary>
    /// Resolves a path whose last segment carries a sigil (the URI grammar of the boss,
    /// 2026-12-15). The chain of the domain slugs is walked greedily, exactly as the bare form
    /// is walked, and the sigils then name the milestone and the ticket.
    /// </summary>
    private FrontTarget? ResolveSigil(Ledger ledger, string repository, List<string> chain,
        string? milestoneSlug, int? ticketNumber)
    {
        var root = ledger.Domains.FirstOrDefault(node => node.ParentDomainId is null);
        if (root is null) return null;

        var node = root;
        var path = new List<string>();
        foreach (var slug in chain)
        {
            if (slug.Length == 0) continue;
            var child = ledger.Domains.FirstOrDefault(candidate =>
                candidate.ParentDomainId == node.DomainId && candidate.Slug == slug);
            if (child is null) return null;
            node = child;
            path.Add(slug);
        }

        string? milestoneDomainId = null;
        if (milestoneSlug is not null)
        {
            var candidates = ledger.Domains.Where(candidate =>
                IsBelowTarget(ledger, candidate, new FrontTarget("domain", repository, "", candidate.DomainId, "", null))
                && ledger.Entries.Any(entry =>
                    entry.Kind == "milestone" &&
                    entry.Payload?["domain_id"]?.GetValue<string>() == candidate.DomainId &&
                    entry.Payload?["slug"]?.GetValue<string>() == milestoneSlug))
                .Select(candidate => candidate.DomainId)
                .ToArray();
            if (candidates.Length != 1) return null;
            milestoneDomainId = candidates[0];
        }

        if (ticketNumber is null)
        {
            if (milestoneSlug is null || milestoneDomainId is null) return null;
            var milestoneNode = ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == milestoneDomainId);
            if (milestoneNode is null) return null;
            return new FrontTarget("milestone", repository,
                PathOf(ledger, milestoneNode) + "/" + milestoneSlug,
                milestoneDomainId, PathOf(ledger, milestoneNode), milestoneSlug);
        }

        var ticketIds = ledger.Entries
            .Where(entry => entry.Kind == "ticket" && entry.TicketId is not null)
            .Select(entry => entry.TicketId!)
            .Distinct()
            .Where(ticketId => TrailingNumberOf(ticketId) == ticketNumber)
            .ToArray();

        // The ROOT address of a ticket (TOWER-8-UNASSIGNED): the path names no domain and no
        // milestone. It resolves the ticket of that number whose current milestone binding is
        // null, and only such a ticket answers it. A ticket that carries a milestone is
        // addressed by the milestone form alone, so the root address of it addresses nothing.
        if (milestoneSlug is null && path.Count == 0)
        {
            var unassigned = ticketIds.Where(ticketId => MilestoneOf(ledger, ticketId) is null).ToArray();
            if (unassigned.Length != 1) return null;
            return new FrontTarget("ticket", repository, "", null, null, null,
                unassigned[0], ticketNumber) { RootTicket = true };
        }

        if (ticketIds.Length != 1) return null;

        var domainId = ledger.Entries
            .Where(entry => entry.Kind == "ticket" && entry.TicketId == ticketIds[0])
            .Select(entry => entry.Payload?["domain_id"]?.GetValue<string>())
            .FirstOrDefault(candidate => candidate is not null);
        var domainNode = domainId is null
            ? null
            : ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == domainId);

        return new FrontTarget("ticket", repository,
            domainNode is null ? "" : PathOf(ledger, domainNode),
            domainId, domainNode is null ? "" : PathOf(ledger, domainNode),
            milestoneSlug, ticketIds[0], ticketNumber);
    }

    /// <summary>The number the trailing digits of an identity name.</summary>
    private static int? TrailingNumberOf(string identity)
    {
        var digits = new string(identity.SkipWhile(char.IsLetterOrDigit).Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        if (digits.Length == 0) return null;
        var trimmed = digits.TrimStart('0');
        return trimmed.Length == 0 ? 0 : int.Parse(trimmed);
    }

    /// <summary>Whether the node is at or below the target of the front request.</summary>
    private static bool IsBelowTarget(Ledger ledger, StubDomain node, FrontTarget target)
    {
        if (target.Kind == "repository") return true;
        if (target.DomainId is null) return false;
        if (node.DomainId == target.DomainId) return true;
        // The target is an ancestor of the node.
        var current = node.ParentDomainId;
        while (current is not null)
        {
            if (current == target.DomainId) return true;
            current = ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == current)?.ParentDomainId;
        }
        return false;
    }

    /// <summary>
    /// Whether the target is the root of the repository or the root domain itself.
    ///
    /// The two pages carry the section of the tickets that carry no milestone
    /// (TOWER-8-UNASSIGNED): they are the pages that hold every domain of the repository.
    /// </summary>
    private static bool IsRootOfRepository(Ledger ledger, FrontTarget target)
    {
        if (target.Kind == "repository") return true;
        if (target.DomainId is null) return false;
        var root = ledger.Domains.FirstOrDefault(node => node.ParentDomainId is null);
        return root is not null && root.DomainId == target.DomainId;
    }

    /// <summary>The slug path of a node, from the root down.</summary>
    private static string PathOf(Ledger ledger, StubDomain node)
    {
        var segments = new List<string>();
        var current = node;
        while (current.Slug.Length > 0)
        {
            segments.Insert(0, current.Slug);
            current = ledger.Domains.FirstOrDefault(candidate => candidate.DomainId == current.ParentDomainId)!;
            if (current is null) break;
        }
        return string.Join('/', segments);
    }

    /// <summary>Whether the subject is published by the rules of the ledger.</summary>
    private bool IsPublished(Ledger ledger, string? domainId, string? ticketId, List<string>? labels, string? milestone)
    {
        if (_defect == "front") return true;
        var (value, visible) = EvaluateVisibility(
            ticketId is null ? "domain" : "ticket", ticketId ?? domainId ?? "",
            domainId, labels is { Count: > 0 } ? labels[0] : null, milestone,
            ledger.VisibilityRules, null);
        return visible;
    }

    /// <summary>The labels of a ticket.</summary>
    private static List<string> LabelsOf(Ledger ledger, string ticketId)
    {
        var labels = new List<string>();
        foreach (var entry in ledger.Entries.Where(entry => entry.TicketId == ticketId))
        {
            if (entry.Payload?["labels"] is not JsonArray array) continue;
            foreach (var label in array)
            {
                var text = label?.GetValue<string>();
                if (!string.IsNullOrEmpty(text) && !labels.Contains(text)) labels.Add(text);
            }
        }
        return labels;
    }

    /// <summary>The milestone of a ticket.</summary>
    private static string? MilestoneOf(Ledger ledger, string ticketId)
    {
        string? milestone = null;
        foreach (var entry in ledger.Entries.Where(entry => entry.TicketId == ticketId))
        {
            var candidate = entry.Payload?["milestone"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(candidate)) milestone = candidate;
        }
        return milestone;
    }

    /// <summary>The state of a ticket.</summary>
    private static string StateOf(Ledger ledger, string ticketId)
    {
        var state = "";
        foreach (var entry in ledger.Entries.Where(entry => entry.TicketId == ticketId))
        {
            var candidate = entry.Payload?["status"]?.GetValue<string>() ?? entry.Payload?["state"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(candidate)) state = candidate;
        }
        return state;
    }

    /// <summary>
    /// The instruction of a ticket.
    ///
    /// The instruction is a carried field, and a carried field is read the way the state is read:
    /// the entries of the ticket are scanned in ledger order and the newest entry that carries
    /// the field wins. The entry that registered the ticket is only the first of them, so a
    /// ticket that was published again carries the instruction of the later entry.
    /// </summary>
    private static string? InstructionOf(Ledger ledger, string ticketId)
    {
        string? instruction = null;
        foreach (var entry in ledger.Entries.Where(entry => entry.TicketId == ticketId))
        {
            var candidate = entry.Payload?["instruction"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(candidate)) instruction = candidate;
        }
        return instruction;
    }

    /// <summary>
    /// The tickets of the ledger, collapsed into one identity per ticket.
    ///
    /// The identity of a ticket is its ticket id. The ledger is append only, so a ticket that was
    /// published again holds several entries: they are collapsed into one identity, and every
    /// field of the ticket is taken from the newest entry that carries it
    /// (TOWER-7-DISCLOSURE-4).
    /// </summary>
    private static List<LedgerIdentity> TicketIdentities(Ledger ledger)
    {
        var identities = new List<LedgerIdentity>();
        var groups = new Dictionary<string, List<StubEntry>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in ledger.Entries.Where(entry => entry.Kind == "ticket"))
        {
            var ticketId = entry.TicketId;
            if (string.IsNullOrEmpty(ticketId)) continue;
            if (!groups.TryGetValue(ticketId, out var entries))
            {
                entries = [];
                groups[ticketId] = entries;
                order.Add(ticketId);
            }
            entries.Add(entry);
        }
        foreach (var ticketId in order)
        {
            identities.Add(new LedgerIdentity(groups[ticketId], ticketId, null, null));
        }
        return identities;
    }

    /// <summary>
    /// The milestones of the ledger, collapsed into one identity per milestone.
    ///
    /// The identity of a milestone is the pair of its domain id and its slug. The ledger is
    /// append only, so a milestone that was published again holds several entries: they are
    /// collapsed into one identity, and every field of the milestone is taken from the newest
    /// entry that carries it (TOWER-7-DISCLOSURE-4).
    /// </summary>
    private static List<LedgerIdentity> MilestoneIdentities(Ledger ledger)
    {
        var identities = new List<LedgerIdentity>();
        var groups = new Dictionary<string, List<StubEntry>>(StringComparer.Ordinal);
        var keys = new Dictionary<string, (string DomainId, string Slug)>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in ledger.Entries.Where(entry => entry.Kind == "milestone"))
        {
            var domainId = entry.Payload?["domain_id"]?.GetValue<string>() ?? "";
            var slug = entry.Payload?["slug"]?.GetValue<string>() ?? "";
            if (slug.Length == 0) continue;
            var key = domainId + "\0" + slug;
            if (!groups.TryGetValue(key, out var entries))
            {
                entries = [];
                groups[key] = entries;
                keys[key] = (domainId, slug);
                order.Add(key);
            }
            entries.Add(entry);
        }
        foreach (var key in order)
        {
            var (domainId, slug) = keys[key];
            identities.Add(new LedgerIdentity(groups[key], null, domainId, slug));
        }
        return identities;
    }

    /// <summary>
    /// The merged view of one identity of the ledger (TOWER-7-DISCLOSURE-4).
    ///
    /// Every field is taken from the newest entry that carries it. An entry that omits a field
    /// does not erase it.
    /// </summary>
    private sealed class LedgerIdentity
    {
        private readonly List<StubEntry> _entries;

        public LedgerIdentity(List<StubEntry> entries, string? ticketId, string? domainId, string? slug)
        {
            _entries = entries;
            TicketId = ticketId;
            DomainId = domainId;
            Slug = slug;
        }

        /// <summary>The identity of the ticket, or null for a milestone.</summary>
        public string? TicketId { get; }

        /// <summary>The domain the identity belongs to.</summary>
        public string? DomainId { get; }

        /// <summary>The slug of the milestone, or null for a ticket.</summary>
        public string? Slug { get; }

        /// <summary>The moment the identity was made at: the one of the entry that registered it.</summary>
        public string? CreatedAt => Oldest()?.CreatedAt;

        /// <summary>The newest entry of the identity, or null when it holds none.</summary>
        public StubEntry? Newest() => _entries
            .OrderByDescending(entry => entry.Watermark)
            .FirstOrDefault();

        /// <summary>The oldest entry of the identity, or null when it holds none.</summary>
        public StubEntry? Oldest() => _entries
            .OrderBy(entry => entry.Watermark)
            .FirstOrDefault();

        /// <summary>
        /// The text a field of the identity holds, or null when no entry carries it.
        /// </summary>
        public string? TextOf(string name)
        {
            foreach (var entry in _entries.OrderByDescending(entry => entry.Watermark))
            {
                var value = entry.Payload?[name]?.GetValue<string>();
                if (!string.IsNullOrEmpty(value)) return value;
            }
            return null;
        }

        /// <summary>
        /// The boolean a field of the identity holds, and false when no entry carries it.
        ///
        /// The mark of the deletion is read the way every other carried field is read: the newest
        /// entry that CARRIES the mark wins, and an entry that omits the mark does not erase it
        /// (spec 9.1).
        /// </summary>
        public bool BoolOf(string name)
        {
            foreach (var entry in _entries.OrderByDescending(entry => entry.Watermark))
            {
                if (entry.Payload?[name] is not JsonNode mark) continue;
                if (mark.GetValueKind() == JsonValueKind.True) return true;
                if (mark.GetValueKind() == JsonValueKind.False) return false;
            }
            return false;
        }
    }

    /// <summary>
    /// The state the ledger holds of the milestones that are deleted.
    ///
    /// The defect "deleted" makes the front ignore the mark of the deletion, so that the suite
    /// can prove that it detects a tower that shows a milestone that was deleted.
    /// </summary>
    private bool IsMilestoneDeleted(Ledger ledger, string domainId, string slug)
    {
        if (_defect == "deleted") return false;
        foreach (var identity in MilestoneIdentities(ledger))
        {
            if (identity.DomainId != domainId || identity.Slug != slug) continue;
            return identity.BoolOf("deleted");
        }
        return false;
    }

    /// <summary>
    /// Whether the milestone the ticket is bound to is deleted (spec 9.1).
    ///
    /// A ticket whose current milestone binding points at a deleted milestone is hidden as well:
    /// the parent disappears and the child must not float.
    /// </summary>
    private bool IsTicketDeleted(Ledger ledger, string ticketId)
    {
        var milestone = MilestoneOf(ledger, ticketId);
        if (milestone is null) return false;
        var domainId = ledger.TicketDomains.TryGetValue(ticketId, out var known)
            ? known
            : ledger.Entries
                .Where(entry => entry.Kind == "ticket" && entry.TicketId == ticketId)
                .Select(entry => entry.Payload?["domain_id"]?.GetValue<string>())
                .FirstOrDefault(candidate => candidate is not null);
        if (domainId is null) return false;
        return IsMilestoneDeleted(ledger, domainId, milestone);
    }

    private void HandleVisibility(HttpListenerContext context, string scope, Ledger ledger)
    {
        var query = context.Request.Url?.Query.TrimStart('?') ?? "";
        var parts = query.Split('&')
            .Select(part => part.Split('=', 2))
            .ToDictionary(part => Uri.UnescapeDataString(part[0]), part => part.Length > 1 ? Uri.UnescapeDataString(part[1]) : "");

        var rules = new List<(string Type, string Value, string Result)>(ledger.VisibilityRules);
        if (parts.TryGetValue("rules", out var raw) && !string.IsNullOrEmpty(raw))
        {
            if (JsonNode.Parse(raw) is JsonArray array)
            {
                foreach (var node in array)
                {
                    if (node is not JsonObject rule) continue;
                    var type = rule["subject"]?["type"]?.GetValue<string>() ?? "";
                    var value = rule["subject"]?["value"]?.GetValue<string>() ?? "";
                    var result = rule["value"]?.GetValue<string>() ?? "private";
                    rules.Add((type, value, result));
                }
            }
        }

        // The subject context tells the tower which ticket, label, milestone and domain the
        // evaluation is about, so the tower can walk the evaluation order itself.
        var subjectType = "domain";
        var subjectValue = "";
        string? domainId = null, label = null, milestone = null;
        if (parts.TryGetValue("subject", out var subjectRaw) && !string.IsNullOrEmpty(subjectRaw))
        {
            if (JsonNode.Parse(subjectRaw) is JsonObject subject)
            {
                subjectType = subject["type"]?.GetValue<string>() ?? "domain";
                subjectValue = subject["value"]?.GetValue<string>() ?? "";
                domainId = subject["domain_id"]?.GetValue<string>();
                label = subject["label"]?.GetValue<string>();
                milestone = subject["milestone"]?.GetValue<string>();
            }
        }
        else
        {
            subjectType = parts.GetValueOrDefault("subject_type", "domain");
            subjectValue = parts.GetValueOrDefault("value", "");
        }

        var (evaluated, level, visible) = EvaluateLevel(subjectType, subjectValue, domainId, label, milestone, rules, _defect);
        Write(context.Response, 200, new JsonObject
        {
            ["value"] = evaluated,
            ["visible"] = visible,
            ["level"] = level
        });
    }

    /// <summary>
    /// Evaluation order: ticket &gt; label &gt; milestone &gt; domain &gt; repository default.
    /// The first matching level wins. Several rules for the same subject are a setting change,
    /// not a conflict: the newest rule wins.
    /// </summary>
    internal static (string Value, bool Visible) EvaluateVisibility(string subjectType, string subjectValue,
        string? domainId, string? label, string? milestone,
        IReadOnlyList<(string Type, string Value, string Result)> rules, string? defect = null)
    {
        var (value, _, _) = EvaluateLevel(subjectType, subjectValue, domainId, label, milestone, rules, defect);
        return (value, value != "private");
    }

    /// <summary>
    /// The evaluation of the visibility rules with the disclosure levels (TOWER-7-DISCLOSURE).
    ///
    /// The evaluation order is by specificity: an individual ticket beats a label, a label beats a
    /// milestone, a milestone beats a domain, and the default of the repository beats nothing.
    /// The first matching level wins. The matches at the winning level share one subject, so
    /// they are a setting change, not a conflict: the newest rule wins — the latest in ledger
    /// order (the boss ruling of 2026-12-16).
    ///
    /// The legacy values keep working: `public` means `summary_open` and `private` means that
    /// the node does not appear at all.
    /// </summary>
    internal static (string Value, string Level, bool Visible) EvaluateLevel(string subjectType, string subjectValue,
        string? domainId, string? label, string? milestone,
        IReadOnlyList<(string Type, string Value, string Result)> rules, string? defect = null)
    {
        // Each level matches a rule whose subject is the subject of that level.
        var candidates = new List<(string Type, string Value)>();
        if (subjectType == "ticket" && subjectValue.Length > 0)
            candidates.Add(("ticket", subjectValue));
        if (label is not null) candidates.Add(("label", label));
        if (milestone is not null) candidates.Add(("milestone", milestone));
        if (domainId is not null) candidates.Add(("domain", domainId));

        var levels = defect == "visibility"
            ? new[] { "domain", "milestone", "label", "ticket" }
            : new[] { "ticket", "label", "milestone", "domain" };
        foreach (var level in levels)
        {
            var value = candidates.FirstOrDefault(candidate => candidate.Type == level).Value;
            if (value is null) continue;
            var matches = rules.Where(rule => rule.Type == level && rule.Value == value).ToArray();
            if (matches.Length == 0) continue;
            var decided = DecideLevel(matches.Select(match => match.Result));
            return decided == "private" ? ("private", "private", false) : ("public", decided, true);
        }

        // Inheritance: a node without a domain rule falls back to the closest ancestor domain.
        if (domainId is not null)
        {
            var ancestor = AncestorDomain(domainId);
            if (ancestor is not null)
            {
                var matches = rules.Where(rule => rule.Type == "domain" && rule.Value == ancestor).ToArray();
                if (matches.Length > 0)
                {
                    var decided = DecideLevel(matches.Select(match => match.Result));
                    return decided == "private" ? ("private", "private", false) : ("public", decided, true);
                }
            }
        }
        return ("private", "private", false);
    }

    /// <summary>
    /// The ladder of the disclosure levels, from the most closed to the most open.
    /// </summary>
    internal static readonly string[] DisclosureLadder =
        ["private", "full_closed", "progress_open", "summary_open", "full_open"];

    /// <summary>
    /// The level of the newest of the levels the rules declare. The matches share one subject,
    /// so they are a setting change: the latest in ledger order wins. The legacy value `public`
    /// is `summary_open`, and a value the tower does not know fails closed to `private`.
    /// </summary>
    internal static string DecideLevel(IEnumerable<string> results)
    {
        string? decided = null;
        foreach (var result in results)
        {
            var level = result == "public" ? "summary_open" : result;
            if (!DisclosureLadder.Contains(level)) level = "private";
            decided = level;
        }
        return decided ?? "private";
    }

    /// <summary>
    /// The level of a node as the viewer sees it. The anonymous viewer never sees more than
    /// `full_closed` (the vitals), whatever the level says.
    ///
    /// The cap of the viewer is the stage of the account (TOWER-11-DISCLOSURE-STAGES). The stage
    /// and the level of the rule are two different things: the rule says how open a node is, the
    /// stage says who may see how much of it, and the more closed side of the two wins.
    /// </summary>
    internal static string EffectiveLevel(string level, bool authenticated, string? stage = null)
    {
        // `private` is not a level of the ladder: it is the cut of the visibility. The
        // administrator roles are outside the stages and see the whole repository, so the private
        // node is shown to them as the full view. No stage exceeds it: the stage 3 does not open a
        // private node either.
        if (level == "private") return authenticated && CapOfStage(stage) is null ? "summary_open" : "private";
        if (authenticated)
        {
            // The administrator roles are outside the stages: the boss and the top audit see the
            // node at its own level, whatever the stage of the account says. A stage of null is
            // the stage of an administrator, and it caps nothing.
            var cap = CapOfStage(stage);
            if (cap is null) return level;
            return Array.IndexOf(DisclosureLadder, level) < Array.IndexOf(DisclosureLadder, cap)
                ? level
                : cap;
        }
        var anonymousCap = "full_closed";
        return Array.IndexOf(DisclosureLadder, level) < Array.IndexOf(DisclosureLadder, anonymousCap)
            ? level
            : anonymousCap;
    }

    /// <summary>
    /// The cap of the stage of an account, or null when the stage does not cap anything.
    ///
    /// The stage is an attribute of the front account. The stage 1 (the default, and the account
    /// without a stage) is capped at the vitals, exactly as the anonymous viewer is: the boss
    /// ruling of 2026-12-16. The stage 2 is capped at `progress_open` (the rates, no lists) and
    /// the stage 3 at `full_open` (the instruction and the note). A null stage is the stage of an
    /// administrator, which is outside the stages and caps nothing.
    /// </summary>
    internal static string? CapOfStage(string? stage) => stage switch
    {
        null => null,
        "1" => "full_closed",
        "2" => "progress_open",
        "3" => "full_open",
        // A stage the tower does not know fails closed to the stage 1.
        _ => "full_closed"
    };

    /// <summary>
    /// Whether the level shows the names of the nodes: the cards of the milestones and the tree of
    /// the domains.
    ///
    /// The vitals name no node: the milestone card carries the name of the milestone and the
    /// domain tree carries the name of the domain. The stage 2 sees the rates only, so it sees no
    /// name either. The names come with the lists, so the level that shows the lists shows the
    /// names.
    /// </summary>
    private static bool ShowsNames(string level) =>
        Array.IndexOf(DisclosureLadder, level) >= Array.IndexOf(DisclosureLadder, "summary_open");

    /// <summary>Whether the level shows the rates of the nodes.</summary>
    private static bool ShowsRates(string level) =>
        Array.IndexOf(DisclosureLadder, level) >= Array.IndexOf(DisclosureLadder, "progress_open");

    /// <summary>
    /// The clear rate of a group of tickets: the completed count divided by the total count minus
    /// the cancelled count (the definition of the house). The denominator of zero gives a rate of
    /// zero, and no exception is thrown.
    /// </summary>
    private static double ClearRate(int total, int completed, int cancelled)
    {
        var living = total - cancelled;
        if (living <= 0) return 0.0;
        return (double)completed / living;
    }

    /// <summary>The parent domain id of a domain in the reference tree.</summary>
    internal static string? AncestorDomain(string domainId) => domainId switch
    {
        "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61" => "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61",
        "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61" => "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61",
        _ => null
    };

    /// <summary>The domain that holds the authority of a domain in the reference tree.</summary>
    internal static string? AuthorityOf(string? domainId) => domainId switch
    {
        "018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61" => "external.mewmew",
        "018f4c2a-3333-7a3e-9c55-2b8e1f0d3a61" => "sound.mewmew",
        _ => null
    };

    /// <summary>The slug grammar of the domain design: ^[a-z0-9][a-z0-9-]*$.</summary>
    internal static readonly System.Text.RegularExpressions.Regex SlugGrammar =
        new("^[a-z0-9][a-z0-9-]*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Whether the domain is frozen for a transfer.</summary>
    private static bool IsFrozen(Ledger ledger, string domain) =>
        ledger.DomainStates.TryGetValue(domain, out var state) && state == "frozen";

    /// <summary>The domains that are frozen for a transfer in the reference tree.</summary>
    internal static readonly HashSet<string> FrozenDomains = new(StringComparer.Ordinal)
    {
        "018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61"
    };

    private bool NameConflicts(Ledger ledger, string parent, string slug, string kind, string? domainId)
    {
        // The reserved word cannot be used at all.
        if (slug == "api") return true;
        foreach (var entry in ledger.Entries)
        {
            if (entry.Payload is not JsonObject payload) continue;
            var otherSlug = payload["slug"]?.GetValue<string>() ?? "";
            if (otherSlug != slug) continue;
            if (entry.Kind == "milestone")
            {
                // A milestone under a node blocks a child domain with the same slug.
                var milestoneDomain = payload["domain_id"]?.GetValue<string>() ?? "";
                if (milestoneDomain == parent) return true;
            }
            else if (entry.Kind == "domain")
            {
                // Two child domains of the same parent cannot share a slug.
                var otherParent = payload["parent_domain_id"]?.GetValue<string>() ?? "";
                if (otherParent == parent) return true;
            }
        }
        return false;
    }

    /// <summary>The domain an entry belongs to. The entries of a ticket take the domain of the ticket.</summary>
    private string? DomainOf(Ledger ledger, string kind, JsonNode? payload, string? ticketId)
    {
        if (payload is JsonObject map && map["domain_id"] is { } domain) return domain.GetValue<string>();
        if (ticketId is not null && ledger.TicketDomains.TryGetValue(ticketId, out var ticketDomain)) return ticketDomain;
        return null;
    }

    private bool IsVisible(Ledger ledger, StubEntry entry, string scope)
    {
        if (entry.Domain is null) return true;
        if (IsFrozen(ledger, entry.Domain)) return false;
        // The boss and the top audit hold the whole repository, so their scope covers every
        // domain of it (spec 4.2 and 9.3).
        if (scope is "full" or "boss" or "auditor") return true;
        if (entry.Domain == RootDomain) return true;
        var scoped = Scopes[scope];
        if (entry.Domain == scoped) return true;
        // The ancestor domain entries are delivered so the node can rebuild the tree skeleton.
        // The content of an ancestor domain is not delivered.
        if (entry.Kind == "domain" && IsAncestorOf(entry.Domain, scoped)) return true;
        return false;
    }

    /// <summary>Whether the first domain is an ancestor of the second.</summary>
    private static bool IsAncestorOf(string candidate, string domain)
    {
        var current = domain;
        while (true)
        {
            var parent = AncestorDomain(current);
            if (parent is null) return false;
            if (parent == candidate) return true;
            current = parent;
        }
    }

    private static bool IsInScopeDomain(string domain, string scope)
    {
        // The boss and the top audit hold the whole repository, so their scope covers every
        // domain of it (spec 4.2 and 9.3).
        if (scope is "full" or "boss" or "auditor") return true;
        if (domain == RootDomain) return true;
        return domain == Scopes[scope];
    }

    private JsonObject ToWire(StubEntry entry)
    {
        var wire = new JsonObject
        {
            ["id"] = entry.Id,
            ["kind"] = entry.Kind,
            ["payload"] = entry.Payload?.DeepClone(),
            ["sha256"] = entry.Sha256,
            ["watermark"] = entry.Watermark
        };
        if (entry.TicketId is not null) wire["ticket_id"] = entry.TicketId;
        if (entry.ActorId is not null) wire["actor_id"] = entry.ActorId;
        if (entry.CreatedAt is not null) wire["created_at"] = entry.CreatedAt;
        return wire;
    }

    private static JsonObject? ReadBody(HttpListenerRequest request)
    {
        using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
        var text = reader.ReadToEnd();
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    internal static string CanonicalDigest(JsonNode? payload) =>
        CanonicalJson.Sha256(payload?.ToJsonString() ?? "null");

    /// <summary>The repository name is the first segment of the path.</summary>
    private static string RepositoryOf(string path)
    {
        var segment = path.TrimStart('/').Split('/', 2)[0];
        return segment.EndsWith(".mewmew", StringComparison.Ordinal)
            ? segment[..^".mewmew".Length] : segment;
    }

    private static void Write(HttpListenerResponse response, int status, JsonNode body)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        response.StatusCode = status;
        response.ContentType = "application/json";
        response.ContentLength64 = bytes.Length;
        response.OutputStream.Write(bytes, 0, bytes.Length);
        response.OutputStream.Close();
    }

    private sealed class StubEntry(string id, string kind, string? domain, string sha256, long watermark,
        string? ticketId, string? actorId, string? createdAt, JsonNode? payload)
    {
        public string Id { get; } = id;
        public string Kind { get; } = kind;
        public string? Domain { get; } = domain;
        public string Sha256 { get; } = sha256;
        public long Watermark { get; } = watermark;
        public string? TicketId { get; } = ticketId;
        public string? ActorId { get; } = actorId;
        public string? CreatedAt { get; } = createdAt;
        public JsonNode? Payload { get; } = payload;
        public StubEntry? Claim { get; set; }
        public string? ClaimActor { get; set; }
        public DateTimeOffset? LeaseExpiresAt { get; set; }
        public long ClaimEpoch { get; set; }
    }

    /// <summary>The lease duration in seconds.</summary>
    private const int LeaseSeconds = 900;

    private const string RootDomain = "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61";

    internal static readonly Dictionary<string, string> Scopes = new(StringComparer.Ordinal)
    {
        ["emulator"] = "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61",
        ["sound"] = "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61",
        ["external"] = "018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61",
        ["frozen"] = "018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61"
    };}
