using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Infrastructure.Time;

/// <summary>
/// The clock of the tower, reading the wall clock of the host (spec 4.3).
/// The tower clock is authoritative for the expiry of a lease, so the clock of the host decides
/// it. The abstraction behind IClock exists so that the tests can move the clock without waiting.
/// </summary>
public sealed class SystemClock : IClock
{
    /// <summary>The current instant, in UTC.</summary>
    public DateTimeOffset Now() => DateTimeOffset.UtcNow;
}
