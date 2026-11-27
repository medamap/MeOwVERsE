using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

/// <summary>
/// PROMPT-2: the instruction written with a rejection waits for the next execution of the
/// ticket. A newer verdict supersedes it, so a stale correction never reaches a later run.
/// </summary>
public sealed class VerdictPromptTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "kkt-prompt2-" + Guid.NewGuid() + ".db");
    private static readonly ActorId Judge = new("gemini");
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
    private string Connection => "Data Source=" + path + ";Pooling=False";
    private ServiceProvider Provider() => new ServiceCollection().AddJudgmentSqlite(Connection).BuildServiceProvider();

    private static TicketId Ticket(ServiceProvider p) =>
        p.GetRequiredService<TicketingService>().RegisterTicket("prompt", Judge).Value!.Id;

    private static Verdict Create(TicketId id, VerdictDecision decision) =>
        new(Guid.NewGuid(), id, VerdictStage.Stage1, decision,
            decision == VerdictDecision.Reject ? "missing_file" : null, "Correct boundary check at specified location",
            Judge, "model", "Sessions/judge.md", Now, reasonLocation: decision == VerdictDecision.Reject ? "src/test.cs:12" : null);

    private static RecordedVerdict Submit(ServiceProvider p, Verdict verdict, string? prompt = null) =>
        p.GetRequiredService<JudgmentService>().RecordVerdictWithPrompt(verdict, prompt);

    private static IVerdictPromptStore Store(ServiceProvider p) => p.GetRequiredService<IVerdictPromptStore>();

    [Fact(DisplayName = "PROMPT-2/3: a rejection with an instruction stores it as pending")]
    public void ARejectionWithAnInstructionStoresItAsPending()
    {
        using var p = Provider(); var id = Ticket(p);
        var recorded = Submit(p, Create(id, VerdictDecision.Reject), "直した指示：テストを先に直せ");

        var pending = Assert.Single(Store(p).GetByTicket(id));
        Assert.Equal(recorded.Verdict.VerdictId, pending.VerdictId);
        Assert.Equal(VerdictPromptState.Pending, pending.State);
        Assert.Equal("直した指示：テストを先に直せ", pending.Prompt);
        Assert.Null(pending.DeliveredSessionId);
        Assert.Equal(recorded.Verdict.VerdictId, Store(p).GetPending(id)!.VerdictId);
    }

    [Fact(DisplayName = "PROMPT-2/3: a rejection without an instruction stores nothing")]
    public void ARejectionWithoutAnInstructionStoresNothing()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject));
        Assert.Empty(Store(p).GetByTicket(id));
        Assert.Null(Store(p).GetPending(id));
    }

    [Theory(DisplayName = "PROMPT-2/3: a new verdict supersedes the waiting instruction")]
    [InlineData(VerdictDecision.Reject, true)]
    [InlineData(VerdictDecision.Reject, false)]
    [InlineData(VerdictDecision.Accept, false)]
    [InlineData(VerdictDecision.Fail, false)]
    public void ANewVerdictSupersedesTheWaitingInstruction(VerdictDecision decision, bool withInstruction)
    {
        using var p = Provider(); var id = Ticket(p);
        var first = Submit(p, Create(id, VerdictDecision.Reject), "first instruction").Verdict;

        // The newer verdict defines the ground to work from again.
        Submit(p, Create(id, decision), withInstruction ? "second instruction" : null);

        // The waiting instruction is superseded; no run consumed it, so the session stays null.
        var superseded = Store(p).GetByTicket(id).Single(x => x.VerdictId == first.VerdictId);
        Assert.Equal(VerdictPromptState.Superseded, superseded.State);
        Assert.Null(superseded.DeliveredSessionId);
        // The newer instruction is the only one waiting now.
        var pending = Store(p).GetPending(id);
        if (!withInstruction) Assert.Null(pending);
        else
        {
            Assert.NotNull(pending);
            Assert.NotEqual(first.VerdictId, pending!.VerdictId);
        }
    }

    [Fact(DisplayName = "PROMPT-2/3: the newer instruction waits in place of the superseded one")]
    public void TheNewerInstructionWaitsInPlaceOfTheSupersededOne()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "first instruction");
        var second = Submit(p, Create(id, VerdictDecision.Reject), "second instruction").Verdict;

        var pending = Store(p).GetPending(id);
        Assert.NotNull(pending);
        Assert.Equal(second.VerdictId, pending!.VerdictId);
        Assert.Equal("second instruction", pending.Prompt);
        Assert.Equal(VerdictPromptState.Pending, pending.State);
    }

    [Fact(DisplayName = "PROMPT-2/3: a verdict of another ticket leaves the waiting instruction alone")]
    public void AVerdictOfAnotherTicketLeavesTheWaitingInstructionAlone()
    {
        using var p = Provider(); var id = Ticket(p); var other = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "first instruction");
        Submit(p, Create(other, VerdictDecision.Accept));

        var pending = Store(p).GetPending(id);
        Assert.NotNull(pending);
        Assert.Equal(VerdictPromptState.Pending, pending!.State);
    }

    [Fact(DisplayName = "PROMPT-2/3: only a rejection carries an instruction")]
    public void OnlyARejectionCarriesAnInstruction()
    {
        using var p = Provider(); var id = Ticket(p);
        Assert.Throws<ArgumentException>(() => Submit(p, Create(id, VerdictDecision.Accept), "instruction"));
        Assert.Empty(Store(p).GetByTicket(id));
    }

    [Fact(DisplayName = "PROMPT-2/3: the consumption of an instruction records the session")]
    public void TheConsumptionOfAnInstructionRecordsTheSession()
    {
        using var p = Provider(); var id = Ticket(p);
        var recorded = Submit(p, Create(id, VerdictDecision.Reject), "instruction");
        Store(p).MarkConsumed(recorded.Verdict.VerdictId, VerdictPromptState.Delivered, "session-0001", Now);

        var delivered = Assert.Single(Store(p).GetByTicket(id));
        Assert.Equal(VerdictPromptState.Delivered, delivered.State);
        Assert.Equal("session-0001", delivered.DeliveredSessionId);
        Assert.Null(Store(p).GetPending(id));
    }

    [Fact(DisplayName = "PROMPT-2/3: the verdict ledger keeps its chain when an instruction is stored")]
    public void TheVerdictLedgerKeepsItsChainWhenAnInstructionIsStored()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "instruction");
        Submit(p, Create(id, VerdictDecision.Accept));

        var chain = p.GetRequiredService<JudgmentService>().VerifyChain(id);
        Assert.True(chain.IsValid);
        Assert.Equal(2, chain.CheckedCount);
        // The instruction lives beside the ledger, not inside it.
        Assert.Equal(2, p.GetRequiredService<IVerdictLedger>().GetByTicket(id).Count);
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); File.Delete(path); }
}
