using System.Text.Json;
using System.Text.Json.Nodes;
using MeOwVERsE.Cli;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed partial class WorkflowCliTests
{
    // The exporter's protected datastore directory is root; publication lives outside it.
    private string OutboxPath => root + "-outbox.json";
    private string ManualSnapshotPath => root + "-manual.json";
    private JsonElement OutboxSnapshot() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(OutboxPath));
    private long OutboxWatermark() => OutboxSnapshot().GetProperty("watermark").GetProperty("max_event_sequence").GetInt64();
    private long EventWatermark()
    {
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = "SELECT COALESCE(MAX(rowid),0) FROM events";
        return (long)command.ExecuteScalar()!;
    }
    private void AssertOutboxAdvanced(ref long before, string status)
    {
        var snapshot = OutboxSnapshot();
        var after = OutboxWatermark();
        Assert.True(after > before);
        Assert.Equal(EventWatermark(), after);
        Assert.Equal(2, snapshot.GetProperty("format").GetInt32());
        Assert.Equal(status, snapshot.GetProperty("tickets")[0].GetProperty("status").GetString());
        before = after;
    }

    private static void AssertSameSnapshotState(JsonNode automatic, JsonNode manual)
    {
        foreach (var snapshot in new[] { automatic, manual })
        {
            snapshot.AsObject().Remove("generated_at");
            // Doctor inspects live context files after the state transaction. Background
            // regeneration can change freshness errors and generation-remnant warnings
            // without changing tickets, events or the watermark between exports.
            var doctor = Assert.IsType<JsonObject>(snapshot["doctor"]);
            doctor.Remove("checked_at");
            doctor.Remove("errors");
            doctor.Remove("warnings");
        }
        Assert.True(JsonNode.DeepEquals(automatic, manual),
            $"Snapshot state differs. Automatic: {automatic}; Manual: {manual}");
    }

    [Fact]
    public void OutboxSettingImmediatelyExportsExistingTicketsMatchingManualSnapshot()
    {
        var id = New("survey");
        var before = EventWatermark();
        Ok("boss", "project", "outbox", OutboxPath);
        Assert.True(File.Exists(OutboxPath));
        Assert.Equal(before, EventWatermark());
        Assert.Equal(before, OutboxWatermark());
        Assert.Equal(2, OutboxSnapshot().GetProperty("format").GetInt32());
        Assert.Equal(id, Assert.Single(OutboxSnapshot().GetProperty("tickets").EnumerateArray()).GetProperty("id").GetString());

        Ok("operator", "snapshot", "--out", ManualSnapshotPath);
        var automatic = JsonNode.Parse(File.ReadAllText(OutboxPath))!;
        var manual = JsonNode.Parse(File.ReadAllText(ManualSnapshotPath))!;
        AssertSameSnapshotState(automatic, manual);
        Assert.Equal(before, EventWatermark());
    }

    [Fact]
    public void OutboxChangingDestinationExportsImmediatelyToNewPath()
    {
        New("survey");
        Ok("boss", "project", "outbox", OutboxPath);
        var bytes = File.ReadAllBytes(OutboxPath);
        var mtime = File.GetLastWriteTimeUtc(OutboxPath);
        var before = EventWatermark();
        Assert.Equal(ManualSnapshotPath, Ok("boss", "project", "outbox", ManualSnapshotPath).GetProperty("snapshot_outbox").GetString());
        var snapshot = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(ManualSnapshotPath));
        Assert.Equal(before, snapshot.GetProperty("watermark").GetProperty("max_event_sequence").GetInt64());
        Assert.Single(snapshot.GetProperty("tickets").EnumerateArray());
        Assert.Equal(before, EventWatermark());
        Assert.Equal(bytes, File.ReadAllBytes(OutboxPath));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(OutboxPath));
    }

    [Fact]
    public void OutboxSettingSamePathPreservesUnchangedFileAndRestoresDeletedFile()
    {
        New("survey");
        Ok("boss", "project", "outbox", OutboxPath);
        File.SetLastWriteTimeUtc(OutboxPath, DateTime.UtcNow.AddDays(-1));
        var bytes = File.ReadAllBytes(OutboxPath);
        var mtime = File.GetLastWriteTimeUtc(OutboxPath);
        var before = EventWatermark();
        Ok("boss", "project", "outbox", OutboxPath);
        Assert.Equal(bytes, File.ReadAllBytes(OutboxPath));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(OutboxPath));
        File.Delete(OutboxPath);
        Ok("boss", "project", "outbox", OutboxPath);
        Assert.True(File.Exists(OutboxPath));
        Assert.Equal(before, OutboxWatermark());
        Assert.Single(OutboxSnapshot().GetProperty("tickets").EnumerateArray());
        Assert.Equal(before, EventWatermark());
    }

    [Fact]
    public void OutboxShowingAndClearingDoNotRestoreDeletedFile()
    {
        New("survey");
        Ok("boss", "project", "outbox", OutboxPath);
        File.Delete(OutboxPath);
        var before = EventWatermark();
        Assert.Equal(OutboxPath, Ok("operator", "project", "outbox").GetProperty("snapshot_outbox").GetString());
        Assert.False(File.Exists(OutboxPath));
        Assert.Equal("not set", Ok("boss", "project", "outbox", "off").GetProperty("snapshot_outbox").GetString());
        Assert.False(File.Exists(OutboxPath));
        Assert.Equal(before, EventWatermark());
    }

    [Fact]
    public void OutboxExportsRegisterTransitionProgressVerdictAndAcceptance()
    {
        Ok("boss", "project", "outbox", OutboxPath);
        long watermark = EventWatermark();
        var id = Ok("operator", "register", "--title", "Outbox workflow", "--instruction", "instruction.md",
            "--assignee", "worker", "--kind", "survey").GetProperty("id").GetString()!;
        AssertOutboxAdvanced(ref watermark, "new");
        Assert.Equal("Outbox workflow", OutboxSnapshot().GetProperty("tickets")[0].GetProperty("title").GetString());
        Ok("operator", "ready", id);
        AssertOutboxAdvanced(ref watermark, "ready");
        Ok("boss", "transition", id, "--to", "in_progress", "--reason", "Manual start", "--session", "manual-session");
        AssertOutboxAdvanced(ref watermark, "in_progress");
        Ok("worker", "progress", id, "--percent", "42", "--note", "Visible while working");
        AssertOutboxAdvanced(ref watermark, "in_progress");
        var progress = OutboxSnapshot().GetProperty("tickets")[0].GetProperty("latest_progress");
        Assert.Equal(42, progress.GetProperty("percent").GetInt32());
        Assert.Equal("Visible while working", progress.GetProperty("note").GetString());
        Report(id, false);
        AssertOutboxAdvanced(ref watermark, "processed");
        Ok("operator", "review", id);
        AssertOutboxAdvanced(ref watermark, "in_review");
        Verdict(id, "accept");
        AssertOutboxAdvanced(ref watermark, "in_review");
        Assert.Equal("accept", OutboxSnapshot().GetProperty("tickets")[0].GetProperty("last_verdict").GetString());
        Ok("boss", "accept", id);
        AssertOutboxAdvanced(ref watermark, "accepted");
        Assert.True(OutboxSnapshot().GetProperty("tickets")[0].GetProperty("is_completed").GetBoolean());
    }

    [Fact]
    public void OutboxReadOnlyCommandsAndUnchangedExporterPreserveContentAndMtime()
    {
        Ok("boss", "project", "outbox", OutboxPath);
        var id = New("survey");
        File.SetLastWriteTimeUtc(OutboxPath, DateTime.UtcNow.AddDays(-1));
        var content = File.ReadAllBytes(OutboxPath); var mtime = File.GetLastWriteTimeUtc(OutboxPath);
        var watermark = EventWatermark();
        Ok("operator", "list"); Show(id);
        Ok("operator", "project", "outbox");
        new SnapshotExporter(Connection, root, MewMew).Export(OutboxPath);
        Assert.Equal(content, File.ReadAllBytes(OutboxPath));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(OutboxPath));
        Assert.Equal(watermark, EventWatermark());
    }

    [Fact]
    public void OutboxSettingRoundTripsNormalizesRelativePathAndClearingStopsExports()
    {
        Assert.Equal("not set", Ok("operator", "project", "outbox").GetProperty("snapshot_outbox").GetString());
        var relative = Path.GetRelativePath(root, OutboxPath);
        Assert.Equal(OutboxPath, Ok("boss", "project", "outbox", relative).GetProperty("snapshot_outbox").GetString());
        Assert.Equal(OutboxPath, Ok("operator", "project", "outbox").GetProperty("snapshot_outbox").GetString());
        New("survey");
        var bytes = File.ReadAllBytes(OutboxPath); var mtime = File.GetLastWriteTimeUtc(OutboxPath);
        Assert.Equal("not set", Ok("boss", "project", "outbox", "off").GetProperty("snapshot_outbox").GetString());
        New("survey");
        Assert.Equal(bytes, File.ReadAllBytes(OutboxPath));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(OutboxPath));
        using var connection = new SqliteConnection(Connection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = "SELECT value FROM meta WHERE key='snapshot_outbox'";
        Assert.Null(command.ExecuteScalar());
    }

    [Theory]
    [InlineData("operator")]
    [InlineData("worker")]
    [InlineData("disabled")]
    [InlineData("unknown")]
    [InlineData("system:zipdekure")]
    public void OutboxChangesRequireActiveHumanBoss(string actor)
    {
        Fails(actor, "project", "outbox", OutboxPath);
        Ok("boss", "project", "outbox", OutboxPath);
        Fails(actor, "project", "outbox", "off");
        Assert.Equal(OutboxPath, Ok("boss", "project", "outbox").GetProperty("snapshot_outbox").GetString());
    }

    [Fact]
    public void OutboxUnsetCreatesNoSnapshot()
    {
        New("survey");
        Assert.False(File.Exists(OutboxPath));
        Assert.Empty(Directory.GetFiles(root, ".snapshot-*", SearchOption.AllDirectories));
        Assert.DoesNotContain(Directory.GetFiles(root, "*.json", SearchOption.AllDirectories),
            path => File.ReadAllText(path).Contains("max_event_sequence"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OutboxFailureKeepsSuccessfulCommandOutputAndExitCode(bool json)
    {
        // A file used as a parent directory fails reliably even for privileged test users.
        var blocked = OutboxPath; File.WriteAllText(blocked, "not a directory");
        var path = Path.Combine(blocked, "viewer.json");
        using (var settingOutput = new StringWriter())
        using (var settingError = new StringWriter())
        {
            Assert.Equal(0, Program.Run(["--db", Db, "--workspace", root, "--mew-mew", MewMew, "--actor", "boss",
                .. (json ? new[] { "--json" } : []), "project", "outbox", path], settingOutput, settingError));
            if (json) Assert.Equal(path, JsonSerializer.Deserialize<JsonElement>(settingOutput.ToString()).GetProperty("snapshot_outbox").GetString());
            else Assert.Contains(path, settingOutput.ToString());
            Assert.DoesNotContain("Warning:", settingOutput.ToString());
            Assert.Contains(path, settingError.ToString()); Assert.Contains("Warning:", settingError.ToString());
            Assert.Single(settingError.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }
        Assert.Equal(path, Ok("operator", "project", "outbox").GetProperty("snapshot_outbox").GetString());
        Assert.Equal("not a directory", File.ReadAllText(blocked));
        using var output = new StringWriter(); using var error = new StringWriter();
        Assert.Equal(0, Program.Run(["--db", Db, "--workspace", root, "--mew-mew", MewMew, "--actor", "operator",
            .. (json ? new[] { "--json" } : []), "register", "--title", "Still succeeds"], output, error));
        if (json) Assert.Equal("Still succeeds", JsonSerializer.Deserialize<JsonElement>(output.ToString()).GetProperty("title").GetString());
        else Assert.Contains("Still succeeds", output.ToString());
        Assert.Contains(path, error.ToString()); Assert.Contains("Warning:", error.ToString());
        Assert.Single(error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void OutboxBindingFailureAndFailedCommandWriteNothing()
    {
        var id = New("survey");
        Ok("boss", "project", "outbox", OutboxPath);
        File.Delete(OutboxPath);
        var before = EventWatermark();
        Fails("operator", "progress", id, "--percent", "42"); // Missing required --note; no startup.
        Assert.Equal(before, EventWatermark()); Assert.False(File.Exists(OutboxPath));
        Fails("operator", "progress", id, "--percent", "42", "--note", "Not in progress");
        Assert.False(File.Exists(OutboxPath));
    }

    [Fact]
    public void OutboxManualSnapshotMatchesAndDoesNotPublishToOutbox()
    {
        Ok("boss", "project", "outbox", OutboxPath);
        New("survey");
        var automatic = JsonNode.Parse(File.ReadAllText(OutboxPath))!;
        File.Delete(OutboxPath);
        var before = EventWatermark();
        Ok("operator", "snapshot", "--out", ManualSnapshotPath);
        Assert.False(File.Exists(OutboxPath)); Assert.Equal(before, EventWatermark());
        var manual = JsonNode.Parse(File.ReadAllText(ManualSnapshotPath))!;
        AssertSameSnapshotState(automatic, manual);
    }

    [Fact]
    public void OutboxUsesExplicitProjectDatabaseAndSnapshotIdentity()
    {
        var registryPath = Path.Combine(root, "registry.db");
        var registryConnection = new SqliteConnectionStringBuilder { DataSource = registryPath, Pooling = false }.ToString();
        using (var database = new SqliteTicketingDatabase(registryConnection))
        {
            var store = new SqliteProjectStore(database); var at = DateTimeOffset.UtcNow;
            var plan = new ProjectPlan("Selected project", root, "remote", "github", "framework", "main", "Prompt", new());
            store.Save(new("selected", plan, ProjectInitStep.Complete, at));
            store.Register(new("selected", "Selected project", root, "remote", "github", new(), Db, at));
            store.Select("selected");
        }
        foreach (var args in new[] { new[] { "project", "outbox", OutboxPath }, new[] { "register", "--title", "Selected ticket" } })
        {
            using var output = new StringWriter(); using var error = new StringWriter();
            Assert.Equal(0, Program.Run(["--registry-db", registryPath, "--project", "selected", "--actor", "boss", "--json", .. args], output, error));
            Assert.Equal("", error.ToString());
        }
        Assert.Equal("selected", OutboxSnapshot().GetProperty("project").GetProperty("id").GetString());
        Assert.Equal(OutboxPath, Ok("operator", "project", "outbox").GetProperty("snapshot_outbox").GetString());
        using var connection = new SqliteConnection(registryConnection); connection.Open();
        using var command = connection.CreateCommand(); command.CommandText = "SELECT value FROM meta WHERE key='snapshot_outbox'";
        Assert.Null(command.ExecuteScalar());
    }
}
