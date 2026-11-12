using System.Threading.Channels;
using MessagePipe;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Board.Domain;

namespace MeOwVERsE.Nyajesty.Board.Application;

/// <summary>Subscribes at hub initialization; one consumer serializes/coalesces all requests.</summary>
public sealed class BoardReadModel(IBoardApi api, ISubscriber<ProjectEventsChanged> changes)
    : IServiceNode, IAsyncDisposable
{
    private BoardSnapshot snapshot = new([], []);
    public BoardSnapshot Snapshot => Volatile.Read(ref snapshot);
    private void Refresh() => Volatile.Write(ref snapshot, api.List());
    private readonly Channel<bool> requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly CancellationTokenSource stop = new();
    private IDisposable? subscription;
    private Task? worker;
    private Task? poller;
    private int disposed;
    public string Name => "NyajestyBoard";
    public int Priority => 100;
    public Exception? LastFailure { get; private set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (worker is not null) return Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        subscription = changes.Subscribe(_ => requests.Writer.TryWrite(true));
        try { Refresh(); }
        catch { subscription.Dispose(); subscription = null; throw; }
        worker = Consume();
        poller = Poll();
        return Task.CompletedTask;
    }

    private async Task Consume()
    {
        await foreach (var _ in requests.Reader.ReadAllAsync())
        {
            try { Refresh(); LastFailure = null; }
            catch (Exception ex) { LastFailure = ex; }
        }
    }

    private async Task Poll()
    {
        // CLI instances own separate brokers. Periodically reconcile their committed events too.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token)) requests.Writer.TryWrite(true);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        subscription?.Dispose();
        await stop.CancelAsync();
        if (poller is not null) await poller;
        requests.Writer.TryComplete();
        if (worker is not null) await worker;
        stop.Dispose();
    }
}
