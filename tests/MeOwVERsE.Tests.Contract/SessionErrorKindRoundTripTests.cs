using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// SESS-ERR-1: every ErrorKind value must survive a session persistence
/// round trip. ErrorKind.model_unavailable is declared in snake_case, and
/// the reader used to strip underscores from the stored value only, so a
/// recorded model_unavailable attempt made every later read of the ticket's
/// sessions throw ArgumentException.
/// </summary>
public sealed class SessionErrorKindRoundTripTests : IDisposable
{
    private static readonly ActorId Boss = new("boss"), Operator = new("operator");
    private readonly string path = Path.Combine(Path.GetTempPath(), "sess-err1-" + Guid.NewGuid() + ".db");
    private readonly ServiceProvider provider;
    private TicketCommandService Commands => provider.GetRequiredService<TicketCommandService>();
    private ISessionRepository Sessions => provider.GetRequiredService<ISessionRepository>();

    public SessionErrorKindRoundTripTests()
    {
        var services = new ServiceCollection();
        var connection = "Data Source=" + path + ";Pooling=False";
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection);
        services.AddSingleton<ISessionRepository, SqliteSessionRepository>();
        services.AddSingleton<TicketCommandService>();
        provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(Boss, "Boss", ActorKind.Human, DateTimeOffset.UtcNow,
            state: ActorState.Active, isBoss: true));
        registry.RegisterActor(new(Operator, "Operator", ActorKind.Manual, DateTimeOffset.UtcNow,
            state: ActorState.Active));
    }

    public void Dispose()
    {
        provider.Dispose();
        if (File.Exists(path)) File.Delete(path);
    }

    [Fact]
    public void EveryErrorKindRoundTripsThroughSessionPersistence()
    {
        var ticket = Commands.Register([new("work", "sess-err1")], [], Operator)[0].Id;
        foreach (var kind in Enum.GetValues<ErrorKind>())
        {
            var attempt = Guid.NewGuid();
            Sessions.Create(new(attempt, Guid.NewGuid().ToString(), ticket, Operator, CliKind.Fake,
                "fake", DateTimeOffset.UtcNow, "test"));
            Sessions.End(attempt, DateTimeOffset.UtcNow, null, kind, "failed");
            Assert.Equal(kind, Sessions.Get(attempt)!.ErrorKind);
        }
        var all = Sessions.GetByTicket(ticket);
        Assert.Equal(Enum.GetValues<ErrorKind>().Length, all.Count);
        Assert.All(all, session => Assert.NotNull(session.ErrorKind));
    }
}
