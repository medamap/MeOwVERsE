using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Domain;

public enum ActorKind { Human, Cli, Api, Manual, System }
public enum ActorState { Active, Disabled, Excluded }

/// <summary>Immutable registration snapshot. Models can only come from a probe.</summary>
public sealed class Actor
{
    public ActorId ActorId { get; }
    public string? DisplayName { get; }
    public ActorKind ActorKind { get; }
    public CliKind? CliKind { get; }
    // For Api actors this may hold an endpoint reference instead of a local path.
    public string? ExecutablePath { get; }
    public string? ProbeMethod { get; }
    public ProbeResult? ProbeSnapshot { get; }
    public IReadOnlyList<string> AllowedModels => ProbeSnapshot?.Models ?? Array.Empty<string>();
    public IReadOnlyList<string> SkillTags { get; }
    public string? CostTier { get; }
    public int MaxConcurrency { get; }
    public ActorState State { get; }
    public bool IsBoss { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }

    public Actor(ActorId actorId, string? displayName, ActorKind actorKind, DateTimeOffset createdAt,
        CliKind? cliKind = null, string? executablePath = null, string? probeMethod = null,
        ProbeResult? probeSnapshot = null, IEnumerable<string>? skillTags = null, string? costTier = null,
        int maxConcurrency = 1, ActorState state = ActorState.Disabled, bool isBoss = false,
        DateTimeOffset? updatedAt = null)
    {
        _ = new ActorId(actorId.Value);
        if (!Enum.IsDefined(actorKind)) throw new ArgumentOutOfRangeException(nameof(actorKind));
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        if (cliKind is { } kind && !Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(cliKind));
        if (maxConcurrency < 1) throw new ArgumentOutOfRangeException(nameof(maxConcurrency));
        if (isBoss && actorKind != ActorKind.Human) throw new InvalidOperationException("Only a human can be boss.");
        if (probeSnapshot is not null && probeSnapshot.CliKind != cliKind)
            throw new InvalidOperationException("Probe CLI kind does not match the actor.");
        ActorId = actorId; DisplayName = displayName; ActorKind = actorKind; CliKind = cliKind;
        ExecutablePath = executablePath; ProbeMethod = probeMethod; ProbeSnapshot = probeSnapshot;
        SkillTags = Array.AsReadOnly((skillTags ?? []).ToArray());
        CostTier = costTier; MaxConcurrency = maxConcurrency; State = state; IsBoss = isBoss;
        CreatedAt = createdAt; UpdatedAt = updatedAt ?? createdAt;
        if (state == ActorState.Active) RequireActivation();
    }

    public void RequireActivation()
    {
        if (ActorKind is ActorKind.Human or ActorKind.Manual or ActorKind.System)
        {
            if (string.IsNullOrWhiteSpace(DisplayName))
                throw new InvalidOperationException("Human and manual actors require a display name to activate.");
        }
        else if (CliKind is null || string.IsNullOrWhiteSpace(ExecutablePath) ||
            string.IsNullOrWhiteSpace(ProbeMethod) || ProbeSnapshot?.IsAuthenticated != true)
            throw new InvalidOperationException("CLI and API actors require a CLI kind, executable/endpoint reference, probe method and authenticated probe to activate.");
    }

    public Actor WithState(ActorState state, DateTimeOffset now) => Copy(state, ProbeSnapshot, now);

    public Actor WithProbe(ProbeResult probe, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(probe);
        // Keep failed authentication evidence without leaving an assignable actor behind.
        var state = State == ActorState.Active && ActorKind is ActorKind.Cli or ActorKind.Api && !probe.IsAuthenticated
            ? ActorState.Disabled : State;
        return Copy(state, probe, now);
    }

    private Actor Copy(ActorState state, ProbeResult? probe, DateTimeOffset now) =>
        new(ActorId, DisplayName, ActorKind, CreatedAt, CliKind, ExecutablePath, ProbeMethod,
            probe, SkillTags, CostTier, MaxConcurrency, state, IsBoss, now);
}

public interface IActorRepository
{
    void Register(Actor actor);
    Actor? Get(ActorId actorId);
    IReadOnlyList<Actor> GetAll();
    void Update(Actor actor);
}
