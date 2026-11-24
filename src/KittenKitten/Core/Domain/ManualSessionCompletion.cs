namespace MeOwVERsE.KittenKitten.Core.Domain;

/// <summary>Closes an open manual execution session when the ticket's work is reported.
/// The dispatch layer owns the session records; other layers only announce the completion.</summary>
public interface IManualSessionCompletion
{
    /// <summary>Ends the ticket's open manual session and finishes its intent.
    /// Returns false when the ticket has no open manual session (process sessions are never touched).</summary>
    bool CompleteManualSession(TicketId ticketId, Guid reportId, DateTimeOffset now);
}
