namespace MeOwVERsE.Tower.Bootstrap.Seed;

/// <summary>
/// One node of the seed plan: the node the tower knows and the actor token it speaks with.
/// </summary>
/// <param name="Node">The identity of the node.</param>
/// <param name="Actor">The actor the node speaks for.</param>
/// <param name="Machine">The name of the machine or the cloud.</param>
/// <param name="Scope">The name of the scope.</param>
/// <param name="Token">The value of the actor token.</param>
/// <param name="Domains">The domains the scope of the node holds.</param>
public sealed record SeedNode(
    string Node,
    string Actor,
    string Machine,
    string Scope,
    string Token,
    IReadOnlyList<string> Domains);

/// <summary>
/// The plan of the seeding of the tower.
/// The plan names the nodes the tower knows and the actor token every node speaks with. The names
/// of the tokens and the scopes are the ones the conformance harness uses
/// (tests/conformance/ConformanceHarness/Infrastructure/StubTower.cs), so that the same harness
/// drives the C# tower and the reference tower.
/// The scope of a node may be narrower than the scope of the repository (domain design 1.2). A
/// node with an empty scope holds everything the repository covers.
/// </summary>
public sealed class SeedPlan
{
    /// <summary>
    /// The identity of the root domain of the reference tree.
    /// </summary>
    public const string RootDomain = "018f4c2a-0000-7a3e-9c55-2b8e1f0d3a61";

    /// <summary>
    /// Creates the plan.
    /// </summary>
    public SeedPlan(IReadOnlyList<SeedNode> nodes)
    {
        Nodes = nodes;
    }

    /// <summary>The nodes the tower knows.</summary>
    public IReadOnlyList<SeedNode> Nodes { get; }

    /// <summary>
    /// The plan of the conformance harness: the same token names, scopes and actors as the
    /// reference tower of the harness.
    /// </summary>
    public static SeedPlan Conformance() => new(new[]
    {
        new SeedNode("node:full", "actor:worker:mc", "cue-cloud", "full", "token-full",
            Array.Empty<string>()),
        new SeedNode("node:emulator", "actor:worker:mc", "cue-cloud", "emulator", "token-emulator",
            new[] { "018f4c2a-1111-7a3e-9c55-2b8e1f0d3a61" }),
        new SeedNode("node:sound", "actor:worker:cue", "cue-cloud", "sound", "token-sound",
            new[] { "018f4c2a-2222-7a3e-9c55-2b8e1f0d3a61" }),
        new SeedNode("node:external", "actor:worker:tetra", "cue-cloud", "external", "token-external",
            new[] { "018f4c2a-9999-7a3e-9c55-2b8e1f0d3a61" }),
        new SeedNode("node:frozen", "actor:worker:tetra", "cue-cloud", "frozen", "token-frozen",
            new[] { "018f4c2a-4444-7a3e-9c55-2b8e1f0d3a61" }),
        // The node of the boss. The boss sets the visibility and administers the tower
        // (spec 4.2 and 9.3), so the seed has to provide a node that speaks as the boss.
        new SeedNode("node:boss", "actor:boss", "cue-cloud", "boss", "token-boss",
            Array.Empty<string>()),
        // The node of the top audit. The top audit sets the visibility as well.
        new SeedNode("node:auditor", "actor:auditor:top", "cue-cloud", "auditor", "token-auditor",
            Array.Empty<string>())
    });

    /// <summary>
    /// The plan the environment describes.
    /// The environment variable TOWER_SEED_PLAN names the plan. The conformance plan is the only
    /// plan the tower ships, so an unknown name falls back to it.
    /// </summary>
    public static SeedPlan FromEnvironment() => Conformance();
}
