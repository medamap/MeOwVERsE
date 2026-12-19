using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Judgment.Domain;

/// <summary>The lifecycle of a stored correction instruction.</summary>
public enum CorrectionState { Pending, Delivered, Superseded }

/// <summary>Where a correction came from: written with a rejection, or registered on its own.</summary>
public enum CorrectionSource { Verdict, Manual }

/// <summary>A correction instruction stored for a ticket's next execution (CORRECT-1).
/// A correction written with a rejection carries that verdict's ID as its own ID; a correction
/// registered on its own has no verdict. The verdict ledger stays immutable: corrections live
/// beside it, not inside it.</summary>
public sealed class Correction
{
    public Guid CorrectionId { get; }
    public TicketId TicketId { get; }
    public CorrectionSource Source { get; }
    /// <summary>The verdict the correction was written with; null for a manual correction.</summary>
    public Guid? VerdictId { get; }
    /// <summary>The actor who wrote the correction.</summary>
    public string Author { get; }
    /// <summary>The session the correction was written in; null when none was recorded.</summary>
    public string? Session { get; }
    public string Prompt { get; }
    public CorrectionState State { get; }
    /// <summary>The correction that replaced this one; null unless it was superseded by name.</summary>
    public Guid? SupersededBy { get; }
    /// <summary>The session that consumed the correction; null while it is still pending,
    /// and null when it was superseded without a run consuming it.</summary>
    public string? DeliveredSessionId { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }

    public Correction(Guid correctionId, TicketId ticketId, CorrectionSource source, Guid? verdictId,
        string author, string? session, string prompt, CorrectionState state, Guid? supersededBy,
        string? deliveredSessionId, DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        if (correctionId == Guid.Empty) throw new ArgumentException("Correction ID is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source));
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        if (source == CorrectionSource.Verdict && verdictId is null)
            throw new ArgumentException("A correction written with a verdict carries the verdict's ID.");
        CorrectionId = correctionId; TicketId = ticketId; Source = source; VerdictId = verdictId;
        Author = author; Session = session; Prompt = prompt; State = state; SupersededBy = supersededBy;
        DeliveredSessionId = deliveredSessionId; CreatedAt = createdAt.ToUniversalTime();
        UpdatedAt = updatedAt.ToUniversalTime();
    }

    /// <summary>The state token stored in the table.</summary>
    public static string Token(CorrectionState state) => state switch
    {
        CorrectionState.Pending => "pending",
        CorrectionState.Delivered => "delivered",
        CorrectionState.Superseded => "superseded",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    /// <summary>The state token read back from the table.</summary>
    public static CorrectionState Parse(string token) => token switch
    {
        "pending" => CorrectionState.Pending,
        "delivered" => CorrectionState.Delivered,
        "superseded" => CorrectionState.Superseded,
        _ => throw new InvalidDataException("Unknown correction state: " + token)
    };

    /// <summary>The source token stored in the table.</summary>
    public static string SourceToken(CorrectionSource source) => source switch
    {
        CorrectionSource.Verdict => "verdict",
        CorrectionSource.Manual => "manual",
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };

    /// <summary>The source token read back from the table.</summary>
    public static CorrectionSource ParseSource(string token) => token switch
    {
        "verdict" => CorrectionSource.Verdict,
        "manual" => CorrectionSource.Manual,
        _ => throw new InvalidDataException("Unknown correction source: " + token)
    };
}

/// <summary>Stores correction instructions and tracks their delivery (CORRECT-1).</summary>
public interface ICorrectionStore
{
    /// <summary>Stores a correction as pending. The caller builds the record: its ID, source,
    /// author and session are part of the record, not of the store.</summary>
    Correction InsertPending(Correction correction);
    /// <summary>The pending correction of a ticket, if one is waiting for delivery.</summary>
    Correction? GetPending(TicketId ticketId);
    /// <summary>Every stored correction of a ticket, in the order they were created.</summary>
    IReadOnlyList<Correction> GetByTicket(TicketId ticketId);
    /// <summary>Marks a correction consumed by a session: delivered or superseded by an explicit prompt.</summary>
    void MarkConsumed(Guid correctionId, CorrectionState state, string sessionId, DateTimeOffset now);
    /// <summary>Supersedes every pending correction of a ticket. The session stays null: no run consumed it.</summary>
    int SupersedePending(TicketId ticketId, DateTimeOffset now);
    /// <summary>Supersedes one named pending correction, recording the correction that replaced it.</summary>
    void SupersedeOne(Guid correctionId, Guid supersededBy, DateTimeOffset now);
    /// <summary>How many corrections of a ticket sit in each state.</summary>
    (int Pending, int Delivered, int Superseded) CountByState(TicketId ticketId);
}
