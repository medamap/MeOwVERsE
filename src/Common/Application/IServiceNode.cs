namespace MeOwVERsE.Common.Application;

public interface IServiceNode
{
    string Name { get; }
    int Priority { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
