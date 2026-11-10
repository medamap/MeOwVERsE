using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Verification.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddVerification(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
