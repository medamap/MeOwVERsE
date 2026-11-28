using MeOwVERsE.KittenKitten.Common.Domain;
using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Rules are ordered literal, case-insensitive matches, loaded from a versioned artifact.</summary>
public sealed class CliErrorClassifier
{
    private sealed record Rule(ErrorKind Kind, string[] Patterns);
    private sealed record Definition(int Version, Rule[] Rules);
    private readonly Rule[] rules;

    /// <summary>The matched rule, the exact pattern that matched, and the surface it was seen on.</summary>
    public sealed record Evidence(ErrorKind Kind, string Pattern, string Surface)
    {
        /// <summary>The surface a signature was seen on.</summary>
        public const string StderrSurface = "stderr";

        /// <summary>The surface a signature was seen on.</summary>
        public const string StdoutSurface = "stdout";
    }

    public CliErrorClassifier(string? definitionPath = null)
    {
        var definition = JsonSerializer.Deserialize<Definition>(File.ReadAllText(definitionPath ??
            Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Missing classification definition.");
        if (definition.Version != 1 || definition.Rules is null || definition.Rules.Any(rule =>
            !Enum.IsDefined(rule.Kind) || rule.Patterns is null || rule.Patterns.Length == 0 ||
            rule.Patterns.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidDataException("Invalid classification definition.");
        rules = definition.Rules;
    }

    public AdapterError? Classify(int? exitCode, IEnumerable<string> standardOutput,
        IEnumerable<string> standardError, bool protocolFailure = false)
    {
        // Successful work may mention error words. Only failed executions are classified.
        if (exitCode == 0 && !protocolFailure) return null;
        var evidence = string.Join('\n', standardOutput.Concat(standardError));
        var kind = rules.FirstOrDefault(rule => rule.Patterns.Any(pattern =>
            evidence.Contains(pattern, StringComparison.OrdinalIgnoreCase)))?.Kind ?? ErrorKind.unknown;
        return new AdapterError("cli_failed", kind, "CLI execution or protocol failed.",
            evidence.Length == 0 ? null : evidence.Length > 8192 ? evidence[^8192..] : evidence);
    }

    /// <summary>
    /// The evidence behind a classification: which rule matched, the exact pattern that
    /// matched, and the surface it was seen on. Returns null when the run did not fail or
    /// when no rule matched, so an unclassified failure never wears a classified face.
    /// </summary>
    public Evidence? Match(int? exitCode, IEnumerable<string> standardOutput,
        IEnumerable<string> standardError, bool protocolFailure = false)
    {
        // Successful work may mention error words. Only failed executions are classified.
        if (exitCode == 0 && !protocolFailure) return null;
        var output = standardOutput as ICollection<string> ?? standardOutput.ToArray();
        var stderr = standardError as ICollection<string> ?? standardError.ToArray();
        foreach (var rule in rules)
            foreach (var pattern in rule.Patterns)
            {
                // The stderr side is the main home of a CLI failure signature, so it is checked first.
                if (stderr.Any(line => line.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
                    return new Evidence(rule.Kind, pattern, Evidence.StderrSurface);
                if (output.Any(line => line.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
                    return new Evidence(rule.Kind, pattern, Evidence.StdoutSurface);
            }
        return null;
    }

    internal static string? EvidenceTail(IEnumerable<string> output, IEnumerable<string> stderr)
    {
        var evidence = string.Join('\n', output.Concat(stderr));
        return evidence.Length == 0 ? null : evidence.Length > 8192 ? evidence[^8192..] : evidence;
    }
}
