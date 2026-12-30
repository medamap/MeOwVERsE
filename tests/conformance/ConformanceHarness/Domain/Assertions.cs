using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeOwVERsE.Conformance.Domain;

/// <summary>One assertion of a golden fixture.</summary>
public sealed record FixtureAssertion
{
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("op")] public string Op { get; init; } = "";
    [JsonPropertyName("value")] public JsonElement? Value { get; init; }
}

/// <summary>The expectation of a golden fixture case.</summary>
public sealed record FixtureExpectation
{
    [JsonPropertyName("status")] public int Status { get; init; } = 200;
    [JsonPropertyName("headers")] public Dictionary<string, string>? Headers { get; init; }
    [JsonPropertyName("assertions")] public List<FixtureAssertion> Assertions { get; init; } = [];
}

/// <summary>State the harness carries between the cases of one sequence.</summary>
public sealed record SequenceState(
    long? HeadWatermark = null,
    string? LastItemId = null,
    long? LastClaimEpoch = null,
    string? LastExpiresAt = null,
    string? LastPreviousExpiresAt = null);
