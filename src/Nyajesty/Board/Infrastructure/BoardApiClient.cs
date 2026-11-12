using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Board.Domain;
using MeOwVERsE.Nyajesty.Common.Application;

namespace MeOwVERsE.Nyajesty.Board.Infrastructure;

public sealed record BoardPaths(string Workspace, string MewMew);

/// <summary>In-process service API adapter, matching the CLI read operations. Never queries SQL.</summary>
public sealed class BoardApiClient(ITicketRepository tickets, ITicketEventStore events,
    IReportRepository reports, IVerdictLedger verdicts, ISessionRepository sessions, IArchiveRepository archives,
    IForceAuthorizationStore authorizations, RegistryService registry, TicketCommandService commands,
    BossAcceptanceService acceptance, BoardPaths paths, IManualOperationStore manualOperations, MeOwVERsE.KittenKitten.Doctor.Application.DoctorService doctor, DelegationService? delegations = null) : IBoardApi
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() } };
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    private BoardCard Card(Ticket ticket, IReadOnlyList<Ticket> all) => new(ticket.Id.Value, ticket.Title,
        ticket.Status.ToWireName(), ticket.Assignee?.Value, ticket.Kind.ToString().ToLowerInvariant(),
        verdicts.GetRejectCount(ticket.Id),
        ticket.Relations.Where(r => r.Kind == RelationKind.Blocks && all.FirstOrDefault(t => t.Id == r.To)?.Status != TicketStatus.Accepted)
            .Select(r => r.To.Value).ToArray());

    public BoardSnapshot List()
    {
        var all = tickets.GetAll();
        var pending = manualOperations.ListUnacknowledged();
        var stalled = doctor.ListStalled().Select(t => t.TicketId).ToHashSet(StringComparer.Ordinal);
        return new(all.Select(t => Card(t, all) with { Stalled = stalled.Contains(t.Id.Value) }).ToArray(), events.GetAll().Where(e => pending.Contains(e.EventId))
            .Select(e => new ManualOperation(e.EventId.ToString(), e.TicketId.Value, e.ActorId.Value, e.EventKind.ToString())).ToArray(),
            delegations?.ListActive().Select(g => $"包括委任中: {g.Id}; project={g.Scope.Project}; milestone={g.Scope.Milestone ?? "all"}; operations={string.Join(",", g.Scope.Operations)}; expires={g.ExpiresAt?.ToString("O") ?? "milestone completion"}; 金銭支出は対象外").ToArray());
    }

    public TicketDetail Get(string id)
    {
        var key = new TicketId(id);
        var ticket = tickets.Get(key) ?? throw new ArgumentException("Ticket not found.");
        var card = Card(ticket, tickets.GetAll());
        var history = verdicts.GetByTicket(key);
        var sections = new List<DetailSection>
        {
            new("概要・関係・ベースライン", Serialize(ticket)),
            new("指示書", Read(ticket.InstructionRef, paths.MewMew)),
            new("経緯タイムライン（IsManual = 手動）", Serialize(events.GetAll().Where(e => e.TicketId == key).OrderBy(e => e.OccurredAt))),
            new("判定履歴・覆しの連鎖（ReversesVerdictId）", Serialize(history)),
            new("セッション履歴", Serialize(sessions.GetByTicket(key)))
        };
        foreach (var report in reports.GetByTicket(key))
        {
            var results = reports.GetResults(report.ReportId);
            sections.Add(new($"レポート {report.Seq}: {report.BodyRef}", Read(report.BodyRef, paths.MewMew)));
            sections.Add(new("claims と検証の対照", Serialize(report.Claims.Select((claim, index) => new {
                Index = index, Claim = JsonSerializer.Serialize<Claim>(claim, Json),
                Result = results.FirstOrDefault(r => r.ClaimIndex == index),
                Comparison = results.FirstOrDefault(r => r.ClaimIndex == index) is { } result
                    ? result.Matches ? "一致" : "不一致" : "未検証" }))));
        }
        var archived = archives.GetByTicket(key);
        sections.Add(new("アーカイブ一覧（ZipPath = zip の取得先）", Serialize(archived)));
        foreach (var archive in archived)
        {
            string manifest;
            try
            {
                using var zip = ZipFile.OpenRead(Path.GetFullPath(archive.ZipPath, paths.MewMew));
                var entry = zip.GetEntry(archive.ManifestRef.Split("!/").Last());
                using var reader = entry is null ? null : new StreamReader(entry.Open());
                manifest = reader?.ReadToEnd() ?? "manifest missing";
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { manifest = ex.Message; }
            sections.Add(new($"manifest {archive.ArchiveId}", manifest));
        }
        var options = Enum.GetValues<TicketStatus>().Select(target =>
        {
            var permission = TicketTransitions.GetPermission(ticket.Status, target);
            var enabled = permission == TransitionPermission.Allowed ||
                permission == TransitionPermission.ResumeRequired ||
                (permission == TransitionPermission.PreviousStatusRequired && target == ticket.PreviousStatus);
            string? reason = null;
            if (permission == TransitionPermission.ResumeRequired) reason = "session reference required";
            if (target == TicketStatus.Ready && ticket.Status == TicketStatus.New && card.WaitingFor.Length > 0)
            { enabled = false; reason = "blocking predecessors must be accepted"; }
            if (target == TicketStatus.Accepted) { enabled = false; reason = "use final acceptance"; }
            return new OperationOption(target.ToWireName(), enabled, reason);
        }).ToArray();
        var boss = registry.ListActors().Any(a => registry.IsBoss(a.ActorId));
        return new(card, sections.ToArray(), options.Select(o => o with { Enabled = o.Enabled && boss }).ToArray(),
            authorizations.ListAvailable().Select(a => new AuthorizationOption(a.AuthorizationId, a.GrantedBy.Value, a.Reason))
                .Concat((delegations?.ListActive() ?? []).Where(g => g.Scope.Project == DelegationService.Project(paths.Workspace) &&
                    (g.Scope.Milestone is null || g.Scope.Milestone == ticket.Milestone) && g.Scope.Operations.Contains(DelegatedOperation.Force))
                    .Select(g => new AuthorizationOption(g.Id, g.GrantedBy.Value, "包括委任: " + g.Reason))).ToArray(),
            boss && ticket.Status == TicketStatus.InReview && history.LastOrDefault() is { Stage: VerdictStage.FinalAudit, Decision: VerdictDecision.Accept },
            boss && TicketTransitions.IsAllowed(ticket.Status, TicketStatus.Cancelled));
    }

    public void Execute(string id, BossOperation operation)
    {
        var boss = registry.ListActors().SingleOrDefault(a => registry.IsBoss(a.ActorId))
            ?? throw new UnauthorizedAccessException("An active human boss is required.");
        var key = new TicketId(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation.Reason);
        TicketStatus Target() => Enum.GetValues<TicketStatus>().FirstOrDefault(t => t.ToWireName() == operation.Target,
            (TicketStatus)(-1));
        switch (operation.Action)
        {
            case "transition": commands.Transition(key, Target(), boss.ActorId, operation.Reason, operation.Session); break;
            case "force": commands.Force(key, Target(), boss.ActorId, operation.Authorization ?? "", operation.Reason, paths.Workspace); break;
            case "accept": acceptance.Accept(key, boss.ActorId, operation.Reason, operation.Session ?? Guid.NewGuid().ToString()); break;
            case "cancel": commands.Cancel(key, boss.ActorId, operation.Reason); break;
            default: throw new ArgumentException("Unknown boss operation.");
        }
    }

    private static string Read(string? reference, string root)
    {
        if (string.IsNullOrWhiteSpace(reference)) return "(none)";
        try { return File.ReadAllText(Path.GetFullPath(reference, root)); }
        catch (IOException ex) { return reference + ": " + ex.Message; }
    }
}
