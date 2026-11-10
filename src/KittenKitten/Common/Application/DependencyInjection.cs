using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Common.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCommon(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
