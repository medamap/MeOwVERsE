using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

/// <summary>Context.generate_handoff and append-only, session-specific comprehension evidence.</summary>
public sealed class HandoffService(ContextService context, IHandoffSource source, ITicketEventStore events, IClock clock)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true };
    private static readonly string[] ContextNames = ["00_purpose.md", "10_status.md", "20_decisions.md", "30_open_items.md", "40_next.md", "50_memory.md"];
    private static readonly string[] PackageNames = [.. ContextNames.Select(n => "ContextFiles/" + n), "instruction.md", "archive-reference.txt", "handoff.md"];
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string HashFile(string path) => Hash(File.ReadAllBytes(path));

    public async Task<GeneratedHandoff> GenerateAsync(TicketId ticket, ActorId actor, string directory,
        CancellationToken cancellationToken = default)
    {
        directory = Path.GetFullPath(directory);
        if (Path.Exists(directory)) throw new IOException("Handoff output already exists.");
        var generated = await context.RegenerateAsync(cancellationToken);
        var inputs = source.Read(ticket);
        if (inputs.LastEventSequence != generated.Stamp.LastEventSequence || inputs.LastEventId != generated.Stamp.LastEventId)
            throw new InvalidOperationException("Project changed while generating handoff; retry.");
        foreach (var name in ContextNames)
            if (!generated.Files.TryGetValue(name, out var body) || string.IsNullOrWhiteSpace(body) || !body.Contains("# ", StringComparison.Ordinal))
                throw new InvalidDataException($"Missing required ContextFiles element: {name}");
        var expectedHeader = $"<!-- generated_at: {generated.Stamp.GeneratedAt:O}; last_event_id: {generated.Stamp.LastEventId ?? "none"}; last_event_sequence: {generated.Stamp.LastEventSequence} -->";
        if (generated.Files.Values.Any(body => !body.StartsWith(expectedHeader, StringComparison.Ordinal)))
            throw new InvalidDataException("ContextFiles stamps do not match.");
        var openItems = generated.Files["30_open_items.md"];
        if (!openItems.Contains($"未確認の手動操作の有無: {(inputs.UnconfirmedManualEventIds.Length > 0 ? "あり" : "なし")}", StringComparison.Ordinal) ||
            inputs.UnconfirmedManualEventIds.Any(id => !openItems.Contains($"event={id};", StringComparison.Ordinal)))
            throw new InvalidDataException("Missing manual operation evidence.");
        if (!File.Exists(inputs.ArchivePath)) throw new InvalidDataException("Referenced MewMew archive is missing.");
        var instruction = File.ReadAllText(inputs.InstructionPath);
        if (string.IsNullOrWhiteSpace(instruction)) throw new InvalidDataException("Target instruction is empty.");
        var parent = Path.GetDirectoryName(directory)!;
        System.IO.Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, ".handoff-stage-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Path.Combine(staging, "ContextFiles"));
        var published = false;
        try
        {
            foreach (var name in ContextNames) File.WriteAllText(Path.Combine(staging, "ContextFiles", name), generated.Files[name]);
            File.WriteAllText(Path.Combine(staging, "instruction.md"), instruction);
            File.WriteAllText(Path.Combine(staging, "archive-reference.txt"), inputs.ArchivePath + "\n");
            File.WriteAllText(Path.Combine(staging, "handoff.md"), expectedHeader + "\n# Handoff\n\n" +
                $"対象チケット: {ticket.Value}\n\nContextFiles/ の全6ファイルと instruction.md を読み、状況を要約して理解度確認を記録する。\n" +
                "判定履歴・未完チケット・次チケットの節に項目がなければ、その時点の該当項目は0件。\n" +
                $"直近 MewMew アーカイブ: {inputs.ArchivePath}\n" +
                $"未確認の手動操作の有無: {(inputs.UnconfirmedManualEventIds.Length > 0 ? "あり" : "なし")}\n" +
                "理解度確認はこのパッケージ内の手動操作を読んだ記録であり、DB 上の未確認フラグは解除しない。\n");
            var hashes = PackageNames.ToDictionary(n => n, n => HashFile(Path.Combine(staging, n)));
            var manifest = new HandoffManifest(Guid.NewGuid(), ticket.Value, generated.Stamp, inputs.ArchivePath, inputs.UnconfirmedManualEventIds, hashes);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest, Json));
            File.WriteAllBytes(Path.Combine(staging, "manifest.json"), bytes);
            cancellationToken.ThrowIfCancellationRequested();
            System.IO.Directory.Move(staging, directory);
            published = true;
            events.Append(new(Guid.NewGuid(), clock.UtcNow, actor, ticket, TicketEventKind.HandoffGenerated,
                Handoff: Evidence(manifest, Hash(bytes))));
            return new(directory, manifest);
        }
        catch
        {
            if (published) System.IO.Directory.Delete(directory, true);
            throw;
        }
        finally { if (System.IO.Directory.Exists(staging)) System.IO.Directory.Delete(staging, true); }
    }

    private static HandoffEvidence Evidence(HandoffManifest manifest, string hash) => new(manifest.HandoffId,
        manifest.Stamp.GeneratedAt, manifest.Stamp.LastEventId, manifest.Stamp.LastEventSequence, hash, manifest.UnconfirmedManualEventIds);

    private (HandoffManifest Manifest, HandoffEvidence Evidence) Read(string directory)
    {
        var bytes = File.ReadAllBytes(Path.Combine(directory, "manifest.json"));
        HandoffManifest manifest;
        try { manifest = JsonSerializer.Deserialize<HandoffManifest>(bytes, Json) ?? throw new InvalidDataException("Missing handoff manifest."); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid handoff manifest.", ex); }
        var generated = events.GetAll().SingleOrDefault(e => e.EventKind == TicketEventKind.HandoffGenerated &&
            e.TicketId.Value == manifest.TicketId && e.Handoff?.HandoffId == manifest.HandoffId);
        if (generated?.Handoff is not { } evidence || evidence.ManifestHash != Hash(bytes))
            throw new InvalidDataException("Handoff does not match its generation event.");
        if (manifest.FileHashes.Count != PackageNames.Length || PackageNames.Any(n =>
                !manifest.FileHashes.TryGetValue(n, out var hash) || HashFile(Path.Combine(directory, n)) != hash))
            throw new InvalidDataException("Handoff required files are missing or changed.");
        return (manifest, evidence);
    }

    public TicketEvent Confirm(string directory, ActorId actor, string session, string summary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);
        var (manifest, evidence) = Read(directory);
        var confirmation = new TicketEvent(Guid.NewGuid(), clock.UtcNow, actor, new(manifest.TicketId),
            TicketEventKind.HandoffConfirmed, Reason: summary, SessionRef: session, Handoff: evidence);
        events.Append(confirmation);
        return confirmation;
    }

    // Query before starting an audit. Actor + new session + exact package must all match.
    // Existing verdict events without preceding comprehension evidence are also exposed.
    public HandoffStatus GetStatus(string directory, ActorId actor, string session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session);
        var (manifest, evidence) = Read(directory);
        return GetStatus(new(manifest.TicketId), evidence, actor, session);
    }

    // Submission has no directory argument: use the latest persisted generation for this ticket.
    // Confirmation already validated the exact package against its generation event.
    public HandoffStatus GetStatus(TicketId ticket, ActorId actor, string session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session);
        var generated = events.GetAll().LastOrDefault(e => e.TicketId == ticket &&
            e.EventKind == TicketEventKind.HandoffGenerated && e.Handoff is not null);
        return generated?.Handoff is { } evidence ? GetStatus(ticket, evidence, actor, session)
            : new(false, false, null, [], [], []) { HasHandoff = false };
    }

    public void RequireAuditReady(TicketId ticket, ActorId actor, string session)
    {
        var status = GetStatus(ticket, actor, session);
        if (!status.AuditReady)
            throw new HandoffNotReadyException($"Handoff {status.State}: " + (status.State switch
            {
                "no_handoff" => "generate a handoff, read it and confirm it for this Actor and session before submitting a top verdict.",
                "not_confirmed" => "read and confirm the latest handoff for this Actor and session before submitting a top verdict.",
                _ => "material events or manual operations arrived after the handoff snapshot; generate a new handoff, read it and confirm it before submitting a top verdict."
            }));
    }

    private HandoffStatus GetStatus(TicketId ticket, HandoffEvidence evidence, ActorId actor, string session)
    {
        var all = events.GetAll();
        bool Matches(TicketEvent e) => e.EventKind == TicketEventKind.HandoffConfirmed && e.ActorId == actor &&
            e.SessionRef == session && e.TicketId == ticket && e.Handoff?.HandoffId == evidence.HandoffId &&
            e.Handoff.ManifestHash == evidence.ManifestHash;
        var confirmation = all.LastOrDefault(Matches);
        var missing = all.Select((e, index) => (e, index)).Where(x =>
            x.e.EventKind == TicketEventKind.VerdictRegistered && x.e.ActorId == actor && x.e.SessionRef == session &&
            x.e.TicketId == ticket && !all.Take(x.index).Any(Matches)).Select(x => x.e.EventId).ToArray();
        // Compare actual SQLite row sequences, never UUID maxima, timestamps or list offsets.
        // Include events committed while the package was being written, before HandoffGenerated.
        var after = source.EventsAfter(evidence.LastEventSequence);
        var newManual = all.Where(e => e.IsManual && after.Contains(e.EventId))
            .Select(e => e.EventId.ToString("D")).ToArray();
        // Handoff bookkeeping and archive publication alone do not change the ticket's audit basis.
        // Every other event on the ticket is material, including reports, instructions and verdicts.
        var material = all.Where(e => e.TicketId == ticket && after.Contains(e.EventId) &&
            e.EventKind is not (TicketEventKind.HandoffGenerated or TicketEventKind.HandoffConfirmed or TicketEventKind.ArchiveBuilt))
            .Select(e => e.EventId).ToArray();
        return new(confirmation is not null, confirmation is not null && newManual.Length == 0 && material.Length == 0,
            confirmation?.EventId, evidence.UnconfirmedManualEventIds, newManual, missing)
            { MaterialEventsSinceHandoff = material };
    }
}
