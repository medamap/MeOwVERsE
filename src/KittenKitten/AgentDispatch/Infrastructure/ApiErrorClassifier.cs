using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Offline contract mapping only; does not parse responses or send/retry HTTP.</summary>
public sealed class ApiErrorClassifier : IApiErrorClassifier
{
    private sealed record Rule(ErrorKind Kind, int[] Statuses, int? StatusMin, int? StatusMax,
        string[] Codes, bool RequiresCode);
    private sealed record Definition(int Version, Rule[] Rules);
    private readonly Rule[] rules;

    public ApiErrorClassifier(string? definitionPath = null)
    {
        var definition = JsonSerializer.Deserialize<Definition>(File.ReadAllText(definitionPath ??
            Path.Combine(AppContext.BaseDirectory, "Infrastructure", "error-patterns.api.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (definition is not { Version: 1, Rules: not null } || definition.Rules.Any(r =>
            !Enum.IsDefined(r.Kind) || r.Statuses is null || r.Codes is null || r.Codes.Any(string.IsNullOrWhiteSpace) ||
            r.StatusMin.HasValue != r.StatusMax.HasValue || r.StatusMin > r.StatusMax ||
            (r.RequiresCode && r.Codes.Length == 0) || (!r.RequiresCode && r.StatusMin is null && r.Statuses.Length == 0)))
            throw new InvalidDataException("Invalid API error classification definition.");
        rules = definition.Rules;
    }

    public AdapterError Classify(ApiFailure failure)
    {
        var kind = failure.TransportFailure || failure.TimedOut ? ErrorKind.network :
            rules.FirstOrDefault(r =>
                ((r.StatusMin is null && r.Statuses.Length == 0) ||
                    (failure.HttpStatus is { } status && (r.Statuses.Contains(status) ||
                        (status >= r.StatusMin && status <= r.StatusMax)))) &&
                (!r.RequiresCode || r.Codes.Contains(failure.ApiCode, StringComparer.OrdinalIgnoreCase)))?.Kind
                ?? ErrorKind.unknown;
        var evidence = failure.SanitizedEvidenceTail;
        return new("api_failed", kind, "API request failed.", evidence.Length == 0 ? null : evidence.Length > 8192 ? evidence[^8192..] : evidence);
    }
}
