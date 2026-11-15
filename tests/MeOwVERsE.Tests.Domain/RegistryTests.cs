using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Registry.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class RegistryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T12:34:56.1234567+09:00");
    private static ProbeResult Probe(string auth = "valid", CliKind kind = CliKind.Codex, params string[] models) =>
        new(kind, "1.2.3", auth, models, Now, "認証結果 ' ; --\nraw evidence");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssignmentOnlyAllowsActiveActors(bool sqlite)
    {
        using var env = new Environment(sqlite);
        foreach (var state in Enum.GetValues<ActorState>())
        {
            var id = new ActorId(state.ToString());
            env.Service.RegisterActor(new(id, "operator", ActorKind.Manual, Now, state: state));
            Assert.Equal(state == ActorState.Active, env.Service.CanAssign(id));
        }
        Assert.False(env.Service.CanAssign(new("unknown")));
        Assert.Null(env.Service.GetActor(new("unknown")));
        if (sqlite)
        {
            foreach (var kind in new[] { CliKind.Gemini, CliKind.ClaudeCode })
            {
                var seed = Assert.Single(env.Service.ListActors(), a => a.CliKind == kind);
                Assert.Equal(ActorState.Excluded, seed.State);
                Assert.False(env.Service.CanAssign(seed.ActorId));
                Assert.False(env.Service.IsBoss(seed.ActorId));
                Assert.Throws<UnauthorizedAccessException>(() => env.Service.RequireBoss(seed.ActorId));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BossIsAnActiveHumanFlagAndCannotBeDuplicatedEvenWhenDisabled(bool sqlite)
    {
        using var env = new Environment(sqlite);
        var boss = new ActorId("actual-boss");
        env.Service.RegisterActor(new(new("boss"), "boss", ActorKind.Human, Now, state: ActorState.Active));
        Assert.False(env.Service.IsBoss(new("boss")));
        Assert.Throws<UnauthorizedAccessException>(() => env.Service.RequireBoss(new("boss")));
        Assert.Throws<UnauthorizedAccessException>(() => env.Service.RequireBoss(new("unregistered")));
        env.Service.RegisterActor(new(boss, "Owner", ActorKind.Human, Now, state: ActorState.Active, isBoss: true));
        Assert.True(env.Service.IsBoss(boss));
        env.Service.RequireBoss(boss);
        Assert.Throws<InvalidOperationException>(() => env.Service.RegisterActor(
            new(new("second"), "Second", ActorKind.Human, Now, isBoss: true)));
        env.Service.SetState(boss, ActorState.Disabled);
        Assert.False(env.Service.IsBoss(boss));
        Assert.Throws<UnauthorizedAccessException>(() => env.Service.RequireBoss(boss));
        Assert.Throws<InvalidOperationException>(() => env.Service.RegisterActor(
            new(new("second"), "Second", ActorKind.Human, Now, isBoss: true)));
        env.Service.SetState(boss, ActorState.Excluded);
        Assert.Throws<UnauthorizedAccessException>(() => env.Service.RequireBoss(boss));
        env.Service.SetState(boss, ActorState.Active);
        env.Service.RequireBoss(boss);
    }

    [Theory]
    [InlineData(ActorKind.Cli)]
    [InlineData(ActorKind.Api)]
    [InlineData(ActorKind.Manual)]
    [InlineData(ActorKind.System)]
    public void NonHumanCannotBeBoss(ActorKind kind) => Assert.Throws<InvalidOperationException>(() =>
        new Actor(new("bad-boss"), "Boss", kind, Now, isBoss: true, state: ActorState.Excluded));

    [Theory]
    [InlineData(false, ActorKind.Cli)]
    [InlineData(true, ActorKind.Cli)]
    [InlineData(false, ActorKind.Api)]
    [InlineData(true, ActorKind.Api)]
    public void MachineActorsRequireEveryActivationFieldAndAnAuthenticatedProbe(bool sqlite, ActorKind kind)
    {
        using var env = new Environment(sqlite);
        for (var missing = 0; missing < 4; missing++)
        {
            var id = new ActorId($"missing-{missing}");
            env.Service.RegisterActor(new(id, null, kind, Now,
                cliKind: missing == 0 ? null : CliKind.Codex,
                executablePath: missing == 1 ? "  " : "endpoint:local",
                probeMethod: missing == 2 ? " " : "probe",
                probeSnapshot: missing is 0 or 3 ? null : Probe(), state: ActorState.Excluded));
            Assert.Throws<InvalidOperationException>(() => env.Service.SetState(id, ActorState.Active));
            Assert.Equal(ActorState.Excluded, env.Service.GetActor(id)!.State);
        }
        var worker = new ActorId("worker");
        env.Service.RegisterActor(new(worker, null, kind, Now, CliKind.Codex, "endpoint:local", "probe"));
        Assert.Throws<InvalidOperationException>(() => env.Service.SetState(worker, ActorState.Active));
        env.Service.UpdateProbe(worker, Probe("expired"));
        Assert.Throws<InvalidOperationException>(() => env.Service.SetState(worker, ActorState.Active));
        env.Service.UpdateProbe(worker, Probe(models: ["model-a"]));
        Assert.Equal(ActorState.Disabled, env.Service.GetActor(worker)!.State);
        env.Service.SetState(worker, ActorState.Active);
        Assert.True(env.Service.CanAssign(worker));
        Assert.Equal(Now.AddMinutes(1), env.Service.GetActor(worker)!.UpdatedAt);
    }

    [Theory]
    [InlineData(ActorKind.Human)]
    [InlineData(ActorKind.Manual)]
    public void HumanAndManualNeedOnlyADisplayNameToActivate(ActorKind kind)
    {
        var actor = new Actor(new("human"), " ", kind, Now, state: ActorState.Excluded);
        Assert.Throws<InvalidOperationException>(() => actor.WithState(ActorState.Active, Now));
        Assert.Throws<InvalidOperationException>(() => new Actor(new("human"), null, kind, Now, state: ActorState.Active));
        Assert.Equal(ActorState.Active, new Actor(new("human"), "Name", kind, Now, state: ActorState.Active).State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProbeModelsAreReplacedAndFailedAuthenticationDisablesAnActiveActor(bool sqlite)
    {
        using var env = new Environment(sqlite);
        var id = new ActorId("worker");
        env.Service.RegisterActor(new(id, "Worker", ActorKind.Cli, Now, CliKind.Codex, "/bin/codex", "probe",
            Probe(models: ["old"]), state: ActorState.Active));
        env.Service.UpdateProbe(id, Probe(models: ["new", "other"]));
        Assert.Equal(new[] { "new", "other" }, env.Service.GetActor(id)!.AllowedModels);
        var before = env.Service.GetActor(id);
        Assert.Throws<InvalidOperationException>(() => env.Service.UpdateProbe(id, Probe(kind: CliKind.OpenCode)));
        Assert.Equal(new[] { "new", "other" }, env.Service.GetActor(id)!.AllowedModels);
        Assert.Equal(before!.UpdatedAt, env.Service.GetActor(id)!.UpdatedAt);
        env.Service.UpdateProbe(id, Probe("expired"));
        Assert.False(env.Service.CanAssign(id));
        Assert.Empty(env.Service.GetActor(id)!.AllowedModels);
        Assert.Equal("expired", env.Service.GetActor(id)!.ProbeSnapshot!.AuthStatus);
        env.Service.UpdateProbe(id, Probe());
        Assert.False(env.Service.CanAssign(id));
        env.Service.SetState(id, ActorState.Active);
        Assert.True(env.Service.CanAssign(id));
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("unauthenticated")]
    [InlineData("unknown")]
    [InlineData("not_valid")]
    [InlineData("Valid")]
    public void UnrecognizedAuthenticationStatusNeverGrantsActivation(string auth) =>
        Assert.Throws<InvalidOperationException>(() => new Actor(new("worker"), "Worker", ActorKind.Cli, Now,
            CliKind.Codex, "codex", "probe", Probe(auth), state: ActorState.Active));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisterNeverOverwritesAndMissingUpdatesNeverCreateActors(bool sqlite)
    {
        using var env = new Environment(sqlite);
        var id = new ActorId("worker");
        env.Service.RegisterActor(new(id, "Original", ActorKind.Human, Now));
        Assert.ThrowsAny<Exception>(() => env.Service.RegisterActor(new(id, "Replacement", ActorKind.Human, Now)));
        Assert.Equal("Original", env.Service.GetActor(id)!.DisplayName);
        Assert.Throws<KeyNotFoundException>(() => env.Service.SetState(new("missing"), ActorState.Active));
        Assert.Throws<KeyNotFoundException>(() => env.Service.UpdateProbe(new("missing"), Probe()));
        Assert.Throws<KeyNotFoundException>(() => env.Repository.Update(new(new("missing"), "Absent", ActorKind.Human, Now)));
    }

    [Fact]
    public void SnapshotsCannotBeMutatedThroughCallerOwnedCollections()
    {
        string[] models = ["model"];
        string[] tags = ["tag"];
        var probe = Probe(models: models);
        var actor = new Actor(new("worker"), "Name", ActorKind.Cli, Now, CliKind.Codex, probeSnapshot: probe, skillTags: tags);
        models[0] = "changed"; tags[0] = "changed";
        Assert.Equal("model", Assert.Single(actor.AllowedModels));
        Assert.Equal("tag", Assert.Single(actor.SkillTags));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)actor.AllowedModels)[0] = "changed");
    }

    [Fact]
    public void SqliteRoundTripPreservesAllActorAndProbeFieldsAndProtocolJson()
    {
        using var env = new Environment(true);
        var id = new ActorId("worker ' ; --");
        var probe = Probe(models: ["model-a", "model-b"]);
        env.Service.RegisterActor(new(id, "担当者", ActorKind.Cli, Now, CliKind.Codex, "/path with space/codex", "probe-json",
            skillTags: ["C#", "SQL"], costTier: "paid", maxConcurrency: 3));
        env.Service.UpdateProbe(id, probe);
        env.Service.SetState(id, ActorState.Active);
        using var reopened = env.CreateProvider(true);
        var actor = reopened.GetRequiredService<RegistryService>().GetActor(id)!;
        Assert.Equal(id, actor.ActorId);
        Assert.Equal("担当者", actor.DisplayName);
        Assert.Equal(ActorKind.Cli, actor.ActorKind);
        Assert.Equal(CliKind.Codex, actor.CliKind);
        Assert.Equal("/path with space/codex", actor.ExecutablePath);
        Assert.Equal("probe-json", actor.ProbeMethod);
        Assert.Equal(new[] { "C#", "SQL" }, actor.SkillTags);
        Assert.Equal("paid", actor.CostTier);
        Assert.Equal(3, actor.MaxConcurrency);
        Assert.Equal(Now, actor.CreatedAt);
        Assert.Equal(Now.AddMinutes(1), actor.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, actor.CreatedAt.Offset);
        Assert.Equal(ActorState.Active, actor.State);
        Assert.False(actor.IsBoss);
        Assert.Equal(probe.Models, actor.AllowedModels);
        Assert.Equal(probe.Version, actor.ProbeSnapshot!.Version);
        Assert.Equal(probe.AuthStatus, actor.ProbeSnapshot.AuthStatus);
        Assert.Equal(probe.ProbedAt, actor.ProbeSnapshot.ProbedAt);
        Assert.Equal(probe.RawSummary, actor.ProbeSnapshot.RawSummary);
        using var json = JsonDocument.Parse(env.Scalar("SELECT probe_snapshot_json FROM actors WHERE actor_kind='cli' AND state='active'"));
        Assert.Equal(new[] { "cliKind", "version", "authStatus", "models", "probedAt", "rawSummary" },
            json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("codex", json.RootElement.GetProperty("cliKind").GetString());
        Assert.Equal("[\"model-a\",\"model-b\"]", env.Scalar("SELECT allowed_models_json FROM actors WHERE state='active' AND actor_kind='cli'"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiSharesProjectDatabaseInEitherRegistrationOrderWithoutChangingTicketPrefix(bool registryFirst)
    {
        using var env = new Environment(true);
        var services = new ServiceCollection();
        services.AddRegistry();
        if (registryFirst) services.AddRegistrySqlite(env.ConnectionString);
        services.AddTicketingSqlite(env.ConnectionString, "CUSTOM-");
        if (!registryFirst) services.AddRegistrySqlite(env.ConnectionString);
        services.AddRegistry();
        services.AddTicketing();
        using var provider = services.BuildServiceProvider();
        Assert.Single(services, d => d.ServiceType == typeof(SqliteTicketingDatabase));
        Assert.IsType<SqliteActorRepository>(provider.GetRequiredService<IActorRepository>());
        Assert.IsType<SqliteTicketRepository>(provider.GetRequiredService<ITicketRepository>());
        Assert.Equal("CUSTOM-0001", provider.GetRequiredService<TicketingService>()
            .RegisterTicket("unregistered actor remains valid for Ticketing", new("opaque")).Value!.Id.Value);
        var registry = provider.GetRequiredService<RegistryService>();
        Assert.False(registry.CanAssign(new("opaque")));
        Assert.Equal(3, registry.ListActors().Count);
        Assert.Throws<InvalidOperationException>(() => services.AddRegistrySqlite("Data Source=different.db"));
    }

    [Fact]
    public async Task ConcurrentBossRegistrationAndUpdatesAreSerializedAcrossConnections()
    {
        using var env = new Environment(true);
        using var second = env.CreateProvider(true);
        var services = new[] { env.Service, second.GetRequiredService<RegistryService>() };
        var results = await Task.WhenAll(services.Select((service, index) => Task.Run(() =>
            Record.Exception(() => service.RegisterActor(new(new($"boss-{index}"), "Boss", ActorKind.Human, Now, isBoss: true))))));
        Assert.Single(results, r => r is null);
        Assert.IsType<InvalidOperationException>(Assert.Single(results, r => r is not null));
        Assert.Single(env.Service.ListActors(), a => a.IsBoss);
        var id = new ActorId("worker");
        env.Service.RegisterActor(new(id, "Worker", ActorKind.Cli, Now, CliKind.Codex, "codex", "probe", Probe()));
        await Task.WhenAll(Task.Run(() => services[0].UpdateProbe(id, Probe(models: ["new"]))),
            Task.Run(() => services[1].SetState(id, ActorState.Active)));
        Assert.True(env.Service.CanAssign(id));
        Assert.Equal("new", Assert.Single(env.Service.GetActor(id)!.AllowedModels));
    }

    [Fact]
    public void DatabaseEnforcesSingleHumanBossOnInsertAndUpdate()
    {
        using var env = new Environment(true);
        env.Service.RegisterActor(new(new("boss"), "Boss", ActorKind.Human, Now, isBoss: true));
        env.Service.RegisterActor(new(new("human"), "Human", ActorKind.Human, Now));
        Assert.Throws<SqliteException>(() => env.Repository.Register(new(new("second"), "Second", ActorKind.Human, Now, isBoss: true)));
        Assert.Throws<SqliteException>(() => env.Repository.Update(new(new("human"), "Human", ActorKind.Human, Now, isBoss: true)));
        Assert.Throws<SqliteException>(() => env.Execute("UPDATE actors SET is_boss=1 WHERE actor_id='human'"));
        env.Execute("UPDATE actors SET is_boss=0 WHERE actor_id='boss'");
        Assert.Throws<SqliteException>(() => env.Execute("UPDATE actors SET is_boss=1 WHERE actor_id='gemini'"));
        Assert.Equal("0", env.Scalar("SELECT count(*) FROM pragma_foreign_key_list('actors')"));
        foreach (var table in new[] { "tickets", "events", "force_operations", "force_authorizations" })
            Assert.Equal("0", env.Scalar($"SELECT count(*) FROM pragma_foreign_key_list('{table}') WHERE [table]='actors'"));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now.AddMinutes(1);
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    private sealed class Environment : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "kkt0201-" + Guid.NewGuid().ToString("N"));
        public string ConnectionString { get; }
        private ServiceProvider Provider { get; }
        public RegistryService Service => Provider.GetRequiredService<RegistryService>();
        public IActorRepository Repository => Provider.GetRequiredService<IActorRepository>();
        public Environment(bool sqlite)
        {
            Directory.CreateDirectory(directory);
            ConnectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();
            Provider = CreateProvider(sqlite);
        }
        public ServiceProvider CreateProvider(bool sqlite)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IClock, FixedClock>();
            if (sqlite) services.AddRegistrySqlite(ConnectionString);
            else services.AddRegistry();
            return services.BuildServiceProvider();
        }
        public void Execute(string sql)
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        public string Scalar(string sql)
        {
            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
        }
        public void Dispose() { Provider.Dispose(); Directory.Delete(directory, true); }
    }
}
