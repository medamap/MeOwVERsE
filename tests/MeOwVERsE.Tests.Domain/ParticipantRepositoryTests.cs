using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ParticipantRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-11T12:34:56.1234567+09:00");
    private readonly string directory = Path.Combine(Path.GetTempPath(), "participant-repo-" + Guid.NewGuid().ToString("N"));
    private string Connection => new SqliteConnectionStringBuilder
        { DataSource = Path.Combine(directory, "project.db"), Pooling = false }.ToString();

    public ParticipantRepositoryTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private ServiceProvider Provider(bool sqlite)
    {
        var services = new ServiceCollection();
        if (sqlite) services.AddRegistrySqlite(Connection);
        else services.AddRegistry();
        return services.BuildServiceProvider();
    }

    private static (IActorRepository Actors, IParticipantRepository Participants) Repositories(ServiceProvider provider) =>
        (provider.GetRequiredService<IActorRepository>(), provider.GetRequiredService<IParticipantRepository>());

    private static void RegisterActor(IActorRepository actors, string id) =>
        actors.Register(new(new(id), id, ActorKind.Manual, Now, state: ActorState.Active));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisterIsIdempotentAndReturnsTheStoredParticipant(bool sqlite)
    {
        using var provider = Provider(sqlite);
        var (_, participants) = Repositories(provider);
        var id = new ParticipantId("alpha");
        var original = new Participant(id, "Alpha", ParticipantKind.Persona, Now, "Muse", "original");
        var duplicate = new Participant(id, "Changed", ParticipantKind.External, Now.AddDays(1), "Elsewhere", "changed");

        Assert.Equal(original, participants.Register(original));
        Assert.Equal(original, participants.Register(duplicate));
        Assert.Equal(original, participants.Get(id));
        Assert.Equal(new[] { original }, participants.GetAll());
        Assert.Equal("Alpha", participants.Get(id)!.DisplayName);
        Assert.Equal(ParticipantKind.Persona, participants.Get(id)!.Kind);
        Assert.Equal("Muse", participants.Get(id)!.Affiliation);
        Assert.Equal("original", participants.Get(id)!.Notes);
        Assert.Equal(Now, participants.Get(id)!.CreatedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindAndUnbindRoundTripWithDuplicateBindingAsNoOp(bool sqlite)
    {
        using var provider = Provider(sqlite);
        var (actors, participants) = Repositories(provider);
        RegisterActor(actors, "actor-a");
        RegisterActor(actors, "actor-b");
        var id = new ParticipantId("alpha");
        var actorA = new ActorId("actor-a");
        var actorB = new ActorId("actor-b");
        participants.Register(new(id, "Alpha", ParticipantKind.Human, Now));

        participants.BindActor(id, actorA);
        participants.BindActor(id, actorA);
        participants.BindActor(id, actorB);
        Assert.Equal(new[] { actorA, actorB }, participants.GetActors(id));

        participants.UnbindActor(id, actorA);
        Assert.Equal(new[] { actorB }, participants.GetActors(id));
        participants.UnbindActor(id, actorA);
        Assert.Equal(new[] { actorB }, participants.GetActors(id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BindWithUnknownParticipantOrActorFailsExplicitly(bool sqlite)
    {
        using var provider = Provider(sqlite);
        var (actors, participants) = Repositories(provider);
        RegisterActor(actors, "actor-a");
        participants.Register(new(new("alpha"), "Alpha", ParticipantKind.Human, Now));

        var missingParticipant = Assert.Throws<KeyNotFoundException>(() =>
            participants.BindActor(new("missing"), new("actor-a")));
        Assert.Contains("missing", missingParticipant.Message);
        var missingActor = Assert.Throws<KeyNotFoundException>(() =>
            participants.BindActor(new("alpha"), new("unknown-actor")));
        Assert.Contains("unknown-actor", missingActor.Message);
        Assert.Empty(participants.GetActors(new("alpha")));
        Assert.Empty(participants.GetParticipants(new("actor-a")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnbindOfMissingBindingIsANoOpButUnknownParticipantIsAnError(bool sqlite)
    {
        using var provider = Provider(sqlite);
        var (actors, participants) = Repositories(provider);
        RegisterActor(actors, "actor-a");
        var id = new ParticipantId("alpha");
        participants.Register(new(id, "Alpha", ParticipantKind.Human, Now));
        participants.BindActor(id, new("actor-a"));

        participants.UnbindActor(id, new("actor-b"));
        Assert.Equal(new[] { new ActorId("actor-a") }, participants.GetActors(id));
        var error = Assert.Throws<KeyNotFoundException>(() =>
            participants.UnbindActor(new("missing"), new("actor-a")));
        Assert.Contains("missing", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetActorsAndGetParticipantsAgree(bool sqlite)
    {
        using var provider = Provider(sqlite);
        var (actors, participants) = Repositories(provider);
        RegisterActor(actors, "actor-a");
        RegisterActor(actors, "actor-b");
        var alpha = new ParticipantId("alpha");
        var beta = new ParticipantId("beta");
        var actorA = new ActorId("actor-a");
        var actorB = new ActorId("actor-b");
        participants.Register(new(alpha, "Alpha", ParticipantKind.Human, Now));
        participants.Register(new(beta, "Beta", ParticipantKind.Agent, Now));

        participants.BindActor(alpha, actorA);
        participants.BindActor(beta, actorA);
        participants.BindActor(alpha, actorB);
        participants.BindActor(beta, actorB);

        Assert.Equal(new[] { "actor-a", "actor-b" }, participants.GetActors(alpha).Select(a => a.Value));
        Assert.Equal(new[] { "actor-a", "actor-b" }, participants.GetActors(beta).Select(a => a.Value));
        Assert.Equal(new[] { "alpha", "beta" }, participants.GetParticipants(actorA).Select(p => p.Value));
        Assert.Equal(new[] { "alpha", "beta" }, participants.GetParticipants(actorB).Select(p => p.Value));
    }
}
