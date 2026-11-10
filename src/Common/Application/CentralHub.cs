using MeOwVERsE.Common.Domain;
namespace MeOwVERsE.Common.Application;

public sealed class CentralHub
{
    private readonly List<IServiceNode> nodes = [];

    public void Register(IServiceNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        nodes.Add(node);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        // Session A initializes sequentially. Future message-based coordination will
        // let nodes await hub status notifications for their priority (DDD §4.5).
        foreach (var node in nodes.OrderBy(node => node.Priority).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await node.InitializeAsync(cancellationToken);
        }
    }
}
