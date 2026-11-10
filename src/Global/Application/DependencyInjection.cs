using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.Global.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddGlobal(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<EnvelopeStamper>();
        return services;
    }
}
