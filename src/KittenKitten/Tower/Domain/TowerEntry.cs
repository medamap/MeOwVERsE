using System.Text.Json;

namespace MeOwVERsE.KittenKitten.Tower.Domain;

/// <summary>
/// An entry of a tower ledger, as the node side sees it.
/// The entry is the unit the tower stores. Its identity is the pair of its id and the sha256 of
/// the canonical form of its payload (spec 2.3). The watermark is assigned by the tower and is
/// absent in an entry that is being pushed.
/// </summary>
public sealed class TowerEntry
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
    /// <param name="watermark">The watermark the tower assigned, when the tower accepted the entry.</param>
    public TowerEntry(string id, string kind, string? ticketId, string? actorId, string? createdAt,
        JsonElement payload, string sha256, int? watermark = null)
    {
        Id = id;
        Kind = kind;
        TicketId = ticketId;
        ActorId = actorId;
        CreatedAt = createdAt;
        Payload = payload;
        Sha256 = sha256;
        Watermark = watermark;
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

    /// <summary>
    /// Builds an entry and computes the sha256 of the canonical form of its payload.
    /// The node computes the digest itself, so the tower can verify it (spec 3.3).
    /// </summary>
    /// <param name="id">The identity of the entry.</param>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="payload">The kind specific content.</param>
    /// <param name="ticketId">The ticket the entry belongs to, when it has one.</param>
    /// <param name="actorId">The actor that issued the entry.</param>
    /// <param name="createdAt">The instant the entry was issued at.</param>
    public static TowerEntry Create(string id, string kind, JsonElement payload, string? ticketId = null,
        string? actorId = null, string? createdAt = null) =>
        new(id, kind, ticketId, actorId, createdAt, payload, CanonicalJson.Sha256(payload));

    /// <summary>
    /// Reads an entry from the wire form of a tower.
    /// The wire form of an entry is the entry itself without the watermark.
    /// </summary>
    public static TowerEntry FromWire(JsonElement wire)
    {
        JsonElement payload;
        if (wire.TryGetProperty("payload", out var declared))
            payload = declared.Clone();
        else
            payload = CanonicalJson.ParseObject("{}");
        return new TowerEntry(
            Text(wire, "id") ?? string.Empty,
            Text(wire, "kind") ?? string.Empty,
            Text(wire, "ticket_id"),
            Text(wire, "actor_id"),
            Text(wire, "created_at"),
            payload,
            (Text(wire, "sha256") ?? string.Empty).ToLowerInvariant(),
            Integer(wire, "watermark"));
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
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    }
}
