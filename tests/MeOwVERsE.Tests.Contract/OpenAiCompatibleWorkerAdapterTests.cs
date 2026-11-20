using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>Offline fixtures only: no HTTP transport, vault or real model is used.</summary>
public sealed class OpenAiCompatibleWorkerAdapterTests
{
    [Fact]
    public async Task StubFailsEveryOperationExplicitlyWithoutStartingASession()
    {
        IOpenAiCompatibleWorkerAdapter adapter = new OpenAiCompatibleWorkerAdapter();
        Assert.Null(adapter.Binding);
        var spawn = await adapter.SpawnAsync(new("KKT-0304", "instructions", "/unused", "read-only", "fixture", "prompt"));
        var resume = await adapter.ResumeAsync(new("kk-api-11111111222243338444555555555555", "/unused", "read-only", "fixture", "prompt"));
        foreach (var result in new[] { spawn, resume })
        {
            Assert.False(result.Succeeded);
            Assert.Null(result.SessionId);
            Assert.Null(result.StartedAt);
            Assert.Null(result.Completion);
            Assert.Equal("api_adapter_not_supported", result.Error!.Code);
        }
        var interrupt = await adapter.InterruptAsync("kk-api-11111111222243338444555555555555");
        Assert.False(interrupt.Succeeded);
        Assert.Equal("api_adapter_not_supported", interrupt.Error!.Code);
        var probe = await adapter.ProbeApiAsync();
        Assert.Equal(ApiObservation.Unsupported, probe.Reachability);
        Assert.Equal(ApiObservation.Unsupported, probe.ModelDiscovery);
        Assert.Null(probe.Authentication);
        Assert.Null(probe.CredentialAvailable);
        Assert.False(probe.Snapshot.IsAuthenticated);
        Assert.Equal("unsupported", probe.Snapshot.AuthStatus);
        Assert.Empty(probe.Snapshot.Models);
        Assert.Equal("api_adapter_not_supported", probe.Snapshot.Error!.Code);
        Assert.Equal("unsupported", (await adapter.ProbeAsync()).AuthStatus);
    }

    [Fact]
    public async Task StubHonorsCancellationForAllOperations()
    {
        var adapter = new OpenAiCompatibleWorkerAdapter();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var token = cancellation.Token;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.ProbeAsync(token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.ProbeApiAsync(token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.SpawnAsync(new("T", "i", "/unused", "s", "m", "p"), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.ResumeAsync(new("id", "/unused", "s", "m", "p"), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.InterruptAsync("id", token));
    }

    [Theory]
    [InlineData(401, "model_not_found", ErrorKind.auth)]
    [InlineData(403, null, ErrorKind.auth)]
    [InlineData(402, null, ErrorKind.unknown)]
    [InlineData(429, "context_length_exceeded", ErrorKind.quota)]
    [InlineData(400, "context_length_exceeded", ErrorKind.context)]
    [InlineData(400, "CONTEXT_WINDOW_EXCEEDED", ErrorKind.context)]
    [InlineData(400, "bad_request", ErrorKind.unknown)]
    [InlineData(404, "model_not_found", ErrorKind.model_unavailable)]
    [InlineData(404, null, ErrorKind.unknown)]
    [InlineData(400, "model_unavailable", ErrorKind.model_unavailable)]
    [InlineData(422, "unknown_model", ErrorKind.model_unavailable)]
    [InlineData(500, "context_length_exceeded", ErrorKind.network)]
    [InlineData(503, "model_not_found", ErrorKind.network)]
    [InlineData(599, null, ErrorKind.network)]
    [InlineData(600, null, ErrorKind.unknown)]
    [InlineData(408, null, ErrorKind.unknown)]
    [InlineData(null, null, ErrorKind.unknown)]
    public void HttpStatusAndStructuredCodesHaveDefinedPrecedence(int? status, string? code, ErrorKind expected)
    {
        var error = new ApiErrorClassifier().Classify(new(status, code, false, false, "sanitized fixture evidence"));
        Assert.Equal(expected, error.Kind);
        Assert.Equal("sanitized fixture evidence", error.Details);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TransportAndTimeoutFailuresAreNetwork(bool transportFailure, bool timeout) =>
        Assert.Equal(ErrorKind.network, new ApiErrorClassifier().Classify(new(null, null, transportFailure, timeout, "fixture")).Kind);

    [Fact]
    public void UnknownFailureKeepsOnlySanitizedEvidenceTail()
    {
        var error = new ApiErrorClassifier().Classify(new(418, "unrecognized", false, false, new string('x', 9000) + "TAIL"));
        Assert.Equal(ErrorKind.unknown, error.Kind);
        Assert.Equal(8192, Assert.IsType<string>(error.Details).Length);
        Assert.EndsWith("TAIL", Assert.IsType<string>(error.Details));
        // Prose is not a structured code and cannot turn an unknown 400 into context.
        Assert.Equal(ErrorKind.unknown, new ApiErrorClassifier().Classify(new(400, null, false, false, "context_length_exceeded")).Kind);
    }

    [Fact]
    public async Task ResolverPreservesExistingAdaptersAndRegistrySnapshotSurvivesReopen()
    {
        var directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-0304-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var connectionString = "Data Source=" + Path.Combine(directory, "registry.db");
            var actorId = new ActorId("api-fixture");
            var services = new ServiceCollection();
            services.AddRegistrySqlite(connectionString);
            services.AddAgentDispatchSqlite(connectionString, new("/missing/fake"));
            DateTimeOffset observedAt;
            await using (var provider = services.BuildServiceProvider())
            {
                var resolver = provider.GetRequiredService<IWorkerAdapterResolver>();
                Assert.IsType<OpenAiCompatibleWorkerAdapter>(resolver.Resolve(CliKind.OpenAiCompatible));
                Assert.IsType<FakeWorkerAdapter>(resolver.Resolve(CliKind.Fake));
                Assert.IsType<CodexWorkerAdapter>(resolver.Resolve(CliKind.Codex));
                Assert.IsType<OpenCodeWorkerAdapter>(resolver.Resolve(CliKind.OpenCode));
                var registry = provider.GetRequiredService<RegistryService>();
                registry.RegisterActor(new(actorId, "API fixture", ActorKind.Api, DateTimeOffset.UtcNow,
                    CliKind.OpenAiCompatible, "endpoint:fixture", "models", costTier: "local", maxConcurrency: 2));
                var probe = await provider.GetRequiredService<ExecutionSupervisor>().ProbeActor(actorId);
                observedAt = probe.ProbedAt;
                Assert.False(probe.IsAuthenticated);
                Assert.Throws<InvalidOperationException>(() => registry.SetState(actorId, ActorState.Active));
            }
            var reopenedServices = new ServiceCollection();
            reopenedServices.AddRegistrySqlite(connectionString);
            await using var reopened = reopenedServices.BuildServiceProvider();
            var actor = reopened.GetRequiredService<RegistryService>().GetActor(actorId)!;
            Assert.Equal(ActorKind.Api, actor.ActorKind);
            Assert.Equal(CliKind.OpenAiCompatible, actor.CliKind);
            Assert.Equal("local", actor.CostTier);
            Assert.Equal(2, actor.MaxConcurrency);
            Assert.Equal(ActorState.Disabled, actor.State);
            Assert.Equal(observedAt, actor.ProbeSnapshot!.ProbedAt);
            Assert.Equal("unsupported", actor.ProbeSnapshot.AuthStatus);
            Assert.Empty(actor.AllowedModels);
            Assert.False(actor.ProbeSnapshot.IsAuthenticated);
            Assert.Throws<InvalidOperationException>(() => actor.RequireActivation());
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(actor.ProbeSnapshot));
            Assert.Equal("openAiCompatible", json.RootElement.GetProperty("cliKind").GetString());
            Assert.Equal(new[] { "authStatus", "cliKind", "models", "probedAt", "rawSummary", "version" },
                json.RootElement.EnumerateObject().Select(p => p.Name).Order());
            Assert.Equal(new[] { "codex", "openCode", "claudeCode", "gemini", "other", "fake" },
                Enum.GetValues<CliKind>().Take(6).Select(k => JsonSerializer.Serialize(k).Trim('"')));
        }
        finally { Directory.Delete(directory, true); }
    }
}
