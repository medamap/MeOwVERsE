using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>
/// ERR-1: the stderr evidence of a failed run is bounded, classified and recorded, so an
/// auditor can tell which signature decided the completion code and which surface it was on.
/// </summary>
public sealed class CliErrorEvidenceTests : IDisposable
{
    private readonly string directory = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "KKT-ERR1-" + Guid.NewGuid());

    public CliErrorEvidenceTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private static CliErrorClassifier Classifier(params (ErrorKind Kind, string[] Patterns)[] rules)
    {
        var path = Path.Combine(Path.GetTempPath(), "kkt-err1-rules-" + Guid.NewGuid() + ".json");
        var definition = new
        {
            version = 1,
            rules = rules.Select(rule => new { kind = rule.Kind.ToString(), patterns = rule.Patterns })
        };
        File.WriteAllText(path, JsonSerializer.Serialize(definition));
        return new CliErrorClassifier(path);
    }

    [Fact(DisplayName = "T-ERR1-01: a signature on stderr names its pattern and the stderr surface")]
    public void StderrSignatureNamesPatternAndSurface()
    {
        var classifier = Classifier((ErrorKind.quota, ["quota exceeded"]));
        var evidence = classifier.Match(1, ["all fine"], ["RateLimitError: quota exceeded"]);
        Assert.NotNull(evidence);
        Assert.Equal(ErrorKind.quota, evidence!.Kind);
        Assert.Equal("quota exceeded", evidence.Pattern);
        Assert.Equal("stderr", evidence.Surface);
    }

    [Fact(DisplayName = "T-ERR1-02: a signature only on stdout names the stdout surface")]
    public void StdoutOnlySignatureNamesStdoutSurface()
    {
        var classifier = Classifier((ErrorKind.quota, ["quota exceeded"]));
        var evidence = classifier.Match(1, ["quota exceeded"], ["nothing to see"]);
        Assert.NotNull(evidence);
        Assert.Equal("quota exceeded", evidence!.Pattern);
        Assert.Equal("stdout", evidence.Surface);
    }

    [Fact(DisplayName = "T-ERR1-03: no matching rule yields no evidence")]
    public void NoMatchingRuleYieldsNoEvidence()
    {
        var classifier = Classifier((ErrorKind.quota, ["quota exceeded"]));
        Assert.Null(classifier.Match(1, ["something else"], ["another thing"]));
    }

    [Fact(DisplayName = "T-ERR1-04: a successful run yields no evidence")]
    public void SuccessfulRunYieldsNoEvidence()
    {
        var classifier = Classifier((ErrorKind.quota, ["quota exceeded"]));
        Assert.Null(classifier.Match(0, ["quota exceeded"], ["quota exceeded"]));
    }

    [Fact(DisplayName = "T-ERR1-05: the stderr surface wins when both sides carry the signature")]
    public void StderrSurfaceWinsOverStdout()
    {
        var classifier = Classifier((ErrorKind.auth, ["not logged in"]));
        var evidence = classifier.Match(1, ["not logged in"], ["not logged in"]);
        Assert.Equal("stderr", evidence!.Surface);
    }

    [Fact(DisplayName = "T-ERR1-06: the existing classification behaviour is unchanged")]
    public void ClassificationBehaviourIsUnchanged()
    {
        var classifier = Classifier((ErrorKind.quota, ["quota exceeded"]));
        var error = classifier.Classify(1, ["QUOTA EXCEEDED"], []);
        Assert.Equal(ErrorKind.quota, error!.Kind);
        Assert.Equal("cli_failed", error.Code);
        Assert.Null(classifier.Classify(0, ["quota exceeded"], []));
        Assert.Equal(ErrorKind.unknown, classifier.Classify(1, ["unmatched"], [])!.Kind);
    }

    [Fact(DisplayName = "T-ERR1-07: the bounded buffer keeps only the last 200 lines")]
    public void BoundedBufferKeepsTheLast200Lines()
    {
        var buffer = new BoundedLineBuffer();
        for (var index = 0; index < 500; index++) buffer.Add("line " + index);
        Assert.Equal(200, buffer.Lines.Count);
        Assert.Equal("line 300", buffer.Lines[0]);
        Assert.Equal("line 499", buffer.Lines[^1]);
    }

    [Fact(DisplayName = "T-ERR1-08: the bounded buffer drops the oldest lines until 65536 characters hold")]
    public void BoundedBufferHonoursTheCharacterCap()
    {
        var buffer = new BoundedLineBuffer();
        var line = new string('x', 1000);
        for (var index = 0; index < 200; index++) buffer.Add(line);
        // 200 lines of 1000 characters is 200000 characters, so the oldest ones go.
        Assert.True(buffer.CharacterCount <= BoundedLineBuffer.MaxCharacters);
        Assert.Equal(65, buffer.Lines.Count);
        Assert.Equal(65000, buffer.CharacterCount);
    }

    [Fact(DisplayName = "T-ERR1-09: the bounded buffer keeps the tail")]
    public void BoundedBufferKeepsTheTail()
    {
        var buffer = new BoundedLineBuffer();
        for (var index = 0; index < 300; index++) buffer.Add("line " + index);
        Assert.Contains("line 299", buffer.Lines);
        Assert.DoesNotContain("line 0", buffer.Lines);
    }

    [Theory(DisplayName = "T-ERR1-10: both new pattern definitions load through the classifier")]
    [InlineData("error-patterns.agy.json")]
    [InlineData("error-patterns.claude.json")]
    public void NewPatternDefinitionsLoadThroughTheClassifier(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Infrastructure", name);
        Assert.True(File.Exists(path), name + " was not copied to the output directory.");
        var classifier = new CliErrorClassifier(path);
        // The definition validates and the rules are usable.
        var evidence = classifier.Match(1, [], ["quota exceeded"]);
        Assert.NotNull(evidence);
        Assert.Equal(ErrorKind.quota, evidence!.Kind);
    }

    [Theory(DisplayName = "T-ERR1-11: both new pattern files are copied to the test output directory")]
    [InlineData("error-patterns.agy.json")]
    [InlineData("error-patterns.claude.json")]
    public void NewPatternFilesAreCopiedToTheOutputDirectory(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Infrastructure", name);
        Assert.True(File.Exists(path), name + " was not copied to the output directory.");
        Assert.NotEmpty(File.ReadAllText(path));
    }
}
