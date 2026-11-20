using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;
using Xunit;
using Pack = MeOwVERsE.SkillPack.Program;

namespace MeOwVERsE.Tests.E2E;

public sealed class SkillPackTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0505-" + Guid.NewGuid().ToString("N"));
    public SkillPackTests() => Directory.CreateDirectory(root);
    private Pack.Request Request(string operation, string actor = "auditor") =>
        new(operation, Path.Combine(root, "installation.db"), root, Path.Combine(root, "MewMew"), actor);

    private JsonElement Cli(params string[] args)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        var exit = MeOwVERsE.Cli.Program.Run(["--db", Request("").Db, "--workspace", root,
            "--mew-mew", Request("").MewMew, "--actor", "boss", "--json", .. args], output, error);
        Assert.True(exit == 0, output + error.ToString());
        return JsonDocument.Parse(output.ToString()).RootElement.Clone();
    }

    [Fact]
    public async Task InstalledPackStartsWizardThroughContextAndNoteWithoutRunningProjectSteps()
    {
        await Pack.Execute(Request("bootstrap", "boss"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Pack.Execute(Request("bootstrap", "boss")));
        var before = Assert.IsType<GeneratedContext>(await Pack.Execute(Request("pull_context")));
        Assert.Equal(6, before.Files.Count);
        var planPath = Path.Combine(root, "plan.json");
        var plan = new
        {
            name = "demo", local_path = Path.Combine(root, "demo"), remote_url = Path.Combine(root, "demo.git"),
            host_kind = "github", framework_url = root, framework_ref = "main", prompt = "Build a demo",
            strategy = new { main = "main", develop = "develop", milestone_pattern = "milestone/<id>", ticket_pattern = "ticket/<ticket-id>" },
            datastore = "datastore", ticket_prefix = "KKT-"
        };
        File.WriteAllText(planPath, JsonSerializer.Serialize(plan));
        var note = Assert.IsType<MemoryItem>(await Pack.Execute(Request("append_note") with
        { Body = File.ReadAllText(planPath) + "\nBoss must approve each step." }));
        var after = Assert.IsType<GeneratedContext>(await Pack.Execute(Request("pull_context")));
        Assert.True(after.Stamp.LastEventSequence > before.Stamp.LastEventSequence);
        Assert.Contains("Build a demo", after.Files["50_memory.md"]);
        Assert.False(string.IsNullOrWhiteSpace(note.ItemId));
        var started = Cli("project", "init", "--plan", planPath);
        Assert.Equal("remote", started.GetProperty("initialization").GetProperty("step").GetString());
        var id = started.GetProperty("initialization").GetProperty("id").GetString()!;
        Assert.True(started.GetProperty("presentation").GetProperty("event_id").GetGuid() != Guid.Empty);
        Assert.Equal("remote", Cli("project", "show", id).GetProperty("step").GetString());
        Assert.False(Directory.Exists(plan.local_path)); Assert.False(Directory.Exists(plan.remote_url));
        using var db = new SqliteConnection($"Data Source={Request("").Db}"); db.Open();
        using var count = db.CreateCommand(); count.CommandText = "SELECT COUNT(*) FROM sessions";
        Assert.Equal(0L, count.ExecuteScalar());
    }

    [Fact]
    public async Task AdapterPreservesTopLevelAndBossBoundariesAndProposalProvenance()
    {
        await Pack.Execute(Request("bootstrap", "boss"));
        var ticket = Cli("register", "--title", "pack test").GetProperty("id").GetString()!;
        var proposal = Assert.IsType<InstructionProposal>(await Pack.Execute(Request("propose_instruction") with
        { Ticket = ticket, Body = "Implement with evidence" }));
        Assert.Equal(ProposalState.Pending, proposal.State);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Pack.Execute(Request("generate_prompt", "operator") with { Proposal = proposal.ProposalId }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Pack.Execute(Request("resolve_proposal") with { Proposal = proposal.ProposalId, Approve = true }));
        await Pack.Execute(Request("resolve_proposal", "boss") with { Proposal = proposal.ProposalId, Approve = true });
        var prompt = Assert.IsType<GeneratedPrompt>(await Pack.Execute(Request("generate_prompt", "operator") with { Proposal = proposal.ProposalId }));
        Assert.Equal(proposal.ProposalId, prompt.ProposalId);
        Assert.Contains("Implement with evidence", prompt.Text);
        Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<InstructionProposal>>(await Pack.Execute(Request("list_proposals"))));
        foreach (var actor in new[] { "operator", "boss", "missing" })
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Pack.Execute(Request("pull_context", actor)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Pack.Execute(Request("append_note", actor) with { Body = "note" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Pack.Execute(Request("propose_instruction", actor) with { Ticket = ticket, Body = "draft" }));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Pack.Execute(Request("submit_verdict", actor) with
            { Ticket = ticket, Decision = VerdictDecision.Accept, Body = "reason", Model = "model", Session = "session" }));
        }
        // Reach final-audit input without dispatching a real worker in this adapter contract test.
        using var db = new SqliteConnection($"Data Source={Request("").Db}"); db.Open();
        using var command = db.CreateCommand(); command.CommandText = "UPDATE tickets SET status='in_review'"; command.ExecuteNonQuery();
        await Assert.ThrowsAsync<ArgumentException>(() => Pack.Execute(Request("submit_verdict") with
        { Ticket = ticket, Decision = VerdictDecision.Accept, Body = "reason", Model = "", Session = "session" }));
        var services = new ServiceCollection();
        services.AddConsultSqlite(db.ConnectionString, root, Request("").MewMew);
        using (var provider = services.BuildServiceProvider())
        {
            HandoffFixture.SeedInputs(db.ConnectionString, Request("").MewMew, new(ticket));
            await HandoffFixture.Confirm(provider, root, new(ticket), new("auditor"), "actual-session");
        }
        var recorded = Assert.IsType<RecordedVerdict>(await Pack.Execute(Request("submit_verdict") with
        { Ticket = ticket, Decision = VerdictDecision.Accept, Body = "checked", Model = "actual-model", Session = "actual-session" }));
        Assert.Equal("actual-model", recorded.Verdict.Model);
        Assert.Equal(new ActorId("auditor"), recorded.Verdict.JudgeActorId);
        command.CommandText = "SELECT status FROM tickets";
        Assert.Equal("in_review", command.ExecuteScalar());
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
