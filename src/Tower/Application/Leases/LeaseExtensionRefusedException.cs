namespace MeOwVERsE.Tower.Application.Leases;

/// <summary>
/// The lease cannot be extended.
/// The refusal carries a reason code, so that the client can tell the reasons apart: a lease
/// that does not exist, a lease that another actor holds, a request that carries no epoch and a
/// request that carries an epoch older than the one of the lease are four different situations.
/// </summary>
public sealed class LeaseExtensionRefusedException : Exception
{
    /// <summary>
    /// Creates the refusal.
    /// </summary>
    /// <param name="reason">The reason code of the refusal.</param>
    /// <param name="message">The human readable detail of the refusal.</param>
    public LeaseExtensionRefusedException(string reason, string message) : base(message)
    {
        Reason = reason;
    }

    /// <summary>The reason code of the refusal.</summary>
    public string Reason { get; }
}
