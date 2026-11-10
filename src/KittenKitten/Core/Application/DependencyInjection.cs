using MessagePipe;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Core.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    public static IServiceCollection AddTicketingSqlite(this IServiceCollection services,
        string connectionString, string prefix = "KKT-")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        TicketId.ValidatePrefix(prefix);
        services.AddSingleton(_ => new SqliteTicketingDatabase(connectionString));
        services.Replace(ServiceDescriptor.Singleton<ITicketRepository, SqliteTicketRepository>());
        services.Replace(ServiceDescriptor.Singleton<ITicketEventStore, SqliteTicketEventStore>());
        services.Replace(ServiceDescriptor.Singleton<ITicketNumberIssuer, SqliteTicketNumberIssuer>());
        services.Replace(ServiceDescriptor.Singleton<IForceOperationStore, SqliteForceOperationStore>());
        services.Replace(ServiceDescriptor.Singleton<ITicketingTransaction>(p => p.GetRequiredService<SqliteTicketingDatabase>()));
        services.Replace(ServiceDescriptor.Singleton(new TicketingOptions(prefix)));
        return services.AddTicketing(prefix);
    }

    public static IServiceCollection AddTicketing(this IServiceCollection services, string prefix = "KKT-")
    {
        ArgumentNullException.ThrowIfNull(services);
        TicketId.ValidatePrefix(prefix);
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton(provider => new EnvelopeStamper(() => provider.GetRequiredService<IClock>().UnixTimeSeconds));
        services.AddMessagePipe();
        services.TryAddSingleton<ITicketRepository, InMemoryTicketRepository>();
        services.TryAddSingleton<ITicketEventStore, InMemoryTicketEventStore>();
        services.TryAddSingleton<ITicketNumberIssuer, InMemoryTicketNumberIssuer>();
        services.TryAddSingleton<IForceOperationStore, InMemoryForceOperationStore>();
        services.TryAddSingleton(new TicketingOptions(prefix));
        services.TryAddSingleton<TicketingService>();
        return services;
    }
}
