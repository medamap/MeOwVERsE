namespace MeOwVERsE.Tower.Domain.Front;

/// <summary>
/// One item of the projection of a repository (spec 9.1).
/// The projection is a read only view. It is cut from the ledger by the visibility rules, and it
/// holds only what the front needs to show: the identity of the item, its kind, its title, the
/// domain and the milestone it belongs to, and the moment it was made.
/// The projection holds no raw entry. The unauthenticated front must never see the payload of an
/// entry, because the payload may hold material the visibility rules do not classify. This is the
/// hard security condition of the ticket: nothing private may appear in the unauthenticated view.
/// </summary>
public sealed class ProjectionItem
{
    /// <summary>
    /// Creates the display form of an item.
    /// </summary>
    /// <param name="id">The identity of the entry the item was cut from.</param>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="title">The title of the item. It is empty when the entry has none.</param>
    /// <param name="ticketId">The ticket the item belongs to.</param>
    /// <param name="domainId">The domain the item belongs to.</param>
    /// <param name="domainPath">The slug path of the domain, from the root down.</param>
    /// <param name="milestoneSlug">The slug of the milestone the item belongs to.</param>
    /// <param name="createdAt">The moment the entry was made at.</param>
    /// <param name="watermark">The watermark of the entry in the ledger.</param>
    /// <param name="state">The state of the ticket, when the item knows one.</param>
    /// <param name="labels">The labels of the item.</param>
    public ProjectionItem(string id, string kind, string title, string? ticketId = null,
        string? domainId = null, string? domainPath = null, string? milestoneSlug = null,
        string? createdAt = null, int watermark = 0, string state = "",
        IReadOnlyList<string>? labels = null)
    {
        Id = id;
        Kind = kind;
        Title = title;
        TicketId = ticketId;
        DomainId = domainId;
        DomainPath = domainPath;
        MilestoneSlug = milestoneSlug;
        CreatedAt = createdAt;
        Watermark = watermark;
        State = state;
        Labels = labels ?? Array.Empty<string>();
    }

    /// <summary>The identity of the entry the item was cut from.</summary>
    public string Id { get; }

    /// <summary>The kind of the entry.</summary>
    public string Kind { get; }

    /// <summary>The title of the item.</summary>
    public string Title { get; }

    /// <summary>The ticket the item belongs to.</summary>
    public string? TicketId { get; }

    /// <summary>The domain the item belongs to.</summary>
    public string? DomainId { get; }

    /// <summary>The slug path of the domain, from the root down.</summary>
    public string? DomainPath { get; }

    /// <summary>The slug of the milestone the item belongs to.</summary>
    public string? MilestoneSlug { get; }

    /// <summary>The moment the entry was made at.</summary>
    public string? CreatedAt { get; }

    /// <summary>The watermark of the entry in the ledger.</summary>
    public int Watermark { get; }

    /// <summary>The state of the ticket, when the item knows one.</summary>
    public string State { get; }

    /// <summary>The labels of the item.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <summary>
    /// The wire form of the item.
    /// </summary>
    public Dictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = Id,
            ["kind"] = Kind,
            ["title"] = Title,
            ["watermark"] = Watermark
        };
        if (TicketId is not null) wire["ticket_id"] = TicketId;
        if (DomainId is not null) wire["domain_id"] = DomainId;
        if (DomainPath is not null) wire["domain_path"] = DomainPath;
        if (MilestoneSlug is not null) wire["milestone"] = MilestoneSlug;
        if (CreatedAt is not null) wire["created_at"] = CreatedAt;
        if (State.Length > 0) wire["state"] = State;
        if (Labels.Count > 0) wire["labels"] = Labels.ToArray();
        return wire;
    }
}
