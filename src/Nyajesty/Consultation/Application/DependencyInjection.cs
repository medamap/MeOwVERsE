using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddConsultation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
