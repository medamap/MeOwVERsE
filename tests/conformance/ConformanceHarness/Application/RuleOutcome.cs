using System.Text.Json;
using MeOwVERsE.Conformance.Domain;
using MeOwVERsE.Conformance.Infrastructure;

namespace MeOwVERsE.Conformance.Application;

/// <summary>
/// Evaluates a rule case. The rule cases assert decisions rather than whole bodies, so they need
/// their own comparison rules.
/// </summary>
public static class RuleOutcome
{
    public static ComparisonResult Evaluate(RuleCase sample, HttpExchange exchange, JsonElement expected)
    {
        var expectedStatus = expected.TryGetProperty("http_status", out var status) ? status.GetInt32() : 200;
        if (exchange.Status != expectedStatus)
            return ComparisonResult.Fail(sample.CaseId, "status_mismatch",
                $"expected status {expectedStatus}, observed {exchange.Status}");

        JsonElement body;
        try { body = JsonDocument.Parse(exchange.Body).RootElement.Clone(); }
        catch (JsonException exception)
        {
            return ComparisonResult.Fail(sample.CaseId, "response_not_json", exception.Message);
        }

        if (expected.TryGetProperty("results", out var expectedResults) && expectedResults.ValueKind == JsonValueKind.Array)
            return CompareResults(sample, expectedResults, body);

        if (expected.TryGetProperty("value", out var expectedValue))
        {
            if (!body.TryGetProperty("value", out var observedValue))
                return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.value: missing in the response.");
            if (!string.Equals(expectedValue.GetString(), observedValue.GetString(), StringComparison.Ordinal))
                return ComparisonResult.Fail(sample.CaseId, "value_mismatch",
                    $"$.value: expected {expectedValue.GetString()}, observed {observedValue.GetString()}.");
        }

        if (expected.TryGetProperty("visible", out var expectedVisible))
        {
            if (!body.TryGetProperty("visible", out var observedVisible))
                return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.visible: missing in the response.");
            if (expectedVisible.GetBoolean() != observedVisible.GetBoolean())
                return ComparisonResult.Fail(sample.CaseId, "value_mismatch",
                    $"$.visible: expected {expectedVisible.GetBoolean()}, observed {observedVisible.GetBoolean()}.");
        }

        if (expected.TryGetProperty("item_is_null", out var itemNull))
        {
            var observed = body.TryGetProperty("item", out var item) && item.ValueKind != JsonValueKind.Null;
            if (itemNull.GetBoolean() != !observed)
                return ComparisonResult.Fail(sample.CaseId, "value_mismatch",
                    $"$.item nullness does not match the expectation.");
        }

        if (expected.TryGetProperty("lease_is_null", out var leaseNull))
        {
            var observed = body.TryGetProperty("lease", out var lease) && lease.ValueKind != JsonValueKind.Null;
            if (leaseNull.GetBoolean() != !observed)
                return ComparisonResult.Fail(sample.CaseId, "value_mismatch",
                    $"$.lease nullness does not match the expectation.");
        }

        if (expected.TryGetProperty("includes_ticket_ids", out var includesTickets))
            return CompareTicketMembership(sample, body, includesTickets, expected, include: true);

        if (expected.TryGetProperty("excludes_ticket_ids", out var excludesTickets))
            return CompareTicketMembership(sample, body, excludesTickets, expected, include: false);

        if (expected.TryGetProperty("includes_domain_ids", out var includesDomains))
            return CompareDomainMembership(sample, body, includesDomains, expected, include: true);

        if (expected.TryGetProperty("excludes_domain_ids", out var excludesDomains))
            return CompareDomainMembership(sample, body, excludesDomains, expected, include: false);

        if (expected.TryGetProperty("includes_kinds", out var includesKinds))
            return CompareKindMembership(sample, body, includesKinds, include: true);

        return ComparisonResult.Pass(sample.CaseId);
    }

    private static ComparisonResult CompareResults(RuleCase sample, JsonElement expectedResults, JsonElement body)
    {
        if (!body.TryGetProperty("results", out var observedResults) || observedResults.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.results: missing in the response.");
        var expectedItems = expectedResults.EnumerateArray().ToArray();
        var observedItems = observedResults.EnumerateArray().ToArray();
        if (expectedItems.Length != observedItems.Length)
            return ComparisonResult.Fail(sample.CaseId, "array_length_mismatch",
                $"$.results: expected {expectedItems.Length} items, observed {observedItems.Length}.");
        for (var index = 0; index < expectedItems.Length; index++)
        {
            var expectedItem = expectedItems[index];
            var observedItem = observedItems[index];
            foreach (var member in expectedItem.EnumerateObject())
            {
                if (!observedItem.TryGetProperty(member.Name, out var observedMember))
                    return ComparisonResult.Fail(sample.CaseId, "member_missing",
                        $"$.results[{index}].{member.Name}: missing in the response.");
                if (!JsonEquals(member.Value, observedMember))
                    return ComparisonResult.Fail(sample.CaseId, "value_mismatch",
                        $"$.results[{index}].{member.Name}: expected {member.Value.GetRawText()}, observed {observedMember.GetRawText()}.");
            }
        }
        return ComparisonResult.Pass(sample.CaseId);
    }

    private static ComparisonResult CompareTicketMembership(RuleCase sample, JsonElement body, JsonElement ids, JsonElement expected, bool include)
    {
        if (!body.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.entries: missing in the response.");
        var observed = entries.EnumerateArray()
            .Select(entry => entry.TryGetProperty("ticket_id", out var ticket) ? ticket.GetString() : null)
            .Where(ticket => ticket is not null).ToHashSet(StringComparer.Ordinal);
        foreach (var id in ids.EnumerateArray())
        {
            var value = id.GetString() ?? "";
            var present = observed.Contains(value);
            if (include && !present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The ticket {value} is expected in the scoped pull but is absent.");
            if (!include && present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The ticket {value} is expected to be filtered out of the scoped pull but is present.");
        }
        return ComparisonResult.Pass(sample.CaseId);
    }

    private static ComparisonResult CompareDomainMembership(RuleCase sample, JsonElement body, JsonElement ids, JsonElement expected, bool include)
    {
        if (!body.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.entries: missing in the response.");
        var observed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object) continue;
            if (payload.TryGetProperty("domain_id", out var domainId) && domainId.GetString() is { } value)
                observed.Add(value);
        }
        foreach (var id in ids.EnumerateArray())
        {
            var value = id.GetString() ?? "";
            var present = observed.Contains(value);
            if (include && !present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The domain {value} is expected in the scoped pull but is absent.");
            if (!include && present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The domain {value} is expected to be filtered out of the scoped pull but is present.");
        }
        return ComparisonResult.Pass(sample.CaseId);
    }

    private static ComparisonResult CompareKindMembership(RuleCase sample, JsonElement body, JsonElement kinds, bool include)
    {
        if (!body.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(sample.CaseId, "member_missing", "$.entries: missing in the response.");
        var observed = entries.EnumerateArray()
            .Select(entry => entry.TryGetProperty("kind", out var kind) ? kind.GetString() : null)
            .Where(kind => kind is not null).ToHashSet(StringComparer.Ordinal);
        foreach (var kind in kinds.EnumerateArray())
        {
            var value = kind.GetString() ?? "";
            var present = observed.Contains(value);
            if (include && !present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The kind {value} is expected in the scoped pull but is absent.");
            if (!include && present)
                return ComparisonResult.Fail(sample.CaseId, "scope_membership_mismatch",
                    $"The kind {value} is expected to be filtered out of the scoped pull but is present.");
        }
        return ComparisonResult.Pass(sample.CaseId);
    }

    private static bool JsonEquals(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => left.GetDecimal() == right.GetDecimal(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.Object => left.EnumerateObject().Count() == right.EnumerateObject().Count() &&
                left.EnumerateObject().All(member =>
                    right.TryGetProperty(member.Name, out var other) && JsonEquals(member.Value, other)),
            JsonValueKind.Array => left.GetArrayLength() == right.GetArrayLength() &&
                left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => JsonEquals(pair.First, pair.Second)),
            _ => left.GetRawText() == right.GetRawText()
        };
    }
}
