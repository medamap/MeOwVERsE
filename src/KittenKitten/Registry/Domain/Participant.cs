using System.Text.RegularExpressions;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Registry.Domain;

/// <summary>Stable identifier of a participant. Callers choose the token; the domain validates it.</summary>
public readonly record struct ParticipantId
{
    public string Value { get; }
    public ParticipantId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        // Lowercase ASCII letters, digits, '-' and '_' only; the token is 1..64 characters.
        if (value.Length > 64 || !Regex.IsMatch(value, @"\A[a-z0-9_-]+\z"))
            throw new ArgumentException(
                "Participant ID must contain only lowercase ASCII letters, digits, '-' and '_' (1..64 characters).", nameof(value));
        Value = value;
    }
    public override string ToString() => Value;
}

/// <summary>Participant classification. The lowercase token text is what the database stores.</summary>
public enum ParticipantKind { Human, Persona, Agent, External }

public static class ParticipantKinds
{
    public const string Human = "human";
    public const string Persona = "persona";
    public const string Agent = "agent";
    public const string External = "external";

    public static string Token(ParticipantKind kind) => kind switch
    {
        ParticipantKind.Human => Human,
        ParticipantKind.Persona => Persona,
        ParticipantKind.Agent => Agent,
        ParticipantKind.External => External,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Parses a known participant token. An unknown token fails explicitly.</summary>
    public static ParticipantKind Parse(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return token switch
        {
            Human => ParticipantKind.Human,
            Persona => ParticipantKind.Persona,
            Agent => ParticipantKind.Agent,
            External => ParticipantKind.External,
            _ => throw new ArgumentException($"Unknown participant kind: {token}")
        };
    }
}

/// <summary>Registry entry of the participant ledger. Distinct from an actor: a participant may map to several actors.</summary>
public sealed record Participant
{
    public ParticipantId ParticipantId { get; }
    public string DisplayName { get; }
    public string? Affiliation { get; }
    public ParticipantKind Kind { get; }
    public string? Notes { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }

    public Participant(ParticipantId participantId, string displayName, ParticipantKind kind,
        DateTimeOffset createdAt, string? affiliation = null, string? notes = null,
        DateTimeOffset? updatedAt = null)
    {
        _ = new ParticipantId(participantId.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        ParticipantId = participantId; DisplayName = displayName; Kind = kind;
        Affiliation = affiliation; Notes = notes;
        CreatedAt = createdAt; UpdatedAt = updatedAt ?? createdAt;
    }
}

public interface IParticipantRepository
{
    /// <summary>Register-if-absent. An existing id keeps the stored participant unchanged.</summary>
    Participant Register(Participant participant);
    Participant? Get(ParticipantId id);
    IReadOnlyList<Participant> GetAll();
    /// <summary>Binds an actor to a participant. Binding the same pair twice is a no-op.</summary>
    void BindActor(ParticipantId id, ActorId actorId);
    /// <summary>Removes a binding. Removing a non-existent binding is a no-op.</summary>
    void UnbindActor(ParticipantId id, ActorId actorId);
    IReadOnlyList<ActorId> GetActors(ParticipantId id);
    IReadOnlyList<ParticipantId> GetParticipants(ActorId actorId);
}
