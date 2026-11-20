using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

internal sealed class SqliteConsultStore(SqliteTicketingDatabase database, ITicketEventStore events, string mewMew) : IConsultStore
{
    public void AddProposal(InstructionProposal p) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO instruction_proposals(proposal_id,ticket_id,draft,proposed_by,proposed_at,state)
            VALUES($id,$ticket,$draft,$actor,$at,'pending')
            """, ("$id", p.ProposalId.ToString("D")), ("$ticket", p.TicketId.Value), ("$draft", p.Draft),
            ("$actor", p.ProposedBy.Value), ("$at", Utc(p.ProposedAt)));
        events.Append(new(Guid.NewGuid(), p.ProposedAt, p.ProposedBy, p.TicketId,
            TicketEventKind.InstructionProposed, Reason: $"proposal:{p.ProposalId:D}"));
        return true;
    });

    public IReadOnlyList<InstructionProposal> ListProposals(TicketId? ticket = null) => database.Run(() =>
    {
        using var command = database.Command("SELECT proposal_id,ticket_id,draft,proposed_by,proposed_at,state,confirmed_at,resolved_by,instruction_ref FROM instruction_proposals WHERE ($ticket IS NULL OR ticket_id=$ticket) ORDER BY rowid",
            ("$ticket", ticket?.Value));
        using var reader = command.ExecuteReader();
        List<InstructionProposal> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)), reader.GetString(2),
            new(reader.GetString(3)), Time(reader.GetString(4)), EnumValue<ProposalState>(reader.GetString(5)),
            reader.IsDBNull(6) ? null : Time(reader.GetString(6)), reader.IsDBNull(7) ? null : new ActorId(reader.GetString(7)), Optional(reader, 8)));
        return (IReadOnlyList<InstructionProposal>)result.AsReadOnly();
    });

    public InstructionProposal Resolve(Guid id, ActorId actor, DateTimeOffset at, bool approve)
    {
        string? published = null;
        try
        {
            using var transaction = database.Begin();
            var source = ListProposals().SingleOrDefault(p => p.ProposalId == id)
                ?? throw new KeyNotFoundException("Proposal does not exist.");
            if (source.State != ProposalState.Pending) throw new InvalidOperationException("Proposal is already resolved.");
            if (approve)
            {
                using var check = database.Command("SELECT status FROM tickets WHERE ticket_id=$ticket", ("$ticket", source.TicketId.Value));
                if ((string?)check.ExecuteScalar() is not ("new" or "ready" or "rejected"))
                    throw new InvalidOperationException("Instruction issuance requires a new, ready or rejected ticket.");
            }
            var reference = approve ? $"Instructions/proposal-{id:D}.md" : null;
            var resolved = source with { State = approve ? ProposalState.Registered : ProposalState.Rejected,
                ConfirmedAt = approve ? at : null, ResolvedBy = actor, InstructionRef = reference };
            database.Execute("""
                UPDATE instruction_proposals SET state=$state,confirmed_at=$at,resolved_by=$actor,instruction_ref=$ref
                WHERE proposal_id=$id
                """, ("$state", Name(resolved.State)), ("$at", approve ? Utc(at) : null), ("$actor", actor.Value),
                ("$ref", reference), ("$id", id.ToString("D")));
            if (approve)
            {
                Directory.CreateDirectory(Path.Combine(mewMew, "Instructions"));
                var path = Path.Combine(mewMew, reference!);
                // A unique immutable instruction for each approved proposal. Never overwrite another issuance.
                using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                {
                    published = path;
                    using var writer = new StreamWriter(stream);
                    writer.Write($"<!-- proposal_id: {id:D}; confirmed_at: {at:O} -->\n{source.Draft}\n");
                }
                database.Execute("UPDATE tickets SET instruction_ref=$ref,updated_at=$at WHERE ticket_id=$ticket",
                    ("$ref", reference), ("$at", Utc(at)), ("$ticket", source.TicketId.Value));
            }
            events.Append(new(Guid.NewGuid(), at, actor, source.TicketId,
                approve ? TicketEventKind.InstructionRegistered : TicketEventKind.InstructionProposalRejected,
                Reason: $"proposal:{id:D}"));
            transaction.Commit();
            return resolved;
        }
        catch
        {
            // Commit notifications may throw after SQLite committed; keep an already registered instruction.
            if (published is not null && !ListProposals().Any(p => p.ProposalId == id && p.State == ProposalState.Registered))
                File.Delete(published);
            throw;
        }
    }

    public void AppendMemory(MemoryItem item, ActorId actor, TicketId? ticket) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO memory_items(item_id,importance,kind,body,source_ref,created_at,superseded_by)
            VALUES($id,$importance,$kind,$body,$source,$at,$superseded)
            """, ("$id", item.ItemId), ("$importance", Name(item.Importance)), ("$kind", item.Kind),
            ("$body", item.Body), ("$source", item.SourceRef), ("$at", Utc(item.CreatedAt)), ("$superseded", item.SupersededBy));
        events.Append(new(Guid.NewGuid(), item.CreatedAt, actor, ticket ?? default, TicketEventKind.MemoryAppended,
            Reason: $"memory:{item.ItemId}"));
        return true;
    });

    public IReadOnlyList<MemoryItem> ListMemory() => database.Run(() =>
    {
        using var command = database.Command("SELECT item_id,importance,kind,body,source_ref,created_at,superseded_by FROM memory_items ORDER BY rowid");
        using var reader = command.ExecuteReader();
        List<MemoryItem> result = [];
        while (reader.Read()) result.Add(new(reader.GetString(0), EnumValue<MemoryImportance>(reader.GetString(1)), reader.GetString(2),
            reader.GetString(3), Optional(reader, 4), Time(reader.GetString(5)), Optional(reader, 6)));
        return (IReadOnlyList<MemoryItem>)result.AsReadOnly();
    });

    public MemoryItem? RollupMemory(ActorId actor, TicketId? ticket,
        Func<IReadOnlyList<MemoryItem>, MemoryRollupPlan?> plan) => database.Run(() =>
    {
        // Memory has no scope column. The append event is the authoritative ticket association.
        // Legacy rows without an append event belong to the project-common scope.
        if (ticket is { } id)
        {
            using var check = database.Command("SELECT COUNT(*) FROM tickets WHERE ticket_id=$id", ("$id", id.Value));
            if ((long)check.ExecuteScalar()! == 0) throw new KeyNotFoundException("Ticket does not exist.");
        }
        var scopes = events.GetAll().Where(e => e.EventKind == TicketEventKind.MemoryAppended && e.Reason is not null)
            .GroupBy(e => e.Reason!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().TicketId.Value, StringComparer.Ordinal);
        var scoped = ListMemory().Where(m => scopes.GetValueOrDefault($"memory:{m.ItemId}") == ticket?.Value).ToArray();
        var result = plan(scoped);
        if (result is null) return null;
        AppendMemory(result.Summary, actor, ticket);
        foreach (var source in result.SourceIds)
            database.Execute("UPDATE memory_items SET superseded_by=$summary WHERE item_id=$id AND superseded_by IS NULL",
                ("$summary", result.Summary.ItemId), ("$id", source));
        return result.Summary;
    });

    public void SavePrompt(GeneratedPrompt prompt, ActorId actor) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO generated_prompts(prompt_id,proposal_id,generated_by,generated_at,confirmed_at,instruction_ref,context_stamp_json,body)
            VALUES($id,$proposal,$actor,$at,$confirmed,$ref,$stamp,$body)
            """, ("$id", prompt.PromptId.ToString("D")), ("$proposal", prompt.ProposalId.ToString("D")),
            ("$actor", actor.Value), ("$at", Utc(prompt.GeneratedAt)), ("$confirmed", Utc(prompt.ConfirmedAt)),
            ("$ref", prompt.InstructionRef), ("$stamp", System.Text.Json.JsonSerializer.Serialize(prompt.ContextStamp)), ("$body", prompt.Text));
        return true;
    });

    public (string Reference, string Text) ReadInstruction(TicketId ticket) => database.Run(() =>
    {
        using var command = database.Command("SELECT instruction_ref FROM tickets WHERE ticket_id=$ticket", ("$ticket", ticket.Value));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new KeyNotFoundException("Ticket does not exist.");
        var reference = Optional(reader, 0);
        if (string.IsNullOrWhiteSpace(reference))
            throw new InvalidOperationException($"Ticket '{ticket}' requires an instruction document.");
        var path = Path.GetFullPath(reference, mewMew);
        if (Path.IsPathRooted(reference) || !path.StartsWith(Path.GetFullPath(mewMew) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Instruction reference must be relative to MewMew.");
        if (!File.Exists(path)) throw new FileNotFoundException($"Instruction document '{reference}' for ticket '{ticket}' is missing.");
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException($"Instruction document '{reference}' is empty.");
        return (reference, text);
    });

    public string ReadRelatedArtifacts(TicketId ticket) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT t.ticket_id,t.instruction_ref,r.body_ref FROM ticket_relations rel
            JOIN tickets t ON t.ticket_id=rel.to_ticket_id
            LEFT JOIN reports r ON r.ticket_id=t.ticket_id AND r.seq=(SELECT MAX(seq) FROM reports WHERE ticket_id=t.ticket_id)
            WHERE rel.from_ticket_id=$ticket AND rel.relation_kind='requires_info' ORDER BY t.ticket_id
            """, ("$ticket", ticket.Value));
        using var reader = command.ExecuteReader();
        List<string> result = [];
        while (reader.Read())
        {
            var reference = Optional(reader, 2);
            var path = reference is null ? null : Path.GetFullPath(reference, mewMew);
            result.Add($"## {reader.GetString(0)}\ninstruction_ref: {Optional(reader, 1)}\nreport_ref: {path ?? "none"}\n" +
                (path is null ? "成果物未提出" : File.ReadAllText(path)));
        }
        return string.Join("\n", result);
    });
}
