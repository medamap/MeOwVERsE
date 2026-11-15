using System.Globalization;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

internal sealed partial class ContextFileStorage
{
    private static bool GenerationId(string name) =>
        Guid.TryParseExact(name, "N", out var id) && id.ToString("N") == name;

    private static bool TrashName(string name)
    {
        const string prefix = ".gc-trash-";
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var parts = name[prefix.Length..].Split('-');
        return parts.Length == 2 && GenerationId(parts[0]) &&
            long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && ticks > 0;
    }

    public ContextGcResult Prune(ActorId actor, DateTimeOffset now, int keep, double minAgeHours,
        bool dryRun, Action<ContextGcResult> audit)
    {
        using var lease = Lock();
        var generations = new List<DirectoryInfo>();
        var trash = new List<DirectoryInfo>();
        // Complete validation before touching even leftovers. Never follow links during deletion.
        foreach (var entry in new DirectoryInfo(Generations).EnumerateFileSystemInfos())
        {
            if (entry.Name == ".lock" && entry is FileInfo && entry.LinkTarget is null) continue;
            if (entry is not DirectoryInfo directory || entry.LinkTarget is not null ||
                (!GenerationId(entry.Name) && !TrashName(entry.Name)))
                throw new IOException("Unknown entry in context generation area; nothing deleted: " + entry.FullName);
            foreach (var child in directory.EnumerateFileSystemInfos())
                if (child is not FileInfo || child.LinkTarget is not null)
                    throw new IOException("Unexpected entry inside context generation; nothing deleted: " + child.FullName);
            if (TrashName(entry.Name)) trash.Add(directory); else generations.Add(directory);
        }
        var context = new DirectoryInfo(Target);
        string? current = null;
        if (context.LinkTarget is not null)
        {
            var resolved = context.ResolveLinkTarget(true)?.FullName;
            current = generations.SingleOrDefault(d => d.FullName == resolved)?.Name
                ?? throw new IOException("ContextFiles does not resolve to a known generation; nothing deleted.");
        }
        else if (Path.Exists(Target))
            throw new IOException("ContextFiles must be a generated directory link; nothing deleted.");

        // Birth/creation UTC is the storage creation order. GUID lexical order breaks ties.
        var ordered = generations.OrderByDescending(d => d.CreationTimeUtc)
            .ThenByDescending(d => d.Name, StringComparer.Ordinal).ToArray();
        var newest = ordered.Take(keep).Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        var kept = new List<string>();
        var deleted = new List<string>();
        foreach (var directory in ordered)
        {
            var modified = directory.EnumerateFiles().Select(f => f.LastWriteTimeUtc)
                .Append(directory.LastWriteTimeUtc).Max();
            if (directory.Name == current || newest.Contains(directory.Name) ||
                (minAgeHours > 0 && (now.UtcDateTime - modified).TotalHours < minAgeHours))
                kept.Add(directory.Name);
            else deleted.Add(directory.Name);
        }
        var result = new ContextGcResult(actor, now, dryRun, kept, deleted,
            trash.Select(d => d.Name).Order(StringComparer.Ordinal).ToArray());
        if (dryRun) return result;
        // Recover interrupted deletions first, then rename each full generation before removing it.
        foreach (var directory in trash) directory.Delete(recursive: true);
        foreach (var id in deleted)
        {
            var destination = Path.Combine(Generations, $".gc-trash-{id}-{DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)}");
            Directory.Move(Path.Combine(Generations, id), destination);
            Directory.Delete(destination, recursive: true);
        }
        audit(result);
        return result;
    }
}
