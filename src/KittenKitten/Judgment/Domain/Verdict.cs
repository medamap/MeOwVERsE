using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Judgment.Domain;

public enum VerdictStage { Stage1, FinalAudit }
public enum VerdictDecision { Accept, Reject, Reverse, Fail }

/// <summary>Immutable signed judgment. Signature means required attribution, not a cryptographic actor signature.</summary>
public sealed class Verdict
{
    public Guid VerdictId { get; }
    public TicketId TicketId { get; }
    public VerdictStage Stage { get; }
    public VerdictDecision Decision { get; }
    public string? ReasonCode { get; }
    public string Reason { get; }
    public string? ReasonLocation { get; }
    public ActorId JudgeActorId { get; }
    public string Model { get; }
    public string SessionRef { get; }
    public DateTimeOffset DecidedAt { get; }
    public Guid? ReversesVerdictId { get; }
    public string PrevHash { get; }
    public string EntryHash { get; private init; }

    public Verdict(Guid verdictId, TicketId ticketId, VerdictStage stage, VerdictDecision decision,
        string? reasonCode, string reason, ActorId judgeActorId, string model, string sessionRef,
        DateTimeOffset decidedAt, Guid? reversesVerdictId = null, string? reasonLocation = null, string prevHash = "")
    {
        if (verdictId == Guid.Empty) throw new ArgumentException("Verdict ID is required.");
        _ = new TicketId(ticketId.Value);
        _ = new ActorId(judgeActorId.Value);
        if (!Enum.IsDefined(stage)) throw new ArgumentOutOfRangeException(nameof(stage));
        if (!Enum.IsDefined(decision)) throw new ArgumentOutOfRangeException(nameof(decision));
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionRef);
        if (decidedAt == default) throw new ArgumentException("Decision time is required.");
        if (decision == VerdictDecision.Reverse && reversesVerdictId is null || reversesVerdictId == Guid.Empty)
            throw new ArgumentException("Reversal requires a target verdict ID.");
        if (reversesVerdictId == verdictId) throw new ArgumentException("A verdict cannot reverse itself.");
        if (decision == VerdictDecision.Reject)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
            ArgumentException.ThrowIfNullOrWhiteSpace(reasonLocation);
        }
        ArgumentNullException.ThrowIfNull(prevHash);
        VerdictId = verdictId; TicketId = ticketId; Stage = stage; Decision = decision;
        ReasonCode = reasonCode; Reason = reason; JudgeActorId = judgeActorId; Model = model;
        SessionRef = sessionRef; DecidedAt = decidedAt.ToUniversalTime(); ReversesVerdictId = reversesVerdictId;
        ReasonLocation = reasonLocation; PrevHash = prevHash; EntryHash = ComputeHash();
    }

    // v1: fixed-order JSON string array, UTF-8, explicit nulls, UTC O timestamp, exact strings.
    // JSON escaping prevents delimiter ambiguity. No culture, whitespace or Unicode normalization.
    public string ComputeHash() => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new string?[]
    {
        "verdict-v1", VerdictId.ToString("D"), TicketId.Value, Stage.ToString(), Decision.ToString(),
        ReasonCode, Reason, ReasonLocation, JudgeActorId.Value, Model, SessionRef,
        DecidedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), ReversesVerdictId?.ToString("D"), PrevHash
    })));

    internal Verdict WithPreviousHash(string hash) => new(VerdictId, TicketId, Stage, Decision, ReasonCode,
        Reason, JudgeActorId, Model, SessionRef, DecidedAt, ReversesVerdictId, ReasonLocation, hash);

    internal static Verdict Restore(Guid id, TicketId ticket, VerdictStage stage, VerdictDecision decision,
        string? code, string reason, ActorId judge, string model, string session, DateTimeOffset time,
        Guid? reverses, string? location, string previous, string hash) =>
        new(id, ticket, stage, decision, code, reason, judge, model, session, time, reverses, location, previous) { EntryHash = hash };
}

public sealed record RecordedVerdict(Verdict Verdict, int RejectCount, bool EscalationWarning);
public sealed record ChainVerificationResult(bool IsValid, int CheckedCount, string? Error = null, Guid? VerdictId = null);

public interface IVerdictLedger
{
    // Atomically links to the ticket's latest hash and updates rejection metadata. No update/delete API.
    RecordedVerdict Append(Verdict verdict);
    Verdict? Get(Guid verdictId);
    IReadOnlyList<Verdict> GetByTicket(TicketId ticketId);
    IReadOnlyList<Verdict> GetAll();
    string GetLatestHash(TicketId ticketId);
    int GetRejectCount(TicketId ticketId)
    {
        var history = GetByTicket(ticketId);
        var last = history.LastOrDefault();
        return last?.Decision == VerdictDecision.Reject
            ? history.Reverse().TakeWhile(v => v.Decision == VerdictDecision.Reject && v.ReasonCode == last.ReasonCode).Count()
            : 0;
    }
}
