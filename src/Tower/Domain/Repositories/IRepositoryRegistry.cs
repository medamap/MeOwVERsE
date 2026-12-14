namespace MeOwVERsE.Tower.Domain.Repositories;

/// <summary>
/// The registry of the repositories of the tower.
/// Every repository is an independent ledger. The registry holds the descriptors and creates a
/// repository that does not exist yet, because the first push of a repository creates it.
/// </summary>
public interface IRepositoryRegistry
{
    /// <summary>The descriptor of the repository with the given name, or null when it does not exist.</summary>
    RepositoryDescriptor? Find(string name);

    /// <summary>The ledger of the repository with the given name. The repository is created if needed.</summary>
    ILedgerRepository Open(string name);

    /// <summary>Every descriptor the registry holds.</summary>
    IReadOnlyList<RepositoryDescriptor> All();
}
