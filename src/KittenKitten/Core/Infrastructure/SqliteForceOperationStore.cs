using MeOwVERsE.KittenKitten.Core.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteForceOperationStore(SqliteTicketingDatabase database) : IForceOperationStore
{
    public void Append(ForceOperation operation) => database.Run(() =>
    {
        database.Execute("""
            INSERT INTO force_operations(operation_id,ticket_id,from_status,to_status,authorization_id,executed_by,approved_by,reason,executed_at)
            VALUES($id,$ticket,$from,$to,$auth,$actor,$approver,$reason,$time)
            """, ("$id", operation.OperationId.ToString("D")), ("$ticket", operation.TicketId.Value),
            ("$from", Name(operation.FromStatus)), ("$to", Name(operation.ToStatus)), ("$auth", operation.AuthorizationRef),
            ("$actor", operation.ExecutedBy.Value), ("$approver", operation.ApprovedBy.Value),
            ("$reason", operation.Reason), ("$time", Utc(operation.ExecutedAt)));
        return true;
    });

    public IReadOnlyList<ForceOperation> GetAll() => database.Run(() =>
    {
        using var command = database.Command("SELECT operation_id,ticket_id,from_status,to_status,authorization_id,executed_by,approved_by,reason,executed_at FROM force_operations ORDER BY rowid");
        using var reader = command.ExecuteReader();
        var result = new List<ForceOperation>();
        while (reader.Read())
            result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)), EnumValue<TicketStatus>(reader.GetString(2)),
                EnumValue<TicketStatus>(reader.GetString(3)), reader.GetString(4), new(reader.GetString(5)), new(reader.GetString(6)),
                reader.GetString(7), Time(reader.GetString(8))));
        return (IReadOnlyList<ForceOperation>)result.AsReadOnly();
    });
}
