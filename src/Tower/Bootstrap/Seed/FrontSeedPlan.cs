using MeOwVERsE.Tower.Domain.Front;
using MeOwVERsE.Tower.Domain.Time;
using MeOwVERsE.Tower.Infrastructure.Front;

namespace MeOwVERsE.Tower.Bootstrap.Seed;

/// <summary>
/// The plan of the front accounts of the tower.
/// The plan names the human accounts of the front and the token of the session that the
/// conformance harness uses. The token of the session is fixed by the plan, so that the harness
/// can drive the front without a sign in of its own. The tower still keeps only the hash of the
/// token, exactly as it does for the token of a node.
/// The account is the first provider of the front authentication. When a company deploys the
/// tower, an OIDC, SAML or LDAP provider takes its place, and the plan is not used at all
/// (spec 5.5).
/// </summary>
public static class FrontSeedPlan
{
    /// <summary>
    /// The account of the boss. It is the only account that may set the visibility in the plan.
    /// </summary>
    public const string BossUserName = "boss";

    /// <summary>The password of the seeded account. The account of the conformance run only.</summary>
    public const string BossPassword = "tower-boss";

    /// <summary>
    /// The token of the session of the seeded boss. The conformance harness uses it as the front
    /// credential of the authenticated cases.
    /// </summary>
    public const string BossSessionToken = "front-session-boss";

    /// <summary>
    /// The account of a viewer. It may read the front, but it may not set the visibility.
    /// </summary>
    public const string ViewerUserName = "viewer";

    /// <summary>The password of the seeded viewer.</summary>
    public const string ViewerPassword = "tower-viewer";

    /// <summary>The identity of the boss inside the tower.</summary>
    public const string BossUserId = "user:boss";

    /// <summary>The identity of the viewer inside the tower.</summary>
    public const string ViewerUserId = "user:viewer";

    /// <summary>
    /// The salt of the seeded accounts. The salt is fixed, so that the seeding of the tower is
    /// idempotent: running it twice does not change the hash of the password and the account
    /// keeps working.
    /// </summary>
    private const string Salt = "towerseed00000000";

    /// <summary>
    /// Applies the plan to the tower.
    /// The seeding is idempotent: it may be run against a database that is already seeded.
    /// </summary>
    /// <param name="store">The store of the accounts and the sessions.</param>
    /// <param name="clock">The clock of the tower.</param>
    public static void Apply(LocalAccountStore store, IClock clock)
    {
        store.Save(new LocalAccount(
            BossUserId,
            BossUserName,
            LocalAccount.HashPasswordWithSalt(Salt, BossPassword),
            "Boss",
            FrontUser.RoleBoss));
        store.Save(new LocalAccount(
            ViewerUserId,
            ViewerUserName,
            LocalAccount.HashPasswordWithSalt(Salt, ViewerPassword),
            "Viewer",
            FrontUser.RoleViewer));

        // The session of the conformance run. The tower keeps only the hash of the token, so the
        // session is opened with the fixed value and the store keeps its hash.
        store.OpenSessionWithToken(BossUserId, BossSessionToken, clock.Now(),
            LocalAccountProvider.SessionSeconds);
    }
}
