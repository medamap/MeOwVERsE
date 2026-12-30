using MeOwVERsE.KittenKitten.Tower.Domain;

namespace MeOwVERsE.KittenKitten.Tower.Infrastructure;

/// <summary>
/// The store of the client state of the tower, as the application layer sees it.
/// The state is the bookkeeping of the node: the watermark it has applied up to, the entries it
/// holds for sending, the refusals the tower has answered and the replica of the tower's ledger
/// the node works against.
/// </summary>
public interface ITowerClientStore
{
    /// <summary>The state of the node about one repository.</summary>
    TowerRepositoryState State(string repository);

    /// <summary>The watermark the node has applied up to for the repository.</summary>
    int WatermarkOf(string repository);

    /// <summary>Moves the watermark of the repository forward. It never moves back.</summary>
    void SetWatermark(string repository, int watermark);

    /// <summary>Holds an entry for sending.</summary>
    void Hold(string repository, TowerHeldEntry entry);

    /// <summary>The entries the node holds for sending.</summary>
    IReadOnlyList<TowerHeldEntry> Held(string repository);

    /// <summary>Drops an entry from the hold.</summary>
    void Release(string repository, string entryId);

    /// <summary>Records the answer of the tower to an entry the node pushed.</summary>
    void Reject(string repository, TowerRejection rejection);

    /// <summary>The rejections of the repository.</summary>
    IReadOnlyList<TowerRejection> Rejections(string repository);

    /// <summary>Removes the note of an entry that the tower has taken.</summary>
    void ClearRejection(string repository, string entryId);

    /// <summary>Applies an entry of the tower into the local replica of the node.</summary>
    void Apply(string repository, TowerEntry entry);

    /// <summary>The entries the local replica of the node holds, in watermark order.</summary>
    IReadOnlyList<TowerReplicaEntry> Replica(string repository);
}
