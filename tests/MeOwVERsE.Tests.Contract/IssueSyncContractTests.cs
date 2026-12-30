using System.Text.Json;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ISSUE-BRIDGE-3: the contract with the host CLI. The reader reads the state of the Issue and of
/// the pull／merge requests from what <c>gh</c>／<c>glab</c> answer, and the bridge state follows
/// the table of the design. The schema does not change: the sync writes to the staging area only.
/// </summary>
public sealed class IssueSyncContractTests
{
    /// <summary>The answer of <c>gh issue view --json state,url</c>.</summary>
    private const string GithubIssueOpen = """{"state":"OPEN","url":"https://example.invalid/medamap/ohm-kitten/issues/17"}""";

    /// <summary>The answer of <c>gh pr list --json ...</c> for one merged pull request.</summary>
    private const string GithubReviewsMerged = """
        [{"number":2,"url":"https://example.invalid/medamap/ohm-kitten/pull/2","state":"MERGED","isDraft":false,"title":"Fixes #17","body":"Closes #17"}]
        """;

    [Fact(DisplayName = "ISSUE-BRIDGE-3/20: the reader reads the Issue state of gh")]
    public void TheReaderReadsTheIssueStateOfGh()
    {
        using var document = JsonDocument.Parse(GithubIssueOpen);
        Assert.Equal(IssueState.Open, CliIssueStateReader.ParseIssueState(document.RootElement));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/21: a closed Issue reads as closed")]
    public void AClosedIssueReadsAsClosed()
    {
        using var document = JsonDocument.Parse("""{"state":"CLOSED","url":"https://example.invalid/issues/17"}""");
        Assert.Equal(IssueState.Closed, CliIssueStateReader.ParseIssueState(document.RootElement));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/22: the GitLab Issue state reads as open")]
    public void TheGitLabIssueStateReadsAsOpen()
    {
        using var document = JsonDocument.Parse("""{"state":"opened","web_url":"https://example.invalid/-/issues/17"}""");
        Assert.Equal(IssueState.Open, CliIssueStateReader.ParseIssueState(document.RootElement));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/23: an Issue state that is not known is refused")]
    public void AnIssueStateThatIsNotKnownIsRefused()
    {
        using var document = JsonDocument.Parse("""{"state":"frozen"}""");
        Assert.Throws<InvalidDataException>(() => CliIssueStateReader.ParseIssueState(document.RootElement));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/24: the pull requests tied to the Issue are the ones that name it")]
    public void ThePullRequestsTiedToTheIssueAreTheOnesThatNameIt()
    {
        var reviews = CliIssueStateReader.ParseReviews(GithubReviewsMerged, 17, true);
        var review = Assert.Single(reviews);
        Assert.Equal(2, review.Number);
        Assert.Equal("https://example.invalid/medamap/ohm-kitten/pull/2", review.Url);
        Assert.Equal(PullRequestState.Merged, review.State);
        Assert.Equal("Fixes #17", review.Title);

        // A pull request of another Issue is not tied to this one.
        Assert.Empty(CliIssueStateReader.ParseReviews(GithubReviewsMerged, 18, true));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/25: a draft pull request reads as a draft")]
    public void ADraftPullRequestReadsAsADraft()
    {
        var output = """
            [{"number":2,"url":"https://example.invalid/pull/2","state":"OPEN","isDraft":true,"title":"Work in progress","body":"#17"}]
            """;
        var review = Assert.Single(CliIssueStateReader.ParseReviews(output, 17, true));
        Assert.Equal(PullRequestState.Draft, review.State);
        // A draft pull request is still being prepared: the work is under way.
        Assert.Equal(IssueBridgeState.Working, IssueBridgeStateRule.Decide(new(IssueState.Open, null,
            CliIssueStateReader.ParseReviews(output, 17, true))));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/26: the GitLab merge requests are read the same way")]
    public void TheGitLabMergeRequestsAreReadTheSameWay()
    {
        var output = """
            [{"iid":3,"web_url":"https://example.invalid/-/merge_requests/3","state":"merged","draft":false,"title":"Fixes #17","description":"Closes #17"}]
            """;
        var review = Assert.Single(CliIssueStateReader.ParseReviews(output, 17, false));
        Assert.Equal(3, review.Number);
        Assert.Equal("https://example.invalid/-/merge_requests/3", review.Url);
        Assert.Equal(PullRequestState.Merged, review.State);
        Assert.Equal(IssueBridgeState.Delivered, IssueBridgeStateRule.Decide(new(IssueState.Open, null,
            CliIssueStateReader.ParseReviews(output, 17, false))));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/27: the tie to the Issue is a whole number only")]
    public void TheTieToTheIssueIsAWholeNumberOnly()
    {
        // A number that is part of a longer one does not tie.
        Assert.False(CliIssueStateReader.Tied("Fixes #170", "body", 17));
        Assert.False(CliIssueStateReader.Tied("Fixes #1", "body", 17));
        // A number that names the Issue ties, wherever it stands.
        Assert.True(CliIssueStateReader.Tied("Fixes #17", "body", 17));
        Assert.True(CliIssueStateReader.Tied("title", "Closes #17.", 17));
        // A number in the middle of a word does not tie.
        Assert.False(CliIssueStateReader.Tied("abc#17def", "body", 17));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/28: the CLI is called with the arguments of the host")]
    public void TheCliIsCalledWithTheArgumentsOfTheHost()
    {
        Assert.Equal(["issue", "view", "17", "--repo", "medamap/ohm-kitten", "--json", "state,url"],
            CliIssueStateReader.IssueArguments("medamap/ohm-kitten", 17, true));
        Assert.Equal(["issue", "view", "17", "--repo", "medamap/ohm-kitten", "--output", "json"],
            CliIssueStateReader.IssueArguments("medamap/ohm-kitten", 17, false));
        Assert.Equal(["pr", "list", "--repo", "medamap/ohm-kitten", "--state", "all", "--json",
            "number,url,state,isDraft,title,body"], CliIssueStateReader.ReviewArguments("medamap/ohm-kitten", true));
        Assert.Equal(["mr", "list", "--repo", "medamap/ohm-kitten", "--all", "--output", "json"],
            CliIssueStateReader.ReviewArguments("medamap/ohm-kitten", false));
    }

    [Fact(DisplayName = "ISSUE-BRIDGE-3/29: the reader refuses an unknown host, a bad repository and a bad number")]
    public async Task TheReaderRefusesBadArguments()
    {
        var reader = new CliIssueStateReader(new());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.ReadAsync(new((VcsHost)99, "medamap/ohm-kitten", 17)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.ReadAsync(new(VcsHost.Github, "  ", 17)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.ReadAsync(new(VcsHost.Github, "-rf", 17)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            reader.ReadAsync(new(VcsHost.Github, "medamap/ohm-kitten", 0)));
    }
}
