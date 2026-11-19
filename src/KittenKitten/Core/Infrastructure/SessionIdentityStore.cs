using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

/// <summary>Read-only external conversation identity queries shared by command boundaries.</summary>
public sealed class SessionIdentityStore(SqliteTicketingDatabase database)
{
    public bool HasExternalSession(TicketId ticketId) => database.Run(() =>
    {
        using var command = database.Command(
            "SELECT EXISTS(SELECT 1 FROM external_sessions WHERE ticket_id=$ticket)",
            ("$ticket", ticketId.Value));
        return (long)command.ExecuteScalar()! != 0;
    });
}
