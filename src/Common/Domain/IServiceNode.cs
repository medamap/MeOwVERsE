namespace MeOwVERsE.Common.Domain;

public interface IServiceNode
{
    string Name { get; }
    int Priority { get; }
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
