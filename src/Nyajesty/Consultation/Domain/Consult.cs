using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Domain;

// Pending = 未登録/提案中, Registered = 登録・承認済み/確定, Rejected = 却下.
public enum ProposalState { Pending, Registered, Rejected }
public sealed record InstructionProposal(Guid ProposalId, TicketId TicketId, string Draft,
    ActorId ProposedBy, DateTimeOffset ProposedAt, ProposalState State = ProposalState.Pending,
    DateTimeOffset? ConfirmedAt = null, ActorId? ResolvedBy = null, string? InstructionRef = null);
public sealed record GeneratedPrompt(Guid PromptId, DateTimeOffset GeneratedAt, Guid ProposalId, DateTimeOffset ConfirmedAt, string InstructionRef,
    ContextStamp ContextStamp, string Text);
public sealed record GeneratedTicketPrompt(TicketId TicketId, string InstructionRef, ContextStamp ContextStamp, string Text);
public interface IConsultStore
{
    void AddProposal(InstructionProposal proposal);
    IReadOnlyList<InstructionProposal> ListProposals(TicketId? ticket = null);
    InstructionProposal Resolve(Guid proposal, ActorId actor, DateTimeOffset at, bool approve);
    void AppendMemory(MemoryItem item, ActorId actor, TicketId? ticket);
    IReadOnlyList<MemoryItem> ListMemory();
    MemoryItem? RollupMemory(ActorId actor, TicketId? ticket,
        Func<IReadOnlyList<MemoryItem>, MemoryRollupPlan?> plan);
    void SavePrompt(GeneratedPrompt prompt, ActorId actor);
    (string Reference, string Text) ReadInstruction(TicketId ticket);
    string ReadRelatedArtifacts(TicketId ticket);
}

public sealed record MemoryRollupPlan(MemoryItem Summary, IReadOnlyList<string> SourceIds);
