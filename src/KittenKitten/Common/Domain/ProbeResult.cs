using System.Text.Json.Serialization;

namespace MeOwVERsE.KittenKitten.Common.Domain;

[JsonConverter(typeof(CliKindJsonConverter))]
public enum CliKind { Codex, OpenCode, ClaudeCode, Gemini, Other, Fake, OpenAiCompatible, Antigravity, Manual }

public sealed record ProbeResult
{
    [JsonPropertyName("cliKind")]
    public CliKind CliKind { get; }
    [JsonPropertyName("version")]
    public string Version { get; }
    [JsonPropertyName("authStatus")]
    public string AuthStatus { get; }
    [JsonPropertyName("models")]
    public IReadOnlyList<string> Models { get; }
    [JsonPropertyName("probedAt")]
    public DateTimeOffset ProbedAt { get; }
    [JsonPropertyName("rawSummary")]
    public string RawSummary { get; }
    [JsonIgnore] public AdapterError? Error { get; init; }
    // MV5 does not specify an authStatus vocabulary. Only explicit "valid" grants activation.
    [JsonIgnore]
    public bool IsAuthenticated => AuthStatus == "valid";

    [JsonConstructor]
    public ProbeResult(CliKind cliKind, string version, string authStatus, IReadOnlyList<string> models,
        DateTimeOffset probedAt, string rawSummary)
    {
        if (!Enum.IsDefined(cliKind)) throw new ArgumentOutOfRangeException(nameof(cliKind));
        ArgumentNullException.ThrowIfNull(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(authStatus);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(rawSummary);
        if (models.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Model names must not be empty.", nameof(models));
        CliKind = cliKind; Version = version; AuthStatus = authStatus;
        Models = Array.AsReadOnly(models.ToArray()); ProbedAt = probedAt; RawSummary = rawSummary;
    }
}

public sealed class CliKindJsonConverter() : JsonStringEnumConverter<CliKind>(System.Text.Json.JsonNamingPolicy.CamelCase, false);
