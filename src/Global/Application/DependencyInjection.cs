using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Global.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddGlobal(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
