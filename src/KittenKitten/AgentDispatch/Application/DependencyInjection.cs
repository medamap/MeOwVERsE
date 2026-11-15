using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddAgentDispatch(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IBaselineCapture, GitBaselineCapture>();
        services.TryAddSingleton<ExecutionSupervisor>();
        return services;
    }

    /// <summary>Registry must be registered by the composition root with the same project database.</summary>
    public static IServiceCollection AddAgentDispatchSqlite(this IServiceCollection services,
        string connectionString, FakeCliInvocation fake)
    {
        services.AddTicketingSqlite(connectionString);
        services.AddAgentDispatch();
        services.TryAddSingleton<ISessionRepository, SqliteSessionRepository>();
        services.TryAddSingleton<IExecutionIntentStore, SqliteExecutionIntentStore>();
        services.TryAddSingleton(fake);
        services.TryAddSingleton<FakeWorkerAdapter>();
        services.TryAddSingleton<CodexWorkerAdapter>();
        services.TryAddSingleton<OpenCodeWorkerAdapter>();
        services.TryAddSingleton<OpenAiCompatibleWorkerAdapter>();
        services.TryAddSingleton<IWorkerAdapterResolver>(p => new WorkerAdapterResolver(
            new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = p.GetRequiredService<FakeWorkerAdapter>(),
                [CliKind.Codex] = p.GetRequiredService<CodexWorkerAdapter>(),
                [CliKind.OpenCode] = p.GetRequiredService<OpenCodeWorkerAdapter>(),
                [CliKind.OpenAiCompatible] = p.GetRequiredService<OpenAiCompatibleWorkerAdapter>() }));
        return services;
    }
}
