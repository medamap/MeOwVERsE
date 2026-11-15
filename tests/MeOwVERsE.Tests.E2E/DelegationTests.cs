using System.Diagnostics;
using System.Text.Json;
using MessagePack;
using MessagePipe;
using MeOwVERsE.Cli;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Vcs.Application;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Common.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class DelegationTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0504-" + Guid.NewGuid().ToString("N"));
    private string Repo => Path.Combine(root, "repo");
    private string Db => Path.Combine(root, "project.db");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db, Pooling = false }.ToString();
    private ServiceProvider provider = null!;
    private readonly TestClock clock = new();
    private readonly ActorId boss = new("boss");
    private readonly ActorId worker = new("worker");
    private DelegationService Delegations => provider.GetRequiredService<DelegationService>();
    private GuidanceService Guidance => provider.GetRequiredService<GuidanceService>();
    private TicketCommandService Commands => provider.GetRequiredService<TicketCommandService>();
    private ITicketEventStore Events => provider.GetRequiredService<ITicketEventStore>();
    private ContextService Context => provider.GetRequiredService<ContextService>();
    private VcsService Vcs => provider.GetRequiredService<VcsService>();
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(clock);
        services.AddNyajestyBoard(Connection, Repo, Path.Combine(Repo, "MewMew"))
            .AddConsultSqlite(Connection, Repo, Path.Combine(Repo, "MewMew")).AddVcsSqlite(Connection);
        return services.BuildServiceProvider();
    }
    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Repo);
        Git("init", "-b", "main"); Git("config", "user.name", "Delegation test"); Git("config", "user.email", "test@example.invalid");
        File.WriteAllText(Path.Combine(Repo, ".gitignore"), "ContextFiles/\nMewMew/\n");
        File.WriteAllText(Path.Combine(Repo, "work.txt"), "working baseline");
        Git("add", "."); Git("commit", "-m", "baseline"); Git("checkout", "-b", "milestone/DM5");
        provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(boss, "Boss", ActorKind.Human, clock.UtcNow, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(worker, "Worker", ActorKind.Manual, clock.UtcNow, skillTags: ["top-level"], state: ActorState.Active));
        Guidance.DefineStrategy(new(), boss); Guidance.Create("DM5", "DM5", Repo, boss); Guidance.Create("OTHER", "Other", Repo, boss);
        return Task.CompletedTask;
    }
    public async Task DisposeAsync() { await provider.DisposeAsync(); Directory.Delete(root, true); }
    private Ticket Ticket(string milestone = "DM5") => Commands.Register([new("ticket", "Delegation ticket", Milestone: milestone)], [], boss).Single();
    private Delegation Grant(params DelegatedOperation[] operations) => Delegations.Grant(boss, Repo, "DM5", operations, clock.UtcNow.AddHours(1), "Milestone delegation");
    private string Git(params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30000)); Assert.True(process.ExitCode == 0, error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult().Trim();
    }
    private void Accept(Ticket ticket, Delegation grant)
    {
        Commands.Force(ticket.Id, TicketStatus.InReview, worker, grant.Id, "review", Repo);
        provider.GetRequiredService<JudgmentService>().RecordVerdict(new(Guid.NewGuid(), ticket.Id,
            VerdictStage.FinalAudit, VerdictDecision.Accept, null, "audited", worker, "test", "audit-session", clock.UtcNow));
        provider.GetRequiredService<BossAcceptanceService>().Accept(ticket.Id, worker, "delegated acceptance", "accept-session", grant.Id, Repo);
    }

    [Fact]
    public void SystemActorCannotGrantRevokeUseDelegationOrAccept()
    {
        var ticket = Ticket();
        var grant = Grant(DelegatedOperation.Acceptance, DelegatedOperation.Force);
        var actor = SystemActors.ZipDeKure;
        Assert.Throws<InvalidOperationException>(() => Delegations.Grant(actor, Repo, "DM5", [DelegatedOperation.Acceptance], clock.UtcNow.AddHours(1), "forbidden"));
        Assert.Throws<InvalidOperationException>(() => Delegations.Revoke(grant.Id, actor));
        Assert.Throws<InvalidOperationException>(() => Delegations.Validate(grant.Id, actor, Repo, "DM5", DelegatedOperation.Acceptance));
        Commands.Force(ticket.Id, TicketStatus.InReview, worker, grant.Id, "review", Repo);
        provider.GetRequiredService<JudgmentService>().RecordVerdict(new(Guid.NewGuid(), ticket.Id,
            VerdictStage.FinalAudit, VerdictDecision.Accept, null, "audited", worker, "test", "audit-session", clock.UtcNow));
        var before = Events.GetAll().Count;
        var acceptance = provider.GetRequiredService<BossAcceptanceService>();
        Assert.Throws<UnauthorizedAccessException>(() => acceptance.Accept(ticket.Id, actor, "forbidden", "session"));
        Assert.Throws<InvalidOperationException>(() => acceptance.Accept(ticket.Id, actor, "forbidden", "session", grant.Id, Repo));
        Assert.Equal(before, Events.GetAll().Count);
        Assert.Equal(TicketStatus.InReview, provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
    }

    [Fact(DisplayName = "T-E2E05: delegation → audited acceptance → milestone rollback → durable lesson in next context/prompt")]
    public async Task FullWorkflowPreservesHistoryAndInjectsFailureLesson()
    {
        var ticket = Ticket(); var other = Ticket("OTHER");
        var grant = Grant(DelegatedOperation.Force, DelegatedOperation.Acceptance, DelegatedOperation.Rollback);
        var baseline = Git("rev-parse", "HEAD");
        Accept(ticket, grant);
        var accepted = Events.GetAll().Where(e => e.TicketId == ticket.Id && e.To == TicketStatus.Accepted).Single();
        Assert.Equal(grant.Id, accepted.AuthorizationRef); Assert.Equal(boss, accepted.ApprovedBy); Assert.False(accepted.IsManual);
        Assert.Equal(grant.Id, Events.GetAll().Last(e => e.EventKind == TicketEventKind.VerdictRegistered).AuthorizationRef);
        File.WriteAllText(Path.Combine(Repo, "work.txt"), "broken implementation"); Git("add", "."); Git("commit", "-m", "intentional failure");
        var failedHead = Git("rev-parse", "HEAD");
        await Vcs.RollbackAsync("DM5", baseline, worker, grant.Id, "bad implementation", "missing invariant", "verify invariant first");
        Assert.Equal("working baseline", File.ReadAllText(Path.Combine(Repo, "work.txt")));
        Assert.NotEqual(baseline, Git("rev-parse", "HEAD")); Assert.Equal(failedHead, Git("rev-parse", "HEAD^"));
        Assert.Equal(TicketStatus.Ready, provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
        Assert.Equal(TicketStatus.New, provider.GetRequiredService<ITicketRepository>().Get(other.Id)!.Status);
        Assert.All(provider.GetRequiredService<IForceOperationStore>().GetAll(), f => Assert.Equal(grant.Id, f.AuthorizationRef));
        var completed = Assert.Single(Events.GetAll(), e => e.EventKind == TicketEventKind.RollbackCompleted);
        Assert.Equal(Git("rev-parse", "HEAD"), completed.Vcs!.CommitRef);
        var memory = Assert.Single(provider.GetRequiredService<MemoryService>().ListMemory());
        Assert.Equal(MemoryImportance.High, memory.Importance); Assert.Contains("missing invariant", memory.Body);
        Assert.Contains("verify invariant first", memory.Body); Assert.Contains(grant.Id, memory.SourceRef);
        await provider.DisposeAsync(); provider = Provider(); // Restart, not just cached service state.
        var context = await Context.RegenerateAsync();
        Assert.Contains(grant.Id, context.Files["30_open_items.md"]);
        Assert.Contains("bad implementation", context.Files["30_open_items.md"]);
        Assert.Contains("verify invariant first", context.Files["40_next.md"]);
        Assert.Contains("missing invariant", context.Files["50_memory.md"]);
        Assert.Contains(provider.GetRequiredService<IBoardApi>().List().Delegations!, text => text.Contains(grant.Id));
        var proposal = provider.GetRequiredService<ConsultService>().ProposeInstruction(worker, ticket.Id, "Retry safely");
        var instructions = provider.GetRequiredService<InstructionProposalService>(); instructions.Resolve(boss, proposal.ProposalId, true);
        Assert.Contains("verify invariant first", (await instructions.GeneratePromptAsync(worker, proposal.ProposalId)).Text);
        Assert.True(provider.GetRequiredService<JudgmentService>().VerifyChain(ticket.Id).IsValid);
    }

    [Fact]
    public async Task ScopeExpiryRevocationAndMilestoneCompletionAreEnforcedAndDisplayed()
    {
        var ticket = Ticket(); var other = Ticket("OTHER"); var grant = Grant(DelegatedOperation.Force);
        Assert.Throws<InvalidOperationException>(() => Commands.Force(other.Id, TicketStatus.Accepted, worker, grant.Id, "outside milestone", Repo));
        Assert.Throws<InvalidOperationException>(() => Commands.Force(ticket.Id, TicketStatus.Accepted, worker, grant.Id, "outside project", root));
        Assert.Throws<InvalidOperationException>(() => Delegations.Validate(grant.Id, worker, Repo, "DM5", DelegatedOperation.Push));
        Assert.Empty(provider.GetRequiredService<IForceOperationStore>().GetAll());
        Commands.Force(ticket.Id, TicketStatus.Ready, worker, grant.Id, "first execution", Repo);
        Commands.Force(ticket.Id, TicketStatus.InReview, worker, grant.Id, "reusable execution", Repo);
        Assert.All(provider.GetRequiredService<IForceOperationStore>().GetAll(), f => Assert.Equal(grant.Id, f.AuthorizationRef));
        Delegations.Revoke(grant.Id, boss);
        Assert.Throws<InvalidOperationException>(() => Commands.Force(ticket.Id, TicketStatus.Accepted, worker, grant.Id, "revoked", Repo));
        Assert.DoesNotContain(grant.Id, (await Context.RegenerateAsync()).Files["30_open_items.md"]);
        Assert.Empty(provider.GetRequiredService<IBoardApi>().List().Delegations!);
        var expires = Grant(DelegatedOperation.Force); clock.UtcNow = expires.ExpiresAt!.Value;
        Assert.Throws<InvalidOperationException>(() => Commands.Force(ticket.Id, TicketStatus.Accepted, worker, expires.Id, "expired exactly at deadline", Repo));
        Assert.NotNull(provider.GetRequiredService<IDelegationStore>().List().Single(g => g.Id == expires.Id).RevokedAt);
        var completes = Grant(DelegatedOperation.Force); Guidance.Close("DM5", worker);
        Assert.Empty(Delegations.ListActive());
        Assert.Contains(Events.GetAll(), e => e.EventKind == TicketEventKind.DelegationRevoked && e.AuthorizationRef == completes.Id && e.Delegation!.EndReason == "milestone completed");
    }

    [Fact]
    public async Task HostedPollersEndExpiredDelegationsWithoutACommand()
    {
        var grant = Grant(DelegatedOperation.Force);
        var model = provider.GetRequiredService<BoardReadModel>();
        var node = provider.GetRequiredService<ContextRegenerationNode>();
        await model.InitializeAsync(); await node.InitializeAsync();
        Assert.Contains(model.Snapshot.Delegations!, text => text.Contains(grant.Id));
        clock.UtcNow = grant.ExpiresAt!.Value;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (model.Snapshot.Delegations!.Length != 0 || Context.GetContext()["30_open_items.md"].Contains(grant.Id))
            await Task.Delay(20, timeout.Token);
        Assert.NotNull(provider.GetRequiredService<IDelegationStore>().List().Single(g => g.Id == grant.Id).RevokedAt);
        Assert.Null(model.LastFailure); Assert.Null(node.LastFailure);
    }

    [Fact]
    public void BossActiveActorsDeadlinesAndMoneyExclusionAreMandatory()
    {
        Assert.Throws<InvalidOperationException>(() => Delegations.Grant(worker, Repo, "DM5", [DelegatedOperation.Force], null, "forged"));
        Assert.Throws<ArgumentException>(() => Delegations.Grant(boss, Repo, null, [DelegatedOperation.Force], null, "no deadline"));
        Assert.Throws<ArgumentException>(() => Grant((DelegatedOperation)999));
        Assert.Throws<ArgumentException>(() => Grant());
        var ticket = Ticket(); var grant = Grant(DelegatedOperation.Force);
        var registry = provider.GetRequiredService<RegistryService>(); registry.SetState(worker, ActorState.Disabled);
        Assert.Throws<InvalidOperationException>(() => Commands.Force(ticket.Id, TicketStatus.Accepted, worker, grant.Id, "disabled worker", Repo));
        registry.SetState(worker, ActorState.Active); registry.SetState(boss, ActorState.Disabled);
        Assert.Throws<InvalidOperationException>(() => Commands.Force(ticket.Id, TicketStatus.Accepted, worker, grant.Id, "disabled grantor", Repo));
        Assert.Empty(provider.GetRequiredService<IForceOperationStore>().GetAll());
    }

    [Fact]
    public async Task GitFailureRetainsLessonAndNoCompensationOrFalseCompletion()
    {
        var ticket = Ticket(); var grant = Grant(DelegatedOperation.Rollback, DelegatedOperation.Force);
        var baseline = Git("rev-parse", "HEAD"); Commands.Force(ticket.Id, TicketStatus.Failed, worker, grant.Id, "failure", Repo);
        Git("checkout", "main");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Vcs.RollbackAsync("DM5", baseline, worker, grant.Id, "failure", "wrong branch", "check milestone branch"));
        Assert.Single(provider.GetRequiredService<MemoryService>().ListMemory());
        Assert.Single(Events.GetAll(), e => e.EventKind == TicketEventKind.RollbackFailed);
        Assert.DoesNotContain(Events.GetAll(), e => e.EventKind == TicketEventKind.RollbackCompleted);
        Assert.Equal(TicketStatus.Failed, provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
        Assert.Contains("wrong branch", (await Context.RegenerateAsync()).Files["50_memory.md"]);
    }

    [Fact]
    public async Task MemoryWriteFailurePreventsGitAndRollbackIntent()
    {
        var grant = Grant(DelegatedOperation.Rollback, DelegatedOperation.Force);
        var baseline = Git("rev-parse", "HEAD");
        using (var connection = new SqliteConnection(Connection))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER reject_lesson BEFORE INSERT ON memory_items BEGIN SELECT RAISE(ABORT,'lesson unavailable'); END";
            command.ExecuteNonQuery();
        }
        await Assert.ThrowsAsync<SqliteException>(() => Vcs.RollbackAsync("DM5", baseline, worker, grant.Id, "failure", "cause", "prevention"));
        Assert.Equal(baseline, Git("rev-parse", "HEAD"));
        Assert.DoesNotContain(Events.GetAll(), e => e.EventKind is TicketEventKind.RollbackStarted or TicketEventKind.FailureLessonRecorded);
        Assert.Empty(provider.GetRequiredService<MemoryService>().ListMemory());
    }

    [Fact]
    public async Task MissingRollbackScopeOrLessonAndPendingIntentPreventSideEffects()
    {
        var ticket = Ticket(); var grant = Grant(DelegatedOperation.Force); var baseline = Git("rev-parse", "HEAD");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Vcs.RollbackAsync("DM5", baseline, worker, grant.Id, "bad", "cause", "avoid"));
        var rollback = Grant(DelegatedOperation.Rollback, DelegatedOperation.Force);
        await Assert.ThrowsAsync<ArgumentException>(() => Vcs.RollbackAsync("DM5", baseline, worker, rollback.Id, "bad", "", "avoid"));
        Assert.Empty(provider.GetRequiredService<MemoryService>().ListMemory()); Assert.Equal(baseline, Git("rev-parse", "HEAD"));
        Delegations.PrepareRollback(rollback.Id, worker, "DM5", baseline, "crash", "process interrupted", "reconcile intent");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Vcs.RollbackAsync("DM5", baseline, worker, rollback.Id, "retry", "pending", "inspect first"));
        Assert.Single(provider.GetRequiredService<MemoryService>().ListMemory());
        Assert.Equal(TicketStatus.New, provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status);
    }

    [Fact]
    public async Task DelegatedPushAndMergeRetainAuthorizationAcrossStartedCompletedAndFailedEvents()
    {
        var ticket = Ticket(); var grant = Grant(DelegatedOperation.Push, DelegatedOperation.Merge);
        Git("init", "--bare", Path.Combine(root, "remote.git")); Git("remote", "add", "origin", Path.Combine(root, "remote.git"));
        var link = await Vcs.BranchAsync(ticket.Id, VcsHost.Github, "ticket/" + ticket.Id, "milestone/DM5", worker, Repo);
        await Vcs.ExecuteAsync(link.LinkId, VcsOperation.Push, worker, Repo, grant.Id);
        await Vcs.ExecuteAsync(link.LinkId, VcsOperation.Push, worker, Repo, grant.Id);
        var pushes = Events.GetAll().Where(e => e.EventKind == TicketEventKind.VcsOperationCompleted && e.Vcs?.Operation == "push").ToArray();
        Assert.Equal(2, pushes.Length); Assert.All(pushes, e => Assert.Equal(grant.Id, e.AuthorizationRef));
        // The adapter is replaceable at this boundary; merge coverage must not contact a real host.
        var store = provider.GetRequiredService<IVcsStore>(); store.Save(link with { PrUrl = "https://example.invalid/pr/1" });
        var adapter = new ObservedAdapter(() =>
        {
            using var fresh = Provider();
            var started = fresh.GetRequiredService<ITicketEventStore>().GetAll().Last();
            Assert.Equal(TicketEventKind.VcsOperationStarted, started.EventKind); Assert.Equal(grant.Id, started.AuthorizationRef);
        });
        var service = new VcsService(store, adapter, provider.GetRequiredService<ITicketRepository>(), Events,
            provider.GetRequiredService<ITicketingTransaction>(), clock, Guidance, Delegations);
        await service.ExecuteAsync(link.LinkId, VcsOperation.Merge, worker, Repo, grant.Id);
        Assert.Equal(grant.Id, Events.GetAll().Last().AuthorizationRef);
        adapter.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(link.LinkId, VcsOperation.Merge, worker, Repo, grant.Id));
        Assert.Equal(TicketEventKind.VcsOperationFailed, Events.GetAll().Last().EventKind); Assert.Equal(grant.Id, Events.GetAll().Last().AuthorizationRef);
        var count = adapter.Calls; Delegations.Revoke(grant.Id, boss);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(link.LinkId, VcsOperation.Merge, worker, Repo, grant.Id));
        Assert.Equal(count, adapter.Calls);
    }

    [Fact]
    public void BoardForcePanelUsesApplicableDelegationAndRecordsItsId()
    {
        var ticket = Ticket(); var other = Ticket("OTHER"); var grant = Grant(DelegatedOperation.Force);
        var api = provider.GetRequiredService<IBoardApi>();
        Assert.Contains(api.Get(ticket.Id.Value).Authorizations, a => a.Id == grant.Id);
        Assert.DoesNotContain(api.Get(other.Id.Value).Authorizations, a => a.Id == grant.Id);
        api.Execute(ticket.Id.Value, new("force", "ready", "boss panel under delegation", grant.Id));
        Assert.Equal(grant.Id, Events.GetAll().Last().AuthorizationRef);
        Delegations.Revoke(grant.Id, boss);
        Assert.DoesNotContain(api.Get(ticket.Id.Value).Authorizations, a => a.Id == grant.Id);
    }

    [Fact]
    public void LifecycleBoundaryMessagesAreStampedAndPublishedOnlyAfterCommit()
    {
        List<MvMessage> messages = [];
        using var subscription = provider.GetRequiredService<ISubscriber<MvMessage>>().Subscribe(message =>
        {
            if (message.Envelope.MessageType is not (MessageType.DelegationGranted or MessageType.DelegationRevoked)) return;
            using var fresh = Provider();
            var payload = MessagePackSerializer.Deserialize<DelegationPayload>(message.Payload);
            var grant = fresh.GetRequiredService<IDelegationStore>().List().Single(g => g.Id == payload.Id);
            Assert.Equal(message.Envelope.MessageType == MessageType.DelegationRevoked, grant.RevokedAt is not null);
            Assert.Equal(Repo, payload.Project); Assert.Equal("DM5", payload.Milestone); Assert.NotNull(payload.ExpiresAt);
            Assert.True(message.Envelope.Serial > 0); Assert.NotEqual(CorrelationId.Empty, message.Envelope.CorrelationId);
            Assert.Equal(new(DomainGroup.KittenKitten, DomainRole.Ticketing), message.Envelope.Source);
            messages.Add(message);
        });
        var grant = Grant(DelegatedOperation.Force); Delegations.Revoke(grant.Id, boss);
        Assert.Equal(6, messages.Count);
        Assert.All(messages.GroupBy(m => m.Envelope.MessageType), group => Assert.Equal(
            new[] { DomainRole.Board, DomainRole.Consultation, DomainRole.Doctor }.Order(), group.Select(m => m.Envelope.DestinationRole).Order()));
    }

    [Fact]
    public void CliGrantForceRevokeAndMoneyRejectionUseThisProject()
    {
        var ticket = Ticket();
        (int Code, string Text) Call(string actor, params string[] args)
        {
            using var output = new StringWriter(); using var error = new StringWriter();
            var code = Program.Run(["--db", Db, "--workspace", Repo, "--actor", actor, "--json", ..args], output, error);
            Assert.Equal("", error.ToString()); return (code, output.ToString());
        }
        foreach (var monetary in new[] { "contract", "billing", "purchase", "money", "spending", "force,purchase" })
        {
            var rejected = Call("boss", "delegation", "grant", "--operations", monetary, "--milestone", "DM5", "--reason", "not delegable");
            Assert.Equal(1, rejected.Code);
        }
        Assert.Empty(Delegations.ListActive());
        var granted = Call("boss", "delegation", "grant", "--operations", "force,acceptance", "--milestone", "DM5", "--reason", "milestone only");
        Assert.Equal(0, granted.Code);
        using var parsed = JsonDocument.Parse(granted.Text); var id = parsed.RootElement.GetProperty("id").GetString()!;
        Assert.Equal(0, Call("worker", "force", ticket.Id.Value, "--to", "ready", "--reason", "delegated", "--auth", id).Code);
        Assert.Equal(0, Call("worker", "force", ticket.Id.Value, "--to", "in_review", "--reason", "review", "--auth", id).Code);
        provider.GetRequiredService<JudgmentService>().RecordVerdict(new(Guid.NewGuid(), ticket.Id, VerdictStage.FinalAudit,
            VerdictDecision.Accept, null, "audited", worker, "test", "audit", clock.UtcNow));
        Assert.Equal(0, Call("worker", "accept", ticket.Id.Value, "--auth", id).Code);
        Assert.Equal(1, Call("worker", "delegation", "revoke", id).Code);
        Assert.Equal(0, Call("boss", "delegation", "revoke", id).Code);
        Assert.Equal(1, Call("worker", "force", ticket.Id.Value, "--to", "accepted", "--reason", "revoked", "--auth", id).Code);
    }

    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.Parse("2026-11-13T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }
    private sealed class ObservedAdapter(Action observe) : IVcsAdapter
    {
        public bool Fail { get; set; }
        public int Calls { get; private set; }
        public Task<VcsResult> ExecuteAsync(VcsOperation operation, VcsLink link, string repositoryPath, string? title = null,
            string? body = null, CancellationToken cancellationToken = default)
        {
            Calls++; observe(); if (Fail) throw new InvalidOperationException("host failure");
            return Task.FromResult(new VcsResult(State: "merged", MergedAt: DateTimeOffset.UtcNow));
        }
    }
}
