using System.Text.Json.Serialization;

namespace MeOwVERsE.Conformance.Application;

/// <summary>The outcome of a conformance run.</summary>
public sealed record ConformanceReport(
    [property: JsonPropertyName("base_url")] string BaseUrl,
    [property: JsonPropertyName("checked")] int Checked,
    [property: JsonPropertyName("passed")] int Passed,
    [property: JsonPropertyName("failed")] int Failed,
    [property: JsonPropertyName("results")] IReadOnlyList<CaseReport> Results)
{
    public static ConformanceReport Create(string baseUrl, IReadOnlyList<ComparisonResult> results) => new(
        baseUrl,
        results.Count,
        results.Count(result => result.Passed),
        results.Count(result => !result.Passed),
        results.Select(result => new CaseReport(result.CaseId, result.Passed, result.Failure, result.Detail)).ToArray());
}

/// <summary>The outcome of a single case.</summary>
public sealed record CaseReport(
    [property: JsonPropertyName("case_id")] string CaseId,
    [property: JsonPropertyName("passed")] bool Passed,
    [property: JsonPropertyName("failure")] string? Failure,
    [property: JsonPropertyName("detail")] string? Detail);
