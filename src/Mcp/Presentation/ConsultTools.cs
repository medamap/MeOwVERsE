using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using ModelContextProtocol.Server;
using ModelContextProtocol;

namespace MeOwVERsE.Mcp.Presentation;

public sealed record ConnectionActor(ActorId Id);

/// <summary>Explicit allowlist over the existing Consult port. Never discovers boss or worker services.</summary>
[McpServerToolType]
public sealed class ConsultTools(ConsultService consult, ConnectionActor connection) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };
    // The service scope owns a single SQLite connection; serialize calls from this MCP connection.
    private readonly SemaphoreSlim gate = new(1, 1);

    private async Task<string> Invoke(string actor, Func<Task<object>> operation, CancellationToken cancellationToken)
    {
        try
        {
            if (!string.Equals(actor, connection.Id.Value, StringComparison.Ordinal))
                throw new UnauthorizedAccessException("Actor must match the MCP connection Actor.");
            await gate.WaitAsync(cancellationToken);
            try { return JsonSerializer.Serialize(await operation(), Json); }
            finally { gate.Release(); }
        }
        catch (Exception ex)
        {
            throw new McpException(JsonSerializer.Serialize(ErrorMapper.FromException(ex), Json));
        }
    }

    private static TicketId? Ticket(string? ticket) => ticket is null ? null : new TicketId(ticket);
    private static T Parse<T>(string value) where T : struct, Enum => Enum.GetValues<T>()
        .Where(item => string.Equals(JsonNamingPolicy.SnakeCaseLower.ConvertName(item.ToString()), value, StringComparison.OrdinalIgnoreCase))
        .Cast<T?>().SingleOrDefault() ?? throw new ArgumentException($"Unknown {typeof(T).Name}: {value}");

    [McpServerTool(Name = "pull_context", ReadOnly = false, Destructive = false, OpenWorld = false),
     Description("Read current top-level context, regenerating the derived context files. Requires an active top-level Actor.")]
    public Task<string> PullContext([Description("Registered Actor ID; must match --actor.")] string actor,
        string? ticket = null, CancellationToken cancellationToken = default) =>
        Invoke(actor, async () => await consult.PullContextAsync(connection.Id, Ticket(ticket), cancellationToken), cancellationToken);

    [McpServerTool(Name = "list_proposals", ReadOnly = true, OpenWorld = false), Description("Read instruction proposals for an active top-level Actor.")]
    public Task<string> ListProposals(string actor, string? ticket = null, CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(consult.ListProposals(connection.Id, Ticket(ticket))), cancellationToken);

    [McpServerTool(Name = "propose_instruction", ReadOnly = false, Destructive = false, OpenWorld = false),
     Description("Append a pending instruction draft. Does not approve or issue the instruction. Requires an active top-level Actor.")]
    public Task<string> ProposeInstruction(string actor, string ticket, string draft, CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(consult.ProposeInstruction(connection.Id, new(ticket), draft)), cancellationToken);

    [McpServerTool(Name = "submit_top_verdict", ReadOnly = false, OpenWorld = false),
     Description("Record a final-audit verdict under existing judgment rules. Requires audit_ready for the latest ticket handoff confirmed by this Actor and session. An accept verdict does not perform boss final acceptance. Requires an active top-level Actor.")]
    public Task<string> SubmitTopVerdict(string actor, string ticket,
        [Description("accept, reject, reverse, or fail")] string decision, string reason, string model, string session_ref,
        string? reason_code = null, string? reason_location = null, Guid? reverses_verdict_id = null,
        CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(consult.SubmitTopVerdict(connection.Id, new(ticket), Parse<VerdictDecision>(decision),
            reason, model, session_ref, reason_code, reason_location, reverses_verdict_id)), cancellationToken);

    [McpServerTool(Name = "append_note", ReadOnly = false, Destructive = false, OpenWorld = false),
     Description("Append a memory note attributed to the active top-level Actor.")]
    public Task<string> AppendNote(string actor, string body, [Description("low, normal, high, or critical")] string importance,
        string? ticket = null, CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(consult.AppendNote(connection.Id, body, Parse<MemoryImportance>(importance), Ticket(ticket))), cancellationToken);

    [McpServerTool(Name = "rollup_memory", ReadOnly = false, Destructive = false, OpenWorld = false),
     Description("Create a mechanical extractive memory digest in the project-common scope, or one ticket scope. Critical items and summaries are excluded. Requires an active top-level Actor.")]
    public Task<string> RollupMemory(string actor, string? ticket = null,
        int max_age_days = MemoryService.DefaultMaxAgeDays, int keep_count = MemoryService.DefaultKeepCount,
        CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(new { summary = consult.RollupMemory(connection.Id, Ticket(ticket), max_age_days, keep_count) }), cancellationToken);

    [McpServerTool(Name = "get_memory", ReadOnly = true, OpenWorld = false),
     Description("Read a full memory item by ID, including its superseded_by link. Digest source IDs allow drill-down. Requires an active top-level Actor.")]
    public Task<string> GetMemory(string actor, string item_id, CancellationToken cancellationToken = default) =>
        Invoke(actor, () => Task.FromResult<object>(consult.GetMemory(connection.Id, item_id)), cancellationToken);

    public void Dispose() => gate.Dispose();
}
