using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Doctor.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddDoctor(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
