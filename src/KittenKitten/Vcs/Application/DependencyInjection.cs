using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Vcs.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddVcs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
