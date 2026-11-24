using System.Text.RegularExpressions;

namespace MeOwVERsE.KittenKitten.Core.Domain;

public readonly record struct TicketId
{
    public string Value { get; }
    public TicketId(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, @"\A[A-Za-z][A-Za-z0-9_]*-[0-9]+\z") ||
            value[(value.LastIndexOf('-') + 1)..].All(c => c == '0'))
            throw new ArgumentException("Ticket ID must contain a prefix and a positive sequence number.", nameof(value));
        Value = value;
    }
    public static void ValidatePrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix) || !Regex.IsMatch(prefix, @"\A[A-Za-z][A-Za-z0-9_]*-\z"))
            throw new ArgumentException("Prefix must end with a hyphen and contain no sequence number.", nameof(prefix));
    }
    public override string ToString() => Value;
}

public readonly record struct ActorId
{
    public string Value { get; }
    public ActorId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }
    public override string ToString() => Value;
}

/// <summary>Stable identifier of a participant. Callers choose the token; the domain validates it.</summary>
public readonly record struct ParticipantId
{
    public string Value { get; }
    public ParticipantId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        // Lowercase ASCII letters, digits, '-' and '_' only; the token is 1..64 characters.
        if (value.Length > 64 || !Regex.IsMatch(value, @"\A[a-z0-9_-]+\z"))
            throw new ArgumentException(
                "Participant ID must contain only lowercase ASCII letters, digits, '-' and '_' (1..64 characters).", nameof(value));
        Value = value;
    }
    public override string ToString() => Value;
}

public enum TicketKind { Implement, Survey, Question, Design, Debug, Document, Chore }
public enum TicketStatus { New, Ready, InProgress, Processed, InReview, Accepted, Failed, Rejected, Interrupted, OnHold, Cancelled }
public enum RelationKind { Blocks, RequiresInfo, Relates }
public enum TicketEventKind { Registered, StatusChanged, RelationAdded, ForceApplied, ReportRegistered, VerificationCompleted, VerdictRegistered, VerdictReversed, VerdictEscalationWarning, ArchiveBuilt, HandoffGenerated, HandoffConfirmed, InstructionProposed, InstructionRegistered, InstructionProposalRejected, MemoryAppended, ManualOperationAcknowledged, VcsApprovalGranted, VcsApprovalValidated, VcsOperationDenied, VcsOperationStarted, VcsOperationCompleted, VcsOperationFailed, ProjectStarted, MilestoneStarted, MilestoneClosed, MilestoneAssigned, BranchStrategyDefined, DeliveryPrepared, WizardPresented, WizardCompleted, ProjectInitializationStarted, ProjectStepCompleted, ProjectStepFailed, ProjectInitializationCompleted, ProjectSwitched, DelegationGranted, DelegationRevoked, FailureLessonRecorded, RollbackStarted, RollbackCompleted, RollbackFailed, ArchiveRestored, ArchivePreserved, ContextGenerationsPruned, MilestoneProgressNoteUpdated, ProjectInitializationAbandoned, RelationRemoved, ProgressReported }
public enum TransitionPermission { Forbidden, Allowed, ResumeRequired, PreviousStatusRequired }

public static class TicketTransitions
{
    public static TransitionPermission GetPermission(TicketStatus from, TicketStatus to) => (from, to) switch
    {
        (TicketStatus.New, TicketStatus.Ready or TicketStatus.Cancelled) => TransitionPermission.Allowed,
        (TicketStatus.Ready, TicketStatus.InProgress or TicketStatus.OnHold or TicketStatus.Cancelled) => TransitionPermission.Allowed,
        (TicketStatus.InProgress, TicketStatus.Processed or TicketStatus.Interrupted or TicketStatus.Failed or TicketStatus.OnHold) => TransitionPermission.Allowed,
        (TicketStatus.Processed, TicketStatus.InReview) => TransitionPermission.Allowed,
        (TicketStatus.InReview, TicketStatus.Accepted or TicketStatus.Rejected or TicketStatus.Failed) => TransitionPermission.Allowed,
        (TicketStatus.Rejected, TicketStatus.Ready or TicketStatus.Cancelled) => TransitionPermission.Allowed,
        (TicketStatus.Interrupted or TicketStatus.Rejected, TicketStatus.InProgress) => TransitionPermission.ResumeRequired,
        (TicketStatus.Interrupted, TicketStatus.Failed or TicketStatus.Cancelled) => TransitionPermission.Allowed,
        (TicketStatus.OnHold, TicketStatus.Cancelled) => TransitionPermission.Allowed,
        (TicketStatus.OnHold, _) when Enum.IsDefined(to) && to != TicketStatus.OnHold => TransitionPermission.PreviousStatusRequired,
        _ => TransitionPermission.Forbidden
    };

    // Conditional edges require the aggregate's additional context.
    public static bool IsAllowed(TicketStatus from, TicketStatus to) => GetPermission(from, to) == TransitionPermission.Allowed;

    public static string ToWireName(this TicketStatus status) => status switch
    {
        TicketStatus.InProgress => "in_progress", TicketStatus.InReview => "in_review", TicketStatus.OnHold => "on_hold",
        _ when Enum.IsDefined(status) => status.ToString().ToLowerInvariant(),
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };
}

// (A, B, Blocks) means A is blocked by B.
public sealed record TicketRelation(TicketId From, TicketId To, RelationKind Kind);

public sealed class Ticket
{
    public TicketId Id { get; }
    public string Title { get; }
    public TicketKind Kind { get; }
    public TicketStatus Status { get; private set; }
    public TicketStatus? PreviousStatus { get; private set; }
    public ActorId? Assignee { get; }
    /// <summary>実装担当者. Distinct from the assignee actor; references the participant registry.</summary>
    public ParticipantId? ImplementerParticipant { get; private set; }
    /// <summary>監査担当者. Distinct from the assignee actor; references the participant registry.</summary>
    public ParticipantId? AuditorParticipant { get; private set; }
    public string? InstructionRef { get; }
    public string? Milestone { get; private set; }
    internal void AssignMilestone(string milestone, DateTimeOffset now) { Milestone = milestone; UpdatedAt = now; }
    public string? BaselineJson { get; private set; }

    /// <summary>Sets the participant slots. A null value clears the slot.</summary>
    internal void AssignParticipants(ParticipantId? implementer, ParticipantId? auditor, DateTimeOffset now)
    {
        if (implementer is { } value) _ = new ParticipantId(value.Value);
        if (auditor is { } other) _ = new ParticipantId(other.Value);
        ImplementerParticipant = implementer; AuditorParticipant = auditor; UpdatedAt = now;
    }

    internal void RecordBaseline(string json, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        BaselineJson = json; UpdatedAt = now;
    }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; private set; }
    private readonly List<TicketRelation> relations = [];
    public IReadOnlyList<TicketRelation> Relations => relations.AsReadOnly();

    public Ticket(TicketId id, string title, TicketKind kind, DateTimeOffset now,
        ActorId? assignee = null, string? instructionRef = null, string? milestone = null,
        ParticipantId? implementerParticipant = null, ParticipantId? auditorParticipant = null)
    {
        _ = new TicketId(id.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (assignee is { } actor) _ = new ActorId(actor.Value);
        if (implementerParticipant is { } implementer) _ = new ParticipantId(implementer.Value);
        if (auditorParticipant is { } auditor) _ = new ParticipantId(auditor.Value);
        Id = id; Title = title; Kind = kind; Status = TicketStatus.New;
        Assignee = assignee; InstructionRef = instructionRef; Milestone = milestone; CreatedAt = UpdatedAt = now;
        ImplementerParticipant = implementerParticipant; AuditorParticipant = auditorParticipant;
    }

    public void Transition(TicketStatus to, DateTimeOffset now, string? reason = null, string? sessionRef = null)
    {
        RequireReason(to, reason);
        var permission = TicketTransitions.GetPermission(Status, to);
        var allowed = permission == TransitionPermission.Allowed ||
            (permission == TransitionPermission.ResumeRequired && !string.IsNullOrWhiteSpace(sessionRef)) ||
            (permission == TransitionPermission.PreviousStatusRequired && to == PreviousStatus);
        if (!allowed) throw new InvalidOperationException($"Transition {Status} -> {to} is forbidden or lacks required context.");
        Apply(to, now);
    }

    // Only the application service in this assembly can enter the force path.
    internal void ForceTransition(TicketStatus to, DateTimeOffset now, string authorizationRef, ActorId approver, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationRef);
        _ = new ActorId(approver.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!Enum.IsDefined(to)) throw new ArgumentOutOfRangeException(nameof(to));
        if (to == Status) throw new InvalidOperationException("A state change must change the status.");
        Apply(to, now);
    }

    private void Apply(TicketStatus to, DateTimeOffset now)
    {
        PreviousStatus = to == TicketStatus.OnHold ? Status : null;
        Status = to; UpdatedAt = now;
    }

    private static void RequireReason(TicketStatus to, string? reason)
    {
        if (to is TicketStatus.Failed or TicketStatus.Cancelled or TicketStatus.Rejected or TicketStatus.OnHold)
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
    }

    internal void AddRelation(TicketRelation relation, DateTimeOffset now)
    {
        if (relation.From != Id) throw new ArgumentException("Relation belongs to another ticket.", nameof(relation));
        if (!Enum.IsDefined(relation.Kind)) throw new ArgumentOutOfRangeException(nameof(relation));
        if (relations.Contains(relation)) throw new InvalidOperationException("Relation already exists.");
        relations.Add(relation); UpdatedAt = now;
    }

    internal void RemoveRelation(TicketRelation relation, DateTimeOffset now)
    {
        if (relation.From != Id) throw new ArgumentException("Relation belongs to another ticket.", nameof(relation));
        if (!Enum.IsDefined(relation.Kind)) throw new ArgumentOutOfRangeException(nameof(relation));
        if (!relations.Remove(relation)) throw new InvalidOperationException("Relation does not exist.");
        UpdatedAt = now;
    }

    // Persistence reconstitution preserves state without performing new domain operations.
    internal static Ticket Restore(TicketId id, string title, TicketKind kind, DateTimeOffset createdAt,
        ActorId? assignee, string? instructionRef, TicketStatus status, TicketStatus? previousStatus,
        DateTimeOffset updatedAt, IEnumerable<TicketRelation> relations, string? baselineJson = null, string? milestone = null,
        ParticipantId? implementerParticipant = null, ParticipantId? auditorParticipant = null)
    {
        var ticket = new Ticket(id, title, kind, createdAt, assignee, instructionRef, milestone,
            implementerParticipant, auditorParticipant)
        { Status = status, PreviousStatus = previousStatus, UpdatedAt = updatedAt, BaselineJson = baselineJson };
        ticket.relations.AddRange(relations);
        return ticket;
    }

    public Ticket Snapshot()
    {
        var copy = new Ticket(Id, Title, Kind, CreatedAt, Assignee, InstructionRef, Milestone,
            ImplementerParticipant, AuditorParticipant)
        { Status = Status, PreviousStatus = PreviousStatus, UpdatedAt = UpdatedAt, BaselineJson = BaselineJson };
        copy.relations.AddRange(relations);
        return copy;
    }
}

public sealed record TicketEvent(Guid EventId, DateTimeOffset OccurredAt, ActorId ActorId, TicketId TicketId,
    TicketEventKind EventKind, TicketStatus? From = null, TicketStatus? To = null, string? Reason = null,
    bool IsManual = false, bool IsForce = false, string? AuthorizationRef = null,
    ActorId? ApprovedBy = null, string? SessionRef = null, TicketRelation? Relation = null, Guid? ReportId = null, Guid? VerdictId = null, bool EscalationWarning = false,
    string? ReasonCode = null, int? RejectCount = null, Guid? ArchiveId = null, HandoffEvidence? Handoff = null, VcsEvidence? Vcs = null, GuidanceEvidence? Guidance = null, DelegationEvidence? Delegation = null, ProgressEvidence? Progress = null);

public sealed record ForceOperation(Guid OperationId, TicketId TicketId, TicketStatus FromStatus,
    TicketStatus ToStatus, string AuthorizationRef, ActorId ExecutedBy, ActorId ApprovedBy,
    string Reason, DateTimeOffset ExecutedAt);

public interface ITicketRepository
{
    void Save(Ticket ticket);
    Ticket? Get(TicketId id);
    IReadOnlyList<Ticket> GetAll();
}
public interface ITicketEventStore
{
    void Append(TicketEvent ticketEvent);
    IReadOnlyList<TicketEvent> GetAll();
}
public interface ITicketNumberIssuer { TicketId Next(string prefix); }
public interface IForceOperationStore
{
    void Append(ForceOperation operation);
    IReadOnlyList<ForceOperation> GetAll();
}

public sealed record ForceAuthorization(string AuthorizationId, ActorId GrantedBy, string Reason, DateTimeOffset GrantedAt);
public interface IForceAuthorizationStore
{
    void Add(ForceAuthorization authorization);
    ForceAuthorization? GetAvailable(string id);
    IReadOnlyList<ForceAuthorization> ListAvailable() => [];
}

// Shared event evidence: UUID event IDs are identifiers; sequence determines freshness.
public sealed record HandoffEvidence(Guid HandoffId, DateTimeOffset GeneratedAt, string? LastEventId,
    long LastEventSequence, string ManifestHash, string[] UnconfirmedManualEventIds);

// Immutable operation snapshots retain history while vcs_links stores the latest host state.
public sealed record VcsEvidence(Guid OperationId, Guid LinkId, string Operation, string RepositoryPath,
    string HostKind, string BranchName, string BaseBranch, string? PrUrl, string? PrState,
    DateTimeOffset? MergedAt, string? CommitRef = null, string? Detail = null);

public sealed record ProgressEvidence(int Percent, string Note);

public interface IProgressWindStore
{
    string Get();
    void Set(string wind);
}
