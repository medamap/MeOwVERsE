using System.Globalization;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Judgment.Domain;

/// <summary>The lifecycle of a stored verdict prompt.</summary>
public enum VerdictPromptState { Pending, Delivered, Superseded }

/// <summary>An instruction written at rejection time and stored for the next execution.
/// The verdict ledger stays immutable: the prompt lives beside it, not inside it.</summary>
public sealed class VerdictPrompt
{
    public Guid VerdictId { get; }
    public TicketId TicketId { get; }
    public string Prompt { get; }
    public VerdictPromptState State { get; }
    /// <summary>The session that consumed the prompt; null while it is still pending.</summary>
    public string? DeliveredSessionId { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset UpdatedAt { get; }

    public VerdictPrompt(Guid verdictId, TicketId ticketId, string prompt, VerdictPromptState state,
        string? deliveredSessionId, DateTimeOffset createdAt, DateTimeOffset updatedAt)
    {
        if (verdictId == Guid.Empty) throw new ArgumentException("Verdict ID is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        VerdictId = verdictId; TicketId = ticketId; Prompt = prompt; State = state;
        DeliveredSessionId = deliveredSessionId; CreatedAt = createdAt.ToUniversalTime();
        UpdatedAt = updatedAt.ToUniversalTime();
    }

    /// <summary>The state token stored in the table.</summary>
    public static string Token(VerdictPromptState state) => state switch
    {
        VerdictPromptState.Pending => "pending",
        VerdictPromptState.Delivered => "delivered",
        VerdictPromptState.Superseded => "superseded",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    /// <summary>The state token read back from the table.</summary>
    public static VerdictPromptState Parse(string token) => token switch
    {
        "pending" => VerdictPromptState.Pending,
        "delivered" => VerdictPromptState.Delivered,
        "superseded" => VerdictPromptState.Superseded,
        _ => throw new InvalidDataException("Unknown verdict prompt state: " + token)
    };
}

/// <summary>Stores the instruction written at rejection time and tracks its delivery.</summary>
public interface IVerdictPromptStore
{
    /// <summary>Stores the prompt of a rejection as pending, keyed by the verdict's ID.</summary>
    VerdictPrompt InsertPending(Guid verdictId, TicketId ticketId, string prompt, DateTimeOffset now);
    /// <summary>The pending prompt of a ticket, if one is waiting for delivery.</summary>
    VerdictPrompt? GetPending(TicketId ticketId);
    /// <summary>Every stored prompt of a ticket, in the order they were created.</summary>
    IReadOnlyList<VerdictPrompt> GetByTicket(TicketId ticketId);
    /// <summary>Marks a prompt consumed by a session: delivered or superseded by an explicit prompt.</summary>
    void MarkConsumed(Guid verdictId, VerdictPromptState state, string sessionId, DateTimeOffset now);
    /// <summary>Supersedes every pending prompt of a ticket. The session stays null: no run consumed it.</summary>
    int SupersedePending(TicketId ticketId, DateTimeOffset now);
}
