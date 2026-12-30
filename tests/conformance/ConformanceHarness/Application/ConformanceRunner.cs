using System.Text.Json;
using MeOwVERsE.Conformance.Domain;
using MeOwVERsE.Conformance.Infrastructure;

namespace MeOwVERsE.Conformance.Application;

/// <summary>Credentials and repository settings of the tower under test.</summary>
public sealed record TowerSettings
{
    public required string BaseUrl { get; init; }
    public string Repository { get; init; } = "cscp";
    public string? Token { get; init; }
    public Dictionary<string, string> ScopeTokens { get; init; } = new(StringComparer.Ordinal);
    public string Version { get; init; } = "v1";
}

/// <summary>Runs the conformance suite against a tower under test.</summary>
public sealed class ConformanceRunner(FixtureSetLoader loader, ITowerTransport transport, TowerSettings settings)
{
    private readonly AssertionEvaluator _evaluator = new();

    public async Task<ConformanceReport> RunAsync(CancellationToken cancellationToken)
    {
        var results = new List<ComparisonResult>();
        // Cases that belong to the same sequence run in order against the same tower, so the
        // sequence state carries the observations the assertions compare against.
        var states = new Dictionary<string, SequenceState>(StringComparer.Ordinal);

        foreach (var name in GoldenFixtureFiles.All)
        {
            GoldenFixture fixture;
            try { fixture = loader.Load<GoldenFixture>(name); }
            catch (FileNotFoundException) { continue; }

            // Each golden fixture owns a repository, so the state it declares is the whole ledger
            // its cases observe. The repository is a ledger of its own in the tower.
            var fixtureSettings = settings with { Repository = fixture.Repository ?? settings.Repository };
            if (fixture.Setup is { } fixtureSetup)
            {
                var setupResult = await PushSetupAsync(fixtureSetup, fixtureSettings, cancellationToken).ConfigureAwait(false);
                if (!setupResult.Passed) results.Add(setupResult);
            }

            foreach (var sample in fixture.Cases)
            {
                if (sample.Request is null || sample.Expect is null) continue;
                var key = sample.Sequence ?? sample.CaseId;
                var state = states.TryGetValue(key, out var known) ? known : new SequenceState();

                // A case may need the tower to be in a particular state before it runs.
                if (sample.Before is { } before)
                {
                    try
                    {
                        await transport.SendAsync(before, TokenFor(before, sample.Scope), cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                    {
                        results.Add(ComparisonResult.Fail(sample.CaseId, "transport_error", exception.Message));
                        continue;
                    }
                }

                var request = SubstitutePlaceholders(sample.Request, state);
                var token = TokenFor(request, sample.Scope);
                HttpExchange exchange;
                try
                {
                    exchange = await transport.SendAsync(request, token, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
                {
                    results.Add(ComparisonResult.Fail(sample.CaseId, "transport_error", exception.Message));
                    continue;
                }
                var result = _evaluator.Evaluate(sample, sample.Expect!, exchange.Status,
                    exchange.Headers.ToDictionary(header => header.Key, header => header.Value, StringComparer.OrdinalIgnoreCase),
                    exchange.Body, state);
                results.Add(result);
                if (sample.Sequence is not null)
                    states[key] = NextState(exchange, state);
            }
        }

        RuleFixture rules;
        try { rules = loader.Load<RuleFixture>("rules.cases.json"); }
        catch (FileNotFoundException) { rules = new RuleFixture(); }

        // The rule cases run against the repository the fixture names. It is a ledger of its own,
        // so the state the fixture declares is the whole ledger the cases observe.
        var ruleRepository = rules.Repository ?? settings.Repository;
        var ruleSettings = settings with { Repository = ruleRepository };

        // The rule cases run against a tower that holds the state the fixture describes.
        if (rules.Setup is { } setup)
        {
            var setupResult = await PushSetupAsync(setup, ruleSettings, cancellationToken).ConfigureAwait(false);
            if (!setupResult.Passed) results.Add(setupResult);
        }

        foreach (var sample in rules.Cases.Concat(rules.DomainFrozenCases))
            results.Add(await RunRuleAsync(sample, ruleSettings, cancellationToken).ConfigureAwait(false));

        return new ConformanceReport(settings.BaseUrl, results.Count,
            results.Count(result => result.Passed), results.Count(result => !result.Passed),
            results.Select(result => new CaseReport(result.CaseId, result.Passed, result.Failure, result.Detail)).ToArray());
    }

    /// <summary>Pushes the state the rule cases depend on. A rejected setup entry fails the run.</summary>
    private async Task<ComparisonResult> PushSetupAsync(RuleSetup setup, TowerSettings settings, CancellationToken cancellationToken)
    {
        var request = new FixtureRequest
        {
            Method = setup.Method,
            Path = setup.Path,
            Body = setup.Body
        };
        HttpExchange exchange;
        try
        {
            exchange = await transport.SendAsync(request, TokenFor(setup.Scope), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return ComparisonResult.Fail("rule.setup", "transport_error", exception.Message);
        }
        if (exchange.Status != 200)
            return ComparisonResult.Fail("rule.setup", "status_mismatch",
                $"the setup push returned {exchange.Status}");

        try
        {
            using var document = JsonDocument.Parse(exchange.Body);
            if (document.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var result in results.EnumerateArray())
                {
                    if (result.TryGetProperty("status", out var status) && status.GetString() == "rejected")
                    {
                        var id = result.TryGetProperty("id", out var idValue) ? idValue.GetString() : "";
                        var reason = result.TryGetProperty("reason", out var reasonValue) ? reasonValue.GetString() : "";
                        return ComparisonResult.Fail("rule.setup", "setup_rejected",
                            $"the setup entry {id} was rejected with reason {reason}.");
                    }
                }
            }
        }
        catch (JsonException exception)
        {
            return ComparisonResult.Fail("rule.setup", "response_not_json", exception.Message);
        }
        return ComparisonResult.Pass("rule.setup");
    }

    private async Task<ComparisonResult> RunRuleAsync(RuleCase sample, TowerSettings settings, CancellationToken cancellationToken)
    {
        var request = sample.Request;
        if (request is null) return ComparisonResult.Fail(sample.CaseId, "fixture_without_request", "The rule case has no request.");
        var token = TokenFor(request.Scope);
        var probe = new FixtureRequest
        {
            Method = request.Method,
            Path = request.Path,
            Body = request.Body
        };
        // A visibility probe carries the rule set it must be evaluated against. The rules travel
        // in the query so the tower evaluates them the same way it evaluates the rules it holds
        // as ledger entries.
        if (request.Rules is { } rules && rules.ValueKind == JsonValueKind.Array)
            probe = probe with { Path = AppendQuery(probe.Path, "rules", rules.GetRawText()) };
        if (request.Subject is { } subject)
            probe = probe with { Path = AppendQuery(probe.Path, "subject", JsonSerializer.Serialize(subject)) };

        HttpExchange exchange;
        try
        {
            exchange = await transport.SendAsync(probe, token, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return ComparisonResult.Fail(sample.CaseId, "transport_error", exception.Message);
        }

        if (sample.Expected is not { } expected || expected.ValueKind != JsonValueKind.Object)
            return ComparisonResult.Fail(sample.CaseId, "fixture_without_expectation", "The rule case has no expectation.");
        if (exchange.Status == 0)
            return ComparisonResult.Fail(sample.CaseId, "not_executed", "The rule case was not executed against a tower.");

        return RuleOutcome.Evaluate(sample, exchange, expected);
    }

    /// <summary>Replaces the placeholders a fixture uses for values the harness must supply.</summary>
    private static FixtureRequest SubstitutePlaceholders(FixtureRequest request, SequenceState state)
    {
        var path = request.Path;
        if (path.Contains("since=previous_head", StringComparison.Ordinal))
        {
            var since = state.HeadWatermark?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "0";
            path = path.Replace("since=previous_head", $"since={since}", StringComparison.Ordinal);
        }
        return request with { Path = path };
    }

    /// <summary>Records the observations the next case of the sequence compares against.</summary>
    private static SequenceState NextState(HttpExchange exchange, SequenceState state)
    {
        var head = state.HeadWatermark;
        var itemId = state.LastItemId;
        var epoch = state.LastClaimEpoch;
        var expiresAt = state.LastExpiresAt;
        var previousExpiresAt = state.LastPreviousExpiresAt;
        if (string.IsNullOrWhiteSpace(exchange.Body)) return new SequenceState(head, itemId, epoch, expiresAt, previousExpiresAt);
        try
        {
            using var document = JsonDocument.Parse(exchange.Body);
            var body = document.RootElement;
            if (body.TryGetProperty("head_watermark", out var watermark) && watermark.ValueKind == JsonValueKind.Number)
                head = watermark.GetInt64();
            if (body.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object &&
                item.TryGetProperty("id", out var id))
                itemId = id.GetString();
            if (body.TryGetProperty("lease", out var lease) && lease.ValueKind == JsonValueKind.Object)
            {
                if (lease.TryGetProperty("claim_epoch", out var claimEpoch) && claimEpoch.ValueKind == JsonValueKind.Number)
                    epoch = claimEpoch.GetInt64();
                if (lease.TryGetProperty("expires_at", out var expiry))
                    expiresAt = expiry.GetString();
            }
            // The lease extension reports the deadline it moved from, so that the suite can tell
            // that the deadline really moved.
            if (body.TryGetProperty("previous_expires_at", out var previous) && previous.ValueKind == JsonValueKind.String)
                previousExpiresAt = previous.GetString();
        }
        catch (JsonException)
        {
            // A response that is not JSON carries no observation to record.
        }
        return new SequenceState(head, itemId, epoch, expiresAt, previousExpiresAt);
    }

    private string? TokenFor(string? scope)
    {
        if (scope is null) return settings.Token;
        return settings.ScopeTokens.TryGetValue(scope, out var scoped) ? scoped : settings.Token;
    }

    private string? TokenFor(FixtureRequest request, string? caseScope = null)
    {
        // A fixture that names a token in its headers uses that token, so that a case can probe
        // the behaviour of an invalid token.
        if (request.Headers is not null)
            foreach (var (name, value) in request.Headers)
                if (name.Equals("authorization", StringComparison.OrdinalIgnoreCase) &&
                    value.StartsWith("Bearer ", StringComparison.Ordinal))
                    return value["Bearer ".Length..].Trim();
        return TokenFor(caseScope ?? request.Scope);
    }

    /// <summary>Appends a query parameter to a path, keeping the parameters already present.</summary>
    internal static string AppendQuery(string path, string name, string value)
    {
        var separator = path.Contains('?') ? "&" : "?";
        return path + separator + name + "=" + Uri.EscapeDataString(value);
    }
}
