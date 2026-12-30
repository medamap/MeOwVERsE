using MeOwVERsE.KittenKitten.Tower.Application;
using MeOwVERsE.KittenKitten.Tower.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Tower.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Adds the client of a tower.
    /// The store of the client state is a file of its own under the MewMew folder, so that the kk
    /// schema stays at version 27.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="mewMewRoot">The root of the MewMew folder of the project.</param>
    public static IServiceCollection AddTowerClient(this IServiceCollection services, string mewMewRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(mewMewRoot);
        services.TryAddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(60) });
        services.TryAddSingleton<ITowerTransport, HttpTowerTransport>();
        services.TryAddSingleton<ITowerClientStore>(_ => new SqliteTowerClientStore(
            SqliteTowerClientStore.PathOf(mewMewRoot)));
        services.TryAddSingleton<TowerClientService>();
        return services;
    }
}
