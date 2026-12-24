using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Domain;

/// <summary>Why a ticket carries an external reference.</summary>
public enum ExternalRefRole
{
    /// <summary>The bridge: an Issue published for this ticket and worked on outside.</summary>
    BridgeIssue,
    /// <summary>A plain reference: an Issue or pull request the ticket merely points at.</summary>
    Reference
}

/// <summary>An external Issue reference attached to a ticket (ISSUE-BRIDGE-1).
///
/// The kk ticket stays the source of truth: an external reference is a mirror, never a driver.
/// The registered values are kept as they were given — the URL and the number are not checked
/// against each other, because the bridge records what the host said, not what it should say.</summary>
public sealed record ExternalRef(Guid RefId, TicketId TicketId, VcsHost Service, string Repository,
    int Number, string Url, ExternalRefRole Role, ActorId RegisteredBy, DateTimeOffset CreatedAt)
{
    /// <summary>The identity of the reference for idempotency: the same (service, repository,
    /// number, role) names the same external thing on the same ticket.</summary>
    public ExternalRefKey Key => new(Service, Repository, Number, Role);
}

/// <summary>The identity of an external reference: service, repository, number and role.</summary>
public readonly record struct ExternalRefKey(VcsHost Service, string Repository, int Number, ExternalRefRole Role)
{
    public override string ToString() =>
        $"{ExternalRefTokens.ServiceToken(Service)}/{Repository}#{Number}:{ExternalRefTokens.RoleToken(Role)}";
}

/// <summary>The stored tokens of an external reference.</summary>
public static class ExternalRefTokens
{
    /// <summary>The service token stored in the table.</summary>
    public static string ServiceToken(VcsHost service) => service switch
    {
        VcsHost.Github => "github",
        VcsHost.Gitlab => "gitlab",
        _ => throw new ArgumentOutOfRangeException(nameof(service))
    };

    /// <summary>The service token read back from the table.</summary>
    public static VcsHost ParseService(string token) => token switch
    {
        "github" => VcsHost.Github,
        "gitlab" => VcsHost.Gitlab,
        _ => throw new InvalidDataException("Unknown external reference service: " + token)
    };

    /// <summary>The role token stored in the table.</summary>
    public static string RoleToken(ExternalRefRole role) => role switch
    {
        ExternalRefRole.BridgeIssue => "bridge_issue",
        ExternalRefRole.Reference => "reference",
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    /// <summary>The role token read back from the table.</summary>
    public static ExternalRefRole ParseRole(string token) => token switch
    {
        "bridge_issue" => ExternalRefRole.BridgeIssue,
        "reference" => ExternalRefRole.Reference,
        _ => throw new InvalidDataException("Unknown external reference role: " + token)
    };
}

/// <summary>Stores the external references of tickets (ISSUE-BRIDGE-1).</summary>
public interface IExternalRefStore
{
    /// <summary>Registers a reference. A reference whose (service, repository, number, role)
    /// already exists on the ticket is returned unchanged: the registration is idempotent.</summary>
    ExternalRef Register(ExternalRef reference);
    /// <summary>Every reference of a ticket, in the order they were registered.</summary>
    IReadOnlyList<ExternalRef> GetByTicket(TicketId ticketId);
    /// <summary>The tickets that carry a reference with the given service, repository and number.</summary>
    IReadOnlyList<TicketId> FindTickets(VcsHost service, string repository, int number);
    /// <summary>The reference of a ticket with the given identity, if it exists.</summary>
    ExternalRef? Find(TicketId ticketId, VcsHost service, string repository, int number, ExternalRefRole role);
}
