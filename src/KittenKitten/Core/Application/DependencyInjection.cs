using MessagePipe;
using MeOwVERsE.Global.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Core.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddGlobal();
        services.TryAddSingleton<GatewayBufferOptions>();
        services.TryAddSingleton<MeOwVERsE.Global.Domain.IDeadLetterSink, MeOwVERsE.Global.Infrastructure.InMemoryDeadLetterSink>();
        services.TryAddSingleton<MessageWatchDoctorHook>();
        services.TryAddSingleton<IDoctorHook>(p => p.GetRequiredService<MessageWatchDoctorHook>());
        services.TryAddSingleton<ResponsibilityGatewayFactory>();
        return services;
    }

    public static IServiceCollection AddTicketingSqlite(this IServiceCollection services,
        string connectionString, string prefix = "KKT-")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        TicketId.ValidatePrefix(prefix);
        services.AddProjectDatabaseSqlite(connectionString);
        services.AddUserLanguageSqlite(connectionString);
        services.TryAddSingleton<GuidanceService>();
        services.TryAddSingleton<IProgressWindStore, SqliteProgressWindStore>();
        services.TryAddSingleton<ProgressService>();
        services.TryAddSingleton<IDelegationStore, SqliteDelegationStore>();
        services.TryAddSingleton<DelegationService>();
        services.Replace(ServiceDescriptor.Singleton<ITicketRepository, SqliteTicketRepository>());
        services.Replace(ServiceDescriptor.Singleton<ITicketEventStore, SqliteTicketEventStore>());
        services.Replace(ServiceDescriptor.Singleton<IManualOperationStore, SqliteManualOperationStore>());
        services.Replace(ServiceDescriptor.Singleton<ITicketNumberIssuer, SqliteTicketNumberIssuer>());
        services.Replace(ServiceDescriptor.Singleton<IForceOperationStore, SqliteForceOperationStore>());
        services.Replace(ServiceDescriptor.Singleton<IForceAuthorizationStore, SqliteForceAuthorizationStore>());
        services.Replace(ServiceDescriptor.Singleton<ITicketingTransaction>(p => p.GetRequiredService<SqliteTicketingDatabase>()));
        services.Replace(ServiceDescriptor.Singleton(new TicketingOptions(prefix)));
        return services.AddTicketing(prefix);
    }

    public static IServiceCollection AddUserLanguageSqlite(this IServiceCollection services, string connectionString)
    {
        services.AddProjectDatabaseSqlite(connectionString);
        services.TryAddSingleton<IGuidanceStore, SqliteGuidanceStore>();
        services.TryAddSingleton<IUserLanguageStore, SqliteUserLanguageStore>();
        services.TryAddSingleton<ITicketingTransaction>(p => p.GetRequiredService<SqliteTicketingDatabase>());
        services.TryAddSingleton<UserLanguageService>();
        services.TryAddSingleton<IClock, SystemClock>();
        return services;
    }

    /// <summary>Register the single project database shared by Ticketing and Registry.</summary>
    public static IServiceCollection AddProjectDatabaseSqlite(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var canonical = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).ToString();
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(ProjectDatabaseConfiguration))
            ?.ImplementationInstance as ProjectDatabaseConfiguration;
        if (existing is not null && !new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(existing.ConnectionString)
            .EquivalentTo(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(canonical)))
            throw new InvalidOperationException("Ticketing and Registry must share the same project database connection string.");
        services.TryAddSingleton(new ProjectDatabaseConfiguration(canonical));
        services.TryAddSingleton<DocumentVersionStore>();
        services.TryAddSingleton<SessionIdentityStore>();
        services.AddMessagePipe();
        services.TryAddSingleton(p => new SqliteTicketingDatabase(canonical, p.GetRequiredService<IPublisher<ProjectEventsChanged>>()));
        return services;
    }

    /// <summary>Call only for the installed application's database, never for project databases.</summary>
    public static IServiceCollection AddProjectRegistrySqlite(this IServiceCollection services, string connectionString)
    {
        services.AddTicketingSqlite(connectionString);
        services.TryAddSingleton<IProjectStore, SqliteProjectStore>();
        services.TryAddSingleton<ProjectService>();
        return services;
    }

    private sealed record ProjectDatabaseConfiguration(string ConnectionString);

    public static IServiceCollection AddTicketing(this IServiceCollection services, string prefix = "KKT-")
    {
        ArgumentNullException.ThrowIfNull(services);
        TicketId.ValidatePrefix(prefix);
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddSingleton(provider => new EnvelopeStamper(() => provider.GetRequiredService<IClock>().UnixTimeSeconds));
        services.AddCore();
        services.AddMessagePipe();
        services.TryAddSingleton<ITicketRepository, InMemoryTicketRepository>();
        services.TryAddSingleton<ITicketEventStore, InMemoryTicketEventStore>();
        services.TryAddSingleton<ITicketNumberIssuer, InMemoryTicketNumberIssuer>();
        services.TryAddSingleton<IForceOperationStore, InMemoryForceOperationStore>();
        services.TryAddSingleton(new TicketingOptions(prefix));
        services.TryAddSingleton<TicketingService>();
        return services;
    }
}
