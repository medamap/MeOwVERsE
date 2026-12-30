namespace MeOwVERsE.Tower.Domain.Time;

/// <summary>
/// The clock of the tower.
/// The tower clock is authoritative for the lease expiry (spec 4.3). The abstraction exists so
/// that the tests can move the clock without waiting.
/// </summary>
public interface IClock
{
    /// <summary>The current instant.</summary>
    DateTimeOffset Now();
}
