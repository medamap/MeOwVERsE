using MeOwVERsE.Tower.Domain.Auth;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Application.Push;

/// <summary>
/// The push of entries into the ledger of a repository (spec 3.3, domain design 4.2).
/// The tower inspects every entry in this order and reports the outcome per entry:
/// 1. the authentication and the permission of the actor, which happens before the entries are
///    read at all,
/// 2. the duplicate of the id, which is the idempotency rule of the spec 2.3,
/// 3. the sha256 of the entry against the canonical form of its payload,
/// 4. the scope of the issuing node,
/// 5. the authority of the repository for the domain of the entry,
/// 6. the state transition, which carries the expected version.
/// The shape of the entry itself is checked before the identity of the entry, because an entry
/// without an id or without a kind cannot be looked up in the ledger at all. A malformed entry is
/// therefore reported as an invalid entry, whatever else it breaks.
/// An entry that fails an earlier check is not evaluated by the later checks, and the reported
/// reason is the first failing check.
/// </summary>
public sealed class PushService
{
    /// <summary>
    /// Pushes the entries of a request.
    /// </summary>
    /// <param name="repository">The ledger of the repository.</param>
    /// <param name="caller">The authenticated caller.</param>
    /// <param name="entries">The entries of the request.</param>
    /// <returns>The results, in the order of the request entries.</returns>
    public IReadOnlyList<PushResult> Push(ILedgerRepository repository, AuthenticatedCaller caller,
        IReadOnlyList<Entry> entries)
    {
        var tree = repository.DomainTree();
        var scope = ScopeOf(caller);
        var results = new List<PushResult>();

        foreach (var entry in entries)
        {
            results.Add(Inspect(repository, tree, scope, caller, entry));
        }

        return results;
    }

    /// <summary>
    /// Inspects one entry and applies it when it passes every check.
    /// The order of the checks is the one the base specification 3.3 fixes, with the scope and
    /// authority checks of the domain design 4.2 inserted after the hash check:
    /// 1. the authentication and the permission of the actor, which happens before the entries are
    ///    read at all,
    /// 2. the duplicate of the id, which is the idempotency rule of the spec 2.3,
    /// 3. the sha256 of the entry against the canonical form of its payload,
    /// 4. the scope of the issuing node,
    /// 5. the authority of the repository for the domain of the entry,
    /// 6. the state transition, which carries the expected version.
    /// The shape of the entry itself is checked before the identity of the entry, because an entry
    /// without an id or without a kind cannot be looked up in the ledger at all. A malformed entry is
    /// therefore reported as an invalid entry, whatever else it breaks.
    /// The permission of the actor to set the visibility is checked after the shape of the entry
    /// and before the idempotency of the entry: the shape of a malformed entry cannot be decided
    /// without looking at the entry itself, and the permission of the actor is decided before the
    /// identity of the entry, because the identity of an entry says nothing about who may write
    /// it (spec 4.2 and 9.3).
    /// An entry that fails an earlier check is not evaluated by the later checks, and the reported
    /// reason is the first failing check.
    /// </summary>
    private PushResult Inspect(ILedgerRepository repository, DomainTree tree, Scope scope,
        AuthenticatedCaller caller, Entry entry)
    {
        // The shape of the entry itself. An entry that carries no id, no kind, an unknown kind or
        // no sha256 cannot be recorded, so it is refused before it is looked up (spec 2.1).
        var malformation = entry.Malformation();
        if (malformation is not null)
        {
            return PushResult.Rejected(entry, RejectionReason.InvalidEntry, malformation);
        }

        // The permission of the actor. Only the boss and the top audit may set the visibility
        // rules and the publication flag (spec 4.2 and 9.3). The rejection is per entry, like
        // every other rejection of a push, and it happens before the idempotency check.
        if (entry.Kind == EntryKind.VisibilityRule && !ActorRole.MaySetVisibility(caller.ActorId))
        {
            return PushResult.Rejected(entry, RejectionReason.PermissionDenied,
                "Only the boss and the top audit may set the visibility.");
        }


        // 2. The duplicate of the id. The identity of an entry is the pair of its id and its
        //    sha256, so the same id with the same digest is a duplicate and the same id with
        //    another digest is a conflict.
        var existing = repository.FindById(entry.Id);
        if (existing is not null)
        {
            if (existing.Sha256 != entry.Sha256)
            {
                return PushResult.Rejected(entry, RejectionReason.IdConflict,
                    "An entry with the same id already exists with a different sha256.");
            }
            return PushResult.Duplicate(entry, existing.Watermark ?? 0);
        }

        // 3. The sha256 of the entry against the canonical form of its payload.
        var actual = CanonicalJson.Sha256(entry.Payload);
        if (actual != entry.Sha256)
        {
            return PushResult.Rejected(entry, RejectionReason.HashMismatch,
                "The declared sha256 does not match the canonical form of the payload.");
        }

        // 4. The scope of the issuing node.
        var domainId = repository.DomainOfEntry(entry);
        if (domainId is not null && !scope.Covers(tree, domainId))
        {
            return PushResult.Rejected(entry, RejectionReason.OutOfScope,
                "The domain of the entry is outside the writing scope of the issuing node.");
        }

        // 5. The authority of the repository for the domain of the entry.
        var authority = AuthorityOf(tree, entry, domainId);
        if (authority is not null && !HoldsAuthority(tree, repository, authority))
        {
            if (entry.Kind == EntryKind.Boundary)
            {
                // A boundary offer for a domain whose authority is another repository names
                // that repository, so the client resends the entry there (domain design 6.3).
                return PushResult.Rejected(entry, RejectionReason.MountedElsewhere,
                    "The target domain is mounted in another repository. Send the entry there.",
                    authority);
            }
            if (entry.Kind != EntryKind.Domain)
            {
                // The domain entry registers the node in the tree, so it is accepted even when
                // the authority of the domain is another repository. Every other entry belongs
                // to the repository that is the authority of its domain (domain design 1.3).
                return PushResult.Rejected(entry, RejectionReason.NotAuthoritative,
                    "This repository is not the authority for the domain of the entry.",
                    authority);
            }
        }

        // The name rules of the tree (domain design 3.3).
        var nameConflict = NameConflict(repository, entry);
        if (nameConflict is not null)
        {
            return PushResult.Rejected(entry, RejectionReason.NameConflict, nameConflict);
        }

        // A frozen domain rejects the work that arrives after the freeze (domain design 4.3).
        // The registration of the tree and the tickets that already exist are kept, so that the
        // tree stays readable and the state of the frozen domain can still be read.
        if (domainId is not null
            && entry.Kind != EntryKind.Domain
            && entry.Kind != EntryKind.Ticket
            && IsFrozen(tree, domainId))
        {
            return PushResult.Rejected(entry, RejectionReason.DomainFrozen,
                "The domain is frozen for a transfer.");
        }

        // 6. The state transition. The tower never retries and never overwrites on its own
        //    (spec 3.6).
        var version = CheckExpectedVersion(repository, entry);
        if (version is not null)
        {
            return version;
        }

        // A report that carries a claim epoch older than the current epoch of the queue item
        // is fenced out (spec 3.5).
        var claimEpoch = entry.ClaimEpoch();
        if (claimEpoch is not null && entry.TicketId is not null)
        {
            var current = repository.ClaimEpochOfTicket(entry.TicketId);
            if (current is not null && claimEpoch.Value < current.Value)
            {
                return PushResult.Rejected(entry, RejectionReason.StaleClaimEpoch,
                    $"The claim epoch {claimEpoch.Value} is older than the current epoch {current.Value} of the queue item.");
            }
        }

        var accepted = repository.Append(entry);
        return PushResult.Accepted(entry, accepted.Watermark ?? 0);
    }

    /// <summary>
    /// The optimistic concurrency of a state transition entry (spec 3.6).
    /// A state transition carries the version the client believes to be current. The tower refuses
    /// the entry when that belief does not hold, and it never retries and never overwrites on its
    /// own. A transition that carries no expected version at all is refused as well, because the
    /// client cannot have seen the current state.
    /// The check applies to the entries that carry a state transition. An entry of another kind that
    /// happens to carry an expected version is not a transition and is not guarded by it.
    /// </summary>
    /// <returns>The rejection, or null when the entry may proceed.</returns>
    private static PushResult? CheckExpectedVersion(ILedgerRepository repository, Entry entry)
    {
        if (!entry.IsStateTransition()) return null;

        if (!entry.HasWellFormedExpectedVersion())
        {
            return PushResult.Rejected(entry, RejectionReason.MissingExpectedVersion,
                "A state transition entry carries the version the client believes to be current.");
        }

        if (entry.TicketId is null)
        {
            // A transition without a target ticket changes no ticket, so there is no version to
            // compare against. The entry is malformed in that case.
            return PushResult.Rejected(entry, RejectionReason.InvalidEntry,
                "A state transition entry belongs to a ticket.");
        }

        var expected = entry.ExpectedVersion();
        var current = repository.VersionOfTicket(entry.TicketId);
        var version = new TicketVersion(current ?? TicketVersion.Initial);
        if (!version.Accepts(expected))
        {
            return PushResult.Rejected(entry, RejectionReason.VersionMismatch,
                "The expected version does not match the current version of the ticket.",
                null, expected, version.Current);
        }
        return null;
    }

    /// <summary>
    /// Whether this repository holds the authority of a domain.
    /// A repository is the single writer of a domain when the domain declares that repository as
    /// its authority (domain design 1.3). The domain entries of a repository declare the
    /// authority of the tree they build: the root of the tree names the repository that is the
    /// authority of the tree, and every domain of the tree keeps that authority until it is
    /// delegated to another repository. A domain that names another repository is therefore a
    /// domain of that repository, and this one holds only a read only replica of it.
    /// </summary>
    /// <param name="authority">The repository the domain declares as its authority.</param>
    private static bool HoldsAuthority(DomainTree tree, ILedgerRepository repository, string authority)
    {
        if (authority == repository.Descriptor().FullName()) return true;
        var root = tree.Root();
        return root is not null && authority == root.AuthorityRepository;
    }

    /// <summary>The scope of the issuing node.</summary>
    private static Scope ScopeOf(AuthenticatedCaller caller) =>
        caller.ScopeDomainIds.Count == 0
            ? Scope.FullScope()
            : new Scope(Scope.Full, caller.ScopeDomainIds);

    /// <summary>
    /// The repository that holds the authority of the domain of the entry, or null when the entry
    /// belongs to no domain or when this repository holds the authority.
    /// </summary>
    private static string? AuthorityOf(DomainTree tree, Entry entry, string? domainId)
    {
        if (entry.Kind == EntryKind.Boundary)
        {
            // A boundary entry carries the domains of both ends. The authority of the target
            // domain decides where the work belongs (domain design 6.3).
            var target = entry.Payload.ValueKind == System.Text.Json.JsonValueKind.Object
                && entry.Payload.TryGetProperty("target_domain_id", out var declared)
                && declared.ValueKind == System.Text.Json.JsonValueKind.String
                ? declared.GetString()
                : null;
            if (string.IsNullOrEmpty(target)) return null;
            var node = tree.Find(target);
            return node?.AuthorityRepository;
        }

        if (domainId is null) return null;
        var domain = tree.Find(domainId);
        return domain?.AuthorityRepository;
    }

    /// <summary>
    /// The detail of the name conflict of the entry, or null when the name is free.
    /// </summary>
    private static string? NameConflict(ILedgerRepository repository, Entry entry)
    {
        if (entry.Kind != EntryKind.Domain && entry.Kind != EntryKind.Milestone) return null;

        var slug = entry.DeclaredSlug();
        if (slug is null || slug == string.Empty)
        {
            // The root node has an empty slug and it never appears in a path.
            return null;
        }
        if (!NameRules.IsValidSlug(slug))
            return $"The slug {slug} does not match the slug grammar.";
        if (NameRules.IsReserved(slug))
            return $"The slug {slug} is reserved.";

        if (entry.Kind == EntryKind.Domain)
        {
            // A child domain may not take the slug of another child domain of its parent, nor
            // the slug of a milestone of that parent (domain design 3.3).
            var parent = entry.DeclaredParentDomainId() ?? string.Empty;
            if (NameRules.Conflicts(repository.SlugsUnder(parent), slug))
                return $"The slug {slug} is already used under the same node.";
            if (NameRules.Conflicts(repository.MilestoneSlugsOf(parent), slug))
                return $"The slug {slug} is already used by a milestone of the same node.";
            return null;
        }

        // A milestone may not take the slug of a child domain of its node. Two milestones of one
        // node may carry the same slug: only the collision of a child domain slug with a
        // milestone slug is forbidden (domain design 3.3).
        var domainId = entry.DeclaredDomainId() ?? string.Empty;
        if (NameRules.Conflicts(repository.SlugsUnder(domainId), slug))
            return $"The slug {slug} is already used by a child domain of the same node.";
        return null;
    }

    /// <summary>Whether the domain is frozen for a transfer.</summary>
    private static bool IsFrozen(DomainTree tree, string domainId)
    {
        var node = tree.Find(domainId);
        return node is not null && node.IsFrozen();
    }
}
