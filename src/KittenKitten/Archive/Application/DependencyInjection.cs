using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Archive.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddArchive(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
