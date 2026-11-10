using System.Collections.Concurrent;
using System.Globalization;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class InMemoryTicketRepository : ITicketRepository
{
    private readonly ConcurrentDictionary<TicketId, Ticket> tickets = new();
    public void Save(Ticket ticket) => tickets[ticket.Id] = ticket.Snapshot();
    public Ticket? Get(TicketId id) => tickets.TryGetValue(id, out var ticket) ? ticket.Snapshot() : null;
    public IReadOnlyList<Ticket> GetAll() => Array.AsReadOnly(tickets.Values.Select(t => t.Snapshot()).ToArray());
}

public sealed class InMemoryTicketEventStore : ITicketEventStore
{
    private readonly object gate = new();
    private readonly List<TicketEvent> events = [];
    public void Append(TicketEvent ticketEvent) { lock (gate) events.Add(ticketEvent); }
    public IReadOnlyList<TicketEvent> GetAll() { lock (gate) return Array.AsReadOnly(events.ToArray()); }
}

public sealed class InMemoryForceOperationStore : IForceOperationStore
{
    private readonly object gate = new();
    private readonly List<ForceOperation> operations = [];
    public void Append(ForceOperation operation) { lock (gate) operations.Add(operation); }
    public IReadOnlyList<ForceOperation> GetAll() { lock (gate) return Array.AsReadOnly(operations.ToArray()); }
}

public sealed class InMemoryTicketNumberIssuer : ITicketNumberIssuer
{
    private readonly object gate = new();
    private readonly Dictionary<string, long> counters = new(StringComparer.Ordinal);
    public TicketId Next(string prefix)
    {
        TicketId.ValidatePrefix(prefix);
        lock (gate)
        {
            var next = checked(counters.GetValueOrDefault(prefix) + 1);
            var id = new TicketId(prefix + next.ToString("D4", CultureInfo.InvariantCulture));
            counters[prefix] = next;
            return id;
        }
    }
}
