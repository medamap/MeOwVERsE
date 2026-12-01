using System.Diagnostics;
using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

/// <summary>
/// PERM-3: the CLI presents the run's staging area to the worker — the spawn prompt names it,
/// the resume context carries it as <c>staging_dir</c>, the recorded request keeps it, and the
/// directory exists on disk for both the spawn and the resume.
/// </summary>
public sealed class StagingDirectoryCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt-perm3-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    private string MewMew => Path.Combine(root, ".mewmew");
    private string Connection => new SqliteConnectionStringBuilder { DataSource = Db }.ToString();

    /// <summary>The staging area the CLI derives for the ticket: the project local path, the
    /// MewMew root and the ticket.</summary>
    private string Staging(string id) => WorkerStagingDirectory.For(root, id);

    public StagingDirectoryCliTests()
    {
        Directory.CreateDirectory(root);
        Git("init");
        Git("-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--allow-empty", "-m", "baseline");
        using var provider = Provider();
        var registry = provider.GetRequiredService<RegistryService>();
        var now = DateTimeOffset.UtcNow;
        registry.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, now, state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(new("operator"), "Operator", ActorKind.Manual, now, state: ActorState.Active));
        var probe = ProbeFake().GetAwaiter().GetResult();
        registry.RegisterActor(new(new("worker"), "Worker", ActorKind.Cli, now, CliKind.Fake,
            Path.Combine(AppContext.BaseDirectory, "fake-cli/fake-cli.sh"), "probe", probe, state: ActorState.Active));
        File.WriteAllText(Path.Combine(root, "instruction.md"), "Implement the ticket.");
        Directory.CreateDirectory(MewMew);
        File.WriteAllText(Path.Combine(MewMew, "instruction.md"), "Implement the ticket.");
    }

    private static async Task<ProbeResult> ProbeFake()
    {
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
        var probe = await adapter.ProbeAsync();
        Assert.True(probe.IsAuthenticated);
        Assert.Null(probe.Error);
        return probe;
    }

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite(Connection).AddRegistrySqlite(Connection).AddVerificationSqlite(Connection)
            .AddJudgmentSqlite(Connection).AddArchiveSqlite(Connection, MewMew);
        services.AddContextFiles(Connection, root, MewMew);
        return services.BuildServiceProvider();
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.GetAwaiter().GetResult());
    }

    private (int Code, JsonElement Json) Call(string actor, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--workspace", root, "--actor", actor, "--json", .. args], output, error);
        using var document = JsonDocument.Parse(output.ToString());
        return (code, document.RootElement.Clone());
    }

    private JsonElement Ok(string actor, params string[] args)
    {
        var result = Call(actor, args);
        Assert.True(result.Code == 0, result.Json.ToString());
        return result.Json;
    }

    private JsonElement Show(string id) => Ok("operator", "show", id);
    private void Status(string id, string status) =>
        Assert.Equal(status, Show(id).GetProperty("ticket").GetProperty("status").GetString());

    /// <summary>A ticket whose worker attempt ended, ready to be resumed.</summary>
    private string Interrupted()
    {
        var id = Ok("operator", "register", "--title", "staging", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        Ok("worker", "spawn", id);
        Status(id, "in_progress");
        Ok("operator", "transition", id, "--to", "interrupted", "--reason", "operator needs a correction");
        Status(id, "interrupted");
        return id;
    }

    /// <summary>The context file the resume generated for the ticket.</summary>
    private string ContextReference(string id)
    {
        var files = Directory.GetFiles(Path.Combine(MewMew, "Context", id), "resume-*.json");
        Assert.Single(files);
        return files[0];
    }

    private static JsonElement Context(string reference)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(reference));
        return document.RootElement.Clone();
    }

    [Fact(DisplayName = "T-PERM3-11: the spawn prompt names the staging area and the directory exists")]
    public void TheSpawnPromptNamesTheStagingAreaAndTheDirectoryExists()
    {
        var id = Ok("operator", "register", "--title", "staging", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        Ok("operator", "ready", id);
        var capture = Path.Combine(root, "prompt.txt");
        var wrapper = Path.Combine(root, "capture.sh");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh");
        File.WriteAllText(wrapper, $"#!/bin/sh\nprevious=\nfor arg do\n  if [ \"$previous\" = --prompt ]; then printf '%s' \"$arg\" > '{capture}'; fi\n  previous=$arg\ndone\nexec '{fixture}' \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(wrapper,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Ok("worker", "spawn", id, "--fake-script", wrapper);
        // The prompt names the staging area, and the area exists for the run.
        var delivered = File.ReadAllText(capture);
        Assert.Contains(Staging(id), delivered);
        Assert.Contains("# Staging directory", delivered);
        Assert.True(Directory.Exists(Staging(id)));
        // The recorded request keeps the path: the presentation is in the provenance too.
        var session = Show(id).GetProperty("sessions")[0];
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        Assert.Equal(Staging(id),
            provenance.RootElement.GetProperty("Request").GetProperty("StagingDirectory").GetString());
    }

    [Fact(DisplayName = "T-PERM3-11: the resume context carries the staging area and the directory exists")]
    public void TheResumeContextCarriesTheStagingArea()
    {
        var id = Interrupted();
        Ok("worker", "resume", id);
        var context = Context(ContextReference(id));
        Assert.Equal(Staging(id), context.GetProperty("staging_dir").GetString());
        // The area exists for the resume as well, and the recorded request keeps the path.
        Assert.True(Directory.Exists(Staging(id)));
        var session = Show(id).GetProperty("sessions")[1];
        using var provenance = JsonDocument.Parse(session.GetProperty("capture_provenance").GetString()!);
        Assert.Equal(Staging(id),
            provenance.RootElement.GetProperty("Request").GetProperty("StagingDirectory").GetString());
    }

    [Fact(DisplayName = "T-PERM3-11: every ticket gets its own staging area")]
    public void EveryTicketGetsItsOwnStagingArea()
    {
        var first = Ok("operator", "register", "--title", "first", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        var second = Ok("operator", "register", "--title", "second", "--instruction", "instruction.md",
            "--assignee", "worker").GetProperty("id").GetString()!;
        Assert.NotEqual(Staging(first), Staging(second));
        Assert.Equal(Path.Combine(root, "MewMew", "Staging", first), Staging(first));
    }

    public void Dispose() => Directory.Delete(root, true);
}
