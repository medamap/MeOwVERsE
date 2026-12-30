using MeOwVERsE.Tower.Domain.Repositories;
using MeOwVERsE.Tower.Domain.Time;

namespace MeOwVERsE.Tower.Bootstrap.Seed;

/// <summary>
/// The seeding of the tower for the conformance harness.
/// The seeding registers the nodes of the plan and stores the hash of the actor token of every
/// node. The client of the tower must know the token value beforehand, so the value of a seeded
/// token is fixed by the plan; the tower still keeps only the SHA-256 hash of it, exactly as it
/// does for a token it issues itself.
/// The seeding is idempotent: it may be run against a database that is already seeded.
/// </summary>
public static class ConformanceSeed
{
    /// <summary>
    /// Applies the plan to the tower.
    /// </summary>
    /// <param name="nodes">The registry of the nodes.</param>
    /// <param name="tokens">The registry of the actor tokens.</param>
    /// <param name="clock">The clock of the tower.</param>
    /// <param name="plan">The plan of the nodes and the tokens.</param>
    public static void Apply(INodeRegistry nodes, ITokenRegistry tokens, IClock clock, SeedPlan plan)
    {
        var now = clock.Now();

        foreach (var node in plan.Nodes)
        {
            nodes.Register(node.Node, node.Actor, node.Machine, node.Domains, now);
            tokens.Adopt(node.Token, node.Actor, node.Node, now);
        }
    }
}
