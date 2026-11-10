using MeOwVERsE.Common.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class CommonSmokeTests
{
    [Fact]
    public void EntityIdsAreUniqueAndRoundTrip()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => EntityId.New()).ToArray();
        Assert.Equal(ids.Length, ids.Distinct().Count());
        Assert.All(ids, id =>
        {
            Assert.NotEqual(Guid.Empty, id.Value);
            Assert.Equal(id, EntityId.Parse(id.ToString()));
        });
    }

    [Theory]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    [InlineData("abc", "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void HashingMatchesKnownVectors(string input, string expected) =>
        Assert.Equal(expected, Hashing.Sha256(input));

    [Fact]
    public async Task CentralHubAwaitsNodesInAscendingPriorityAndRegistrationOrderForTies()
    {
        var initialized = new List<string>();
        var hub = new CentralHub();
        hub.Register(new RecordingNode("last", 10, initialized));
        hub.Register(new RecordingNode("first", -1, initialized));
        hub.Register(new RecordingNode("middle", 0, initialized));
        hub.Register(new RecordingNode("middle-tie", 0, initialized));

        await hub.InitializeAsync();

        Assert.Equal(new[] { "first", "middle", "middle-tie", "last" }, initialized);
    }

    [Fact]
    public async Task CentralHubHonorsCancellationBeforeInitializingNodes()
    {
        var initialized = new List<string>();
        var hub = new CentralHub();
        hub.Register(new RecordingNode("node", 0, initialized));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hub.InitializeAsync(cancellation.Token));

        Assert.Empty(initialized);
    }

    [Fact]
    public void SystemClockReturnsCurrentUtcAndUnixTime()
    {
        IClock clock = new SystemClock();
        var before = DateTimeOffset.UtcNow;
        var actual = clock.UtcNow;
        var unix = clock.UnixTimeSeconds;
        var after = DateTimeOffset.UtcNow;

        Assert.Equal(TimeSpan.Zero, actual.Offset);
        Assert.InRange(actual, before, after);
        Assert.InRange(unix, before.ToUnixTimeSeconds(), after.ToUnixTimeSeconds());
    }

    private sealed class RecordingNode(string name, int priority, List<string> initialized) : IServiceNode
    {
        public string Name => name;
        public int Priority => priority;

        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            initialized.Add(Name);
        }
    }
}
