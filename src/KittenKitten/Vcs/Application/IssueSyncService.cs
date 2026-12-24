using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Vcs.Domain;

namespace MeOwVERsE.KittenKitten.Vcs.Application;

/// <summary>The result of one ticket's sync (ISSUE-BRIDGE-3).</summary>
/// <param name="TicketId">The ticket the sync was about.</param>
/// <param name="Ok">Whether the host's state could be read.</param>
/// <param name="BridgeState">The bridge state, when the state could be read.</param>
/// <param name="Reason">The reason of the failure, when the state could not be read.</param>
/// <param name="SnapshotPath">The path of the snapshot that was written.</param>
/// <param name="LogPath">The path of the log that was appended.</param>
public sealed record IssueSyncOutcome(TicketId TicketId, bool Ok, IssueBridgeState? BridgeState,
    string? Reason = null, string? SnapshotPath = null, string? LogPath = null);

/// <summary>Reads the state of the bridge for a ticket and reflects it into the staging area
/// (ISSUE-BRIDGE-3).
///
/// The kk ticket stays the source of truth: the sync never changes the ticket's state, never
/// registers a verdict and never accepts anything. It writes two files into the ticket's staging
/// area — the latest snapshot and one appended log line — and nothing else.</summary>
public sealed class IssueSyncService(ITicketRepository tickets, IExternalRefStore references,
    IIssueStateReader reader, IClock clock)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new TicketIdConverter(), new BridgeStateConverter(),
                       new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    /// <summary>The log is one line per sync: it is never indented and never spans lines.</summary>
    private static readonly JsonSerializerOptions LogJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
        Converters = { new TicketIdConverter(), new BridgeStateConverter(),
                       new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    /// <summary>Writes a ticket ID as the plain string it names, not as an object.</summary>
    private sealed class TicketIdConverter : JsonConverter<TicketId>
    {
        public override TicketId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString() ?? throw new InvalidDataException("Missing ticket ID."));
        public override void Write(Utf8JsonWriter writer, TicketId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    /// <summary>Writes a bridge state as its own token, the one of the design's table
    /// (<c>in-review</c>, not <c>in_review</c>).</summary>
    private sealed class BridgeStateConverter : JsonConverter<IssueBridgeState>
    {
        public override IssueBridgeState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            IssueBridgeStateTokens.Parse(reader.GetString() ?? throw new InvalidDataException("Missing bridge state."));
        public override void Write(Utf8JsonWriter writer, IssueBridgeState value, JsonSerializerOptions options) =>
            writer.WriteStringValue(IssueBridgeStateTokens.Token(value));
    }

    /// <summary>The name of the latest snapshot inside the ticket's staging area.</summary>
    public const string SnapshotFileName = "issue-sync.json";

    /// <summary>The name of the appended log inside the ticket's staging area.</summary>
    public const string LogFileName = "issue-sync-log.jsonl";

    /// <summary>The staging root: <c>MewMew/Staging</c> under the project local path.</summary>
    public string StagingRoot { get; set; } = "";

    /// <summary>The directory the host CLI runs in.</summary>
    public string WorkingDirectory { get; set; } = "";

    /// <summary>Syncs one ticket and writes the two staging files.</summary>
    public async Task<IssueSyncOutcome> SyncAsync(TicketId id, CancellationToken cancellationToken = default)
    {
        if (tickets.Get(id) is null) throw new ArgumentException("Ticket not found.", nameof(id));
        var bridge = references.GetByTicket(id).FirstOrDefault(reference => reference.Role == ExternalRefRole.BridgeIssue);
        var now = clock.UtcNow;
        var staging = TicketStaging(id);
        if (bridge is null)
        {
            // Nothing was published for the ticket: the bridge is unpublished and the host is not
            // asked anything.
            var snapshot = new IssueSyncSnapshot(id, now, IssueBridgeState.Unpublished, "", "", 0, null,
                IssueState.Open, []);
            var log = new IssueSyncLogEntry(now, id, true, IssueBridgeState.Unpublished, null, IssueState.Open, []);
            var written = Write(staging, snapshot, log);
            return new(id, true, IssueBridgeState.Unpublished, null, written.Snapshot, written.Log);
        }
        try
        {
            var report = await reader.ReadAsync(new(bridge.Service, bridge.Repository, bridge.Number,
                string.IsNullOrWhiteSpace(WorkingDirectory) ? null : WorkingDirectory), cancellationToken);
            var state = IssueBridgeStateRule.Decide(report);
            var snapshot = new IssueSyncSnapshot(id, now, state, ExternalRefTokens.ServiceToken(bridge.Service),
                bridge.Repository, bridge.Number, report.Url ?? bridge.Url, report.State, report.Reviews);
            var log = new IssueSyncLogEntry(now, id, true, state, null, report.State, report.Reviews);
            var written = Write(staging, snapshot, log);
            return new(id, true, state, null, written.Snapshot, written.Log);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One broken ticket does not stop the others: the reason is written to its log line.
            var log = new IssueSyncLogEntry(now, id, false, null, Reason(ex));
            var written = WriteLog(staging, log);
            return new(id, false, null, Reason(ex), null, written);
        }
    }

    /// <summary>Syncs every ticket that carries a bridge_issue reference. A ticket whose state cannot
    /// be read does not stop the round: the failure is reported and the round goes on.</summary>
    public async Task<IReadOnlyList<IssueSyncOutcome>> SyncAllAsync(CancellationToken cancellationToken = default)
    {
        List<IssueSyncOutcome> outcomes = [];
        foreach (var ticket in tickets.GetAll())
        {
            var bridged = references.GetByTicket(ticket.Id).Any(reference => reference.Role == ExternalRefRole.BridgeIssue);
            if (!bridged) continue;
            outcomes.Add(await SyncAsync(ticket.Id, cancellationToken));
        }
        return outcomes.AsReadOnly();
    }

    /// <summary>The staging directory of the ticket: <c>MewMew/Staging/&lt;ticket&gt;</c>.</summary>
    public string TicketStaging(TicketId id)
    {
        if (string.IsNullOrWhiteSpace(StagingRoot)) throw new InvalidOperationException("The staging root is not set.");
        return Path.Combine(StagingRoot, id.Value);
    }

    /// <summary>The reason of a failure, as it is written to the log line.</summary>
    private static string Reason(Exception ex) => ex is InvalidOperationException or InvalidDataException
        ? ex.Message
        : $"{ex.GetType().Name}: {ex.Message}";

    private (string Snapshot, string Log) Write(string staging, IssueSyncSnapshot snapshot, IssueSyncLogEntry log)
    {
        Directory.CreateDirectory(staging);
        var snapshotPath = Path.Combine(staging, SnapshotFileName);
        File.WriteAllText(snapshotPath, JsonSerializer.Serialize(snapshot, Json) + "\n");
        return (snapshotPath, WriteLog(staging, log));
    }

    private string WriteLog(string staging, IssueSyncLogEntry log)
    {
        Directory.CreateDirectory(staging);
        var logPath = Path.Combine(staging, LogFileName);
        // The log is appended, never rewritten: every sync leaves exactly one line behind.
        File.AppendAllText(logPath, JsonSerializer.Serialize(log, LogJson) + "\n");
        return logPath;
    }
}
