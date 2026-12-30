using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Infrastructure.Persistence;

/// <summary>
/// The SQLite implementation of the registry of the repositories.
/// Every repository is an independent ledger. The registry creates a repository the first time it
/// is opened, because the first push of a repository creates it (spec 11.2: the first tenant
/// starts as a single repository that covers every scope).
/// </summary>
public sealed class SqliteRepositoryRegistry : IRepositoryRegistry
{
    private readonly TowerDatabase _database;
    private readonly IClock _clock;
    private readonly Dictionary<string, SqliteLedgerRepository> _open = new(StringComparer.Ordinal);

    /// <summary>Creates the registry.</summary>
    /// <param name="database">The database of the tower.</param>
    /// <param name="clock">The clock of the tower. It is authoritative for the expiry of a lease.</param>
    public SqliteRepositoryRegistry(TowerDatabase database, IClock clock)
    {
        _database = database;
        _clock = clock;
    }

    /// <summary>The descriptor of the repository with the given name, or null when it does not exist.</summary>
    public RepositoryDescriptor? Find(string name) => RowOf(name);

    /// <summary>The ledger of the repository with the given name. The repository is created if needed.</summary>
    public ILedgerRepository Open(string name)
    {
        if (_open.TryGetValue(name, out var known)) return known;
        var repository = new SqliteLedgerRepository(_database, name, _clock);
        if (RowOf(name) is null)
        {
            // The repository is created with a root domain node. The identity of the root domain
            // is derived from the name of the repository, so the creation is reproducible and
            // does not need a clock.
            repository.Create(
                name,
                RootDomainIdOf(name),
                "actor:tower",
                "1970-01-01T00:00:00.000Z",
                Array.Empty<string>(),
                Array.Empty<string>(),
                new[] { "v1" });
        }
        _open[name] = repository;
        return repository;
    }

    /// <summary>Every descriptor the registry holds.</summary>
    public IReadOnlyList<RepositoryDescriptor> All()
    {
        var names = new List<string>();
        using (var command = _database.Connection().CreateCommand())
        {
            command.CommandText = """
                SELECT name FROM repositories ORDER BY name
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
        }
        var descriptors = new List<RepositoryDescriptor>();
        foreach (var name in names) descriptors.Add(Open(name).Descriptor());
        return descriptors;
    }

    /// <summary>
    /// The raw row of a repository, or null when the repository does not exist.
    /// This is the only place the registry reads the repositories table. Both Find() and Open()
    /// use it, so that neither of them calls the other and the pair cannot recurse.
    /// </summary>
    private RepositoryDescriptor? RowOf(string name)
    {
        using var command = _database.Connection().CreateCommand();
        command.CommandText = """
            SELECT * FROM repositories WHERE name = @name
            """;
        command.Parameters.AddWithValue("@name", name);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ToDescriptor(reader) : null;
    }

    /// <summary>Builds the descriptor of a repository out of its row.</summary>
    private static RepositoryDescriptor ToDescriptor(SqliteDataReader reader)
    {
        string Text(string column) => reader.GetString(reader.GetOrdinal(column));
        return new RepositoryDescriptor(
            Text("name"),
            Text("display_name"),
            SqliteLedgerRepository.DecodeList(Text("scope_domain_ids")),
            SqliteLedgerRepository.DecodeList(Text("authority_domain_ids")),
            SqliteLedgerRepository.DecodeList(Text("protocol_versions")),
            Text("created_by"),
            Text("created_at"),
            reader.IsDBNull(reader.GetOrdinal("parent_repository"))
                ? null
                : reader.GetString(reader.GetOrdinal("parent_repository")));
    }

    /// <summary>
    /// The identity of the root domain of a repository.
    /// The root domain is created together with the repository (domain design 2.1). The identity
    /// is derived from the name of the repository, so that the creation is reproducible.
    /// </summary>
    public static string RootDomainIdOf(string name)
    {
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("tower-root-domain:" + name)))
            .ToLowerInvariant();
        return $"{digest[..8]}-{digest[8..12]}-4{digest[13..16]}-8{digest[17..20]}-{digest[20..32]}";
    }
}
