using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

public sealed class ProgressService(IGuidanceStore actors, ITicketRepository tickets,
    ITicketEventStore events, ITicketingTransaction transactions, IClock clock, IProgressWindStore wind)
{
    public static string ValidateWind(string value) => value is "calm" or "breeze" or "gout" ? value
        : throw new ArgumentException("Progress wind must be calm, breeze or gout.");

    public string Wind => ValidateWind(wind.Get());

    public string SetWind(string value, ActorId actor)
    {
        ValidateWind(value);
        using var tx = transactions.Begin();
        actors.RequireActor(actor);
        wind.Set(value);
        tx.Commit();
        return value;
    }

    public TicketEvent Report(TicketId id, ActorId actor, int percent, string note)
    {
        if (percent is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(percent), "Percent must be between 0 and 100.");
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        if (note.Length > 500) throw new ArgumentException("Progress note must be 1–500 characters.", nameof(note));
        using var tx = transactions.Begin();
        actors.RequireActor(actor);
        var ticket = tickets.Get(id) ?? throw new ArgumentException("Ticket not found.");
        if (ticket.Status != TicketStatus.InProgress)
            throw new InvalidOperationException($"Progress requires an InProgress ticket; current status is {ticket.Status}.");
        var entry = new TicketEvent(Guid.NewGuid(), clock.UtcNow, actor, id, TicketEventKind.ProgressReported,
            Progress: new(percent, note));
        events.Append(entry);
        tx.Commit();
        return entry;
    }
}
