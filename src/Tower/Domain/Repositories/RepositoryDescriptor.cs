namespace MeOwVERsE.Tower.Domain.Repositories;

/// <summary>
/// The descriptor of a repository (domain design 1.2).
/// The descriptor holds the name, the display name, the scope, the domains the repository is the
/// authority of, the protocol versions it speaks and the creation information. The scope of the
/// repository is the range of the domain responsibility tree that the repository may hold and
/// read. The authority domains are the domains whose single writer the repository is.
/// </summary>
public sealed class RepositoryDescriptor
{
    /// <summary>
    /// Creates a descriptor.
    /// </summary>
    /// <param name="name">The name of the repository without the .mewmew suffix.</param>
    /// <param name="displayName">The display name of the repository.</param>
    /// <param name="scopeDomainIds">The domains the scope covers. The root domain alone means
    /// every domain of the repository.</param>
    /// <param name="authorityDomainIds">The domains the repository is the authority of. It is a
    /// subset of the scope.</param>
    /// <param name="protocolVersions">The protocol versions the repository speaks.</param>
    /// <param name="createdBy">The actor that created the repository.</param>
    /// <param name="createdAt">The instant the repository was created at.</param>
    /// <param name="parentRepository">The repository this one was split from.</param>
    public RepositoryDescriptor(string name, string displayName, IReadOnlyList<string> scopeDomainIds,
        IReadOnlyList<string> authorityDomainIds, IReadOnlyList<string> protocolVersions,
        string createdBy, string createdAt, string? parentRepository = null)
    {
        Name = name;
        DisplayName = displayName;
        ScopeDomainIds = scopeDomainIds;
        AuthorityDomainIds = authorityDomainIds;
        ProtocolVersions = protocolVersions;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ParentRepository = parentRepository;
    }

    /// <summary>The name of the repository without the .mewmew suffix.</summary>
    public string Name { get; }

    /// <summary>The display name of the repository.</summary>
    public string DisplayName { get; }

    /// <summary>The domains the scope covers.</summary>
    public IReadOnlyList<string> ScopeDomainIds { get; }

    /// <summary>The domains the repository is the authority of.</summary>
    public IReadOnlyList<string> AuthorityDomainIds { get; }

    /// <summary>The protocol versions the repository speaks.</summary>
    public IReadOnlyList<string> ProtocolVersions { get; }

    /// <summary>The actor that created the repository.</summary>
    public string CreatedBy { get; }

    /// <summary>The instant the repository was created at.</summary>
    public string CreatedAt { get; }

    /// <summary>The repository this one was split from.</summary>
    public string? ParentRepository { get; }

    /// <summary>The full name of the repository, with the .mewmew suffix.</summary>
    public string FullName() => Name + ".mewmew";

    /// <summary>The domains of the authority that the scope does not cover.</summary>
    public IReadOnlyList<string> AuthorityOutsideScope()
    {
        var outside = new List<string>();
        foreach (var domain in AuthorityDomainIds)
        {
            if (!ScopeDomainIds.Contains(domain, StringComparer.Ordinal)) outside.Add(domain);
        }
        return outside;
    }
}
