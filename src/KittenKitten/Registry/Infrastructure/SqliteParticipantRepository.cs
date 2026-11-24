using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Registry.Infrastructure;

public sealed class SqliteParticipantRepository(SqliteTicketingDatabase database) : IParticipantRepository
{
    public Participant Register(Participant participant) => database.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(participant);
        var existing = Read(participant.ParticipantId).SingleOrDefault();
        if (existing is not null) return existing;
        using var command = database.Command("""
            INSERT INTO participants(participant_id,display_name,affiliation,kind,notes,created_at,updated_at)
            VALUES($id,$display,$affiliation,$kind,$notes,$created,$updated)
            """, ("$id", participant.ParticipantId.Value), ("$display", participant.DisplayName),
            ("$affiliation", participant.Affiliation), ("$kind", ParticipantKinds.Token(participant.Kind)),
            ("$notes", participant.Notes), ("$created", Utc(participant.CreatedAt)), ("$updated", Utc(participant.UpdatedAt)));
        command.ExecuteNonQuery();
        return participant;
    });

    public Participant? Get(ParticipantId id) => database.Run(() => Read(id).SingleOrDefault());

    public IReadOnlyList<Participant> GetAll() => database.Run(() => Read(null));

    public void BindActor(ParticipantId id, ActorId actorId) => database.Run(() =>
    {
        if (Read(id).SingleOrDefault() is null)
            throw new KeyNotFoundException($"Participant '{id}' is not registered.");
        if (ReadActor(actorId) is null)
            throw new KeyNotFoundException($"Actor '{actorId}' is not registered.");
        // Binding the same pair twice is a no-op.
        database.Execute("INSERT OR IGNORE INTO participant_actors(participant_id,actor_id) VALUES($participant,$actor)",
            ("$participant", id.Value), ("$actor", actorId.Value));
        return true;
    });

    public void UnbindActor(ParticipantId id, ActorId actorId) => database.Run(() =>
    {
        if (Read(id).SingleOrDefault() is null)
            throw new KeyNotFoundException($"Participant '{id}' is not registered.");
        // Removing a non-existent binding is a no-op.
        database.Execute("DELETE FROM participant_actors WHERE participant_id=$participant AND actor_id=$actor",
            ("$participant", id.Value), ("$actor", actorId.Value));
        return true;
    });

    public IReadOnlyList<ActorId> GetActors(ParticipantId id) => database.Run(() =>
    {
        using var command = database.Command(
            "SELECT actor_id FROM participant_actors WHERE participant_id=$id ORDER BY actor_id", ("$id", id.Value));
        using var reader = command.ExecuteReader();
        var actors = new List<ActorId>();
        while (reader.Read()) actors.Add(new(reader.GetString(0)));
        return (IReadOnlyList<ActorId>)actors.AsReadOnly();
    });

    public IReadOnlyList<ParticipantId> GetParticipants(ActorId actorId) => database.Run(() =>
    {
        using var command = database.Command(
            "SELECT participant_id FROM participant_actors WHERE actor_id=$actor ORDER BY participant_id",
            ("$actor", actorId.Value));
        using var reader = command.ExecuteReader();
        var participants = new List<ParticipantId>();
        while (reader.Read()) participants.Add(new(reader.GetString(0)));
        return (IReadOnlyList<ParticipantId>)participants.AsReadOnly();
    });

    private IReadOnlyList<Participant> Read(ParticipantId? participantId)
    {
        using var command = database.Command("""
            SELECT participant_id,display_name,affiliation,kind,notes,created_at,updated_at
            FROM participants
            """ + (participantId is null ? " ORDER BY participant_id" : " WHERE participant_id=$id"), ("$id", participantId?.Value));
        using var reader = command.ExecuteReader();
        var participants = new List<Participant>();
        while (reader.Read())
        {
            participants.Add(new(new(reader.GetString(0)), reader.GetString(1), ParticipantKinds.Parse(reader.GetString(3)),
                Time(reader.GetString(5)), Optional(reader, 2), Optional(reader, 4), Time(reader.GetString(6))));
        }
        return participants.AsReadOnly();
    }

    private string? ReadActor(ActorId actorId)
    {
        using var command = database.Command("SELECT actor_id FROM actors WHERE actor_id=$id", ("$id", actorId.Value));
        return command.ExecuteScalar() as string;
    }
}
