using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Archive.Infrastructure;

public sealed class SqliteArchiveRepository(SqliteTicketingDatabase database) : IArchiveRepository
{
    private ArchiveSnapshotStore Snapshots => new(sql => database.Command(sql));
    private static ArchiveSnapshotStore.Identity Identity(ArchiveRecord r) => new(r.ArchiveId.ToString("D"), r.TicketId.Value,
        r.Seq, r.ActionKind, r.ZipPath, r.ZipHash, r.ManifestRef, r.CreatedAt);
    public bool HasSnapshot(Guid id) => database.Run(() => Snapshots.Exists(id.ToString("D")));
    public void Preserve(ArchiveRecord record, Stream zip, Func<string, Stream>? staged = null) => database.Run(() =>
    { Snapshots.Preserve(Identity(record), zip, staged); return true; });
    public void ValidateSnapshot(ArchiveRecord record) => database.Run(() => { Snapshots.Validate(Identity(record)); return true; });
    public void CopyZip(ArchiveRecord record, Stream destination) => database.Run(() => { Snapshots.CopyZip(Identity(record), destination); return true; });

    public void Save(ArchiveRecord record) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at,
                summary,implementer_participant_id,auditor_participant_id)
            VALUES($id,$ticket,$seq,$action,$path,$hash,$manifest,$time,$summary,$implementer,$auditor)
            """, ("$id", record.ArchiveId.ToString("D")), ("$ticket", record.TicketId.Value), ("$seq", record.Seq),
            ("$action", record.ActionKind), ("$path", record.ZipPath), ("$hash", record.ZipHash),
            ("$manifest", record.ManifestRef), ("$time", Utc(record.CreatedAt)),
            ("$summary", record.Summary), ("$implementer", record.ImplementerParticipant?.Value),
            ("$auditor", record.AuditorParticipant?.Value));
        return true;
    });

    public int NextSequence(TicketId ticketId) => database.Run(() =>
    {
        var key = "archive_sequence:" + ticketId.Value;
        database.Execute("""
            INSERT INTO meta(key,value) SELECT $key,CAST(COALESCE(MAX(seq),0)+1 AS TEXT) FROM archives WHERE ticket_id=$ticket
            ON CONFLICT(key) DO UPDATE SET value=CAST(MAX(CAST(meta.value AS INTEGER),
                COALESCE((SELECT MAX(seq) FROM archives WHERE ticket_id=$ticket),0))+1 AS TEXT)
            """, ("$key", key), ("$ticket", ticketId.Value));
        using var command = database.Command("SELECT value FROM meta WHERE key=$key", ("$key", key));
        return int.Parse((string)command.ExecuteScalar()!, System.Globalization.CultureInfo.InvariantCulture);
    });

    public ArchiveRecord? Get(Guid archiveId) => database.Run(() => Read("WHERE archive_id=$id", [("$id", archiveId.ToString("D"))], "ORDER BY seq").SingleOrDefault());
    public IReadOnlyList<ArchiveRecord> GetByTicket(TicketId ticketId) => database.Run(() => Read("WHERE ticket_id=$id", [("$id", ticketId.Value)], "ORDER BY seq"));

    // Filters run in SQL so the archive index stays the single source of truth for the search.
    public IReadOnlyList<ArchiveRecord> Query(ArchiveQuery query) => database.Run(() =>
    {
        List<string> predicates = [];
        List<(string Name, object? Value)> parameters = [];
        if (query.Ticket is { } ticket)
        {
            predicates.Add("ticket_id=$ticket");
            parameters.Add(("$ticket", ticket.Value));
        }
        if (query.Participant is { } participant)
        {
            // The participant filter matches either frozen slot.
            predicates.Add("(implementer_participant_id=$participant OR auditor_participant_id=$participant)");
            parameters.Add(("$participant", participant.Value));
        }
        if (!string.IsNullOrEmpty(query.Summary))
        {
            // The summary filter is a case-insensitive substring match.
            predicates.Add("summary IS NOT NULL AND LOWER(summary) LIKE $summary ESCAPE '\\'");
            parameters.Add(("$summary", "%" + Escape(query.Summary) + "%"));
        }
        var where = predicates.Count == 0 ? "" : " WHERE " + string.Join(" AND ", predicates);
        return Read(where, [.. parameters], "ORDER BY created_at, seq");
    });

    // The LIKE escape character is the backslash; wildcards in the needle stay literal.
    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private IReadOnlyList<ArchiveRecord> Read(string predicate, (string Name, object? Value)[] parameters, string order)
    {
        using var command = database.Command("SELECT archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at,summary,implementer_participant_id,auditor_participant_id FROM archives " + predicate + " " + order, parameters);
        using var reader = command.ExecuteReader();
        List<ArchiveRecord> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)), reader.GetInt32(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), Time(reader.GetString(7)),
            Optional(reader, 8),
            reader.IsDBNull(9) ? null : new ParticipantId(reader.GetString(9)),
            reader.IsDBNull(10) ? null : new ParticipantId(reader.GetString(10))));
        return result.AsReadOnly();
    }
}
