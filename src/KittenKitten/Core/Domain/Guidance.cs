namespace MeOwVERsE.KittenKitten.Core.Domain;

public enum JunctureKind { ProjectStart, MilestoneStart, MilestoneEnd, TicketStart, TicketComplete, BeforeMerge, BeforeDelivery }

public static class JuncturePresentationPolicy
{
    // Project/milestone boundaries require boss presentation; routine events are their own record.
    public static bool RequiresBossPresentation(this JunctureKind kind) => kind switch
    {
        JunctureKind.ProjectStart or JunctureKind.MilestoneStart or JunctureKind.MilestoneEnd => true,
        JunctureKind.TicketStart or JunctureKind.TicketComplete or JunctureKind.BeforeMerge or JunctureKind.BeforeDelivery => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed record DevelopmentMilestone(string Id, string Name, string Repository, string Branch,
    string State, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt = null,
    string? ProgressNote = null, DateTimeOffset? ProgressNoteAt = null, string? ProgressNoteBy = null);
public sealed record BranchStrategy(string Main = "main", string Develop = "develop",
    string MilestonePattern = "milestone/<id>", string TicketPattern = "ticket/<ticket-id>");
public sealed record PromptTemplate(string Id, JunctureKind Kind, string Version, string Body);
public sealed record GuidanceEvidence(string? MilestoneId = null, string? JunctureId = null,
    JunctureKind? Kind = null, string? TemplateId = null, string? TemplateVersion = null,
    string? Body = null, string? Result = null, string? BossDecision = null, Guid? PresentationId = null);
public sealed record Juncture(string Id, JunctureKind Kind, Guid SourceEventId, TicketId TicketId,
    string? MilestoneId, bool Passed, bool Presented, bool Completed);
public interface IGuidanceStore
{
    void RequireActor(ActorId actor, bool boss = false);
    BranchStrategy? GetStrategy();
    void SaveStrategy(BranchStrategy strategy);
    IReadOnlyList<DevelopmentMilestone> Milestones();
    void SaveMilestone(DevelopmentMilestone milestone);
    PromptTemplate? GetTemplate(JunctureKind kind);
    void SaveTemplate(PromptTemplate template, DateTimeOffset now);
}
