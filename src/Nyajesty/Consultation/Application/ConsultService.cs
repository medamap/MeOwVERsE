using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

/// <summary>The top-level port. No worker/session dispatch or boss acceptance operation.</summary>
public sealed class ConsultService(ContextService context, IConsultStore store, RegistryService registry,
    ITicketRepository tickets, JudgmentService judgment, IClock clock, HandoffService handoff, MemoryService memory)
{
    // Explicit capability in the existing Registry vocabulary; never infer it from name or CLI kind.
    public const string TopLevelTag = "top-level";
    private void RequireTopLevel(ActorId actor)
    {
        if (registry.GetActor(actor) is not { State: ActorState.Active, ActorKind: not ActorKind.System } registered ||
            !registered.SkillTags.Contains(TopLevelTag, StringComparer.Ordinal))
            throw new UnauthorizedAccessException("An active top-level Actor is required.");
    }
    private void RequireTicket(TicketId? ticket)
    {
        if (ticket is { } id && tickets.Get(id) is null) throw new KeyNotFoundException("Ticket does not exist.");
    }
    public Task<GeneratedContext> PullContextAsync(ActorId actor, TicketId? ticket = null,
        CancellationToken cancellationToken = default)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        return context.RegenerateAsync(cancellationToken);
    }
    public InstructionProposal ProposeInstruction(ActorId actor, TicketId ticket, string draft)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft);
        var proposal = new InstructionProposal(Guid.NewGuid(), ticket, draft, actor, clock.UtcNow);
        store.AddProposal(proposal);
        return proposal;
    }
    public IReadOnlyList<InstructionProposal> ListProposals(ActorId actor, TicketId? ticket = null)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        return store.ListProposals(ticket);
    }
    public RecordedVerdict SubmitTopVerdict(ActorId actor, TicketId ticket, VerdictDecision decision,
        string reason, string model, string sessionRef, string? reasonCode = null,
        string? reasonLocation = null, Guid? reversesVerdictId = null)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        handoff.RequireAuditReady(ticket, actor, sessionRef);
        return judgment.Submit(new(Guid.NewGuid(), ticket, VerdictStage.FinalAudit, decision, reasonCode,
            reason, actor, model, sessionRef, clock.UtcNow, reversesVerdictId, reasonLocation));
    }
    public MemoryItem? RollupMemory(ActorId actor, TicketId? ticket = null,
        int maxAgeDays = MemoryService.DefaultMaxAgeDays, int keepCount = MemoryService.DefaultKeepCount)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        return memory.RollupMemory(actor, ticket, maxAgeDays, keepCount);
    }
    public MemoryItem GetMemory(ActorId actor, string itemId)
    {
        RequireTopLevel(actor);
        return memory.GetMemory(itemId);
    }

    public MemoryItem AppendNote(ActorId actor, string body, MemoryImportance importance, TicketId? ticket = null)
        => AppendNoteWithSource(actor, body, importance, ticket, "");

    internal MemoryItem AppendNoteWithSource(ActorId actor, string body, MemoryImportance importance, TicketId? ticket, string provenance)
    {
        RequireTopLevel(actor); RequireTicket(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (!Enum.IsDefined(importance)) throw new ArgumentOutOfRangeException(nameof(importance));
        var item = new MemoryItem(Guid.NewGuid().ToString("D"), importance, "note", body,
            $"actor:{actor.Value}" + (ticket is { } id ? $";ticket:{id.Value}" : "") + provenance, clock.UtcNow);
        store.AppendMemory(item, actor, ticket);
        return item;
    }
}

/// <summary>Operator support outside the four-operation Consult port. Only boss approves issuance.</summary>
public sealed class InstructionProposalService(IConsultStore store, RegistryService registry, ContextService context, IClock clock)
{
    public InstructionProposal Resolve(ActorId actor, Guid proposal, bool approve)
    {
        registry.RequireBoss(actor);
        return store.Resolve(proposal, actor, clock.UtcNow, approve);
    }
    public async Task<GeneratedPrompt> GeneratePromptAsync(ActorId actor, Guid proposal,
        CancellationToken cancellationToken = default)
    {
        if (!registry.CanAssign(actor))
            throw new UnauthorizedAccessException("An active registered Actor is required.");
        var source = store.ListProposals().SingleOrDefault(p => p.ProposalId == proposal)
            ?? throw new KeyNotFoundException("Proposal does not exist.");
        if (source.State != ProposalState.Registered || source.ConfirmedAt is null || source.InstructionRef is null)
            throw new InvalidOperationException("Prompt requires a registered, approved proposal.");
        var package = await AssembleAsync(source.TicketId, source.InstructionRef, source.Draft,
            $"proposal_id: {source.ProposalId:D}\nconfirmed_at: {source.ConfirmedAt:O}\n", cancellationToken);
        var result = new GeneratedPrompt(Guid.NewGuid(), clock.UtcNow, source.ProposalId, source.ConfirmedAt.Value,
            source.InstructionRef, package.ContextStamp, package.Text);
        store.SavePrompt(result, actor);
        return result;
    }

    public async Task<GeneratedTicketPrompt> GeneratePromptAsync(ActorId actor, TicketId ticket,
        CancellationToken cancellationToken = default)
    {
        if (!registry.CanAssign(actor))
            throw new UnauthorizedAccessException("An active registered Actor is required.");
        var instruction = store.ReadInstruction(ticket);
        return await AssembleAsync(ticket, instruction.Reference, instruction.Text, "", cancellationToken);
    }

    private async Task<GeneratedTicketPrompt> AssembleAsync(TicketId ticket, string instructionRef, string instruction,
        string provenance, CancellationToken cancellationToken)
    {
        // Read required artifacts before publishing context or emitting any package.
        var artifacts = store.ReadRelatedArtifacts(ticket);
        var generated = await context.RegenerateAsync(cancellationToken);
        var body = $"# 指示パッケージ: {ticket}\n" + provenance + $"instruction_ref: {instructionRef}\n\n" +
            instruction + "\n\n# requires_info 成果物\n" + artifacts +
            "\n\n# 関連文脈\n" + string.Join("\n", generated.Files.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"## {p.Key}\n{p.Value}"));
        var fence = new string('`', Math.Max(3, System.Text.RegularExpressions.Regex.Matches(body, "`+").Select(m => m.Length + 1).DefaultIfEmpty(3).Max()));
        return new(ticket, instructionRef, generated.Stamp, fence + "text\n" + body + "\n" + fence);
    }
}
