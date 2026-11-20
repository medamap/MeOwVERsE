using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class ConsultTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0403-" + Guid.NewGuid().ToString("N"));
    private static readonly ActorId Top = new("auditor"), Boss = new("boss"), Worker = new("worker");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "project.db"), Pooling = false }.ToString();
    public ConsultTests() => Directory.CreateDirectory(root);
    private ServiceProvider Provider(bool seed = true)
    {
        var services = new ServiceCollection();
        services.AddConsultSqlite(Connection, root, "MewMew");
        var p = services.BuildServiceProvider();
        var registry = p.GetRequiredService<RegistryService>();
        if (seed)
        {
            registry.RegisterActor(new(Top, "auditor", ActorKind.Manual, DateTimeOffset.UtcNow,
                state: ActorState.Active, skillTags: [ConsultService.TopLevelTag]));
            registry.RegisterActor(new(Boss, "boss", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
            registry.RegisterActor(new(Worker, "worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        }
        return p;
    }
    private void Sql(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private string Scalar(string sql)
    {
        using var c = new SqliteConnection(Connection); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql; return Convert.ToString(command.ExecuteScalar())!;
    }

    [Fact]
    public async Task SystemCannotUseConsultMemoryOrInstructionIssuanceEvenWithTopLevelTag()
    {
        using var p = Provider();
        var actor = SystemActors.ZipDeKure;
        Sql("""UPDATE actors SET skill_tags_json='["top-level"]' WHERE actor_id='system:zipdekure'""");
        var consult = p.GetRequiredService<ConsultService>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => consult.PullContextAsync(actor));
        Assert.Throws<UnauthorizedAccessException>(() => consult.AppendNote(actor, "forbidden", MemoryImportance.Normal));
        Assert.Throws<UnauthorizedAccessException>(() => p.GetRequiredService<MemoryService>().AppendMemory(actor, "forbidden", MemoryImportance.Normal));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => p.GetRequiredService<InstructionProposalService>().GeneratePromptAsync(actor, Guid.NewGuid()));
    }

    [Fact]
    public async Task TopLevelRoundTripWithoutWorkerDispatch_T_E2E07()
    {
        await using var p = Provider();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("audit", Worker).Value!;
        Sql("UPDATE tickets SET status='in_review'");
        var consult = p.GetRequiredService<ConsultService>();
        var context = await consult.PullContextAsync(Top, ticket.Id);
        Assert.Equal(6, context.Files.Count); Assert.Equal(1, context.Stamp.LastEventSequence);
        var proposal = consult.ProposeInstruction(Top, ticket.Id, "next instruction");
        Assert.Equal(ProposalState.Pending, proposal.State);
        HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), ticket.Id);
        await HandoffFixture.Confirm(p, root, ticket.Id, Top, "audit-session");
        var verdict = consult.SubmitTopVerdict(Top, ticket.Id, VerdictDecision.Accept, "evidence checked", "model", "audit-session");
        Assert.Equal(VerdictStage.FinalAudit, verdict.Verdict.Stage);
        Assert.Equal(Top, verdict.Verdict.JudgeActorId);
        Assert.Equal("audit-session", verdict.Verdict.SessionRef);
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
        Assert.Single(p.GetRequiredService<IVerdictLedger>().GetAll());
        Assert.Equal(TicketStatus.InReview, p.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
        Assert.Equal("0", Scalar("SELECT COUNT(*) FROM sessions"));
        Assert.Equal("1", Scalar("SELECT COUNT(*) FROM events WHERE event_kind='verdict_registered'"));
        var refreshed = await consult.PullContextAsync(Top);
        Assert.True(refreshed.Stamp.LastEventSequence > context.Stamp.LastEventSequence);
        Assert.Contains(verdict.Verdict.VerdictId.ToString(), refreshed.Files["20_decisions.md"]);
        await using var reopened = Provider(false);
        Assert.Single(reopened.GetRequiredService<ConsultService>().ListProposals(Top, ticket.Id));
    }

    [Fact]
    public async Task DraftNeverBecomesInstructionOrPromptUntilBossApprovesAndProvenancePersists()
    {
        await using var p = Provider();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("work", Worker).Value!;
        var consult = p.GetRequiredService<ConsultService>();
        var packages = p.GetRequiredService<InstructionProposalService>();
        var draft = consult.ProposeInstruction(Top, ticket.Id, "Do the work\n````\nwith evidence");
        Assert.Null(p.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.InstructionRef);
        Assert.False(Directory.Exists(Path.Combine(root, "MewMew", "Instructions")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => packages.GeneratePromptAsync(Worker, draft.ProposalId));
        Assert.Throws<UnauthorizedAccessException>(() => packages.Resolve(Top, draft.ProposalId, true));
        Assert.Throws<UnauthorizedAccessException>(() => packages.Resolve(Worker, draft.ProposalId, true));
        var rejected = consult.ProposeInstruction(Top, ticket.Id, "discard");
        Assert.Equal(ProposalState.Rejected, packages.Resolve(Boss, rejected.ProposalId, false).State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => packages.GeneratePromptAsync(Worker, rejected.ProposalId));
        var registered = packages.Resolve(Boss, draft.ProposalId, true);
        Assert.Equal(ProposalState.Registered, registered.State);
        Assert.Equal(registered.InstructionRef, p.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.InstructionRef);
        Assert.Contains(draft.Draft, File.ReadAllText(Path.Combine(root, "MewMew", registered.InstructionRef!)));
        Assert.Throws<InvalidOperationException>(() => packages.Resolve(Boss, draft.ProposalId, true));
        var prompt = await packages.GeneratePromptAsync(Worker, draft.ProposalId);
        Assert.Contains(draft.ProposalId.ToString("D"), prompt.Text);
        Assert.Contains($"confirmed_at: {registered.ConfirmedAt:O}", prompt.Text);
        Assert.Contains(draft.Draft, prompt.Text);
        Assert.Contains("50_memory.md", prompt.Text);
        Assert.StartsWith("`````text\n", prompt.Text);
        Assert.Equal("1", Scalar("SELECT COUNT(*) FROM generated_prompts"));
        Assert.Equal(prompt.Text, Scalar("SELECT body FROM generated_prompts"));
        Assert.Equal("0", Scalar("SELECT COUNT(*) FROM sessions"));
    }

    [Fact]
    public async Task EveryTopLevelOperationRejectsWorkerBossUnknownAndDisabledActors()
    {
        await using var p = Provider();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("work", Worker).Value!;
        var consult = p.GetRequiredService<ConsultService>();
        foreach (var actor in new[] { Worker, Boss, new ActorId("missing") }) await Rejected(actor);
        p.GetRequiredService<RegistryService>().SetState(Top, ActorState.Disabled);
        await Rejected(Top);
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListMemory());
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListProposals());
        Assert.Empty(p.GetRequiredService<IVerdictLedger>().GetAll());
        async Task Rejected(ActorId actor)
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => consult.PullContextAsync(actor));
            Assert.Throws<UnauthorizedAccessException>(() => consult.ProposeInstruction(actor, ticket.Id, "draft"));
            Assert.Throws<UnauthorizedAccessException>(() => consult.ListProposals(actor));
            Assert.Throws<UnauthorizedAccessException>(() => consult.SubmitTopVerdict(actor, ticket.Id, VerdictDecision.Accept, "reason", "model", "session"));
            Assert.Throws<UnauthorizedAccessException>(() => consult.AppendNote(actor, "note", MemoryImportance.High));
        }
    }

    [Fact]
    public async Task AppendNoteImportanceAndSupersessionReachContextWithSequenceFreshness()
    {
        await using var p = Provider();
        var consult = p.GetRequiredService<ConsultService>();
        var before = await consult.PullContextAsync(Top);
        var low = consult.AppendNote(Top, "low-body", MemoryImportance.Low);
        consult.AppendNote(Top, "normal-body", MemoryImportance.Normal);
        consult.AppendNote(Top, "high-body", MemoryImportance.High);
        var critical = consult.AppendNote(Top, "critical-body", MemoryImportance.Critical);
        var after = await consult.PullContextAsync(Top);
        Assert.Equal(before.Stamp.LastEventSequence + 4, after.Stamp.LastEventSequence);
        var text = after.Files["50_memory.md"];
        var ordered = new[] { "critical-body", "high-body", "normal-body", "low-body" }.Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToArray();
        Assert.Equal(ordered.Order(), ordered);
        Assert.Equal(4, p.GetRequiredService<IConsultStore>().ListMemory().Count);
        Assert.Equal(4, p.GetRequiredService<ITicketEventStore>().GetAll().Count);
        Sql($"UPDATE memory_items SET superseded_by='{critical.ItemId}' WHERE item_id='{low.ItemId}'");
        Assert.DoesNotContain("low-body", (await consult.PullContextAsync(Top)).Files["50_memory.md"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => consult.AppendNote(Top, "bad", (MemoryImportance)99));
        Assert.Throws<ArgumentException>(() => consult.AppendNote(Top, " ", MemoryImportance.Low));
    }

    [Fact]
    public async Task ManualFlagPassesThroughAndRelatedReportIsIncludedInPrompt()
    {
        await using var p = Provider();
        var ticketing = p.GetRequiredService<TicketingService>();
        var result = ticketing.RegisterTickets([new("a", "work"), new("b", "research")],
            [new("a", "b", RelationKind.RequiresInfo)], Worker).Value!;
        var ticket = result[0]; var dependency = result[1];
        Directory.CreateDirectory(Path.Combine(root, "MewMew", "Reports"));
        File.WriteAllText(Path.Combine(root, "MewMew", "Reports", "research.md"), "research evidence");
        Sql($"INSERT INTO reports VALUES('research','{dependency.Id.Value}',1,'Reports/research.md','[]','worker','2026-11-13T00:00:00Z'); UPDATE events SET is_manual=1");
        var consult = p.GetRequiredService<ConsultService>();
        Assert.True((await consult.PullContextAsync(Top, ticket.Id)).HasUnacknowledgedManualOperations);
        var proposal = consult.ProposeInstruction(Top, ticket.Id, "use research");
        var service = p.GetRequiredService<InstructionProposalService>();
        service.Resolve(Boss, proposal.ProposalId, true);
        Assert.Contains("research evidence", (await service.GeneratePromptAsync(Worker, proposal.ProposalId)).Text);
        Assert.Equal("1", Scalar("SELECT COUNT(*) FROM sqlite_master WHERE name='manual_operation_notes'"));
    }
    [Fact]
    public async Task FailedApprovalLeavesProposalAndTicketUnchangedAndCanBeRetried()
    {
        await using var p = Provider();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("work", Worker).Value!;
        var consult = p.GetRequiredService<ConsultService>();
        var proposal = consult.ProposeInstruction(Top, ticket.Id, "draft");
        var service = p.GetRequiredService<InstructionProposalService>();
        Directory.CreateDirectory(Path.Combine(root, "MewMew"));
        var blocker = Path.Combine(root, "MewMew", "Instructions");
        File.WriteAllText(blocker, "block directory creation");
        Assert.Throws<IOException>(() => service.Resolve(Boss, proposal.ProposalId, true));
        Assert.Equal(ProposalState.Pending, Assert.Single(consult.ListProposals(Top)).State);
        Assert.Null(p.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.InstructionRef);
        Assert.Equal("0", Scalar("SELECT COUNT(*) FROM events WHERE event_kind='instruction_registered'"));
        File.Delete(blocker);
        // Also roll back an instruction file if event persistence fails after file publication.
        Sql("CREATE TRIGGER fail_registration BEFORE INSERT ON events WHEN NEW.event_kind='instruction_registered' BEGIN SELECT RAISE(ABORT,'test'); END");
        Assert.Throws<SqliteException>(() => service.Resolve(Boss, proposal.ProposalId, true));
        Assert.Empty(Directory.GetFiles(blocker));
        Assert.Equal(ProposalState.Pending, Assert.Single(consult.ListProposals(Top)).State);
        Sql("DROP TRIGGER fail_registration");
        Assert.Equal(ProposalState.Registered, service.Resolve(Boss, proposal.ProposalId, true).State);
    }

    [Fact]
    public async Task FinalAuditUsesExistingRejectionAndSignatureValidationRules()
    {
        await using var p = Provider();
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("audit", Worker).Value!;
        Sql("UPDATE tickets SET status='in_review'");
        var consult = p.GetRequiredService<ConsultService>();
        HandoffFixture.SeedInputs(Connection, Path.Combine(root, "MewMew"), ticket.Id);
        await HandoffFixture.Confirm(p, root, ticket.Id, Top, "session");
        Assert.Throws<ArgumentException>(() => consult.SubmitTopVerdict(Top, ticket.Id, VerdictDecision.Accept, "reason", "", "session"));
        Assert.Throws<ArgumentNullException>(() => consult.SubmitTopVerdict(Top, ticket.Id, VerdictDecision.Reject, "reason", "model", "session"));
        Assert.Empty(p.GetRequiredService<IVerdictLedger>().GetAll());
        var rejected = consult.SubmitTopVerdict(Top, ticket.Id, VerdictDecision.Reject, "incorrect claim", "model", "session", "claim", "report:1");
        Assert.Equal(TicketStatus.Rejected, p.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
        Assert.Equal(1, rejected.RejectCount);
        Assert.True(p.GetRequiredService<JudgmentService>().VerifyChain().IsValid);
    }

    public void Dispose() => Directory.Delete(root, true);
}
