using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Domain;

public enum VcsHost { Github, Gitlab }
public enum VcsOperation { Branch, Push, Create, Status, Merge, Rollback }
public sealed record VcsLink(Guid LinkId, TicketId TicketId, VcsHost HostKind, string BranchName,
    string BaseBranch, string? PrUrl = null, string? PrState = null, DateTimeOffset? MergedAt = null)
{
    public string ReviewTerm => HostKind == VcsHost.Github ? "PR" : "MR";
}
public sealed record VcsApproval(string AuthorizationId, Guid LinkId, VcsOperation Operation,
    ActorId GrantedBy, DateTimeOffset GrantedAt, string Reason, string RepositoryPath);
public sealed record VcsResult(string? Url = null, string? State = null, DateTimeOffset? MergedAt = null,
    string? CommitRef = null, string? Detail = null);
public interface IVcsAdapter
{
    Task<VcsResult> ExecuteAsync(VcsOperation operation, VcsLink link, string repositoryPath,
        string? title = null, string? body = null, CancellationToken cancellationToken = default);
}
public interface IVcsStore
{
    void Save(VcsLink link);
    VcsLink? Get(Guid id);
    IReadOnlyList<VcsLink> GetByTicket(TicketId ticketId);
    void RequireActor(ActorId actor, bool boss = false);
    void AddApproval(VcsApproval approval);
    VcsApproval? GetApproval(string id);
    void ConsumeApproval(string id, DateTimeOffset now);
}
