using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.Global.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddGlobal(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddLogging();
        services.TryAddSingleton<BoundaryDebugOptions>();
        services.TryAddSingleton<BoundaryDebugService>();
        services.TryAddSingleton<GlobalMessageRelay>();
        services.TryAddSingleton<EnvelopeStamper>();
        return services;
    }
}
