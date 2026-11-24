using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Registry.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Registry.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddRegistry(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton<IActorRepository, InMemoryActorRepository>();
        services.TryAddSingleton<IParticipantRepository>(provider =>
            new InMemoryParticipantRepository(provider.GetRequiredService<IActorRepository>()));
        services.TryAddSingleton<RegistryService>();
        services.TryAddSingleton<IExecutionRegistry, ExecutionRegistry>();
        return services;
    }

    public static IServiceCollection AddRegistrySqlite(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddProjectDatabaseSqlite(connectionString);
        services.AddRegistry();
        services.Replace(ServiceDescriptor.Singleton<IActorRepository, SqliteActorRepository>());
        services.Replace(ServiceDescriptor.Singleton<IParticipantRepository, SqliteParticipantRepository>());
        services.Replace(ServiceDescriptor.Singleton(p => new RegistryService(
            p.GetRequiredService<IActorRepository>(), p.GetRequiredService<IClock>(),
            p.GetRequiredService<SqliteTicketingDatabase>())));
        return services;
    }
}
