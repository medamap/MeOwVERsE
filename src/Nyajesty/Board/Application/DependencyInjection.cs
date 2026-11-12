using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.Nyajesty.Board.Infrastructure;
using MeOwVERsE.Nyajesty.Common.Application;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Board.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddBoard(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }

    public static IServiceCollection AddNyajestyBoard(this IServiceCollection services, string connection,
        string workspace, string mewMew)
    {
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection).AddVerificationSqlite(connection)
            .AddJudgmentSqlite(connection).AddArchiveSqlite(connection, mewMew);
        MeOwVERsE.KittenKitten.Doctor.Application.DependencyInjection.AddDoctorSqlite(services, connection, workspace, mewMew);
        services.AddSingleton<ISessionRepository, SqliteSessionRepository>();
        services.AddSingleton<TicketCommandService>();
        services.AddSingleton<BossAcceptanceService>();
        services.AddSingleton(new BoardPaths(workspace, mewMew));
        services.AddSingleton<IBoardApi, BoardApiClient>();
        services.AddSingleton<BoardReadModel>();
        services.AddSingleton<IServiceNode>(p => p.GetRequiredService<BoardReadModel>());
        return services;
    }
}
