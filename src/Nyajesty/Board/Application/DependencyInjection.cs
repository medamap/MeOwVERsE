using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Board.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddBoard(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
