using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Registry.Infrastructure;

public sealed class SqliteActorRepository(SqliteTicketingDatabase database) : IActorRepository
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter<CliKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public void Register(Actor actor) => Store(actor, false);
    public void Update(Actor actor) => Store(actor, true);
    public Actor? Get(ActorId actorId) => database.Run(() => Read(actorId).SingleOrDefault());
    public IReadOnlyList<Actor> GetAll() => database.Run(() => Read(null));

    private void Store(Actor actor, bool update) => database.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(actor);
        using var command = database.Command(update ? """
            UPDATE actors SET display_name=$display,actor_kind=$kind,cli_kind=$cli,executable_path=$path,
                probe_method=$method,allowed_models_json=$models,skill_tags_json=$tags,cost_tier=$cost,
                max_concurrency=$max,state=$state,is_boss=$boss,created_at=$created,updated_at=$updated,
                probe_snapshot_json=$probe WHERE actor_id=$id
            """ : """
            INSERT INTO actors(actor_id,display_name,actor_kind,cli_kind,executable_path,probe_method,
                allowed_models_json,skill_tags_json,cost_tier,max_concurrency,state,is_boss,created_at,updated_at,probe_snapshot_json)
            VALUES($id,$display,$kind,$cli,$path,$method,$models,$tags,$cost,$max,$state,$boss,$created,$updated,$probe)
            """, ("$id", actor.ActorId.Value), ("$display", actor.DisplayName), ("$kind", Name(actor.ActorKind)),
            ("$cli", actor.CliKind is { } cli ? Name(cli) : null), ("$path", actor.ExecutablePath),
            ("$method", actor.ProbeMethod), ("$models", JsonSerializer.Serialize(actor.AllowedModels)),
            ("$tags", JsonSerializer.Serialize(actor.SkillTags)), ("$cost", actor.CostTier),
            ("$max", actor.MaxConcurrency), ("$state", Name(actor.State)), ("$boss", actor.IsBoss ? 1 : 0),
            ("$created", Utc(actor.CreatedAt)), ("$updated", Utc(actor.UpdatedAt)),
            ("$probe", actor.ProbeSnapshot is null ? null : JsonSerializer.Serialize(actor.ProbeSnapshot, Json)));
        if (command.ExecuteNonQuery() != 1) throw new KeyNotFoundException("Actor is not registered.");
        return true;
    });

    private IReadOnlyList<Actor> Read(ActorId? actorId)
    {
        using var command = database.Command("""
            SELECT actor_id,display_name,actor_kind,cli_kind,executable_path,probe_method,
                skill_tags_json,cost_tier,max_concurrency,state,is_boss,created_at,updated_at,probe_snapshot_json
            FROM actors
            """ + (actorId is null ? " ORDER BY actor_id" : " WHERE actor_id=$id"), ("$id", actorId?.Value));
        using var reader = command.ExecuteReader();
        var actors = new List<Actor>();
        while (reader.Read())
        {
            var cli = Optional(reader, 3);
            var probe = Optional(reader, 13);
            actors.Add(new(new(reader.GetString(0)), Optional(reader, 1), EnumValue<ActorKind>(reader.GetString(2)),
                Time(reader.GetString(11)), cli is null ? null : EnumValue<CliKind>(cli),
                Optional(reader, 4), Optional(reader, 5), probe is null ? null : JsonSerializer.Deserialize<ProbeResult>(probe, Json),
                JsonSerializer.Deserialize<string[]>(reader.GetString(6)), Optional(reader, 7), reader.GetInt32(8),
                EnumValue<ActorState>(reader.GetString(9)), reader.GetInt32(10) == 1, Time(reader.GetString(12))));
        }
        return actors.AsReadOnly();
    }
}
