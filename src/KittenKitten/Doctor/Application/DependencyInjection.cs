using Microsoft.Extensions.DependencyInjection;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Doctor.Domain;
using MeOwVERsE.KittenKitten.Doctor.Infrastructure;

namespace MeOwVERsE.KittenKitten.Doctor.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddDoctorSqlite(this IServiceCollection services, string connection, string workspace, string mewMew)
    {
        services.AddTicketingSqlite(connection);
        services.AddSingleton<IDoctorSource>(new SqliteDoctorSource(connection, Path.GetFullPath(workspace), Path.GetFullPath(mewMew, Path.GetFullPath(workspace))));
        services.AddSingleton<DoctorService>();
        return services;
    }

    public static IServiceCollection AddDoctor(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
