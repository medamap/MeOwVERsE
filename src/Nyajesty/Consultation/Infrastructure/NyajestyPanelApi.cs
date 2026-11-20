using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Doctor.Application;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Infrastructure;

public sealed record PanelPaths(string MewMew);

public sealed class NyajestyPanelApi(ContextService context, IConsultStore store, HandoffService handoff,
    DoctorService doctor, RegistryService registry, ITicketEventStore events, MemoryService memory, InstructionProposalService proposals, PanelPaths paths,
    Style3HostService style3) : INyajestyPanelApi
{
    private static string Json(object value) => JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
    public PanelSnapshot Read(string panel)
    {
        var sections = new List<PanelSection>();
        PanelManual[] manual = [];
        switch (panel)
        {
            case "consultation":
                sections.AddRange(context.GetContext().OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new PanelSection(f.Key, f.Value)));
                sections.Add(new("MemoryItem（重要度順）", string.Join("\n", memory.ListMemory()
                    .Select(m => $"{m.Importance} / {m.Kind} / {m.CreatedAt:O} / {m.ItemId} / {m.SourceRef}\n{m.Body}"))));
                sections.Add(new("相談の記録（スタイル3・閲覧）", Json(store.ListProposals())));
                sections.Add(new("判定・指示・申し送りのイベント", Json(events.GetAll().Where(e => e.EventKind is
                    TicketEventKind.VerdictRegistered or TicketEventKind.InstructionProposed or TicketEventKind.InstructionRegistered or TicketEventKind.MemoryAppended))));
                break;
            case "handoff":
                sections.Add(new("理解度チェック", "目的・原則・再開点を要約し、新セッションの Actor と session を指定して記録する。記録の正本は HandoffConfirmed events。手動操作の確認解除は Doctor で別に行う。"));
                sections.Add(new("交代と理解度確認の記録", Json(events.GetAll().Where(e => e.EventKind is TicketEventKind.HandoffGenerated or TicketEventKind.HandoffConfirmed))));
                break;
            case "doctor":
                sections.Add(new("診断結果（読み取り専用）", Json(doctor.Diagnose())));
                sections.Add(new("滞留チケット（既定24時間・実行中セッション不在）", Json(doctor.ListStalled())));
                manual = doctor.ListUnacknowledgedManualOps().Select(e => new PanelManual(e.EventId.ToString(), e.TicketId.Value, e.ActorId.Value, e.EventKind.ToString())).ToArray();
                break;
            default: throw new ArgumentException("Unknown panel.");
        }
        return new(sections.ToArray(), registry.ListActors().Where(a => registry.CanAssign(a.ActorId))
            .Select(a => new PanelActor(a.ActorId.Value, a.DisplayName ?? a.ActorId.Value)).ToArray(), manual);
    }
    public async Task<string?> ExecuteAsync(string panel, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken = default)
    {
        string Get(string key) => fields.TryGetValue(key, out var value) ? value : "";
        var action = Get("action");
        if (panel == "consultation" && action == "run_style3")
        {
            try { return Json(await style3.RunAsync(new ActorId(Get("actor")), new TicketId(Get("ticket")), cancellationToken)); }
            catch (Exception ex)
            {
                var error = ErrorMapper.FromException(ex);
                throw new PanelOperationException(error.Message, JsonSerializer.Serialize(error));
            }
        }
        if (panel == "consultation" && action == "regenerate")
        { await context.RegenerateAsync(cancellationToken); return null; }
        var actor = new ActorId(Get("actor"));
        if (!registry.CanAssign(actor)) throw new UnauthorizedAccessException("An active registered Actor is required.");
        switch (panel, action)
        {
            case ("consultation", "append_note"):
                var body = Get("body"); ArgumentException.ThrowIfNullOrWhiteSpace(body);
                if (!Enum.TryParse<MemoryImportance>(Get("importance"), true, out var importance) || !Enum.IsDefined(importance))
                    throw new ArgumentException("Invalid importance.");
                memory.AppendMemory(actor, body, importance);
                await context.RegenerateAsync(cancellationToken);
                return null;
            case ("consultation", "prompt"):
                return (await proposals.GeneratePromptAsync(actor, Guid.Parse(Get("proposal")), cancellationToken)).Text;
            case ("doctor", "acknowledge"):
                doctor.AcknowledgeManualOp(Guid.Parse(Get("event")), actor);
                await context.RegenerateAsync(cancellationToken);
                return null;
            case ("handoff", "generate"):
                var directory = Path.Combine(paths.MewMew, "Handoffs", Guid.NewGuid().ToString("N"));
                var generated = await handoff.GenerateAsync(new TicketId(Get("ticket")), actor, directory, cancellationToken);
                return $"フォルダ: {generated.Directory}\n{Json(generated.Manifest)}\n" +
                    string.Join("\n", generated.Manifest.FileHashes.Keys.OrderBy(n => n, StringComparer.Ordinal)
                        .Select(n => $"## {n}\n{File.ReadAllText(Path.Combine(directory, n))}"));
            case ("handoff", "confirm"):
                var path = Path.GetFullPath(Get("directory"));
                var root = Path.Combine(Path.GetFullPath(paths.MewMew), "Handoffs") + Path.DirectorySeparatorChar;
                if (!path.StartsWith(root, StringComparison.Ordinal)) throw new ArgumentException("Choose a generated handoff folder.");
                var summary = $"目的: {Get("purpose")}\n原則: {Get("principles")}\n再開点: {Get("resume")}";
                foreach (var key in new[] { "purpose", "principles", "resume" }) ArgumentException.ThrowIfNullOrWhiteSpace(Get(key));
                var confirmation = handoff.Confirm(path, actor, Get("session"), summary);
                return Json(confirmation);
            default: throw new ArgumentException("Unknown panel operation.");
        }
    }
}
