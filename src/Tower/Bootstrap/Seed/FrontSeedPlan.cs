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
    /// The accounts of the stages (TOWER-11-DISCLOSURE-STAGES).
    ///
    /// The conformance harness drives the front of the stages with one session token per stage.
    /// The account of the stage 1 has no stage at all: an account without a stage is the stage 1.
    /// </summary>
    public static readonly IReadOnlyList<StageAccount> StageAccounts = new[]
    {
        new StageAccount("one", "stage-one", "tower-stage-one", "Stage One", null,
            "front-session-stage-one"),
        new StageAccount("two", "stage-two", "tower-stage-two", "Stage Two", FrontUser.StageTwo,
            "front-session-stage-two"),
        new StageAccount("three", "stage-three", "tower-stage-three", "Stage Three",
            FrontUser.StageThree, "front-session-stage-three")
    };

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
        store.Save(AccountOf(store, BossUserId, BossUserName, BossPassword, "Boss",
            FrontUser.RoleBoss, null));
        store.Save(AccountOf(store, ViewerUserId, ViewerUserName, ViewerPassword, "Viewer",
            FrontUser.RoleViewer, null));

        // The accounts of the stages. The account of the stage 1 carries no stage: an account
        // without a stage is the stage 1 (TOWER-11-DISCLOSURE-STAGES design 3.1).
        foreach (var account in StageAccounts)
        {
            store.Save(AccountOf(store, "user:" + account.UserName, account.UserName,
                account.Password, account.DisplayName, FrontUser.RoleViewer, account.Stage));
        }

        // The session of the conformance run. The tower keeps only the hash of the token, so the
        // session is opened with the fixed value and the store keeps its hash.
        store.OpenSessionWithToken(BossUserId, BossSessionToken, clock.Now(),
            LocalAccountProvider.SessionSeconds);
        foreach (var account in StageAccounts)
        {
            store.OpenSessionWithToken("user:" + account.UserName, account.Token, clock.Now(),
                LocalAccountProvider.SessionSeconds);
        }
    }

    /// <summary>
    /// The account of the seed, with the profile of the account that is already in the tower kept.
    ///
    /// The seed names the identity, the password, the display name, the role and the stage of an
    /// account. The bio, the icon and the language of an account that is already in the tower
    /// belong to the user, and the seed leaves them alone (TOWER-M2 design 5.1 and 5.4).
    /// </summary>
    /// <param name="store">The store of the accounts.</param>
    /// <param name="userId">The identity of the account.</param>
    /// <param name="userName">The name of the account.</param>
    /// <param name="password">The password of the account.</param>
    /// <param name="displayName">The name the front shows.</param>
    /// <param name="role">The role of the account.</param>
    /// <param name="stage">The stage of the account.</param>
    private static LocalAccount AccountOf(LocalAccountStore store, string userId, string userName,
        string password, string displayName, string role, string? stage)
    {
        var existing = store.Find(userName);
        return new LocalAccount(
            userId,
            userName,
            LocalAccount.HashPasswordWithSalt(Salt, password),
            displayName,
            role,
            Array.Empty<string>(),
            stage,
            existing is null ? string.Empty : existing.Bio,
            existing is null ? null : existing.IconId,
            existing is null ? "ja" : existing.Locale,
            existing is null ? null : existing.CreatedAt);
    }
}

/// <summary>
/// One account of the stages of the seed plan (TOWER-11-DISCLOSURE-STAGES).
/// </summary>
/// <param name="Name">The name of the stage in the plan.</param>
/// <param name="UserName">The name the account logs in with.</param>
/// <param name="Password">The password of the account.</param>
/// <param name="DisplayName">The name the front shows for the account.</param>
/// <param name="Stage">The stage of the account, or null when it has none.</param>
/// <param name="Token">The token of the session of the conformance run.</param>
public sealed record StageAccount(string Name, string UserName, string Password, string DisplayName,
    string? Stage, string Token);
