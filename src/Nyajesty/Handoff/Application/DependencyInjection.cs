using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Handoff.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddHandoff(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
