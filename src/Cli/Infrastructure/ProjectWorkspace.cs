using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Cli.Infrastructure;

public sealed class ProjectWorkspace(IActorRepository actors) : IProjectWorkspace
{
    public async Task CreateDatastoreAsync(ProjectPlan plan, ActorId boss, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.Combine(plan.LocalPath, plan.Datastore);
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();
        var services = new ServiceCollection();
        services.AddTicketingSqlite(connection, plan.TicketPrefix).AddRegistrySqlite(connection);
        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        if (registry.GetActor(boss) is null)
            registry.RegisterActor(actors.Get(boss) ?? throw new InvalidOperationException("Boss not found in installation registry."));
        var guidance = provider.GetRequiredService<GuidanceService>();
        if (guidance.Strategy is null) guidance.DefineStrategy(plan.Strategy, boss);
    }
    public async Task CreateMewMewAsync(ProjectPlan plan, CancellationToken cancellationToken = default)
    {
        var mewMew = Path.Combine(plan.LocalPath, "MewMew");
        foreach (var name in new[] { ".staging", "Archive", "Reports", "Instructions" }) Directory.CreateDirectory(Path.Combine(mewMew, name));
        await File.WriteAllTextAsync(Path.Combine(mewMew, "project-plan.md"), plan.Prompt, cancellationToken);
        var connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(plan.LocalPath, plan.Datastore, "project.db"), Pooling = false }.ToString();
        var services = new ServiceCollection();
        services.AddContextFiles(connection, plan.LocalPath, mewMew);
        await using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<ContextService>().RegenerateAsync(cancellationToken);
    }
}
