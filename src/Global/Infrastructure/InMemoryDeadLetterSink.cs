using MeOwVERsE.Global.Application;

namespace MeOwVERsE.Global.Infrastructure;

public sealed class InMemoryDeadLetterSink : IDeadLetterSink
{
    private readonly object gate = new();
    private readonly List<DeadLetter> items = [];
    public void Write(DeadLetter deadLetter) { lock (gate) items.Add(deadLetter); }
    public IReadOnlyList<DeadLetter> ReadAll() { lock (gate) return Array.AsReadOnly(items.ToArray()); }
}
