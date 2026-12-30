using System.Text.Json;

namespace MeOwVERsE.Tower.Domain.Entries;

/// <summary>
/// An entry of the ledger.
/// The entry is the unit the tower stores. Its identity is the pair of its id and the sha256 of
/// the canonical form of its payload (spec 2.3). The watermark is assigned by the tower when the
/// entry is accepted and is absent in an entry that is being pushed.
/// </summary>
public sealed class Entry
{
    /// <summary>
    /// Creates an entry.
    /// </summary>
    /// <param name="id">The identity of the entry.</param>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="ticketId">The ticket the entry belongs to, when it has one.</param>
    /// <param name="actorId">The actor that issued the entry.</param>
    /// <param name="createdAt">The instant the entry was issued at.</param>
    /// <param name="payload">The kind specific content.</param>
    /// <param name="sha256">The sha256 of the canonical form of the payload.</param>
    /// <param name="watermark">The watermark the tower assigned, when it accepted the entry.</param>
    /// <param name="payloadIsObject">
    /// Whether the payload of the entry is a JSON object. An entry that carries a payload that is
    /// not an object is malformed, so the fact is carried with the entry.
    /// </param>
    public Entry(string id, string kind, string? ticketId, string? actorId, string? createdAt,
        JsonElement payload, string sha256, int? watermark = null, bool payloadIsObject = true)
    {
        Id = id;
        Kind = kind;
        TicketId = ticketId;
        ActorId = actorId;
        CreatedAt = createdAt;
        Payload = payload;
        Sha256 = sha256;
        Watermark = watermark;
        PayloadIsObject = payloadIsObject;
    }

    /// <summary>The identity of the entry.</summary>
    public string Id { get; }

    /// <summary>The kind of the entry.</summary>
    public string Kind { get; }

    /// <summary>The ticket the entry belongs to, when it has one.</summary>
    public string? TicketId { get; }

    /// <summary>The actor that issued the entry.</summary>
    public string? ActorId { get; }

    /// <summary>The instant the entry was issued at.</summary>
    public string? CreatedAt { get; }

    /// <summary>The kind specific content.</summary>
    public JsonElement Payload { get; }

    /// <summary>The sha256 of the canonical form of the payload.</summary>
    public string Sha256 { get; }

    /// <summary>The watermark the tower assigned, when it accepted the entry.</summary>
    public int? Watermark { get; }

    /// <summary>Whether the payload of the entry is a JSON object.</summary>
    public bool PayloadIsObject { get; }

    /// <summary>
    /// Reads an entry from the wire form. The wire form of an entry is the entry itself without
    /// the watermark. An entry whose shape the tower cannot accept is not refused here: it becomes
    /// an entry that the inspection of the push rejects with the reason invalid_entry, so that one
    /// malformed entry does not fail the whole batch (spec 3.3).
    /// </summary>
    public static Entry FromWire(JsonElement wire)
    {
        JsonElement payload;
        var payloadIsObject = false;
        if (wire.TryGetProperty("payload", out var declared))
        {
            payload = declared.Clone();
            payloadIsObject = declared.ValueKind == JsonValueKind.Object;
        }
        else
        {
            payload = ParseObject("{}");
        }
        return new Entry(
            Text(wire, "id") ?? string.Empty,
            Text(wire, "kind") ?? string.Empty,
            Text(wire, "ticket_id"),
            Text(wire, "actor_id"),
            Text(wire, "created_at"),
            payload,
            (Text(wire, "sha256") ?? string.Empty).ToLowerInvariant(),
            payloadIsObject: payloadIsObject);
    }

    /// <summary>
    /// The wire form of the entry. The watermark is present only when the tower assigned it.
    /// </summary>
    public Dictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = Id,
            ["kind"] = Kind,
            ["payload"] = Payload.Clone(),
            ["sha256"] = Sha256
        };
        if (TicketId is not null) wire["ticket_id"] = TicketId;
        if (ActorId is not null) wire["actor_id"] = ActorId;
        if (CreatedAt is not null) wire["created_at"] = CreatedAt;
        if (Watermark is not null) wire["watermark"] = Watermark.Value;
        return wire;
    }

    /// <summary>The domain the entry declares in its own payload.</summary>
    public string? DeclaredDomainId() => Text(Payload, "domain_id");

    /// <summary>The slug the entry declares in its own payload.</summary>
    public string? DeclaredSlug() => Text(Payload, "slug");

    /// <summary>The parent domain the entry declares in its own payload.</summary>
    public string? DeclaredParentDomainId() => Text(Payload, "parent_domain_id");

    /// <summary>The authoritative repository the entry declares in its own payload.</summary>
    public string? DeclaredAuthorityRepository() => Text(Payload, "authority_repository");

    /// <summary>
    /// The expected version the entry carries, when it carries one.
    /// The expected version of a state transition is the version the client believes to be current
    /// (spec 3.6). It travels in the payload of the entry, because the payload is what the sha256
    /// covers: the expected version is part of the content of the transition and therefore part of
    /// its identity.
    /// </summary>
    public int? ExpectedVersion() => Integer(Payload, "expected_version");

    /// <summary>
    /// Whether the entry is a state transition, which is the kind that carries an expected version.
    /// </summary>
    public bool IsStateTransition() => EntryKind.IsStateTransition(Kind);

    /// <summary>
    /// Whether the entry carries a well formed expected version.
    /// A state transition entry carries the version its client believes to be current (spec 3.6).
    /// The member must be an integer: a value of another type is a malformed entry, not a missing
    /// expected version, because the client did send the member.
    /// </summary>
    public bool HasWellFormedExpectedVersion()
    {
        if (Payload.ValueKind != JsonValueKind.Object) return false;
        if (!Payload.TryGetProperty("expected_version", out var value)) return false;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _);
    }

    /// <summary>
    /// The reason the entry itself is malformed, or null when the entry is well formed.
    /// The entry carries an id, a kind the tower knows, a sha256 and a payload that is a JSON
    /// object (spec 2.1 and 2.2). An entry that breaks one of those rules cannot be recorded, so
    /// it is rejected as an invalid entry rather than accepted with a broken identity.
    /// </summary>
    public string? Malformation()
    {
        if (string.IsNullOrWhiteSpace(Id)) return "The entry carries no id.";
        if (string.IsNullOrWhiteSpace(Kind)) return "The entry carries no kind.";
        if (!EntryKind.IsKnown(Kind)) return $"The kind {Kind} is not one the tower knows.";
        if (string.IsNullOrWhiteSpace(Sha256)) return "The entry carries no sha256.";
        if (!PayloadIsObject) return "The payload of the entry must be a JSON object.";
        return null;
    }

    /// <summary>The claim epoch the entry carries, when it carries one.</summary>
    public int? ClaimEpoch() => Integer(Payload, "claim_epoch");

    /// <summary>The state the entry declares for its domain, when it declares one.</summary>
    public string? DeclaredState() => Text(Payload, "state");

    /// <summary>Reads a text member of a JSON object.</summary>
    private static string? Text(JsonElement source, string name)
    {
        if (source.ValueKind != JsonValueKind.Object) return null;
        if (!source.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>Reads an integer member of a JSON object.</summary>
    private static int? Integer(JsonElement source, string name)
    {
        if (source.ValueKind != JsonValueKind.Object) return null;
        if (!source.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;
    }

    /// <summary>Builds an empty JSON object.</summary>
    public static JsonElement ParseObject(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
