using MessagePipe;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using MeOwVERsE.Nyajesty.Consultation.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddConsultation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    public static IServiceCollection AddContextFiles(this IServiceCollection services, string connectionString,
        string workspace, string mewMew)
    {
        ArgumentNullException.ThrowIfNull(services);
        workspace = Path.GetFullPath(workspace);
        mewMew = Path.GetFullPath(mewMew, workspace);
        services.AddMessagePipe();
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton<IContextSource>(new SqliteContextSource(connectionString, workspace, mewMew));
        services.AddSingleton<IContextStorage>(new ContextFileStorage(workspace));
        services.AddSingleton<ContextService>();
        services.AddSingleton<IHandoffSource>(new SqliteHandoffSource(connectionString, mewMew));
        services.AddSingleton<HandoffService>();
        services.AddSingleton<ContextRegenerationNode>();
        services.AddSingleton<IServiceNode>(p => p.GetRequiredService<ContextRegenerationNode>());
        return services;
    }
}
