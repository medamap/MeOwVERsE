using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Entries;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Scope;
using MeOwVERsE.Tower.Domain.Time;
using MeOwVERsE.Tower.Domain.Visibility;

namespace MeOwVERsE.Tower.Infrastructure.Persistence;

/// <summary>
/// The SQLite implementation of the ledger of one repository.
/// The ledger is append only. The acceptance of an entry and the assignment of its watermark
/// happen inside one transaction, so two writers of the same repository never receive the same
/// watermark.
/// </summary>
public sealed class SqliteLedgerRepository : ILedgerRepository
{
    private readonly TowerDatabase _database;
    private readonly string _repository;
    private readonly IClock _clock;
    private RepositoryDescriptor? _descriptor;

    /// <summary>
    /// Creates the ledger of one repository.
    /// </summary>
    /// <param name="database">The database of the tower.</param>
    /// <param name="repository">The name of the repository, without the .mewmew suffix.</param>
    /// <param name="clock">The clock of the tower. It is authoritative for the expiry of a lease.</param>
    public SqliteLedgerRepository(TowerDatabase database, string repository, IClock clock)
    {
        _database = database;
        _repository = repository;
        _clock = clock;
    }

    /// <summary>The name of the repository, without the .mewmew suffix.</summary>
    public string Name() => _repository;

    /// <summary>The descriptor of the repository.</summary>
    public RepositoryDescriptor Descriptor()
    {
        if (_descriptor is not null) return _descriptor;
        using var command = Command("""
            SELECT * FROM repositories WHERE name = @name
            """);
        command.Parameters.AddWithValue("@name", _repository);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException($"The repository {_repository} does not exist.");
        _descriptor = ToDescriptor(reader);
        return _descriptor;
    }

    /// <summary>
    /// Creates the repository with its descriptor and its root domain node.
    /// The root node is created together with the repository (domain design 2.1). The caller
    /// supplies the identity of the root domain.
    /// </summary>
    public RepositoryDescriptor Create(string displayName, string rootDomainId, string createdBy,
        string createdAt, IReadOnlyList<string> scopeDomainIds, IReadOnlyList<string> authorityDomainIds,
        IReadOnlyList<string> protocolVersions)
    {
        var scope = scopeDomainIds.Count == 0 ? new[] { rootDomainId } : scopeDomainIds.ToArray();
        var authority = authorityDomainIds.Count == 0 ? new[] { rootDomainId } : authorityDomainIds.ToArray();

        using (var command = Command("""
            INSERT OR IGNORE INTO repositories
                (name, display_name, scope_domain_ids, authority_domain_ids, protocol_versions,
                 parent_repository, created_by, created_at, head_watermark, claim_epoch)
            VALUES (@name, @display_name, @scope, @authority, @versions, NULL, @created_by, @created_at, 0, 0)
            """))
        {
            command.Parameters.AddWithValue("@name", _repository);
            command.Parameters.AddWithValue("@display_name", displayName);
            command.Parameters.AddWithValue("@scope", JsonSerializer.Serialize(scope));
            command.Parameters.AddWithValue("@authority", JsonSerializer.Serialize(authority));
            command.Parameters.AddWithValue("@versions", JsonSerializer.Serialize(protocolVersions));
            command.Parameters.AddWithValue("@created_by", createdBy);
            command.Parameters.AddWithValue("@created_at", createdAt);
            command.ExecuteNonQuery();
        }

        using (var command = Command("""
            INSERT OR IGNORE INTO domain_nodes
                (repository, domain_id, parent_domain_id, slug, display_name, state, authority_repository)
            VALUES (@repository, @domain_id, NULL, '', @display_name, @state, @authority)
            """))
        {
            command.Parameters.AddWithValue("@repository", _repository);
            command.Parameters.AddWithValue("@domain_id", rootDomainId);
            command.Parameters.AddWithValue("@display_name", displayName);
            command.Parameters.AddWithValue("@state", DomainNode.StateActive);
            command.Parameters.AddWithValue("@authority", _repository + ".mewmew");
            command.ExecuteNonQuery();
        }

        _descriptor = null;
        return Descriptor();
    }

    /// <summary>The entries of the ledger after the given watermark, ordered by watermark.</summary>
    public IReadOnlyList<Entry> EntriesAfter(int since)
    {
        using var command = Command("""
            SELECT * FROM entries WHERE repository = @repository AND watermark > @since ORDER BY watermark
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@since", since);
        var entries = new List<Entry>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) entries.Add(ToEntry(reader));
        return entries;
    }

    /// <summary>The entry with the given id, or null when the ledger does not hold it.</summary>
    public Entry? FindById(string id)
    {
        using var command = Command("""
            SELECT * FROM entries WHERE repository = @repository AND id = @id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToEntry(reader) : null;
    }

    /// <summary>Adds an entry to the ledger and assigns it the next watermark.</summary>
    public Entry Append(Entry entry) => _database.Transaction(() =>
    {
        using (var command = Command("""
            UPDATE repositories SET head_watermark = head_watermark + 1 WHERE name = @name
            """))
        {
            command.Parameters.AddWithValue("@name", _repository);
            command.ExecuteNonQuery();
        }

        int watermark;
        using (var command = Command("""
            SELECT head_watermark FROM repositories WHERE name = @name
            """))
        {
            command.Parameters.AddWithValue("@name", _repository);
            watermark = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        var domainId = DomainOfEntry(entry);
        using (var command = Command("""
            INSERT INTO entries
                (repository, id, watermark, kind, ticket_id, actor_id, created_at, payload, sha256, domain_id)
            VALUES (@repository, @id, @watermark, @kind, @ticket_id, @actor_id, @created_at, @payload, @sha256, @domain_id)
            """))
        {
            command.Parameters.AddWithValue("@repository", _repository);
            command.Parameters.AddWithValue("@id", entry.Id);
            command.Parameters.AddWithValue("@watermark", watermark);
            command.Parameters.AddWithValue("@kind", entry.Kind);
            command.Parameters.AddWithValue("@ticket_id", (object?)entry.TicketId ?? DBNull.Value);
            command.Parameters.AddWithValue("@actor_id", (object?)entry.ActorId ?? DBNull.Value);
            command.Parameters.AddWithValue("@created_at", (object?)entry.CreatedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("@payload", entry.Payload.GetRawText());
            command.Parameters.AddWithValue("@sha256", entry.Sha256);
            command.Parameters.AddWithValue("@domain_id", (object?)domainId ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        RecordNames(entry);
        RecordDomainState(entry);
        RecordTicket(entry);
        RecordVisibilityRule(entry);
        RecordStateTransition(entry);

        return new Entry(entry.Id, entry.Kind, entry.TicketId, entry.ActorId, entry.CreatedAt,
            entry.Payload, entry.Sha256, watermark);
    });

    /// <summary>The current head watermark of the repository.</summary>
    public int HeadWatermark()
    {
        using var command = Command("""
            SELECT head_watermark FROM repositories WHERE name = @name
            """);
        command.Parameters.AddWithValue("@name", _repository);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <summary>The domain tree of the repository.</summary>
    public DomainTree DomainTree()
    {
        using var command = Command("""
            SELECT * FROM domain_nodes WHERE repository = @repository
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        var nodes = new List<DomainNode>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            nodes.Add(new DomainNode(
                reader.GetString(reader.GetOrdinal("domain_id")),
                reader.IsDBNull(reader.GetOrdinal("parent_domain_id"))
                    ? null
                    : reader.GetString(reader.GetOrdinal("parent_domain_id")),
                reader.GetString(reader.GetOrdinal("slug")),
                reader.GetString(reader.GetOrdinal("display_name")),
                reader.GetString(reader.GetOrdinal("state")),
                reader.GetString(reader.GetOrdinal("authority_repository"))));
        }
        return new DomainTree(nodes);
    }

    /// <summary>The domain a ticket belongs to, or null when the ticket is not known.</summary>
    public string? DomainOfTicket(string ticketId)
    {
        using var command = Command("""
            SELECT domain_id FROM ticket_domains WHERE repository = @repository AND ticket_id = @ticket_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    /// <summary>The domain an entry belongs to, or null when the entry belongs to no domain.</summary>
    public string? DomainOfEntry(Entry entry)
    {
        // The attribution follows the table of the domain design 2.3.
        if (entry.Kind == EntryKind.Domain) return entry.DeclaredDomainId();
        var declared = entry.DeclaredDomainId();
        if (declared is not null) return declared;
        if (entry.Kind == EntryKind.Boundary)
        {
            // A boundary entry belongs to both of its domains. The tower records the source
            // domain; the target is resolved when the authority is inspected.
            if (entry.Payload.ValueKind == JsonValueKind.Object
                && entry.Payload.TryGetProperty("source_domain_id", out var source)
                && source.ValueKind == JsonValueKind.String)
                return source.GetString();
            return null;
        }
        if (entry.Kind == EntryKind.Node || entry.Kind == EntryKind.Event) return null;
        if (entry.TicketId is not null) return DomainOfTicket(entry.TicketId);
        return null;
    }

    /// <summary>
    /// The current version of a ticket, or null when the ticket is not known.
    /// </summary>
    public int? VersionOfTicket(string ticketId)
    {
        using var command = Command("""
            SELECT version FROM ticket_domains WHERE repository = @repository AND ticket_id = @ticket_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Moves a ticket to its next version.
    /// The version only moves forward: a transition that the tower accepted moves the ticket to the
    /// next version and never back (spec 3.6).
    /// </summary>
    public void AdvanceTicketVersion(string ticketId)
    {
        using var command = Command("""
            UPDATE ticket_domains SET version = version + 1
              WHERE repository = @repository AND ticket_id = @ticket_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        command.ExecuteNonQuery();
    }

    /// <summary>The current claim epoch of a ticket, or null when the ticket is not known.</summary>
    public int? ClaimEpochOfTicket(string ticketId)
    {
        using var command = Command("""
            SELECT claim_epoch FROM ticket_domains WHERE repository = @repository AND ticket_id = @ticket_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <summary>Records the claim epoch of a ticket.</summary>
    public void RecordClaimEpochOfTicket(string ticketId, int claimEpoch)
    {
        // The epoch of a ticket only moves forward: a claim that carries an older epoch never
        // takes the place of a newer one (spec 3.5).
        using var command = Command("""
            UPDATE ticket_domains SET claim_epoch = @epoch
              WHERE repository = @repository AND ticket_id = @ticket_id AND claim_epoch < @epoch
            """);
        command.Parameters.AddWithValue("@epoch", claimEpoch);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        command.ExecuteNonQuery();
    }

    /// <summary>The slugs that are already used under the given parent node by child domains.</summary>
    public IReadOnlySet<string> SlugsUnder(string parentDomainId)
    {
        using var command = Command("""
            SELECT slug FROM names WHERE repository = @repository AND parent_id = @parent AND kind = @kind
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@parent", parentDomainId);
        command.Parameters.AddWithValue("@kind", EntryKind.Domain);
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read()) slugs.Add(reader.GetString(0));
        return slugs;
    }

    /// <summary>The slugs of the milestones that belong to the given domain.</summary>
    public IReadOnlySet<string> MilestoneSlugsOf(string domainId)
    {
        using var command = Command("""
            SELECT slug FROM names WHERE repository = @repository AND parent_id = @parent AND kind = @kind
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@parent", domainId);
        command.Parameters.AddWithValue("@kind", EntryKind.Milestone);
        var slugs = new HashSet<string>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read()) slugs.Add(reader.GetString(0));
        return slugs;
    }

    /// <summary>The visibility rules the ledger holds.</summary>
    public IReadOnlyList<VisibilityRule> VisibilityRules()
    {
        using var command = Command("""
            SELECT * FROM visibility_rules WHERE repository = @repository ORDER BY ordinal
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        var rules = new List<VisibilityRule>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rules.Add(new VisibilityRule(
                new VisibilitySubject(reader.GetString(reader.GetOrdinal("subject_type")),
                    reader.GetString(reader.GetOrdinal("subject_value"))),
                reader.GetString(reader.GetOrdinal("value"))));
        }
        return rules;
    }

    /// <summary>
    /// The milestone entries of the ledger, ordered by watermark.
    /// The projection of the front reads the milestones from here.
    /// </summary>
    public IReadOnlyList<Entry> Milestones() => EntriesOfKind(EntryKind.Milestone);

    /// <summary>
    /// The ticket entries of the ledger, ordered by watermark.
    /// The projection of the front reads the tickets from here.
    /// </summary>
    public IReadOnlyList<Entry> Tickets() => EntriesOfKind(EntryKind.Ticket);

    /// <summary>
    /// The entries of the ledger of one kind, ordered by watermark.
    /// </summary>
    private IReadOnlyList<Entry> EntriesOfKind(string kind)
    {
        using var command = Command("""
            SELECT * FROM entries WHERE repository = @repository AND kind = @kind ORDER BY watermark
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@kind", kind);
        var entries = new List<Entry>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) entries.Add(ToEntry(reader));
        return entries;
    }

    /// <summary>
    /// The state of a ticket, or an empty string when the ledger holds none.
    /// The latest transition wins, because the front shows the state the work is in now.
    /// </summary>
    public string StateOfTicket(string ticketId)
    {
        var state = string.Empty;
        foreach (var entry in EntriesOfTicket(ticketId))
        {
            var candidate = TextOf(entry, "status") ?? TextOf(entry, "state");
            if (!string.IsNullOrEmpty(candidate)) state = candidate;
        }
        return state;
    }

    /// <summary>
    /// The milestone of a ticket, or null when the ticket names none.
    /// The latest entry that names one wins.
    /// </summary>
    public string? MilestoneOfTicket(string ticketId)
    {
        string? milestone = null;
        foreach (var entry in EntriesOfTicket(ticketId))
        {
            var candidate = TextOf(entry, "milestone");
            if (!string.IsNullOrEmpty(candidate)) milestone = candidate;
        }
        return milestone;
    }

    /// <summary>
    /// The labels of a ticket.
    /// The labels are collected from every entry of the ticket, in the order they appear.
    /// </summary>
    public IReadOnlyList<string> LabelsOfTicket(string ticketId)
    {
        var labels = new List<string>();
        foreach (var entry in EntriesOfTicket(ticketId))
        {
            if (entry.Payload.ValueKind != JsonValueKind.Object) continue;
            if (!entry.Payload.TryGetProperty("labels", out var declared)) continue;
            if (declared.ValueKind != JsonValueKind.Array) continue;
            foreach (var label in declared.EnumerateArray())
            {
                if (label.ValueKind != JsonValueKind.String) continue;
                var value = label.GetString();
                if (string.IsNullOrEmpty(value)) continue;
                if (!labels.Contains(value, StringComparer.Ordinal)) labels.Add(value);
            }
        }
        return labels;
    }

    /// <summary>The entries of the ledger that belong to the given ticket, ordered by watermark.</summary>
    private IReadOnlyList<Entry> EntriesOfTicket(string ticketId)
    {
        using var command = Command("""
            SELECT * FROM entries WHERE repository = @repository AND ticket_id = @ticket_id ORDER BY watermark
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket_id", ticketId);
        var entries = new List<Entry>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) entries.Add(ToEntry(reader));
        return entries;
    }

    /// <summary>Reads a text member of the payload of an entry.</summary>
    private static string? TextOf(Entry entry, string name)
    {
        if (entry.Payload.ValueKind != JsonValueKind.Object) return null;
        if (!entry.Payload.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>The queue items of the ledger, ordered by watermark.</summary>
    public IReadOnlyList<Entry> QueueItems()
    {        using var command = Command("""
            SELECT * FROM entries WHERE repository = @repository AND kind = @kind ORDER BY watermark
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@kind", EntryKind.QueueItem);
        var items = new List<Entry>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) items.Add(ToEntry(reader));
        return items;
    }

    /// <summary>The lease the actor holds at the given instant, or null when it holds none.</summary>
    public Lease? FindActiveLease(string actorId, DateTimeOffset now)
    {
        using var command = Command("""
            SELECT * FROM leases
              WHERE repository = @repository AND claimed_by = @actor AND state = 'active'
                AND expires_at > @now
              ORDER BY expires_at DESC
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@actor", actorId);
        command.Parameters.AddWithValue("@now", Timestamps.Format(now));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToLease(reader) : null;
    }

    /// <summary>
    /// The leases the actor holds at the given instant.
    /// An actor may hold more than one lease: it may work on several work items at the same time.
    /// The dequeue answers with the lease of the work item that matches the destination of the
    /// request, so the whole set is needed.
    /// </summary>
    public IReadOnlyList<Lease> ActiveLeasesOf(string actorId, DateTimeOffset now)
    {
        using var command = Command("""
            SELECT * FROM leases
              WHERE repository = @repository AND claimed_by = @actor AND state = 'active'
                AND expires_at > @now
              ORDER BY queue_item_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@actor", actorId);
        command.Parameters.AddWithValue("@now", Timestamps.Format(now));
        var leases = new List<Lease>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) leases.Add(ToLease(reader));
        return leases;
    }

    /// <summary>
    /// The lease of the queue item, or null when the item has no lease at all.
    /// Unlike FindActiveLease this does not judge the expiry: the caller needs the lease of the
    /// item itself, not the lease the actor happens to hold.
    /// </summary>
    public Lease? LeaseOf(string queueItemId)
    {
        using var command = Command("""
            SELECT * FROM leases WHERE repository = @repository AND queue_item_id = @item
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", queueItemId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToLease(reader) : null;
    }

    /// <summary>
    /// The lease of the queue item when it is still valid at the given instant.
    /// The method answers whether the item is claimed at that instant. The two answers are asked
    /// apart because the lease-extend operation must refuse an expired lease, while the dequeue
    /// must let the item return to the queue.
    /// </summary>
    public Lease? ActiveLeaseOf(string queueItemId, DateTimeOffset now)
    {
        using var command = Command("""
            SELECT * FROM leases
              WHERE repository = @repository AND queue_item_id = @item
                AND state = 'active' AND expires_at > @now
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", queueItemId);
        command.Parameters.AddWithValue("@now", Timestamps.Format(now));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToLease(reader) : null;
    }

    /// <summary>Whether the queue item holds a lease that is still valid at the given instant.</summary>
    public bool HasActiveLease(string queueItemId, DateTimeOffset now)
    {
        using var command = Command("""
            SELECT 1 FROM leases
              WHERE repository = @repository AND queue_item_id = @item
                AND state = 'active' AND expires_at > @now LIMIT 1
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", queueItemId);
        command.Parameters.AddWithValue("@now", Timestamps.Format(now));
        return command.ExecuteScalar() is not null;
    }

    /// <summary>The claim entry that belongs to the lease of the queue item.</summary>
    public Entry? ClaimOf(string queueItemId)
    {
        using var command = Command("""
            SELECT claim_entry_id FROM leases WHERE repository = @repository AND queue_item_id = @item
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", queueItemId);
        var value = command.ExecuteScalar();
        if (value is null or DBNull) return null;
        return FindById(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
    }

    /// <summary>Grants the lease of a queue item.</summary>
    public void GrantLease(Lease lease)
    {
        using var command = Command("""
            INSERT INTO leases
                (repository, queue_item_id, claimed_by, claim_epoch, expires_at, claim_entry_id, state)
            VALUES (@repository, @item, @actor, @epoch, @expires, NULL, 'active')
            ON CONFLICT (repository, queue_item_id) DO UPDATE SET
                claimed_by = excluded.claimed_by,
                claim_epoch = excluded.claim_epoch,
                expires_at = excluded.expires_at,
                claim_entry_id = excluded.claim_entry_id,
                state = excluded.state
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", lease.QueueItemId);
        command.Parameters.AddWithValue("@actor", lease.ClaimedBy);
        command.Parameters.AddWithValue("@epoch", lease.ClaimEpoch);
        command.Parameters.AddWithValue("@expires", Timestamps.Format(lease.ExpiresAt));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Moves the deadline of a lease forward.
    /// The holder and the claim epoch stay what they are: an extension is not a new claim
    /// (spec 3.5). The update only touches the row of the lease that is still active and whose
    /// holder and epoch are the ones the caller read, so that a lease that expired in the
    /// meantime is not revived by a stale extension.
    /// </summary>
    public void ExtendLease(Lease lease)
    {
        using var command = Command("""
            UPDATE leases SET expires_at = @expires
              WHERE repository = @repository AND queue_item_id = @item
                AND state = 'active' AND claimed_by = @actor AND claim_epoch = @epoch
            """);
        command.Parameters.AddWithValue("@expires", Timestamps.Format(lease.ExpiresAt));
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", lease.QueueItemId);
        command.Parameters.AddWithValue("@actor", lease.ClaimedBy);
        command.Parameters.AddWithValue("@epoch", lease.ClaimEpoch);
        command.ExecuteNonQuery();
    }

    /// <summary>Records the claim entry that belongs to the lease of a queue item.</summary>
    public void AttachClaim(string queueItemId, string claimEntryId)
    {
        using var command = Command("""
            UPDATE leases SET claim_entry_id = @claim
              WHERE repository = @repository AND queue_item_id = @item
            """);
        command.Parameters.AddWithValue("@claim", claimEntryId);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@item", queueItemId);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Expires the leases of the repository. It is the test hook of the lease expiry case.
    /// The tower clock is authoritative for the expiry of a lease (spec 4.3). The hook stands in
    /// for the passage of the time: it expires every lease the repository holds, as if the clock
    /// had moved forward far enough for all of them to have expired. The clock of the host cannot
    /// be moved, so the hook moves the deadlines instead.
    /// The hook expires every lease and not only the ones that would have expired after one lease
    /// duration: a lease that has been extended reaches further into the future, and the hook has
    /// to be able to expire that one as well.
    /// </summary>
    public int ExpireLeases(DateTimeOffset now)
    {
        using var command = Command("""
            UPDATE leases SET state = 'expired'
              WHERE repository = @repository AND state = 'active'
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        return command.ExecuteNonQuery();
    }

    /// <summary>The next claim epoch of the repository.</summary>
    public int NextClaimEpoch() => _database.Transaction(() =>
    {
        using (var update = Command("""
            UPDATE repositories SET claim_epoch = claim_epoch + 1 WHERE name = @name
            """))
        {
            update.Parameters.AddWithValue("@name", _repository);
            update.ExecuteNonQuery();
        }
        using var select = Command("""
            SELECT claim_epoch FROM repositories WHERE name = @name
            """);
        select.Parameters.AddWithValue("@name", _repository);
        return Convert.ToInt32(select.ExecuteScalar(), CultureInfo.InvariantCulture);
    });

    /// <summary>
    /// Selects the oldest unclaimed queue item and attaches a lease to it, atomically.
    /// The whole work happens inside one transaction. The candidate is read, the claim epoch is
    /// assigned, the claim entry is appended and the lease is granted, and either all of it
    /// happens or none of it does. There is therefore no window in which two towers could read
    /// the same candidate and both claim it (spec 3.5: the selection is atomic).
    /// The candidate is read from the ledger with the leases joined in, so that the read and the
    /// write see one state of the ledger. The write of the lease is guarded by the same
    /// transaction, so a second writer that waits for the lock finds the item already leased and
    /// moves on to the next candidate.
    /// </summary>
    /// <param name="claimFactory">Builds the claim entry from the candidate and the claim epoch.</param>
    /// <param name="isCandidate">Decides whether a queue item is a candidate.</param>
    /// <returns>The candidate, the lease and the claim, or null when there is no candidate.</returns>
    public ClaimResult? ClaimOldestCandidate(Func<Entry, int, Entry> claimFactory,
        Func<Entry, bool> isCandidate) =>
        // The transaction is immediate: it takes the write lock before the candidate is read, so
        // a second writer waits for this one to finish and then reads the state this one left
        // behind. A deferred transaction would take the lock at the first write, and two writers
        // would read the same candidate in between.
        _database.ImmediateTransaction(() =>
        {
            // The tower clock is authoritative for the expiry of a lease (spec 4.3). The instant
            // is read once, so that the candidate selection and the deadline of the lease that
            // is granted are judged by the same instant.
            var now = _clock.Now();

            // The candidate is looked up with the lease joined in. Only the items that no valid
            // lease covers are candidates: an expired lease returns the item to the queue
            // (spec 3.5), and the tower clock decides the expiry (spec 4.3).
            var candidates = new List<Entry>();
            using (var command = Command("""
                SELECT e.* FROM entries e
                  WHERE e.repository = @repository AND e.kind = @kind
                    AND NOT EXISTS (
                        SELECT 1 FROM leases l
                          WHERE l.repository = e.repository AND l.queue_item_id = e.id
                            AND l.state = 'active' AND l.expires_at > @now)
                  ORDER BY e.watermark
                """))
            {
                command.Parameters.AddWithValue("@repository", _repository);
                command.Parameters.AddWithValue("@kind", EntryKind.QueueItem);
                command.Parameters.AddWithValue("@now", Timestamps.Format(now));
                using var reader = command.ExecuteReader();
                while (reader.Read()) candidates.Add(ToEntry(reader));
            }

            foreach (var candidate in candidates)
            {
                if (!isCandidate(candidate)) continue;

                // The epoch is assigned inside the transaction, so two claims never share it.
                var epoch = NextClaimEpoch();
                var claim = claimFactory(candidate, epoch);
                var accepted = Append(claim);

                var lease = new Lease(candidate.Id, claim.ActorId ?? string.Empty, epoch,
                    now.AddSeconds(Lease.DurationSeconds));
                GrantLease(lease);
                AttachClaim(candidate.Id, accepted.Id);

                if (candidate.TicketId is not null)
                {
                    // The claim epoch of the ticket moves with the claim, so that a report that
                    // carries an older epoch is fenced out (spec 3.5).
                    RecordClaimEpochOfTicket(candidate.TicketId, epoch);
                }

                return new ClaimResult(candidate, lease, accepted);
            }

            return null;
        });

    /// <summary>
    /// Records the names the tree uses, so that a collision is found at the registration.
    /// </summary>
    private void RecordNames(Entry entry)
    {
        var slug = entry.DeclaredSlug();
        if (slug is null || slug == string.Empty) return;

        if (entry.Kind == EntryKind.Domain)
        {
            var parent = entry.DeclaredParentDomainId() ?? string.Empty;
            RecordName(parent, slug, EntryKind.Domain);
            return;
        }
        if (entry.Kind == EntryKind.Milestone)
        {
            var domain = entry.DeclaredDomainId() ?? string.Empty;
            RecordName(domain, slug, EntryKind.Milestone);
        }
    }

    /// <summary>Records one name of the tree.</summary>
    private void RecordName(string parent, string slug, string kind)
    {
        using var command = Command("""
            INSERT OR IGNORE INTO names (repository, parent_id, slug, kind)
            VALUES (@repository, @parent, @slug, @kind)
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@parent", parent);
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@kind", kind);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Records the state of the domain, so that a frozen domain is known.
    /// </summary>
    private void RecordDomainState(Entry entry)
    {
        if (entry.Kind != EntryKind.Domain) return;
        var domainId = entry.DeclaredDomainId();
        if (domainId is null) return;

        var state = entry.DeclaredState() ?? DomainNode.StateActive;
        var slug = entry.DeclaredSlug() ?? string.Empty;
        var displayName = entry.Payload.ValueKind == JsonValueKind.Object
            && entry.Payload.TryGetProperty("display_name", out var declared)
            && declared.ValueKind == JsonValueKind.String
            ? declared.GetString() ?? string.Empty
            : string.Empty;
        var authority = entry.DeclaredAuthorityRepository() ?? (_repository + ".mewmew");
        var parent = entry.DeclaredParentDomainId();

        using (var command = Command("""
            INSERT INTO domain_nodes
                (repository, domain_id, parent_domain_id, slug, display_name, state, authority_repository)
            VALUES (@repository, @domain_id, @parent, @slug, @display_name, @state, @authority)
            ON CONFLICT (repository, domain_id) DO UPDATE SET
                parent_domain_id = excluded.parent_domain_id,
                slug = excluded.slug,
                display_name = excluded.display_name,
                state = excluded.state,
                authority_repository = excluded.authority_repository
            """))
        {
            command.Parameters.AddWithValue("@repository", _repository);
            command.Parameters.AddWithValue("@domain_id", domainId);
            command.Parameters.AddWithValue("@parent", (object?)parent ?? DBNull.Value);
            command.Parameters.AddWithValue("@slug", slug);
            command.Parameters.AddWithValue("@display_name", displayName);
            command.Parameters.AddWithValue("@state", state);
            command.Parameters.AddWithValue("@authority", authority);
            command.ExecuteNonQuery();
        }

        if (parent is null)
        {
            // The repository is created with a placeholder root whose identity is derived from
            // the name of the repository. A domain entry that declares itself the root takes
            // that place, so that the tree has exactly one root (domain design 2.1).
            RemovePlaceholderRoot(domainId);
        }
    }

    /// <summary>
    /// Removes the placeholder root of the repository, unless it is the domain itself.
    /// The placeholder root is the node the repository was created with. Its identity is derived
    /// from the name of the repository, so it is never the identity of a domain the clients use.
    /// </summary>
    /// <param name="rootDomainId">The identity of the domain that declares itself the root.</param>
    private void RemovePlaceholderRoot(string rootDomainId)
    {
        var placeholder = SqliteRepositoryRegistry.RootDomainIdOf(_repository);
        if (placeholder == rootDomainId) return;
        using var command = Command("""
            DELETE FROM domain_nodes
              WHERE repository = @repository AND domain_id = @domain AND parent_domain_id IS NULL
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@domain", placeholder);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Records the domain of a ticket and the version of its state.
    /// The definition entry of a ticket registers the ticket. The conflict clause updates the
    /// domain only, so that re-pushing a ticket definition does not reset the version the state
    /// transitions have moved (spec 3.6).
    /// </summary>
    private void RecordTicket(Entry entry)
    {
        if (entry.Kind != EntryKind.Ticket || entry.TicketId is null) return;
        var domainId = entry.DeclaredDomainId();
        if (domainId is null) return;

        using var command = Command("""
            INSERT INTO ticket_domains (repository, ticket_id, domain_id, version, claim_epoch)
            VALUES (@repository, @ticket, @domain, 1, 0)
            ON CONFLICT (repository, ticket_id) DO UPDATE SET domain_id = excluded.domain_id
            """);
        command.Parameters.AddWithValue("@repository", _repository);
        command.Parameters.AddWithValue("@ticket", entry.TicketId);
        command.Parameters.AddWithValue("@domain", domainId);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Moves the ticket of an accepted state transition to its next version.
    /// The tower is the authority of the state transition (spec 4.1), so the version of the ticket
    /// moves when the tower records the transition. The move happens in the same transaction as the
    /// append, so a version and the transition that caused it are recorded together or not at all.
    /// A transition whose ticket the ledger does not know changes no version: the ticket is
    /// registered by its own ticket entry, and a transition that arrives before it is not a
    /// transition of a known state.
    /// </summary>
    private void RecordStateTransition(Entry entry)
    {
        if (!EntryKind.IsStateTransition(entry.Kind) || entry.TicketId is null) return;
        AdvanceTicketVersion(entry.TicketId);
    }

    /// <summary>
    /// Records a visibility rule the ledger carries.
    /// </summary>
    private void RecordVisibilityRule(Entry entry)
    {
        if (entry.Kind != EntryKind.VisibilityRule) return;
        if (entry.Payload.ValueKind != JsonValueKind.Object) return;
        if (!entry.Payload.TryGetProperty("subject", out var subject)
            || subject.ValueKind != JsonValueKind.Object) return;
        if (!entry.Payload.TryGetProperty("value", out var value)
            || value.ValueKind != JsonValueKind.String) return;

        var type = subject.TryGetProperty("type", out var declaredType)
            && declaredType.ValueKind == JsonValueKind.String
            ? declaredType.GetString() ?? string.Empty
            : string.Empty;
        var subjectValue = subject.TryGetProperty("value", out var declaredValue)
            && declaredValue.ValueKind == JsonValueKind.String
            ? declaredValue.GetString() ?? string.Empty
            : string.Empty;

        int ordinal;
        using (var command = Command("""
            SELECT COALESCE(MAX(ordinal), 0) + 1 FROM visibility_rules WHERE repository = @repository
            """))
        {
            command.Parameters.AddWithValue("@repository", _repository);
            ordinal = Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        using var insert = Command("""
            INSERT INTO visibility_rules
                (repository, ordinal, subject_type, subject_value, value)
            VALUES (@repository, @ordinal, @type, @subject, @value)
            """);        insert.Parameters.AddWithValue("@repository", _repository);
        insert.Parameters.AddWithValue("@ordinal", ordinal);
        insert.Parameters.AddWithValue("@type", type);
        insert.Parameters.AddWithValue("@subject", subjectValue);
        insert.Parameters.AddWithValue("@value", value.GetString() ?? string.Empty);
        insert.ExecuteNonQuery();
    }

    /// <summary>Creates a command on the connection of the tower.</summary>
    private SqliteCommand Command(string sql)
    {
        var command = _database.Connection().CreateCommand();
        command.CommandText = sql;
        return command;
    }

    /// <summary>Builds the descriptor of a repository out of its row.</summary>
    private static RepositoryDescriptor ToDescriptor(SqliteDataReader reader)
    {
        string Text(string column) => reader.GetString(reader.GetOrdinal(column));
        return new RepositoryDescriptor(
            Text("name"),
            Text("display_name"),
            DecodeList(Text("scope_domain_ids")),
            DecodeList(Text("authority_domain_ids")),
            DecodeList(Text("protocol_versions")),
            Text("created_by"),
            Text("created_at"),
            reader.IsDBNull(reader.GetOrdinal("parent_repository"))
                ? null
                : reader.GetString(reader.GetOrdinal("parent_repository")));
    }

    /// <summary>Reads an entry from a row of the entries table.</summary>
    private static Entry ToEntry(SqliteDataReader reader)
    {
        var payloadText = reader.GetString(reader.GetOrdinal("payload"));
        var payload = payloadText.Trim() == string.Empty
            ? Entry.ParseObject("{}")
            : Entry.ParseObject(payloadText);
        return new Entry(
            reader.GetString(reader.GetOrdinal("id")),
            reader.GetString(reader.GetOrdinal("kind")),
            reader.IsDBNull(reader.GetOrdinal("ticket_id"))
                ? null
                : reader.GetString(reader.GetOrdinal("ticket_id")),
            reader.IsDBNull(reader.GetOrdinal("actor_id"))
                ? null
                : reader.GetString(reader.GetOrdinal("actor_id")),
            reader.IsDBNull(reader.GetOrdinal("created_at"))
                ? null
                : reader.GetString(reader.GetOrdinal("created_at")),
            payload,
            reader.GetString(reader.GetOrdinal("sha256")),
            reader.GetInt32(reader.GetOrdinal("watermark")));
    }

    /// <summary>Reads a lease from a row of the leases table.</summary>
    private static Lease ToLease(SqliteDataReader reader) => new(
        reader.GetString(reader.GetOrdinal("queue_item_id")),
        reader.GetString(reader.GetOrdinal("claimed_by")),
        reader.GetInt32(reader.GetOrdinal("claim_epoch")),
        Timestamps.Parse(reader.GetString(reader.GetOrdinal("expires_at"))));

    /// <summary>
    /// Decodes a list of strings a column stores as JSON.
    /// </summary>
    public static IReadOnlyList<string> DecodeList(string json)
    {
        if (json.Trim() == string.Empty) return Array.Empty<string>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            var values = new List<string>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String) values.Add(item.GetString() ?? string.Empty);
            }
            return values;
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }
}
