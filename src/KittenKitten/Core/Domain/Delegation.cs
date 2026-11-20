namespace MeOwVERsE.KittenKitten.Core.Domain;

// Money is deliberately absent: no delegated contract, billing or purchase operation exists.
public enum DelegatedOperation { Acceptance, Force, Push, Merge, Rollback }
public sealed record DelegationScope(string Project, string? Milestone, DelegatedOperation[] Operations);
public sealed record Delegation(string Id, DelegationScope Scope, ActorId GrantedBy, DateTimeOffset GrantedAt,
    DateTimeOffset? ExpiresAt, string Reason, DateTimeOffset? RevokedAt = null);
public sealed record DelegationEvidence(Delegation Grant, string? EndReason = null, string? RollbackId = null,
    string? Target = null, string? Lesson = null);
public interface IDelegationStore
{
    IReadOnlyList<Delegation> List();
    void Save(Delegation delegation);
    void SaveFailureLesson(string id, string body, string source, DateTimeOffset now);
}
