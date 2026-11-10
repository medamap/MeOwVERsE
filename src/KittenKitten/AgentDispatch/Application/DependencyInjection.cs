using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddAgentDispatch(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
