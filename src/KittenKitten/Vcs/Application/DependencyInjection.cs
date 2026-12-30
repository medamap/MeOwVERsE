using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Vcs.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddVcs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(new VcsCliOptions());
        services.TryAddSingleton<IVcsAdapter, CliVcsAdapter>();
        services.TryAddSingleton<IProjectVcsAdapter, CliVcsAdapter>();
        services.TryAddSingleton<VcsService>();
        // The bridge to the external Issues (ISSUE-BRIDGE-2). The publisher delegates the access to
        // the host CLI's own login state; kk holds no token.
        services.TryAddSingleton<IIssuePublisher, CliIssuePublisher>();
        services.TryAddSingleton<IssueBridgeService>();
        // The bridge that reads the state back from the host (ISSUE-BRIDGE-3). The reader delegates
        // the access to the host CLI's own login state; kk holds no token.
        services.TryAddSingleton<IIssueStateReader, CliIssueStateReader>();
        services.TryAddSingleton<IssueSyncService>();
        return services;
    }
    public static IServiceCollection AddVcsSqlite(this IServiceCollection services, string connectionString, VcsCliOptions? options = null)
    {
        services.AddTicketingSqlite(connectionString).AddVcs();
        if (options is not null) services.Replace(ServiceDescriptor.Singleton(options));
        services.TryAddSingleton<IVcsStore, SqliteVcsStore>();
        services.TryAddSingleton<IExternalRefStore, SqliteExternalRefStore>();
        return services;
    }
}
