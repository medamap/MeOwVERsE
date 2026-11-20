using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class DocumentCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "document-cli-" + Guid.NewGuid().ToString("N"));
    private string Mew => Path.Combine(root, "evidence");
    private string Db => Path.Combine(root, "project.db");
    public DocumentCliTests()
    {
        Directory.CreateDirectory(Mew);
        var services = new ServiceCollection(); services.AddRegistrySqlite("Data Source=" + Db);
        using var p = services.BuildServiceProvider();
        p.GetRequiredService<RegistryService>().RegisterActor(new(new("operator"), "Operator", ActorKind.Human, DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
    }
    private (int Code, JsonElement Body, string Error) Call(params string[] args)
    {
        using var output = new StringWriter(); using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--mew-mew", Mew, "--actor", "operator", "--json", .. args], output, error);
        using var json = JsonDocument.Parse(output.ToString()); return (code, json.RootElement.Clone(), error.ToString());
    }
    private JsonElement Ok(params string[] args)
    {
        var r = Call(args); Assert.True(r.Code == 0, r.Body.ToString() + r.Error); Assert.Equal("", r.Error); return r.Body;
    }
    private static void AssertUnexpected(JsonElement error)
    {
        Assert.Equal(new[] { "code", "kind", "message", "details" }, error.EnumerateObject().Select(p => p.Name));
        Assert.Equal("cli_failed", error.GetProperty("code").GetString());
        Assert.Equal("unknown", error.GetProperty("kind").GetString());
        Assert.Equal("An unexpected error occurred.", error.GetProperty("message").GetString());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("details").ValueKind);
    }

    [Fact]
    public void RegisterAndBatchCaptureInstructions()
    {
        File.WriteAllBytes(Path.Combine(Mew, "instruction.md"), [239, 187, 191, 0, 255]);
        Ok("register", "--title", "present", "--instruction", "instruction.md");
        var first = Assert.Single(Ok("document", "versions", "instruction.md").EnumerateArray());
        Assert.Equal("instruction", first.GetProperty("source").GetString()); Assert.Equal(1, first.GetProperty("version").GetInt32());
        File.WriteAllText(Path.Combine(Mew, "batch.md"), "batch");
        var batch = Path.Combine(root, "batch.json");
        File.WriteAllText(batch, """{"tickets":[{"key":"a","title":"a","kind":"survey","instruction_ref":"batch.md"},{"key":"b","title":"b","kind":"survey"}]}""");
        var result = Call("register-batch", batch); Assert.Equal(0, result.Code); Assert.Equal(2, result.Body.GetArrayLength());
        Assert.Equal("", result.Error); Assert.Single(Ok("document", "versions", "batch.md").EnumerateArray());
        File.WriteAllText(Path.Combine(Mew, "later.md"), "later");
        Assert.Equal("manual", Ok("document", "capture", "later.md").GetProperty("source").GetString());
    }
    [Theory]
    [InlineData("missing.md")]
    [InlineData("unreadable.md")]
    [InlineData("../invalid.md")]
    [InlineData("/absolute.md")]
    [InlineData("")]
    public void FailedInstructionCaptureLeavesNoTicketRelationsEventsOrNumber(string reference)
    {
        Directory.CreateDirectory(Path.Combine(Mew, "unreadable.md"));
        var existing = Ok("register", "--title", "existing").GetProperty("id").GetString()!;
        var result = Call("register", "--title", "failed", "--instruction", reference, "--relates", existing);
        Assert.NotEqual(0, result.Code); Assert.Equal("", result.Error);
        var error = result.Body.GetProperty("message").GetString()!;
        if (reference == "unreadable.md") AssertUnexpected(result.Body);
        else { Assert.Contains("Instruction capture failed", error); Assert.Contains($"({reference}): ", error); }
        Assert.Single(Ok("list").EnumerateArray());
        Assert.NotEqual(0, Call("show", "KKT-0002").Code);
        Assert.Empty(Ok("show", existing).GetProperty("relations").EnumerateArray());
        AssertCounts(1, 0, 1, 0, 0);
        Assert.Equal("KKT-0002", Ok("register", "--title", "without instruction").GetProperty("id").GetString());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedBatchInstructionCaptureRollsBackWholeBatchIncludingCapturedDocuments(bool storageFailure)
    {
        File.WriteAllText(Path.Combine(Mew, "good.md"), "good");
        File.WriteAllText(Path.Combine(Mew, "bad.md"), "bad");
        if (storageFailure)
        {
            using var c = new SqliteConnection("Data Source=" + Db); c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TRIGGER fail_capture BEFORE INSERT ON artifact_versions WHEN NEW.ref='bad.md' BEGIN SELECT RAISE(ABORT, 'capture storage failure'); END";
            cmd.ExecuteNonQuery();
        }
        else File.Delete(Path.Combine(Mew, "bad.md"));
        var batch = Path.Combine(root, "batch.json");
        File.WriteAllText(batch, """{"tickets":[{"key":"good","title":"good","instruction_ref":"good.md"},{"key":"bad","title":"bad","instruction_ref":"bad.md"},{"key":"plain","title":"plain"}],"relations":[{"from":"good","to":"bad","kind":"relates"}]}""");
        var result = Call("register-batch", batch);
        Assert.NotEqual(0, result.Code); Assert.Equal("", result.Error);
        var error = result.Body.GetProperty("message").GetString()!;
        if (storageFailure) AssertUnexpected(result.Body);
        else Assert.Contains("ticket 'bad' (bad.md): ", error);
        Assert.Empty(Ok("list").EnumerateArray());
        foreach (var id in new[] { "KKT-0001", "KKT-0002", "KKT-0003" }) Assert.NotEqual(0, Call("show", id).Code);
        Assert.Empty(Ok("document", "versions", "good.md").EnumerateArray());
        Assert.Empty(Ok("document", "versions", "bad.md").EnumerateArray());
        AssertCounts(0, 0, 0, 0, 0);
        // Retrying the same batch succeeds with the original IDs once capture can succeed.
        if (storageFailure)
        {
            using var c = new SqliteConnection("Data Source=" + Db); c.Open();
            using var cmd = c.CreateCommand(); cmd.CommandText = "DROP TRIGGER fail_capture"; cmd.ExecuteNonQuery();
        }
        else File.WriteAllText(Path.Combine(Mew, "bad.md"), "bad");
        var tickets = Ok("register-batch", batch);
        Assert.Equal(3, tickets.GetArrayLength()); Assert.Equal("KKT-0001", tickets[0].GetProperty("id").GetString());
        AssertCounts(3, 1, 4, 2, 2);
    }
    [Fact]
    public void FailedTicketWriteAlsoRollsBackCapturedInstruction()
    {
        File.WriteAllText(Path.Combine(Mew, "instruction.md"), "instruction");
        using (var c = new SqliteConnection("Data Source=" + Db))
        {
            c.Open(); using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TRIGGER fail_registration BEFORE INSERT ON tickets BEGIN SELECT RAISE(ABORT, 'ticket storage failure'); END";
            cmd.ExecuteNonQuery();
        }
        var result = Call("register", "--title", "failed", "--instruction", "instruction.md");
        Assert.NotEqual(0, result.Code);
        AssertUnexpected(result.Body);
        using var humanOutput = new StringWriter(); using var humanError = new StringWriter();
        Assert.Equal(1, Program.Run(["--db", Db, "--workspace", root, "--mew-mew", Mew, "--actor", "operator",
            "register", "--title", "failed", "--instruction", "instruction.md"], humanOutput, humanError));
        Assert.Equal("", humanOutput.ToString());
        Assert.Equal("An unexpected error occurred." + Environment.NewLine, humanError.ToString());
        Assert.Empty(Ok("list").EnumerateArray());
        AssertCounts(0, 0, 0, 0, 0);
    }
    [Fact]
    public async Task MissingInstructionReturnsProcessFailureAndHumanReadableError()
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            WorkingDirectory = root
        };
        foreach (var arg in new[] { typeof(Program).Assembly.Location, "--db", Db, "--workspace", root,
            "--mew-mew", Mew, "--actor", "operator", "register", "--title", "failed", "--instruction", "missing.md" })
            start.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotEqual(0, process.ExitCode); Assert.Equal("", await stdout);
        Assert.Contains("Instruction capture failed for ticket 'ticket' (missing.md): ", await stderr);
        Assert.Empty(Ok("list").EnumerateArray());
        Assert.NotEqual(0, Call("show", "KKT-0001").Code);
        AssertCounts(0, 0, 0, 0, 0);
    }
    private void AssertCounts(int tickets, int relations, int events, int versions, int blobs)
    {
        using var c = new SqliteConnection("Data Source=" + Db); c.Open();
        foreach (var (table, expected) in new[] { ("tickets", tickets), ("ticket_relations", relations), ("events", events), ("artifact_versions", versions), ("archive_blobs", blobs) })
        {
            using var cmd = c.CreateCommand(); cmd.CommandText = $"SELECT COUNT(*) FROM {table}";
            Assert.Equal((long)expected, (long)cmd.ExecuteScalar()!);
        }
    }
    [Fact]
    public void ManualCaptureVersionsAndRestoreUseExactBytesAndRejectCorruptionAndOverwrite()
    {
        var file = Path.Combine(Mew, "binary.md"); byte[] first = [255, 0, 13, 10]; File.WriteAllBytes(file, first);
        Assert.Equal(1, Ok("document", "capture", "binary.md").GetProperty("version").GetInt32());
        Assert.Equal(1, Ok("document", "capture", "binary.md").GetProperty("version").GetInt32());
        File.WriteAllBytes(file, [128, 1]); Assert.Equal(2, Ok("document", "capture", "binary.md").GetProperty("version").GetInt32());
        Assert.Equal(2, Ok("document", "versions", "binary.md").GetArrayLength()); File.Delete(file);
        Ok("document", "restore", "binary.md", "--out", "latest"); Assert.Equal(new byte[] { 128, 1 }, File.ReadAllBytes(Path.Combine(root, "latest")));
        Ok("document", "restore", "binary.md", "--version", "1", "--out", "old"); Assert.Equal(first, File.ReadAllBytes(Path.Combine(root, "old")));
        Assert.NotEqual(0, Call("document", "restore", "binary.md", "--out", "old").Code); Assert.Equal(first, File.ReadAllBytes(Path.Combine(root, "old")));
        using (var c = new SqliteConnection("Data Source=" + Db))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE archive_blobs SET data=zeroblob(size)"; cmd.ExecuteNonQuery();
        }
        Assert.NotEqual(0, Call("document", "restore", "binary.md", "--out", "corrupt").Code); Assert.False(File.Exists(Path.Combine(root, "corrupt")));
    }
    [Fact]
    public void ReportCommandPreservesSubmittedBytesInConfiguredMewMewRoot()
    {
        var id = Ok("register", "--title", "report", "--kind", "survey").GetProperty("id").GetString()!;
        Ok("ready", id); Ok("transition", id, "--to", "in_progress", "--reason", "test");
        byte[] bytes = [239, 187, 191, 255, 0, 13, 10]; var input = Path.Combine(root, "input.md"); File.WriteAllBytes(input, bytes);
        var report = Ok("report", id, "--file", input).GetProperty("report");
        var reference = report.GetProperty("body_ref").GetString()!;
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(Mew, reference)));
        var version = Assert.Single(Ok("document", "versions", reference).EnumerateArray());
        Assert.Equal("report", version.GetProperty("source").GetString());
        Ok("document", "restore", reference, "--out", "restored"); Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(root, "restored")));
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
}
