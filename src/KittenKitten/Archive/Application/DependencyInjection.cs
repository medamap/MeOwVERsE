using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Archive.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Archive.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddArchive(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ZipDeKure>();
        return services;
    }

    public static IServiceCollection AddArchiveSqlite(this IServiceCollection services, string connectionString, string mewMewRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mewMewRoot);
        services.AddTicketingSqlite(connectionString);
        services.AddArchive();
        services.TryAddSingleton<IArchiveRepository, SqliteArchiveRepository>();
        services.TryAddSingleton<IZipDeKureStorage>(_ => new ZipDeKureFileStorage(mewMewRoot));
        return services;
    }
}
