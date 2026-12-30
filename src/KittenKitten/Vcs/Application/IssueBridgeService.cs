using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Application;

/// <summary>Publishes a ticket as an Issue on GitHub／GitLab and records the bridge reference
/// (ISSUE-BRIDGE-2).
///
/// The kk ticket stays the source of truth. The published Issue is a mirror: publishing never
/// changes the ticket's state, and the bridge records what the host said without checking the URL
/// against the number.</summary>
public sealed class IssueBridgeService(ITicketRepository tickets, IExternalRefStore references,
    IIssuePublisher publisher, IClock clock)
{
    /// <summary>The directory the ticket's instruction is read from.</summary>
    public string InstructionRoot { get; set; } = ".";

    /// <summary>The project the ticket belongs to; it is named in the machine-readable marker.</summary>
    public string ProjectId { get; set; } = "";

    /// <summary>The directory the host CLI runs in.</summary>
    public string WorkingDirectory { get; set; } = "";

    /// <summary>Publishes the ticket's instruction as an Issue and registers the bridge reference.
    ///
    /// The call is idempotent: when the ticket already carries a bridge_issue reference on the same
    /// host and repository, nothing is published and the reference that is already there is
    /// returned.</summary>
    public async Task<IssuePublishOutcome> PublishAsync(TicketId id, VcsHost host, string repository,
        string? assignee, ActorId actor, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(host)) throw new ArgumentException("Unknown issue host.", nameof(host));
        var ticket = tickets.Get(id) ?? throw new ArgumentException("Ticket not found.");
        var normalized = repository?.Trim();
        if (string.IsNullOrWhiteSpace(normalized)) throw new ArgumentException("A repository is required.", nameof(repository));
        // The bridge publishes one Issue per ticket and host: the reference that is already there is
        // the answer, so nothing is published twice.
        var existing = references.GetByTicket(id).FirstOrDefault(reference =>
            reference.Role == ExternalRefRole.BridgeIssue && reference.Service == host &&
            string.Equals(reference.Repository, normalized, StringComparison.Ordinal));
        if (existing is not null) return new(existing, true);
        var instruction = ReadInstruction(ticket);
        var title = ticket.Title;
        var body = instruction.Content;
        var overridePath = IssueBridgeOverride.Find(instruction.Path);
        if (overridePath is not null)
        {
            var over = IssueBridgeOverride.Parse(File.ReadAllText(overridePath), overridePath);
            title = over.Title;
            body = over.Body;
        }
        var published = await publisher.PublishAsync(new(host, normalized, title,
            IssueBridgeMarker.Body(body, id, ProjectId), assignee,
            string.IsNullOrWhiteSpace(WorkingDirectory) ? null : WorkingDirectory), cancellationToken);
        // The registration happens only after the host confirmed the Issue: a failed publication
        // leaves no record behind.
        var reference = new ExternalRef(Guid.NewGuid(), id, host, normalized, published.Number, published.Url,
            ExternalRefRole.BridgeIssue, actor, clock.UtcNow);
        return new(references.Register(reference), false);
    }

    /// <summary>The ticket's instruction, read from the file the ticket points at.</summary>
    private InstructionFile ReadInstruction(Ticket ticket)
    {
        var reference = ticket.InstructionRef;
        if (string.IsNullOrWhiteSpace(reference))
            throw new InvalidOperationException("Ticket requires an instruction reference.");
        var path = Path.GetFullPath(reference, InstructionRoot);
        if (!File.Exists(path))
            throw new InvalidOperationException($"Ticket instruction '{reference}' was not found under '{InstructionRoot}'.");
        return new(path, File.ReadAllText(path));
    }

    /// <summary>The instruction file: where it is and what it says.</summary>
    private sealed record InstructionFile(string Path, string Content);
}
