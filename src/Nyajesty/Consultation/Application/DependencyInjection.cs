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
    public static IServiceCollection AddNyajestyPanels(this IServiceCollection services, string connection, string workspace, string mewMew,
        Style3TopOptions? style3Top = null)
    {
        services.AddConsultSqlite(connection, workspace, mewMew);
        MeOwVERsE.KittenKitten.Doctor.Application.DependencyInjection.AddDoctorSqlite(services, connection, workspace, mewMew);
        services.AddSingleton(new PanelPaths(Path.GetFullPath(mewMew, Path.GetFullPath(workspace))));
        services.AddSingleton<IStyle3TopRunner>(new Style3TopRunner(style3Top ?? new()));
        services.AddSingleton<Style3HostService>();
        services.AddSingleton<MeOwVERsE.Nyajesty.Common.Domain.INyajestyPanelApi, NyajestyPanelApi>();
        return services;
    }

    public static IServiceCollection AddConsultation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    public static IServiceCollection AddConsultSqlite(this IServiceCollection services, string connectionString,
        string workspace, string mewMew)
    {
        MeOwVERsE.KittenKitten.Judgment.Application.DependencyInjection.AddJudgmentSqlite(services, connectionString);
        MeOwVERsE.KittenKitten.Registry.Application.DependencyInjection.AddRegistrySqlite(services, connectionString);
        services.AddContextFiles(connectionString, workspace, mewMew);
        services.AddSingleton<IConsultStore>(p => new SqliteConsultStore(
            p.GetRequiredService<MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase>(),
            p.GetRequiredService<MeOwVERsE.KittenKitten.Core.Domain.ITicketEventStore>(), Path.GetFullPath(mewMew, Path.GetFullPath(workspace))));
        services.AddSingleton<ConsultService>();
        services.AddSingleton<MemoryService>();
        services.AddSingleton<InstructionProposalService>();
        return services;
    }

    public static IServiceCollection AddContextFiles(this IServiceCollection services, string connectionString,
        string workspace, string mewMew)
    {
        ArgumentNullException.ThrowIfNull(services);
        workspace = Path.GetFullPath(workspace);
        mewMew = Path.GetFullPath(mewMew, workspace);
        MeOwVERsE.KittenKitten.Core.Application.DependencyInjection.AddUserLanguageSqlite(services, connectionString);
        services.AddMessagePipe();
        services.TryAddSingleton<IClock, SystemClock>();
        services.AddSingleton<IContextSource>(p => new SqliteContextSource(connectionString, workspace, mewMew,
            p.GetService<MeOwVERsE.KittenKitten.Core.Application.DelegationService>()));
        services.AddSingleton(new ContextFileStorage(workspace));
        services.AddSingleton<IContextStorage>(p => p.GetRequiredService<ContextFileStorage>());
        services.AddSingleton<IContextGenerationCollector>(p => p.GetRequiredService<ContextFileStorage>());
        services.AddSingleton<ContextGcService>();
        services.AddSingleton<ContextService>();
        services.AddSingleton<IHandoffSource>(new SqliteHandoffSource(connectionString, mewMew));
        services.AddSingleton<HandoffService>();
        services.AddSingleton<ContextRegenerationNode>();
        services.AddSingleton<IServiceNode>(p => p.GetRequiredService<ContextRegenerationNode>());
        return services;
    }
}
