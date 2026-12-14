using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Tests.Contract;

public sealed class ApiWorkerTransportTests
{
    private const string Reply = "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"answer\"}}]}";
    private static SpawnRequest Spawn => new("T", "system instructions", "/unused", "read-only", "exact-model", "first user");
    private static ResumeRequest Resume(string id) => new(id, "/unused", "read-only", "exact-model", "next user");

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly HttpListener listener;
        private readonly Task server;
        private readonly CancellationTokenSource stop = new();
        private readonly List<Task> handlers = [];
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "api-worker-" + Guid.NewGuid().ToString("N"));
        public Uri BaseUri { get; }
        public FileApiConversationStore Store { get; }
        public int Calls;
        public Func<HttpListenerContext, Task> Handle { get; set; } = context => Respond(context, 200, Reply);
        public Fixture()
        {
            // Picking a free port and binding it are two separate steps, so a parallel
            // test process can claim the port in between (observed 2026-12-14: the full
            // suite failed once with HttpListenerException "Address already in use").
            // Retry with a fresh port and listener instead of failing the fixture.
            for (var attempt = 0; ; attempt++)
            {
                using var port = new TcpListener(IPAddress.Loopback, 0);
                port.Start(); var number = ((IPEndPoint)port.LocalEndpoint).Port; port.Stop();
                var candidate = new HttpListener();
                candidate.Prefixes.Add($"http://127.0.0.1:{number}/");
                try { candidate.Start(); }
                catch (HttpListenerException) when (attempt < 9) { candidate.Close(); continue; }
                listener = candidate;
                BaseUri = new($"http://127.0.0.1:{number}/v1/");
                break;
            }
            Store = new(DirectoryPath);
            server = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    HttpListenerContext context;
                    try { context = await listener.GetContextAsync().WaitAsync(stop.Token); }
                    catch (OperationCanceledException) { break; }
                    Interlocked.Increment(ref Calls);
                    handlers.Add(Task.Run(async () => { try { await Handle(context); } finally { context.Response.Close(); } }));
                }
            });
        }
        public ApiActorBinding Binding(ApiAuthenticationMethod auth = ApiAuthenticationMethod.None, string? reference = null) =>
            new("actor", "endpoint.json", new(BaseUri, auth, reference));
        public OpenAiCompatibleWorkerAdapter Adapter(IApiConversationStore? store = null, ApiActorBinding? binding = null,
            int retries = 0, TimeSpan? timeout = null, IApiErrorClassifier? classifier = null) =>
            new(binding ?? Binding(), store ?? Store, classifier: classifier, networkRetries: retries, requestTimeout: timeout);
        public static async Task Respond(HttpListenerContext context, int status, string body)
        {
            try
            {
                context.Response.StatusCode = status;
                var bytes = Encoding.UTF8.GetBytes(body);
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
            }
            catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException) { }
        }
        public async ValueTask DisposeAsync()
        {
            stop.Cancel(); await server; await Task.WhenAll(handlers);
            listener.Close(); stop.Dispose();
            if (Directory.Exists(DirectoryPath)) Directory.Delete(DirectoryPath, true);
        }
    }

    [Theory]
    [InlineData(ApiAuthenticationMethod.None, false, true)]
    [InlineData(ApiAuthenticationMethod.BearerApiKey, true, true)]
    [InlineData(ApiAuthenticationMethod.BearerApiKey, false, false)]
    public async Task ProbeSeparatesDiscoveryReachabilityAndCredentialPresence(ApiAuthenticationMethod auth, bool set, bool valid)
    {
        await using var f = new Fixture();
        var name = "API_WORKER_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, set ? "fixture-secret" : null);
        try
        {
            f.Handle = async c =>
            {
                Assert.Equal("/v1/models", c.Request.Url!.AbsolutePath);
                Assert.Equal(set ? "Bearer fixture-secret" : null, c.Request.Headers["Authorization"]);
                await Fixture.Respond(c, 200, "{\"data\":[{\"id\":\"discovered-model\"}]}");
            };
            var result = await f.Adapter(binding: f.Binding(auth, auth == ApiAuthenticationMethod.None ? null : name)).ProbeApiAsync();
            Assert.Equal(ApiObservation.Succeeded, result.Reachability);
            Assert.Equal(ApiObservation.Succeeded, result.ModelDiscovery);
            Assert.Equal(valid, result.Snapshot.IsAuthenticated);
            Assert.Equal(valid, result.CredentialAvailable);
            Assert.Equal(["discovered-model"], result.Snapshot.Models);
            Assert.DoesNotContain("fixture-secret", JsonSerializer.Serialize(result));
        }
        finally { Environment.SetEnvironmentVariable(name, null); }
    }

    [Theory]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(500)]
    [InlineData(200)]
    public async Task FailedDiscoveryCannotActivateEvenWhenReachable(int status)
    {
        await using var f = new Fixture();
        f.Handle = c => Fixture.Respond(c, status, "{}");
        var result = await f.Adapter().ProbeApiAsync();
        Assert.Equal(ApiObservation.Succeeded, result.Reachability);
        Assert.Equal(ApiObservation.Failed, result.ModelDiscovery);
        Assert.False(result.Snapshot.IsAuthenticated);
        Assert.Empty(result.Snapshot.Models);
        Assert.NotNull(result.Snapshot.Error);
    }

    [Fact]
    public async Task UnreachableProbeDoesNotActivate()
    {
        await using var f = new Fixture();
        using var port = new TcpListener(IPAddress.Loopback, 0); port.Start();
        var number = ((IPEndPoint)port.LocalEndpoint).Port; port.Stop();
        var binding = f.Binding() with { Endpoint = new(new Uri($"http://127.0.0.1:{number}/v1/"), ApiAuthenticationMethod.None, null) };
        var result = await f.Adapter(binding: binding).ProbeApiAsync();
        Assert.Equal(ApiObservation.Failed, result.Reachability);
        Assert.False(result.Snapshot.IsAuthenticated);
        Assert.Empty(result.Snapshot.Models);
        Assert.Equal(ErrorKind.network, result.Snapshot.Error!.Kind);
    }

    [Fact]
    public async Task SpawnPersistsBeforeSendingAndResumeReopensExactConversation()
    {
        await using var f = new Fixture();
        string? id = null;
        f.Handle = async c =>
        {
            Assert.Equal("/v1/chat/completions", c.Request.Url!.AbsolutePath);
            var files = Directory.GetFiles(f.DirectoryPath, "*.json");
            var saved = JsonSerializer.Deserialize<ApiConversation>(await File.ReadAllTextAsync(Assert.Single(files)))!;
            id = saved.LogicalSessionId;
            Assert.Matches("^kk-api-[0-9a-f]{32}$", id);
            using var body = JsonDocument.Parse(await new StreamReader(c.Request.InputStream).ReadToEndAsync());
            Assert.Equal("exact-model", body.RootElement.GetProperty("model").GetString());
            var messages = body.RootElement.GetProperty("messages");
            Assert.Equal(f.Calls == 1 ? 2 : 4, messages.GetArrayLength());
            Assert.Equal(f.Calls == 1 ? 0 : 1, saved.Revision);
            if (f.Calls == 2) Assert.Equal("next user", messages[3].GetProperty("content").GetString());
            await Fixture.Respond(c, 200, Reply);
        };
        var spawn = await f.Adapter().SpawnAsync(Spawn);
        Assert.True(spawn.Succeeded);
        var completion = await spawn.Completion!;
        Assert.Null(completion.Error);
        Assert.Equal(["answer"], completion.StandardOutput);
        Assert.Contains("Sandbox unsupported/advisory", Assert.Single(completion.StandardError));
        Assert.Equal(id, spawn.SessionId);
        var reopened = new FileApiConversationStore(f.DirectoryPath);
        var history = (await reopened.GetAsync(id!))!;
        Assert.Equal([ApiMessageRole.System, ApiMessageRole.User, ApiMessageRole.Assistant], history.Messages.Select(m => m.Role));
        Assert.Equal("system instructions", history.Messages[0].Content);
        var resume = await f.Adapter(store: reopened).ResumeAsync(Resume(id!));
        Assert.Equal(id, resume.SessionId);
        Assert.Null((await resume.Completion!).Error);
        Assert.Equal(5, (await reopened.GetAsync(id!))!.Messages.Count);
        Assert.Equal(2, (await reopened.GetAsync(id!))!.Revision);
    }

    [Fact]
    public async Task MissingOrMismatchedHistoryFailsBeforeHttpOrMutation()
    {
        await using var f = new Fixture();
        var adapter = f.Adapter();
        Assert.Equal("api_history_missing", (await adapter.ResumeAsync(Resume("kk-api-" + Guid.NewGuid().ToString("N")))).Error!.Code);
        Assert.Equal("invalid_session_id", (await adapter.ResumeAsync(Resume("../bad"))).Error!.Code);
        var spawn = await adapter.SpawnAsync(Spawn); await spawn.Completion!;
        var before = await File.ReadAllTextAsync(Directory.GetFiles(f.DirectoryPath, "*.json").Single());
        foreach (var binding in new[] { f.Binding() with { ActorId = "other" }, f.Binding() with { EndpointReference = "other" },
            f.Binding() with { Endpoint = f.Binding().Endpoint with { ModelsPath = "other" } } })
            Assert.Equal("api_history_mismatch", (await f.Adapter(binding: binding).ResumeAsync(Resume(spawn.SessionId!))).Error!.Code);
        Assert.Equal("api_history_mismatch", (await adapter.ResumeAsync(Resume(spawn.SessionId!) with { Model = "substitute" })).Error!.Code);
        Assert.Equal(1, f.Calls);
        Assert.Equal(before, await File.ReadAllTextAsync(Directory.GetFiles(f.DirectoryPath, "*.json").Single()));
    }

    [Fact]
    public async Task StoreIsInsertOnlyAndRejectsStaleRevisionAcrossInstances()
    {
        await using var f = new Fixture();
        var c = new ApiConversation("kk-api-" + Guid.NewGuid().ToString("N"), "actor", "endpoint", "m", 0, []);
        await f.Store.CreateAsync(c);
        var reopened = new FileApiConversationStore(f.DirectoryPath);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.CreateAsync(c));
        await reopened.SaveAsync(c, 0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Store.SaveAsync(c, 0));
        Assert.Equal(1, (await f.Store.GetAsync(c.LogicalSessionId))!.Revision);
    }

    private sealed class FailingStore(IApiConversationStore inner, bool failCreate) : IApiConversationStore
    {
        public Task<ApiConversation?> GetAsync(string id, CancellationToken token = default) => inner.GetAsync(id, token);
        public Task CreateAsync(ApiConversation c, CancellationToken token = default) => failCreate ? throw new IOException("secret exception") : inner.CreateAsync(c, token);
        public Task SaveAsync(ApiConversation c, long revision, CancellationToken token = default) => throw new InvalidOperationException("CAS conflict secret");
    }

    [Fact]
    public async Task StorageFailuresAreObservableAndCreationFailureNeverSends()
    {
        await using var f = new Fixture();
        var failed = await f.Adapter(store: new FailingStore(f.Store, true)).SpawnAsync(Spawn);
        Assert.Equal("api_conversation_store_failed", failed.Error!.Code); Assert.Equal(0, f.Calls);
        var spawn = await f.Adapter(store: new FailingStore(f.Store, false)).SpawnAsync(Spawn);
        var done = await spawn.Completion!;
        Assert.Equal("api_conversation_store_failed", done.Error!.Code);
        Assert.Empty(done.StandardOutput);
        Assert.Equal(2, (await f.Store.GetAsync(spawn.SessionId!))!.Messages.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SlowResponseCanBeInterruptedWithoutCommittingAssistant(bool callerCancellation)
    {
        await using var f = new Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Handle = async c => { entered.SetResult(); await release.Task; await Fixture.Respond(c, 200, Reply); };
        using var cancel = new CancellationTokenSource();
        var adapter = f.Adapter();
        var spawn = await adapter.SpawnAsync(Spawn, cancel.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("session_already_running", (await adapter.ResumeAsync(Resume(spawn.SessionId!))).Error!.Code);
            if (callerCancellation) cancel.Cancel();
            else Assert.True((await adapter.InterruptAsync(spawn.SessionId!)).Succeeded);
            var done = await spawn.Completion!.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(done.Interrupted); Assert.Null(done.Error); Assert.Empty(done.StandardOutput);
            Assert.Equal(2, (await f.Store.GetAsync(spawn.SessionId!))!.Messages.Count);
            Assert.Equal("session_not_running", (await adapter.InterruptAsync(spawn.SessionId!)).Error!.Code);
        }
        finally { release.TrySetResult(); }
    }

    private sealed class RecordingClassifier : IApiErrorClassifier
    {
        public List<ApiFailure> Failures { get; } = [];
        public AdapterError Classify(ApiFailure failure) { Failures.Add(failure); return new ApiErrorClassifier().Classify(failure); }
    }

    [Theory]
    [InlineData(401, ErrorKind.auth, 1)]
    [InlineData(429, ErrorKind.quota, 1)]
    [InlineData(500, ErrorKind.network, 2)]
    [InlineData(404, ErrorKind.model_unavailable, 1)]
    public async Task HttpErrorsUseClassifierAndOnlyNetworkRetriesWithoutLeakingCredentials(int status, ErrorKind expected, int calls)
    {
        await using var f = new Fixture();
        var name = "API_WORKER_TEST_" + Guid.NewGuid().ToString("N");
        const string secret = "super-private-api-key";
        Environment.SetEnvironmentVariable(name, secret);
        try
        {
            f.Handle = c => Fixture.Respond(c, status, "{\"error\":{\"code\":\"model_not_found\",\"message\":\"" + secret + "\"}}");
            var classifier = new RecordingClassifier();
            var spawn = await f.Adapter(binding: f.Binding(ApiAuthenticationMethod.BearerApiKey, name), retries: 1, classifier: classifier).SpawnAsync(Spawn);
            var done = await spawn.Completion!;
            Assert.Equal(expected, done.Error!.Kind); Assert.Equal("api_failed", done.Error.Code);
            Assert.Equal(calls, f.Calls); Assert.Equal(calls, classifier.Failures.Count);
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(done));
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(classifier.Failures));
            foreach (var file in Directory.GetFiles(f.DirectoryPath)) Assert.DoesNotContain(secret, await File.ReadAllTextAsync(file));
            Assert.Equal(2, (await f.Store.GetAsync(spawn.SessionId!))!.Messages.Count);
        }
        finally { Environment.SetEnvironmentVariable(name, null); }
    }

    [Fact]
    public async Task TimeoutIsClassifiedAsNetworkWithDefaultZeroRetries()
    {
        await using var f = new Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Handle = async c => { await release.Task; await Fixture.Respond(c, 200, Reply); };
        try
        {
            var classifier = new RecordingClassifier();
            var spawn = await f.Adapter(timeout: TimeSpan.FromMilliseconds(100), classifier: classifier).SpawnAsync(Spawn);
            var done = await spawn.Completion!;
            Assert.False(done.Interrupted); Assert.Equal(ErrorKind.network, done.Error!.Kind);
            Assert.True(Assert.Single(classifier.Failures).TimedOut); Assert.Equal(1, f.Calls);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"role\":\"assistant\",\"content\":\"partial\"}}]}")]
    [InlineData("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"text\",\"tool_calls\":[]}}]}")]
    [InlineData("{\"choices\":[]}")]
    [InlineData("not-json")]
    public async Task PartialOrNonTextResponsesNeverCommit(string response)
    {
        await using var f = new Fixture(); f.Handle = c => Fixture.Respond(c, 200, response);
        var spawn = await f.Adapter().SpawnAsync(Spawn);
        Assert.Equal("api_invalid_response", (await spawn.Completion!).Error!.Code);
        Assert.Equal(2, (await f.Store.GetAsync(spawn.SessionId!))!.Messages.Count);
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"typo\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"BearerApiKey\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"None\",\"credentialReference\":\"literal\"}")]
    [InlineData("{\"baseUri\":\"http://user:password@localhost/v1/\",\"authentication\":\"None\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1\",\"authentication\":\"None\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"None\",\"modelsPath\":\"../models\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"None\",\"modelsPath\":\"%2e%2e/models\"}")]
    [InlineData("{\"baseUri\":\"http://localhost/v1/\",\"authentication\":\"None\",\"apiKey\":\"secret\"}")]
    public async Task InvalidConfigurationFailsClosedWithSanitizedError(string json)
    {
        await using var f = new Fixture();
        Directory.CreateDirectory(f.DirectoryPath);
        var path = Path.Combine(f.DirectoryPath, "endpoint.json");
        await File.WriteAllTextAsync(path, json);
        Assert.Throws<InvalidDataException>(() => ApiEndpointConfiguration.Load(path));
        var resolver = new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter>(), f.Store, f.DirectoryPath);
        var actor = new ExecutionActor("actor", CliKind.OpenAiCompatible, false, 1, null, EndpointReference: "endpoint.json");
        var adapter = resolver.Resolve(actor)!;
        var result = await adapter.SpawnAsync(Spawn);
        Assert.Equal("api_endpoint_invalid", result.Error!.Code);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(result));
        Assert.Equal(0, f.Calls);
        File.Delete(path);
        Assert.Equal("api_endpoint_invalid", (await resolver.Resolve(actor)!.ProbeAsync()).Error!.Code);
    }

    [Fact]
    public async Task CompositionBindsRegistryActorsAndProbeAllowsActivationOnlyAfterDiscovery()
    {
        await using var f = new Fixture();
        Directory.CreateDirectory(f.DirectoryPath);
        await File.WriteAllTextAsync(Path.Combine(f.DirectoryPath, "endpoint.json"),
            JsonSerializer.Serialize(f.Binding().Endpoint, new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
        var services = new ServiceCollection();
        var connection = "Data Source=" + Path.Combine(f.DirectoryPath, "project.db");
        services.AddRegistrySqlite(connection);
        services.AddAgentDispatchSqlite(connection, new("/missing/fake"));
        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        var id = new ActorId("api-one");
        registry.RegisterActor(new(id, "API one", ActorKind.Api, DateTimeOffset.UtcNow,
            CliKind.OpenAiCompatible, "endpoint.json", "models"));
        registry.RegisterActor(new(new("api-two"), "API two", ActorKind.Api, DateTimeOffset.UtcNow,
            CliKind.OpenAiCompatible, "endpoint.json", "models"));
        var resolver = provider.GetRequiredService<IWorkerAdapterResolver>();
        var view = provider.GetRequiredService<IExecutionRegistry>();
        var one = Assert.IsType<OpenAiCompatibleWorkerAdapter>(resolver.Resolve(view.GetExecutionActor(id.Value)!));
        var two = Assert.IsType<OpenAiCompatibleWorkerAdapter>(resolver.Resolve(view.GetExecutionActor("api-two")!));
        Assert.NotSame(one, two); Assert.Equal("api-one", one.Binding!.ActorId); Assert.Equal("api-two", two.Binding!.ActorId);
        Assert.Throws<InvalidOperationException>(() => registry.SetState(id, ActorState.Active));
        f.Handle = c => Fixture.Respond(c, 200, "{\"data\":[{\"id\":\"exact-model\"}]}");
        var probe = await provider.GetRequiredService<ExecutionSupervisor>().ProbeActor(id);
        Assert.True(probe.IsAuthenticated);
        registry.SetState(id, ActorState.Active);
        f.Handle = c => Fixture.Respond(c, 200, Reply);
        var spawn = await one.SpawnAsync(Spawn);
        Assert.Null((await spawn.Completion!).Error);
        Assert.True(File.Exists(Path.Combine(f.DirectoryPath, "api-conversations", spawn.SessionId + ".json")));
        f.Handle = c => Fixture.Respond(c, 401, "{}");
        Assert.False((await provider.GetRequiredService<ExecutionSupervisor>().ProbeActor(id)).IsAuthenticated);
        Assert.Equal(ActorState.Disabled, registry.GetActor(id)!.State);
    }

    [Fact]
    public async Task MissingCredentialFailsSpawnAndResumeWithoutSending()
    {
        await using var f = new Fixture();
        var name = "API_WORKER_TEST_" + Guid.NewGuid().ToString("N");
        var adapter = f.Adapter(binding: f.Binding(ApiAuthenticationMethod.BearerApiKey, name));
        Assert.Equal("auth_required", (await adapter.SpawnAsync(Spawn)).Error!.Code);
        Assert.Equal(0, f.Calls);
        Environment.SetEnvironmentVariable(name, "fixture");
        SpawnResult spawn;
        try { spawn = await adapter.SpawnAsync(Spawn); await spawn.Completion!; }
        finally { Environment.SetEnvironmentVariable(name, null); }
        Assert.Equal("auth_required", (await adapter.ResumeAsync(Resume(spawn.SessionId!))).Error!.Code);
        Assert.Equal(1, f.Calls);
    }

    [Fact]
    public async Task ConcurrentStoresAllowOnlyOneSaveForARevision()
    {
        await using var f = new Fixture();
        var c = new ApiConversation("kk-api-" + Guid.NewGuid().ToString("N"), "actor", "endpoint", "m", 0, []);
        await f.Store.CreateAsync(c);
        var other = new FileApiConversationStore(f.DirectoryPath);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Save(IApiConversationStore store)
        {
            await start.Task;
            try { await store.SaveAsync(c, 0); return true; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { return false; }
        }
        var one = Task.Run(() => Save(f.Store)); var two = Task.Run(() => Save(other));
        start.SetResult();
        Assert.Single(await Task.WhenAll(one, two), success => success);
        Assert.Equal(1, (await f.Store.GetAsync(c.LogicalSessionId))!.Revision);
    }

}
