namespace MeOwVERsE.KittenKitten.Core.Domain;

public enum ProjectInitStep { Remote, Clone, Submodule, Datastore, MewMew, Branches, Complete }
public sealed record ProjectPlan(string Name, string LocalPath, string RemoteUrl, string HostKind,
    string FrameworkUrl, string FrameworkRef, string Prompt, BranchStrategy Strategy,
    string Datastore = "datastore", string TicketPrefix = "KKT-", bool ExistingCheckout = false);
public sealed record ProjectEntry(string ProjectId, string Name, string LocalPath, string RemoteUrl,
    string HostKind, BranchStrategy BranchStrategy, string DatastorePath, DateTimeOffset CreatedAt);
public sealed record ProjectInitialization(string Id, ProjectPlan Plan, ProjectInitStep Step, DateTimeOffset CreatedAt);
public interface IProjectStore
{
    IReadOnlyList<ProjectEntry> List();
    string? SelectedId { get; }
    void Select(string id);
    ProjectInitialization? Get(string id);
    void Save(ProjectInitialization run);
    void Register(ProjectEntry project);
    void RemoveInitialization(string id);
}
// Implementations are composed at the CLI boundary; Core never depends on sibling responsibilities.
public interface IProjectVcsAdapter
{
    Task ExecuteProjectStepAsync(ProjectInitStep step, ProjectPlan plan, CancellationToken cancellationToken = default);
}
public interface IProjectWorkspace
{
    Task CompleteInitializationAsync(ProjectPlan plan, CancellationToken cancellationToken = default);
    Task CreateDatastoreAsync(ProjectPlan plan, ActorId boss, CancellationToken cancellationToken = default);
    Task CreateMewMewAsync(ProjectPlan plan, CancellationToken cancellationToken = default);
}
