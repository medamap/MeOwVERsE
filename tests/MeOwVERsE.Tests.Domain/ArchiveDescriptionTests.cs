using System.IO.Compression;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Archive.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

// PART-3: the archive record freezes the summary and the participant slots at build time.
public sealed class ArchiveDescriptionTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0303-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-24T09:00:00Z");
    private string Root => Path.Combine(directory, "MewMew");
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();
    public ArchiveDescriptionTests() => Directory.CreateDirectory(directory);

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(new FixedClock());
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection).AddArchiveSqlite(Connection, Root);
        return services.BuildServiceProvider();
    }

    private void Register(ServiceProvider provider, string id, string name = "Alpha")
    {
        provider.GetRequiredService<IParticipantRepository>()
            .Register(new(new(id), name, ParticipantKind.Human, Now));
    }

    private TicketId Ticket(ServiceProvider provider, string title = "archive")
        => provider.GetRequiredService<TicketingService>().RegisterTicket(title, new("operator")).Value!.Id;

    private void Assign(ServiceProvider provider, TicketId ticket, string? implementer, string? auditor)
    {
        var result = provider.GetRequiredService<TicketingService>()
            .AssignParticipants(ticket, implementer is null ? null : new(implementer), auditor is null ? null : new(auditor));
        Assert.True(result.Success, result.Error);
    }

    private ArchiveSourceFile Source(string path = "report/result.md", string body = "evidence")
    {
        var source = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        File.WriteAllText(source, body);
        return new(path, source);
    }

    private string ZipPath(ArchiveRecord record) => Path.Combine(Root, record.ZipPath);

    private ArchiveManifest Manifest(ArchiveRecord record)
    {
        using var zip = ZipFile.OpenRead(ZipPath(record));
        using var stream = zip.GetEntry("manifest.json")!.Open();
        return JsonSerializer.Deserialize<ArchiveManifest>(stream)!;
    }

    private void Execute(string sql)
    {
        using var connection = new SqliteConnection(Connection);
        connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }

    [Fact]
    public void AnExplicitSummaryAndTheParticipantSlotsReachTheRecordAndTheManifest()
    {
        using var p = Provider();
        Register(p, "alpha", "Alpha");
        Register(p, "beta", "Beta");
        var ticket = Ticket(p);
        Assign(p, ticket, "alpha", "beta");
        var service = p.GetRequiredService<ZipDeKure>();

        var record = service.BuildArchive(ticket, "report", [Source()], "explicit summary");

        Assert.Equal("explicit summary", record.Summary);
        Assert.Equal(new ParticipantId("alpha"), record.ImplementerParticipant);
        Assert.Equal(new ParticipantId("beta"), record.AuditorParticipant);
        var manifest = Manifest(record);
        Assert.Equal("explicit summary", manifest.Summary);
        Assert.Equal("alpha", manifest.Participants!.Implementer);
        Assert.Equal("beta", manifest.Participants!.Auditor);
        Assert.True(service.VerifyArchive(record.ArchiveId).IsMatch);
        // The stored record carries the same values after a restart.
        using var restarted = Provider();
        var reloaded = restarted.GetRequiredService<IArchiveRepository>().Get(record.ArchiveId)!;
        Assert.Equal(record, reloaded);
    }

    [Fact]
    public void ReassigningTheSlotsLeavesTheEarlierArchiveRecordUnchanged()
    {
        using var p = Provider();
        Register(p, "alpha", "Alpha");
        Register(p, "beta", "Beta");
        Register(p, "gamma", "Gamma");
        var ticket = Ticket(p);
        Assign(p, ticket, "alpha", "beta");
        var service = p.GetRequiredService<ZipDeKure>();

        var first = service.BuildArchive(ticket, "report", [Source()], "first summary");
        Assign(p, ticket, "gamma", "beta");
        var second = service.BuildArchive(ticket, "review", [Source()], "second summary");

        Assert.Equal(new ParticipantId("alpha"), first.ImplementerParticipant);
        Assert.Equal(new ParticipantId("beta"), first.AuditorParticipant);
        Assert.Equal("first summary", first.Summary);
        Assert.Equal(new ParticipantId("gamma"), second.ImplementerParticipant);
        var manifest = Manifest(first);
        Assert.Equal("alpha", manifest.Participants!.Implementer);
        Assert.Equal("first summary", manifest.Summary);
        // The stored row keeps the frozen values.
        using var restarted = Provider();
        Assert.Equal(first, restarted.GetRequiredService<IArchiveRepository>().Get(first.ArchiveId));
    }

    [Fact]
    public void WithoutAnExplicitSummaryTheTicketTitleBecomesTheSummary()
    {
        using var p = Provider();
        var ticket = Ticket(p, "the ticket title");
        var service = p.GetRequiredService<ZipDeKure>();

        var record = service.BuildArchive(ticket, "report", [Source()]);

        Assert.Equal("the ticket title", record.Summary);
        Assert.Equal("the ticket title", Manifest(record).Summary);
        // A blank explicit summary is not an explicit summary.
        var blank = service.BuildArchive(ticket, "review", [Source()], "   ");
        Assert.Equal("the ticket title", blank.Summary);
    }

    [Fact]
    public void ATicketWithoutSlotsArchivesWithNullParticipants()
    {
        using var p = Provider();
        var ticket = Ticket(p);
        var service = p.GetRequiredService<ZipDeKure>();

        var record = service.BuildArchive(ticket, "report", [Source()]);

        Assert.Null(record.ImplementerParticipant);
        Assert.Null(record.AuditorParticipant);
        var manifest = Manifest(record);
        Assert.Null(manifest.Participants!.Implementer);
        Assert.Null(manifest.Participants!.Auditor);
        Assert.True(service.VerifyArchive(record.ArchiveId).IsMatch);
    }

    [Fact]
    public void AManifestWithoutTheNewFieldsStillDeserializesAndVerifies()
    {
        using var p = Provider();
        var ticket = Ticket(p);
        var service = p.GetRequiredService<ZipDeKure>();
        var record = service.BuildArchive(ticket, "report", [Source()]);

        // Rewrite the manifest in the pre-PART-3 shape and keep the stored hash consistent.
        var legacy = new
        {
            ticket = ticket.Value, seq = record.Seq, action = record.ActionKind, created = record.CreatedAt,
            files = Manifest(record).Files, generator = "ZipDeKure/historical-0.0.1"
        };
        using (var zip = ZipFile.Open(ZipPath(record), ZipArchiveMode.Update))
        {
            zip.GetEntry("manifest.json")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            writer.Write(JsonSerializer.Serialize(legacy));
        }
        Execute("UPDATE archives SET zip_hash='" + Hashing.Sha256(File.ReadAllBytes(ZipPath(record))) + "'");

        // The old manifest deserializes with empty description fields.
        var manifest = Manifest(record);
        Assert.Null(manifest.Summary);
        Assert.Null(manifest.Participants);
        // An archive recorded before PART-3 has no summary or participants in the database either.
        Execute("UPDATE archives SET summary=NULL, implementer_participant_id=NULL, auditor_participant_id=NULL WHERE archive_id='"
            + record.ArchiveId.ToString("D") + "'");
        var stored = p.GetRequiredService<IArchiveRepository>().Get(record.ArchiveId)!;
        Assert.Null(stored.Summary);
        Assert.Null(stored.ImplementerParticipant);
        Assert.Null(stored.AuditorParticipant);
        // The archive still verifies: the missing fields are not a defect of an old archive.
        Assert.True(service.VerifyArchive(record.ArchiveId).IsMatch);
    }

    [Fact]
    public void AMissingSummaryInTheManifestIsDetectedForANewArchive()
    {
        using var p = Provider();
        var ticket = Ticket(p);
        var service = p.GetRequiredService<ZipDeKure>();
        var record = service.BuildArchive(ticket, "report", [Source()], "the summary");
        var files = Manifest(record).Files;

        using (var zip = ZipFile.Open(ZipPath(record), ZipArchiveMode.Update))
        {
            zip.GetEntry("manifest.json")!.Delete();
            var legacy = new
            {
                ticket = ticket.Value, seq = record.Seq, action = record.ActionKind, created = record.CreatedAt,
                files, generator = "ZipDeKure/historical-0.0.1"
            };
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            writer.Write(JsonSerializer.Serialize(legacy));
        }
        Execute("UPDATE archives SET zip_hash='" + Hashing.Sha256(File.ReadAllBytes(ZipPath(record))) + "'");

        // The record claims a summary, so the manifest must carry the same one.
        var result = service.VerifyArchive(record.ArchiveId);
        Assert.False(result.IsMatch);
        Assert.Contains(result.Mismatches, m => m.Kind == "ManifestSummary");
    }

    [Fact]
    public void TheArchiveIndexFiltersByTicketParticipantAndSummary()
    {
        using var p = Provider();
        Register(p, "alpha", "Alpha");
        Register(p, "beta", "Beta");
        var first = Ticket(p, "first ticket");
        var second = Ticket(p, "second ticket");
        Assign(p, first, "alpha", null);
        Assign(p, second, null, "beta");
        var service = p.GetRequiredService<ZipDeKure>();
        service.BuildArchive(first, "report", [Source()], "Implement the parser");
        service.BuildArchive(second, "review", [Source()], "Review the parser");

        var repository = p.GetRequiredService<IArchiveRepository>();
        Assert.Equal(2, repository.Query(new ArchiveQuery()).Count);
        Assert.Single(repository.Query(new ArchiveQuery(Ticket: first)));
        // The participant filter matches either frozen slot.
        Assert.Single(repository.Query(new ArchiveQuery(Participant: new("alpha"))));
        Assert.Single(repository.Query(new ArchiveQuery(Participant: new("beta"))));
        Assert.Empty(repository.Query(new ArchiveQuery(Participant: new("alpha"), Ticket: second)));
        // The summary filter is a case-insensitive substring match.
        Assert.Equal(2, repository.Query(new ArchiveQuery(Summary: "PARSER")).Count);
        Assert.Single(repository.Query(new ArchiveQuery(Summary: "implement")));
        Assert.Empty(repository.Query(new ArchiveQuery(Summary: "nothing here")));
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => Now; public long UnixTimeSeconds => Now.ToUnixTimeSeconds(); }
}
