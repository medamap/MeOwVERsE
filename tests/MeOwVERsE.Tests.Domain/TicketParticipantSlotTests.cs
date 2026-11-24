using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Registry.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class TicketParticipantSlotTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-24T00:00:00Z");
    private readonly string directory = Path.Combine(Path.GetTempPath(), "ticket-participant-slots-" + Guid.NewGuid().ToString("N"));
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public TicketParticipantSlotTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private SqliteTicketingDatabase Database()
    {
        var database = new SqliteTicketingDatabase(Connection);
        new SqliteParticipantRepository(database).Register(new(new("alpha"), "Alpha", ParticipantKind.Human, Now));
        new SqliteParticipantRepository(database).Register(new(new("beta"), "Beta", ParticipantKind.Persona, Now));
        return database;
    }

    private static Ticket Ticket(ParticipantId? implementer = null, ParticipantId? auditor = null) =>
        new(new("KKT-0001"), "Work", TicketKind.Implement, Now, null, null, null, implementer, auditor);

    [Fact]
    public void BothParticipantSlotsRoundTripThroughTheRepository()
    {
        using var database = Database();
        var repository = new SqliteTicketRepository(database);
        var implementer = new ParticipantId("alpha");
        var auditor = new ParticipantId("beta");
        repository.Save(Ticket(implementer, auditor));

        var reloaded = repository.Get(new("KKT-0001"))!;
        Assert.Equal(implementer, reloaded.ImplementerParticipant);
        Assert.Equal(auditor, reloaded.AuditorParticipant);
        // The actor assignee keeps its own meaning and stays untouched.
        Assert.Null(reloaded.Assignee);
    }

    [Fact]
    public void ATicketWithoutSlotsReloadsWithNullSlots()
    {
        using var database = Database();
        var repository = new SqliteTicketRepository(database);
        repository.Save(Ticket());

        var reloaded = repository.Get(new("KKT-0001"))!;
        Assert.Null(reloaded.ImplementerParticipant);
        Assert.Null(reloaded.AuditorParticipant);
    }

    [Fact]
    public void SavingAnUnregisteredParticipantFailsAndNamesTheId()
    {
        using var database = Database();
        var repository = new SqliteTicketRepository(database);

        var implementer = Assert.Throws<InvalidOperationException>(() =>
            repository.Save(Ticket(new ParticipantId("missing"))));
        Assert.Contains("missing", implementer.Message);

        var auditor = Assert.Throws<InvalidOperationException>(() =>
            repository.Save(Ticket(null, new ParticipantId("absent"))));
        Assert.Contains("absent", auditor.Message);

        Assert.Null(repository.Get(new("KKT-0001")));
    }

    [Fact]
    public void TheCopyOfATicketCarriesBothSlots()
    {
        var ticket = Ticket(new ParticipantId("alpha"), new ParticipantId("beta"));
        var copy = ticket.Snapshot();
        Assert.Equal(ticket.ImplementerParticipant, copy.ImplementerParticipant);
        Assert.Equal(ticket.AuditorParticipant, copy.AuditorParticipant);
    }
}
