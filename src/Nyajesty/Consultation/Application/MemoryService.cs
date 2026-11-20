using System.Text;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

// Memory port used by the human panel, independently of the top-level Consult capability.
public sealed class MemoryService(IConsultStore store, RegistryService registry, IClock clock)
{
    public IReadOnlyList<MemoryItem> ListMemory() => store.ListMemory().Where(m => m.SupersededBy is null)
        .OrderByDescending(m => m.Importance).ThenByDescending(m => m.CreatedAt)
        .ThenBy(m => m.ItemId, StringComparer.Ordinal).ToArray();
    public const int DefaultMaxAgeDays = 30;
    public const int DefaultKeepCount = 100;
    public const int ExcerptLimit = 200;
    public const string MechanicalHeader = "Mechanical extractive digest (not authored synthesis).";

    // Explicit drill-down retains full bodies and forward supersession links.
    public MemoryItem GetMemory(string itemId) => store.ListMemory().SingleOrDefault(m => m.ItemId == itemId)
        ?? throw new KeyNotFoundException("Memory item does not exist.");

    public MemoryItem? RollupMemory(ActorId actor, TicketId? ticket = null,
        int maxAgeDays = DefaultMaxAgeDays, int keepCount = DefaultKeepCount)
    {
        if (!registry.CanAssign(actor))
            throw new UnauthorizedAccessException("An active registered Actor is required.");
        if (maxAgeDays < 0) throw new ArgumentOutOfRangeException(nameof(maxAgeDays));
        if (keepCount < 0) throw new ArgumentOutOfRangeException(nameof(keepCount));
        var now = clock.UtcNow;
        var cutoff = now.AddDays(-maxAgeDays);
        return store.RollupMemory(actor, ticket, items =>
        {
            var candidates = items.Where(m => m.SupersededBy is null && m.Kind != "summary" &&
                m.Importance != MemoryImportance.Critical)
                .OrderByDescending(m => m.CreatedAt).ThenBy(m => m.ItemId, StringComparer.Ordinal).ToArray();
            var overflow = candidates.Skip(keepCount).Select(m => m.ItemId).ToHashSet(StringComparer.Ordinal);
            var sources = candidates.Where(m => m.CreatedAt < cutoff || overflow.Contains(m.ItemId))
                .OrderByDescending(m => m.Importance).ThenBy(m => m.CreatedAt)
                .ThenBy(m => m.ItemId, StringComparer.Ordinal).ToArray();
            if (sources.Length == 0) return null;
            // JSON strings keep each excerpt/ref on one physical line, including embedded newlines.
            string Quote(string? value) => System.Text.Json.JsonSerializer.Serialize(value);
            string Excerpt(string body)
            {
                var runes = body.EnumerateRunes().Take(ExcerptLimit + 1).ToArray();
                return string.Concat(runes.Take(ExcerptLimit).Select(r => r.ToString())) +
                    (runes.Length > ExcerptLimit ? "…" : "");
            }
            var body = MechanicalHeader + "\n" + string.Join("\n", sources.Select(m =>
                $"- importance={m.Importance.ToString().ToLowerInvariant()}; kind={m.Kind}; created_at={m.CreatedAt.ToUniversalTime():O}; " +
                $"id={Quote(m.ItemId)}; source_ref={Quote(m.SourceRef)}; excerpt={Quote(Excerpt(m.Body))}"));
            var summary = new MemoryItem(Guid.NewGuid().ToString("D"), sources.Max(m => m.Importance),
                "summary", body, "memory-rollup:" + (ticket?.Value ?? "project"), now);
            return new MemoryRollupPlan(summary, sources.Select(m => m.ItemId).ToArray());
        });
    }

    public MemoryItem AppendMemory(ActorId actor, string body, MemoryImportance importance)
    {
        if (!registry.CanAssign(actor))
            throw new UnauthorizedAccessException("An active registered Actor is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (!Enum.IsDefined(importance)) throw new ArgumentOutOfRangeException(nameof(importance));
        var item = new MemoryItem(Guid.NewGuid().ToString("D"), importance, "note", body, $"actor:{actor.Value}", clock.UtcNow);
        store.AppendMemory(item, actor, null); return item;
    }
}
