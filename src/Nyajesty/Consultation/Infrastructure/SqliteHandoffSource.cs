using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using MeOwVERsE.KittenKitten.Core.Infrastructure;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

internal sealed class SqliteHandoffSource(string connectionString, string mewMew) : IHandoffSource
{
    public IReadOnlySet<Guid> EventsAfter(long sequence)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT event_id FROM events WHERE rowid > $sequence";
        command.Parameters.AddWithValue("$sequence", sequence);
        using var reader = command.ExecuteReader();
        var result = new HashSet<Guid>();
        while (reader.Read()) result.Add(Guid.Parse(reader.GetString(0)));
        return result;
    }

    public HandoffInputs Read(TicketId ticket)
    {
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT instruction_ref FROM tickets WHERE ticket_id=$ticket";
        command.Parameters.AddWithValue("$ticket", ticket.Value);
        var instruction = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(instruction)) throw new InvalidDataException("Handoff requires the target ticket instruction.");
        command.CommandText = "SELECT zip_path FROM archives ORDER BY created_at DESC,rowid DESC LIMIT 1";
        var archive = command.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(archive)) throw new InvalidDataException("Handoff requires a recent MewMew archive reference.");
        command.CommandText = "SELECT MAX(event_id),COALESCE(MAX(rowid),0) FROM events";
        string? id;
        long sequence;
        using (var reader = command.ExecuteReader())
        {
            reader.Read(); id = reader.IsDBNull(0) ? null : reader.GetString(0); sequence = reader.GetInt64(1);
        }
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='manual_operation_notes'";
        var hasNotes = (long)command.ExecuteScalar()! > 0;
        command.CommandText = "SELECT e.event_id FROM events e WHERE " + ManualOperationQuery.Predicate(hasNotes) + " ORDER BY e.rowid";
        var manual = new List<string>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) manual.Add(reader.GetString(0));
        transaction.Commit();
        return new(Path.GetFullPath(instruction, mewMew), Path.GetFullPath(archive, mewMew), id, sequence, manual.ToArray());
    }
}
