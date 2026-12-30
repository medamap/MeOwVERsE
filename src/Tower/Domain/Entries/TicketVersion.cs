namespace MeOwVERsE.Tower.Domain.Entries;

/// <summary>
/// The version of the state of a ticket, and the optimistic concurrency that guards it.
/// A ticket that exists has the version 1. Every state transition the tower accepts moves the
/// ticket to the next version. A state transition entry carries the version its client believes to
/// be current, and the tower refuses the entry when that belief does not hold (spec 3.6).
/// The tower never retries and never overwrites on its own (spec 3.6). The comparison is therefore
/// a plain equality against the version the tower holds, and the tower advances the version itself
/// when it accepts the transition.
/// </summary>
public sealed class TicketVersion
{
    /// <summary>The version a ticket holds when it is created.</summary>
    public const int Initial = 1;

    /// <summary>
    /// Creates the version of a ticket.
    /// </summary>
    /// <param name="current">The version the tower holds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The version is below the initial version.</exception>
    public TicketVersion(int current)
    {
        if (current < Initial)
            throw new ArgumentOutOfRangeException(nameof(current), current,
                $"The version of a ticket is {Initial} or more.");
        Current = current;
    }

    /// <summary>The version the tower holds.</summary>
    public int Current { get; }

    /// <summary>The version of a ticket the tower does not know yet.</summary>
    public static TicketVersion Unknown() => new(Initial);

    /// <summary>
    /// Whether the entry that expects the given version may proceed.
    /// The equality is the whole rule of the optimistic concurrency (spec 3.6).
    /// </summary>
    /// <param name="expected">The version the client believes to be current.</param>
    public bool Accepts(int? expected) => expected == Current;

    /// <summary>The version the ticket holds after the transition the tower has just accepted.</summary>
    public TicketVersion Advanced() => new(Current + 1);
}
