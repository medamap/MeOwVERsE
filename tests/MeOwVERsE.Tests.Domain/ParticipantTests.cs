using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ParticipantTests
{
    [Fact]
    public void ParticipantIdAcceptsLowercaseTokensWithinLengthLimit()
    {
        foreach (var token in new[] { "a", "alpha-1_x", new string('a', 64) })
            Assert.Equal(token, new ParticipantId(token).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Upper")]
    [InlineData("with space")]
    [InlineData("dot.id")]
    [InlineData("slash/id")]
    public void ParticipantIdRejectsInvalidTokens(string token) =>
        Assert.Throws<ArgumentException>(() => new ParticipantId(token));

    [Fact]
    public void ParticipantIdRejectsTokensLongerThan64Characters() =>
        Assert.Throws<ArgumentException>(() => new ParticipantId(new string('a', 65)));

    [Theory]
    [InlineData("human", ParticipantKind.Human)]
    [InlineData("persona", ParticipantKind.Persona)]
    [InlineData("agent", ParticipantKind.Agent)]
    [InlineData("external", ParticipantKind.External)]
    public void ParticipantKindsParseAndRenderKnownTokens(string token, ParticipantKind expected)
    {
        Assert.Equal(expected, ParticipantKinds.Parse(token));
        Assert.Equal(token, ParticipantKinds.Token(expected));
    }

    [Fact]
    public void ParticipantKindsRejectUnknownTokens()
    {
        var error = Assert.Throws<ArgumentException>(() => ParticipantKinds.Parse("worker"));
        Assert.Contains("worker", error.Message);
    }
}
