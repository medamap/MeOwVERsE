using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.KittenKitten.Judgment.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddJudgment(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
