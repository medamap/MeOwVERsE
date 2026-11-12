namespace MeOwVERsE.Nyajesty.Consultation.Domain;

public sealed record ContextStamp(DateTimeOffset GeneratedAt, string? LastEventId, long LastEventSequence);
public sealed record ContextSnapshot(string? LastEventId, long LastEventSequence,
    IReadOnlyList<string> Status, IReadOnlyList<string> Decisions, IReadOnlyList<string> OpenItems,
    IReadOnlyList<string> Next, IReadOnlyList<MemoryItem> Memory, bool HasUnacknowledgedManualOperations,
    bool MemoryStorageAvailable);
public enum MemoryImportance { Low, Normal, High, Critical }
public sealed record MemoryItem(string ItemId, MemoryImportance Importance, string Kind, string Body,
    string? SourceRef, DateTimeOffset CreatedAt, string? SupersededBy = null);
public interface IContextSource { ContextSnapshot Read(); }
public interface IContextStorage
{
    // Hold this lease from snapshot capture through publication, also across CLI processes.
    IDisposable BeginGeneration();
    // Call while holding the generation lease. Failure preserves the previous generation.
    void Publish(IReadOnlyDictionary<string, string> files);
    IReadOnlyDictionary<string, string> Read();
}
public sealed record GeneratedContext(ContextStamp Stamp, bool HasUnacknowledgedManualOperations,
    IReadOnlyDictionary<string, string> Files);
