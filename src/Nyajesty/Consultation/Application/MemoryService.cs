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
    public MemoryItem AppendMemory(ActorId actor, string body, MemoryImportance importance)
    {
        if (registry.GetActor(actor)?.State != ActorState.Active)
            throw new UnauthorizedAccessException("An active registered Actor is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (!Enum.IsDefined(importance)) throw new ArgumentOutOfRangeException(nameof(importance));
        var item = new MemoryItem(Guid.NewGuid().ToString("D"), importance, "note", body, $"actor:{actor.Value}", clock.UtcNow);
        store.AppendMemory(item, actor, null); return item;
    }
}
