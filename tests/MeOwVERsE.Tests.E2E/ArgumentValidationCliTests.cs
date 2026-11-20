using System.Text.Json;
using MeOwVERsE.Cli;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class ArgumentValidationCliTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "argument-validation-" + Guid.NewGuid().ToString("N"));
    private string Db => Path.Combine(root, "project.db");
    public ArgumentValidationCliTests() => Directory.CreateDirectory(root);

    public static IEnumerable<object[]> BindingCases()
    {
        (string[] Args, string Option, string Expected)[] cases =
        [
            (["delegation", "grant", "--operations", "acceptance", "--milestone", "M2"], "--reason", "not specified"),
            (["register"], "--title", "not specified"),
            (["show"], "id", "not specified"),
            (["actor", "register", "worker"], "--kind", "not specified"),
            (["progress", "KKT-0001", "--percent", "abc", "--note", "test"], "--percent", "Int32"),
            (["delegation", "grant", "--operations", "acceptance", "--reason", "test", "--expires", "not-a-date"], "--expires", "DateTimeOffset"),
            (["register", "--title", "test", "--bogus", "value"], "--bogus", "not recognized"),
            (["delegation", "list", "--bogus"], "--bogus", "no command arguments"),
            (["doctor", "--bogus"], "--bogus", "no command arguments"),
            (["anchor", "init", "--bogus"], "--bogus", "no command arguments"),
            (["register", "--title"], "--title", "String"),
            (["document", "restore", "file.md", "--out", "restored.md", "--version", "abc"], "--version", "Int32"),
            (["snapshot", "--out", "out", "--bogus"], "--bogus", "not recognized")
        ];
        foreach (var c in cases)
            foreach (var json in new[] { false, true })
                yield return [c.Args, c.Option, c.Expected, json];
    }

    private void Seed()
    {
        var services = new ServiceCollection();
        services.AddTicketingSqlite("Data Source=" + Db).AddRegistrySqlite("Data Source=" + Db);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(new("boss"), "Boss", ActorKind.Human,
            DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
    }

    private (int Code, string Message) Call(bool json, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(["--db", Db, "--actor", "boss", "--workspace", root,
            .. json ? new[] { "--json" } : [], .. args], output, error);
        if (!json)
        {
            Assert.Equal("", output.ToString());
            Assert.EndsWith(Environment.NewLine, error.ToString());
            return (code, error.ToString()[..^Environment.NewLine.Length]);
        }
        Assert.Equal("", error.ToString());
        using var document = JsonDocument.Parse(output.ToString());
        var dto = document.RootElement;
        Assert.Equal(new[] { "code", "kind", "message", "details" }, dto.EnumerateObject().Select(p => p.Name));
        Assert.Equal("cli_failed", dto.GetProperty("code").GetString());
        Assert.Equal("unknown", dto.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("details").ValueKind);
        return (code, dto.GetProperty("message").GetString()!);
    }

    [Theory]
    [MemberData(nameof(BindingCases))]
    public void BindingFailuresNameInputAndExpectationWithoutCreatingOrChangingDatabase(string[] args, string option, string expected, bool json)
    {
        // Binding precedes even database creation/migration and actor lookup.
        var absent = Call(json, args);
        Assert.Equal(1, absent.Code);
        Assert.Contains(option, absent.Message);
        Assert.Contains(expected, absent.Message);
        Assert.False(File.Exists(Db));

        Seed();
        var before = File.ReadAllBytes(Db);
        var existing = Call(json, args);
        Assert.Equal(absent, existing);
        Assert.Equal(existing, Call(!json, args));
        Assert.Equal(before, File.ReadAllBytes(Db));
        using var connection = new SqliteConnection("Data Source=" + Db);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT COUNT(*) FROM force_authorizations WHERE kind='delegation') + (SELECT COUNT(*) FROM tickets) + (SELECT COUNT(*) FROM events)";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ServiceArgumentValidationAlreadyUsesValidationMapping(bool json)
    {
        Seed();
        var result = Call(json, "delegation", "grant", "--operations", "acceptance", "--milestone", "M2", "--reason", " ");
        Assert.Equal(1, result.Code);
        Assert.Contains("reason", result.Message);
        Assert.DoesNotContain(ErrorMapper.UnexpectedMessage, result.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnexpectedStorageFailureRemainsSanitized(bool json)
    {
        Seed();
        using (var connection = new SqliteConnection("Data Source=" + Db))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_registration BEFORE INSERT ON tickets BEGIN SELECT RAISE(ABORT, 'secret database credentials'); END";
            command.ExecuteNonQuery();
        }
        var result = Call(json, "register", "--title", "test");
        Assert.Equal(1, result.Code);
        Assert.Equal(ErrorMapper.UnexpectedMessage, result.Message);
    }

    [Fact]
    public void BindingFailureDoesNotReconcileExpiredDelegation()
    {
        Seed();
        var services = new ServiceCollection();
        services.AddTicketingSqlite("Data Source=" + Db);
        using (var provider = services.BuildServiceProvider())
            provider.GetRequiredService<MeOwVERsE.KittenKitten.Core.Domain.IDelegationStore>().Save(new("expired",
                new(root, null, [MeOwVERsE.KittenKitten.Core.Domain.DelegatedOperation.Acceptance]), new("boss"),
                DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1), "expired grant"));
        var before = File.ReadAllBytes(Db);
        var result = Call(true, "delegation", "grant", "--operations", "acceptance", "--milestone", "M2");
        Assert.Equal(1, result.Code);
        Assert.Contains("--reason", result.Message);
        Assert.Equal(before, File.ReadAllBytes(Db));
    }

    [Fact]
    public void MissingProjectArgumentDoesNotCreateInstallationRegistry()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Program.Run(["--registry-db", Db, "--actor", "boss", "--json", "project", "show"], output, error));
        using var json = JsonDocument.Parse(output.ToString());
        Assert.Contains("id", json.RootElement.GetProperty("message").GetString());
        Assert.Equal("", error.ToString());
        Assert.False(File.Exists(Db));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReportedCaseReturnsProcessExitOneWithoutCreatingDatabase(bool json)
    {
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var arg in new[] { typeof(Program).Assembly.Location, "--db", Db, "--actor", "boss", "--workspace", root,
            "delegation", "grant", "--operations", "acceptance", "--milestone", "M2" }) start.ArgumentList.Add(arg);
        if (json) start.ArgumentList.Add("--json");
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(1, process.ExitCode);
        if (json)
        {
            Assert.Equal("", await error);
            using var document = JsonDocument.Parse(await output);
            Assert.Equal("cli_failed", document.RootElement.GetProperty("code").GetString());
            Assert.Equal("unknown", document.RootElement.GetProperty("kind").GetString());
            Assert.Equal("Required argument '--reason' was not specified.", document.RootElement.GetProperty("message").GetString());
            Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("details").ValueKind);
        }
        else
        {
            Assert.Equal("", await output);
            Assert.Equal("Required argument '--reason' was not specified." + Environment.NewLine, await error);
        }
        Assert.False(File.Exists(Db));
    }

    public void Dispose() => Directory.Delete(root, true);
}
