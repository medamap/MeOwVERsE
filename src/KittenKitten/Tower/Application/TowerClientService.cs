using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Tower.Domain;
using MeOwVERsE.KittenKitten.Tower.Infrastructure;

namespace MeOwVERsE.KittenKitten.Tower.Application;

/// <summary>
/// The client of a tower: the node side of the push and the pull (spec chapter 7).
/// The node holds the entries it created for sending, sends them to the tower and keeps the ones
/// the tower refused. It pulls the entries of the tower into its local replica and moves the
/// watermark of the repository only after the entries have been applied.
/// </summary>
public sealed class TowerClientService(ITowerTransport transport, ITowerClientStore store, IClock clock)
{
    /// <summary>The name of the environment variable that carries the actor token of the tower.</summary>
    public const string TokenVariable = "MEOWVERSE_TOWER_TOKEN";

    /// <summary>
    /// Creates an entry on the node and holds it for sending.
    /// The entry is the unit the tower stores: the node computes the sha256 of the canonical form of
    /// the payload, so that the tower can verify it (spec 3.3).
    /// </summary>
    /// <param name="repository">The repository the entry belongs to, without the .mewmew suffix.</param>
    /// <param name="kind">The kind of the entry.</param>
    /// <param name="payload">The kind specific content.</param>
    /// <param name="ticketId">The ticket the entry belongs to, when it has one.</param>
    /// <param name="actorId">The actor that issued the entry.</param>
    public TowerEntry Create(string repository, string kind, JsonElement payload, string? ticketId = null,
        string? actorId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        var id = Guid.NewGuid().ToString("D");
        var entry = TowerEntry.Create(id, kind, payload, ticketId, actorId, clock.UtcNow.ToString("O"));
        store.Hold(repository, new TowerHeldEntry(entry.Id, entry.Kind, entry.TicketId,
            CanonicalJson.Serialize(entry.Payload), entry.Sha256, clock.UtcNow));
        return entry;
    }

    /// <summary>
    /// Pushes the entries the node holds for sending to the tower.
    /// An entry is marked as sent only when the tower takes it, either as a new entry or as a
    /// duplicate of an entry it has already taken. An entry the tower refuses stays held and the
    /// reason of the refusal is recorded, so that the operator can see it.
    /// </summary>
    /// <param name="connection">The tower and the repository to talk to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The outcome of every entry that was pushed.</returns>
    public async Task<IReadOnlyList<TowerPushOutcome>> PushAsync(TowerConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var held = store.Held(connection.Repository);
        if (held.Count == 0) return [];

        var entries = held.Select(ToEntry).ToArray();
        var outcomes = await transport.PushAsync(connection, entries, cancellationToken).ConfigureAwait(false);

        foreach (var outcome in outcomes)
        {
            if (outcome.Taken)
            {
                // The tower has the entry: the node does not send it again. A resend would be
                // collapsed into a duplicate anyway.
                store.Release(connection.Repository, outcome.Id);
                store.ClearRejection(connection.Repository, outcome.Id);
                continue;
            }
            // The tower refused the entry: it stays held and the reason is kept.
            store.Reject(connection.Repository,
                new TowerRejection(outcome.Id, outcome.Reason ?? "rejected", outcome.Detail ?? string.Empty,
                    clock.UtcNow));
        }
        return outcomes;
    }

    /// <summary>
    /// Pulls the entries of the tower into the local replica and moves the watermark forward.
    /// The entries are applied in the order the tower sends them. The watermark moves only after
    /// every entry of the range has been applied: an application that fails leaves the watermark
    /// untouched, so that the next pull retries the same range.
    /// </summary>
    /// <param name="connection">The tower and the repository to talk to.</param>
    /// <param name="apply">The action that applies one entry into the local replica.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The entries that were applied.</returns>
    public async Task<IReadOnlyList<TowerEntry>> PullAsync(TowerConnection connection,
        Func<TowerEntry, CancellationToken, Task> apply, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(apply);

        var since = store.WatermarkOf(connection.Repository);
        var entries = await transport.PullAsync(connection, since, cancellationToken).ConfigureAwait(false);

        var applied = new List<TowerEntry>();
        var watermark = since;
        foreach (var entry in entries)
        {
            // The application is the point of the pull: an entry that cannot be applied stops the
            // pull, and the watermark stays where it was.
            await apply(entry, cancellationToken).ConfigureAwait(false);
            applied.Add(entry);
            if (entry.Watermark is { } value && value > watermark) watermark = value;
        }
        if (applied.Count > 0) store.SetWatermark(connection.Repository, watermark);
        return applied;
    }

    /// <summary>
    /// The state of the node about the repository: the watermark, the entries held for sending and
    /// the refusals the tower has answered.
    /// </summary>
    /// <param name="repository">The repository name, without the .mewmew suffix.</param>
    public TowerRepositoryState State(string repository) => store.State(repository);

    /// <summary>
    /// Reads the actor token of the tower from the environment.
    /// The value never reaches the disk, a log or a report: it lives only in the memory of the
    /// process that reads it.
    /// </summary>
    /// <param name="variable">The name of the environment variable.</param>
    public static string ReadToken(string variable = TokenVariable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"The environment variable {variable} must carry the actor token of the tower.");
        return value.Trim();
    }

    /// <summary>Rebuilds an entry the node holds.</summary>
    private static TowerEntry ToEntry(TowerHeldEntry held) =>
        new(held.Id, held.Kind, held.TicketId, null, null,
            CanonicalJson.ParseObject(held.PayloadJson), held.Sha256);
}
