using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

/// <summary>
/// CORRECT-1: the instruction written with a rejection is stored as a correction and waits
/// for the next execution of the ticket. A newer verdict supersedes it, so a stale correction
/// never reaches a later run. (Carries the PROMPT-2 cases onto the corrections store.)
/// </summary>
public sealed class CorrectionTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), "kkt-correct1-" + Guid.NewGuid() + ".db");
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

    private static ICorrectionStore Store(ServiceProvider p) => p.GetRequiredService<ICorrectionStore>();

    [Fact(DisplayName = "CORRECT-1/1: a rejection with an instruction stores it as a pending correction")]
    public void ARejectionWithAnInstructionStoresItAsPending()
    {
        using var p = Provider(); var id = Ticket(p);
        var recorded = Submit(p, Create(id, VerdictDecision.Reject), "直した指示：テストを先に直せ");

        var pending = Assert.Single(Store(p).GetByTicket(id));
        Assert.Equal(recorded.Verdict.VerdictId, pending.CorrectionId);
        Assert.Equal(recorded.Verdict.VerdictId, pending.VerdictId);
        Assert.Equal(CorrectionSource.Verdict, pending.Source);
        Assert.Equal(Judge.Value, pending.Author);
        Assert.Equal(CorrectionState.Pending, pending.State);
        Assert.Equal("直した指示：テストを先に直せ", pending.Prompt);
        Assert.Null(pending.DeliveredSessionId);
        Assert.Equal(recorded.Verdict.VerdictId, Store(p).GetPending(id)!.CorrectionId);
    }

    [Fact(DisplayName = "CORRECT-1/1: a rejection without an instruction stores nothing")]
    public void ARejectionWithoutAnInstructionStoresNothing()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject));
        Assert.Empty(Store(p).GetByTicket(id));
        Assert.Null(Store(p).GetPending(id));
    }

    [Theory(DisplayName = "CORRECT-1/1: a new verdict supersedes the waiting correction")]
    [InlineData(VerdictDecision.Reject, true)]
    [InlineData(VerdictDecision.Reject, false)]
    [InlineData(VerdictDecision.Accept, false)]
    [InlineData(VerdictDecision.Fail, false)]
    public void ANewVerdictSupersedesTheWaitingCorrection(VerdictDecision decision, bool withInstruction)
    {
        using var p = Provider(); var id = Ticket(p);
        var first = Submit(p, Create(id, VerdictDecision.Reject), "first instruction").Verdict;

        // The newer verdict defines the ground to work from again.
        Submit(p, Create(id, decision), withInstruction ? "second instruction" : null);

        // The waiting correction is superseded; no run consumed it, so the session stays null.
        var superseded = Store(p).GetByTicket(id).Single(x => x.CorrectionId == first.VerdictId);
        Assert.Equal(CorrectionState.Superseded, superseded.State);
        Assert.Null(superseded.DeliveredSessionId);
        // The newer correction is the only one waiting now.
        var pending = Store(p).GetPending(id);
        if (!withInstruction) Assert.Null(pending);
        else
        {
            Assert.NotNull(pending);
            Assert.NotEqual(first.VerdictId, pending!.CorrectionId);
        }
    }

    [Fact(DisplayName = "CORRECT-1/1: the newer correction waits in place of the superseded one")]
    public void TheNewerCorrectionWaitsInPlaceOfTheSupersededOne()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "first instruction");
        var second = Submit(p, Create(id, VerdictDecision.Reject), "second instruction").Verdict;

        var pending = Store(p).GetPending(id);
        Assert.NotNull(pending);
        Assert.Equal(second.VerdictId, pending!.CorrectionId);
        Assert.Equal("second instruction", pending.Prompt);
        Assert.Equal(CorrectionState.Pending, pending.State);
    }

    [Fact(DisplayName = "CORRECT-1/1: a verdict of another ticket leaves the waiting correction alone")]
    public void AVerdictOfAnotherTicketLeavesTheWaitingCorrectionAlone()
    {
        using var p = Provider(); var id = Ticket(p); var other = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "first instruction");
        Submit(p, Create(other, VerdictDecision.Accept));

        var pending = Store(p).GetPending(id);
        Assert.NotNull(pending);
        Assert.Equal(CorrectionState.Pending, pending!.State);
    }

    [Fact(DisplayName = "CORRECT-1/1: only a rejection carries an instruction")]
    public void OnlyARejectionCarriesAnInstruction()
    {
        using var p = Provider(); var id = Ticket(p);
        Assert.Throws<ArgumentException>(() => Submit(p, Create(id, VerdictDecision.Accept), "instruction"));
        Assert.Empty(Store(p).GetByTicket(id));
    }

    [Fact(DisplayName = "CORRECT-1/1: the consumption of a correction records the session and the counts")]
    public void TheConsumptionOfACorrectionRecordsTheSession()
    {
        using var p = Provider(); var id = Ticket(p);
        var recorded = Submit(p, Create(id, VerdictDecision.Reject), "instruction");
        Assert.Equal((1, 0, 0), Store(p).CountByState(id));

        Store(p).MarkConsumed(recorded.Verdict.VerdictId, CorrectionState.Delivered, "session-0001", Now);

        var delivered = Assert.Single(Store(p).GetByTicket(id));
        Assert.Equal(CorrectionState.Delivered, delivered.State);
        Assert.Equal("session-0001", delivered.DeliveredSessionId);
        Assert.Null(Store(p).GetPending(id));
        Assert.Equal((0, 1, 0), Store(p).CountByState(id));
    }

    [Fact(DisplayName = "CORRECT-1/1: a manual correction waits without a verdict")]
    public void AManualCorrectionWaitsWithoutAVerdict()
    {
        using var p = Provider(); var id = Ticket(p);
        var manual = new Correction(Guid.NewGuid(), id, CorrectionSource.Manual, null, "mint", null,
            "manual correction", CorrectionState.Pending, null, null, Now, Now);
        Store(p).InsertPending(manual);

        var pending = Store(p).GetPending(id);
        Assert.NotNull(pending);
        Assert.Equal(manual.CorrectionId, pending!.CorrectionId);
        Assert.Equal(CorrectionSource.Manual, pending.Source);
        Assert.Null(pending.VerdictId);
    }

    [Fact(DisplayName = "CORRECT-1/1: the verdict ledger keeps its chain when a correction is stored")]
    public void TheVerdictLedgerKeepsItsChainWhenACorrectionIsStored()
    {
        using var p = Provider(); var id = Ticket(p);
        Submit(p, Create(id, VerdictDecision.Reject), "instruction");
        Submit(p, Create(id, VerdictDecision.Accept));

        var chain = p.GetRequiredService<JudgmentService>().VerifyChain(id);
        Assert.True(chain.IsValid);
        Assert.Equal(2, chain.CheckedCount);
        // The correction lives beside the ledger, not inside it.
        Assert.Equal(2, p.GetRequiredService<IVerdictLedger>().GetByTicket(id).Count);
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); File.Delete(path); }
}
