using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Judgment.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Judgment.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddJudgment(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<JudgmentService>();
        return services;
    }

    public static IServiceCollection AddJudgmentSqlite(this IServiceCollection services, string connectionString)
    {
        services.AddTicketingSqlite(connectionString);
        services.AddJudgment();
        services.TryAddSingleton<IVerdictLedger, SqliteVerdictLedger>();
        services.TryAddSingleton<IVerdictPromptStore, SqliteVerdictPromptStore>();
        return services;
    }
}
