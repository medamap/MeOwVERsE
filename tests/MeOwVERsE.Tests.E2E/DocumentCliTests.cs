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
    [Fact]
    public void RegisterAndBatchCaptureInstructionsAndExplicitlyWarnForMissingFiles()
    {
        File.WriteAllBytes(Path.Combine(Mew, "instruction.md"), [239, 187, 191, 0, 255]);
        Ok("register", "--title", "present", "--instruction", "instruction.md");
        var first = Assert.Single(Ok("document", "versions", "instruction.md").EnumerateArray());
        Assert.Equal("instruction", first.GetProperty("source").GetString()); Assert.Equal(1, first.GetProperty("version").GetInt32());
        var missing = Call("register", "--title", "missing", "--instruction", "later.md");
        Assert.Equal(0, missing.Code); Assert.Contains("document-uncaptured: later.md", missing.Error);
        Assert.Empty(Ok("document", "versions", "later.md").EnumerateArray());
        File.WriteAllText(Path.Combine(Mew, "batch.md"), "batch");
        var batch = Path.Combine(root, "batch.json");
        File.WriteAllText(batch, """{"tickets":[{"key":"a","title":"a","kind":"survey","instruction_ref":"batch.md"},{"key":"b","title":"b","kind":"survey","instruction_ref":"absent.md"}]}""");
        var result = Call("register-batch", batch); Assert.Equal(0, result.Code); Assert.Equal(2, result.Body.GetArrayLength());
        Assert.Contains("document-uncaptured: absent.md", result.Error); Assert.Single(Ok("document", "versions", "batch.md").EnumerateArray());
        File.WriteAllText(Path.Combine(Mew, "later.md"), "later");
        Assert.Equal("manual", Ok("document", "capture", "later.md").GetProperty("source").GetString());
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
