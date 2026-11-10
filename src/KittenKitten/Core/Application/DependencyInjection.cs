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
