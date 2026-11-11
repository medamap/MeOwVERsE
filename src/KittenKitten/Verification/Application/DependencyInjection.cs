using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Verification.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeOwVERsE.KittenKitten.Verification.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddVerification(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClaimVerifier, FileExistsVerifier>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClaimVerifier, LineCountVerifier>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClaimVerifier, FileHashVerifier>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClaimVerifier, SetEqualsVerifier>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClaimVerifier, CommandRerunVerifier>());
        services.TryAddSingleton<VerificationService>();
        return services;
    }
    public static IServiceCollection AddVerificationSqlite(this IServiceCollection services, string connectionString)
    {
        services.AddTicketingSqlite(connectionString);
        services.AddVerification();
        services.TryAddSingleton<IReportRepository, SqliteReportRepository>();
        return services;
    }
}
