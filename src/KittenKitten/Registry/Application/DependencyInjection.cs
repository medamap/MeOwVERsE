using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Registry.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddRegistry(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
