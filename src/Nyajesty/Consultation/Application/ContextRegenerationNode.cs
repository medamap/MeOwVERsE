using System.Threading.Channels;
using MessagePipe;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

/// <summary>Subscribes at hub initialization; one consumer serializes/coalesces all requests.</summary>
public sealed class ContextRegenerationNode(ContextService context, ISubscriber<ProjectEventsChanged> changes)
    : IServiceNode, IAsyncDisposable
{
    private readonly Channel<bool> requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly CancellationTokenSource stop = new();
    private IDisposable? subscription;
    private Task? worker;
    private Task? poller;
    private int disposed;
    public string Name => "ContextFiles";
    public int Priority => 100;
    public Exception? LastFailure { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (worker is not null) return;
        subscription = changes.Subscribe(_ => requests.Writer.TryWrite(true));
        try { await context.RegenerateAsync(cancellationToken); }
        catch { subscription.Dispose(); subscription = null; throw; }
        worker = Consume();
        poller = Poll();
    }

    private async Task Consume()
    {
        await foreach (var _ in requests.Reader.ReadAllAsync())
        {
            try { await context.RegenerateIfChangedAsync(); LastFailure = null; }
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
