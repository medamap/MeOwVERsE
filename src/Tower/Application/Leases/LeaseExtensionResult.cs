using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Application.Leases;

/// <summary>
/// The result of a lease extension.
/// The result carries the lease as it is after the extension and the head watermark of the
/// repository. An extension does not append anything to the ledger, so the watermark does not
/// move: the extension is a change of the state of the lease, not a new entry.
/// </summary>
public sealed class LeaseExtensionResult
{
    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="extension">The lease after the extension.</param>
    /// <param name="headWatermark">The current head watermark of the repository.</param>
    public LeaseExtensionResult(LeaseExtension extension, int headWatermark)
    {
        Extension = extension;
        HeadWatermark = headWatermark;
    }

    /// <summary>The lease after the extension.</summary>
    public LeaseExtension Extension { get; }

    /// <summary>The current head watermark of the repository.</summary>
    public int HeadWatermark { get; }
}
