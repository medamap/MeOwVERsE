using System.Globalization;
using System.Text.Json;
using MeOwVERsE.Conformance.Domain;

namespace MeOwVERsE.Conformance.Application;

/// <summary>
/// Evaluates the assertions of a golden fixture against an observed response.
/// The assertions are relations, not literal snapshots, so that the same fixture is valid for the
/// C# implementation and for the PHP implementation regardless of the ledger history they built.
/// </summary>
public sealed class AssertionEvaluator
{
    public ComparisonResult Evaluate(FixtureCase sample, FixtureExpectation expectation,
        int observedStatus, IDictionary<string, string> observedHeaders, string observedBody, SequenceState state)
    {
        if (observedStatus != expectation.Status)
            return ComparisonResult.Fail(sample.CaseId, "status_mismatch",
                $"expected status {expectation.Status}, observed {observedStatus}. Body: {Truncate(observedBody ?? string.Empty)}");

        foreach (var (name, expectedValue) in expectation.Headers ?? new Dictionary<string, string>())
        {
            if (!observedHeaders.TryGetValue(name, out var observedValue))
                return ComparisonResult.Fail(sample.CaseId, "header_missing",
                    $"The response does not carry the {name} header.");
            if (!string.Equals(expectedValue, observedValue, StringComparison.OrdinalIgnoreCase))
                return ComparisonResult.Fail(sample.CaseId, "header_mismatch",
                    $"expected {name} {expectedValue}, observed {observedValue}");
        }

        var body = default(JsonElement);
        if (!string.IsNullOrWhiteSpace(observedBody))
        {
            try { body = JsonDocument.Parse(observedBody).RootElement.Clone(); }
            catch (JsonException exception)
            {
                return ComparisonResult.Fail(sample.CaseId, "response_not_json", exception.Message);
            }
        }

        foreach (var assertion in expectation.Assertions)
        {
            var result = EvaluateOne(sample.CaseId, assertion, body, state);
            if (!result.Passed) return result;
        }

        return ComparisonResult.Pass(sample.CaseId);
    }

    private ComparisonResult EvaluateOne(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        switch (assertion.Op)
        {
            case "present":
                return Found(assertion, body, state)
                    ? ComparisonResult.Pass(caseId)
                    : ComparisonResult.Fail(caseId, "path_missing", $"{assertion.Path}: missing in the response.");

            case "absent":
                return Found(assertion, body, state)
                    ? ComparisonResult.Fail(caseId, "path_present", $"{assertion.Path}: unexpected in the response.")
                    : ComparisonResult.Pass(caseId);

            case "null":
                {
                    var observed = Resolve(assertion, body, state);
                    return observed.ValueKind == JsonValueKind.Null
                        ? ComparisonResult.Pass(caseId)
                        : ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: expected null.");
                }

            case "not_null":
                {
                    var observed = Resolve(assertion, body, state);
                    return observed.ValueKind != JsonValueKind.Null && observed.ValueKind != JsonValueKind.Undefined
                        ? ComparisonResult.Pass(caseId)
                        : ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: expected a value.");
                }

            case "equals":
                return EqualsAssertion(caseId, assertion, body, state);

            case "not_equals":
                {
                    var result = EqualsAssertion(caseId, assertion, body, state);
                    return result.Passed
                        ? ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: the value must differ.")
                        : ComparisonResult.Pass(caseId);
                }

            case "integer_gt":
            case "integer_ge":
            case "integer_lt":
            case "integer_le":
                return IntegerAssertion(caseId, assertion, body, state);

            case "timestamp_gt":
            case "timestamp_lt":
            case "timestamp_ge":
            case "timestamp_le":
                return TimestampAssertion(caseId, assertion, body, state);

            case "array_length":
                return ArrayLengthAssertion(caseId, assertion, body, state);

            case "array_contains_entry":
                return MembershipAssertion(caseId, assertion, body, state, expectPresent: true);

            case "array_excludes_entry":
                return MembershipAssertion(caseId, assertion, body, state, expectPresent: false);

            case "array_contains_ticket":
                return TicketMembershipAssertion(caseId, assertion, body, state, expectPresent: true);

            case "array_excludes_ticket":
                return TicketMembershipAssertion(caseId, assertion, body, state, expectPresent: false);

            case "array_contains_slug":
                return SlugMembershipAssertion(caseId, assertion, body, state, expectPresent: true);

            case "array_excludes_slug":
                return SlugMembershipAssertion(caseId, assertion, body, state, expectPresent: false);

            case "entries_ordered_by_watermark":
                return OrderedByWatermarkAssertion(caseId, assertion, body, state);

            case "watermark_increased":
                {
                    if (state.HeadWatermark is not { } previous)
                        return ComparisonResult.Pass(caseId, "no previous watermark to compare with");
                    var observed = HeadWatermark(body);
                    return observed is { } value && value > previous
                        ? ComparisonResult.Pass(caseId)
                        : ComparisonResult.Fail(caseId, "watermark_not_increased",
                            $"the head watermark must be greater than {previous}");
                }

            case "watermark_unchanged":
                {
                    if (state.HeadWatermark is not { } previous)
                        return ComparisonResult.Pass(caseId, "no previous watermark to compare with");
                    var observed = HeadWatermark(body);
                    return observed is { } value && value == previous
                        ? ComparisonResult.Pass(caseId)
                        : ComparisonResult.Fail(caseId, "watermark_changed",
                            $"the head watermark must stay {previous}");
                }

            case "watermark_assigned":
                {
                    var head = HeadWatermark(body);
                    var assigned = Resolve(assertion, body, state);
                    if (assigned.ValueKind != JsonValueKind.Number)
                        return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: a watermark is required.");
                    var value = assigned.GetInt64();
                    if (value <= 0)
                        return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: the watermark must be positive.");
                    if (head is { } headValue && value != headValue)
                        return ComparisonResult.Fail(caseId, "value_mismatch",
                            $"{assertion.Path}: the watermark {value} must equal the head watermark {headValue}.");
                    return ComparisonResult.Pass(caseId);
                }

            default:
                return ComparisonResult.Fail(caseId, "unknown_operator", $"Unknown assertion operator {assertion.Op}.");
        }
    }

    private ComparisonResult EqualsAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind == JsonValueKind.Undefined)
            return ComparisonResult.Fail(caseId, "path_missing", $"{assertion.Path}: missing in the response.");
        var expected = Text(assertion.Value);
        if (expected is null)
            return ComparisonResult.Fail(caseId, "fixture_without_value", $"{assertion.Path}: the assertion has no value.");

        // The expected value may refer to another part of the same response, written as a path.
        if (expected.StartsWith('$'))
        {
            var referenced = ResolvePath(body, expected);
            if (referenced.ValueKind == JsonValueKind.Undefined)
                return ComparisonResult.Fail(caseId, "path_missing", $"{expected}: missing in the response.");
            return SameValue(observed, referenced)
                ? ComparisonResult.Pass(caseId)
                : ComparisonResult.Fail(caseId, "value_mismatch",
                    $"{assertion.Path}: expected {referenced.GetRawText()}, observed {observed.GetRawText()}.");
        }

        // The expected value may refer to the previous case of the same sequence.
        var previous = ResolvePrevious(assertion, expected, state);
        if (previous.ValueKind != JsonValueKind.Undefined)
            return SameValue(observed, previous)
                ? ComparisonResult.Pass(caseId)
                : ComparisonResult.Fail(caseId, "value_mismatch",
                    $"{assertion.Path}: expected {previous.GetRawText()}, observed {observed.GetRawText()}.");

        var literal = JsonValueOf(expected);
        return SameValue(observed, literal)
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "value_mismatch",
                $"{assertion.Path}: expected {literal.GetRawText()}, observed {observed.GetRawText()}.");
    }

    private ComparisonResult IntegerAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Number)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an integer is required.");

        long bound;
        var expected = Text(assertion.Value);
        if (expected is not null && expected.StartsWith('$'))
        {
            var referenced = ResolvePath(body, expected);
            if (referenced.ValueKind != JsonValueKind.Number)
                return ComparisonResult.Fail(caseId, "path_missing", $"{expected}: missing in the response.");
            bound = referenced.GetInt64();
        }
        else if (expected is not null && long.TryParse(expected, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            bound = parsed;
        }
        else if (assertion.Value is { } literal && literal.ValueKind == JsonValueKind.Number)
        {
            bound = literal.GetInt64();
        }
        else
        {
            return ComparisonResult.Fail(caseId, "fixture_without_value", $"{assertion.Path}: the assertion has no bound.");
        }

        var value = observed.GetInt64();
        var satisfied = assertion.Op switch
        {
            "integer_gt" => value > bound,
            "integer_ge" => value >= bound,
            "integer_lt" => value < bound,
            "integer_le" => value <= bound,
            _ => false
        };
        return satisfied
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "value_mismatch",
                $"{assertion.Path}: {value} does not satisfy {assertion.Op} {bound}.");
    }

    /// <summary>
    /// Compares two ISO 8601 instants.
    ///
    /// The lease of the tower is judged by the tower clock (spec 4.3), so the instants the tower
    /// reports are the only ones the suite may compare. The operator reads both instants and
    /// compares them as instants, not as text, so that a different representation of the same
    /// instant does not change the outcome.
    /// </summary>
    private ComparisonResult TimestampAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.String)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: a timestamp is required.");

        var expected = Text(assertion.Value);
        if (expected is null)
            return ComparisonResult.Fail(caseId, "fixture_without_value", $"{assertion.Path}: the assertion has no bound.");

        // The bound may be another instant of the same response, written as a path.
        var bound = expected;
        if (expected.StartsWith('$'))
        {
            var referenced = ResolvePath(body, expected);
            if (referenced.ValueKind != JsonValueKind.String)
                return ComparisonResult.Fail(caseId, "path_missing", $"{expected}: missing in the response.");
            bound = referenced.GetString() ?? "";
        }

        var observedText = observed.GetString() ?? "";
        if (!TryParseInstant(observedText, out var left))
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: {observedText} is not an instant.");
        if (!TryParseInstant(bound, out var right))
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: the bound {bound} is not an instant.");

        var satisfied = assertion.Op switch
        {
            "timestamp_gt" => left > right,
            "timestamp_ge" => left >= right,
            "timestamp_lt" => left < right,
            "timestamp_le" => left <= right,
            _ => false
        };
        return satisfied
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "value_mismatch",
                $"{assertion.Path}: {observed.GetString()} does not satisfy {assertion.Op} {expected}.");
    }

    /// <summary>Reads an ISO 8601 instant, with or without a fractional part and a zone.</summary>
    private static bool TryParseInstant(string text, out DateTimeOffset instant)
    {
        return DateTimeOffset.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out instant);
    }

    private ComparisonResult ArrayLengthAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an array is required.");
        int expected;
        if (assertion.Value is { } literal && literal.ValueKind == JsonValueKind.Number)
            expected = literal.GetInt32();
        else if (Text(assertion.Value) is { } text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            expected = parsed;
        else
            return ComparisonResult.Fail(caseId, "fixture_without_value", $"{assertion.Path}: the assertion has no length.");
        return observed.GetArrayLength() == expected
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "value_mismatch",
                $"{assertion.Path}: expected {expected} items, observed {observed.GetArrayLength()}.");
    }

    private ComparisonResult MembershipAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state, bool expectPresent)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an array is required.");
        var wanted = Text(assertion.Value) ?? "";
        var present = observed.EnumerateArray().Any(entry =>
            entry.TryGetProperty("id", out var id) && string.Equals(id.GetString(), wanted, StringComparison.Ordinal));
        return present == expectPresent
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "membership_mismatch",
                $"{assertion.Path}: the entry {wanted} is {(present ? "present" : "absent")} but the expectation is the opposite.");
    }

    private ComparisonResult OrderedByWatermarkAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an array is required.");
        long? previous = null;
        foreach (var entry in observed.EnumerateArray())
        {
            if (!entry.TryGetProperty("watermark", out var watermark) || watermark.ValueKind != JsonValueKind.Number) continue;
            var value = watermark.GetInt64();
            if (previous is { } last && value <= last)
                return ComparisonResult.Fail(caseId, "order_mismatch",
                    $"{assertion.Path}: the watermark {value} does not follow {last}.");
            previous = value;
        }
        return ComparisonResult.Pass(caseId);
    }

    /// <summary>
    /// Membership of a ticket in an array of projection items.
    ///
    /// The items of the projection carry the identity of the entry they were cut from and the
    /// ticket the entry belongs to. The projection is what the front shows, so the membership of
    /// a ticket in it is the question the security condition of the front asks: a private ticket
    /// must be absent from the unauthenticated view.
    /// </summary>
    private ComparisonResult TicketMembershipAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state, bool expectPresent)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an array is required.");
        var wanted = Text(assertion.Value) ?? "";
        var present = observed.EnumerateArray().Any(entry =>
            entry.TryGetProperty("ticket_id", out var ticket) &&
            string.Equals(ticket.GetString(), wanted, StringComparison.Ordinal));
        return present == expectPresent
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "membership_mismatch",
                $"{assertion.Path}: the ticket {wanted} is {(present ? "present" : "absent")} but the expectation is the opposite.");
    }

    /// <summary>
    /// Membership of a slug in an array of projection nodes or milestones.
    /// </summary>
    private ComparisonResult SlugMembershipAssertion(string caseId, FixtureAssertion assertion, JsonElement body, SequenceState state, bool expectPresent)
    {
        var observed = Resolve(assertion, body, state);
        if (observed.ValueKind != JsonValueKind.Array)
            return ComparisonResult.Fail(caseId, "value_mismatch", $"{assertion.Path}: an array is required.");
        var wanted = Text(assertion.Value) ?? "";
        var present = observed.EnumerateArray().Any(entry =>
            entry.TryGetProperty("slug", out var slug) &&
            string.Equals(slug.GetString(), wanted, StringComparison.Ordinal));
        return present == expectPresent
            ? ComparisonResult.Pass(caseId)
            : ComparisonResult.Fail(caseId, "membership_mismatch",
                $"{assertion.Path}: the slug {wanted} is {(present ? "present" : "absent")} but the expectation is the opposite.");
    }

    /// <summary>Resolves the value at the assertion path. Undefined means the path is absent.</summary>
    private JsonElement Resolve(FixtureAssertion assertion, JsonElement body, SequenceState state)
    {
        if (assertion.Path.StartsWith("previous_", StringComparison.Ordinal))
            return ResolvePrevious(assertion, assertion.Path, state);
        return ResolvePath(body, assertion.Path);
    }

    private bool Found(FixtureAssertion assertion, JsonElement body, SequenceState state) =>
        Resolve(assertion, body, state).ValueKind != JsonValueKind.Undefined;

    /// <summary>Resolves a reference to the previous case of the same sequence.</summary>
    private JsonElement ResolvePrevious(FixtureAssertion assertion, string reference, SequenceState state)
    {
        if (reference == "previous_head")
            return state.HeadWatermark is { } head ? JsonValueOf(head) : default;
        if (reference == "previous_epoch")
            return state.LastClaimEpoch is { } epoch ? JsonValueOf(epoch) : default;
        if (reference == "same_as_previous_item" && assertion.Path == "$.item.id")
            return state.LastItemId is { } item ? JsonValueOf(item) : default;
        if (reference == "same_as_previous_epoch" && assertion.Path == "$.lease.claim_epoch")
            return state.LastClaimEpoch is { } epoch ? JsonValueOf(epoch) : default;
        if (reference == "same_as_previous_expiry" &&
            (assertion.Path == "$.lease.expires_at" || assertion.Path == "$.previous_expires_at"))
            return state.LastExpiresAt is { } expiry ? JsonValueOf(expiry) : default;
        return default;
    }

    /// <summary>Resolves a JSON path of the form $.a.b[0].c. Undefined means the path is absent.</summary>
    internal static JsonElement ResolvePath(JsonElement root, string path)
    {
        if (!path.StartsWith('$')) return default;
        var current = root;
        var index = 1;
        while (index < path.Length)
        {
            if (path[index] == '.')
            {
                index++;
                var start = index;
                while (index < path.Length && path[index] != '.' && path[index] != '[') index++;
                var name = path[start..index];
                if (current.ValueKind != JsonValueKind.Object) return default;
                if (!current.TryGetProperty(name, out current)) return default;
                continue;
            }
            if (path[index] == '[')
            {
                var close = path.IndexOf(']', index);
                if (close < 0) return default;
                var segment = path[(index + 1)..close];
                if (current.ValueKind != JsonValueKind.Array) return default;
                if (!int.TryParse(segment, NumberStyles.Integer, CultureInfo.InvariantCulture, out var item)) return default;
                if (item >= current.GetArrayLength()) return default;
                current = current[item];
                index = close + 1;
                continue;
            }
            return default;
        }
        return current;
    }

    /// <summary>Reads the text of an assertion value. A number is rendered in its invariant form.</summary>
    internal static string? Text(JsonElement? value)
    {
        if (value is not { } element) return null;
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            _ => null
        };
    }

    /// <summary>Builds a JSON value from a literal string, a number or a boolean.</summary>
    internal static JsonElement JsonValueOf(string literal)    {
        if (long.TryParse(literal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            return JsonValueOf(number);
        // A literal that carries a fraction or an exponent is a number and not a string. The
        // clear rate of the vitals is a real number between 0 and 1, and the `equals` operator has
        // to compare it with the number the tower answers.
        if (double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var real)
            && literal.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0)
            return JsonDocument.Parse(real.ToString("R", CultureInfo.InvariantCulture)).RootElement.Clone();
        if (literal is "true" or "false")
            return JsonDocument.Parse(literal).RootElement.Clone();
        return JsonDocument.Parse(JsonSerializer.Serialize(literal)).RootElement.Clone();
    }

    /// <summary>Builds a JSON number.</summary>
    internal static JsonElement JsonValueOf(long value) =>
        JsonDocument.Parse(value.ToString(CultureInfo.InvariantCulture)).RootElement.Clone();

    /// <summary>Shortens a body so a failure message stays readable.</summary>
    private static string Truncate(string body) =>
        body.Length <= 400 ? body : body[..400] + "...";

    private static long? HeadWatermark(JsonElement body) =>        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("head_watermark", out var value) &&
        value.ValueKind == JsonValueKind.Number ? value.GetInt64() : null;

    private static bool SameValue(JsonElement left, JsonElement right)
    {
        if (left.ValueKind != right.ValueKind) return false;
        return left.ValueKind switch
        {
            JsonValueKind.String => string.Equals(left.GetString(), right.GetString(), StringComparison.Ordinal),
            JsonValueKind.Number => left.GetDecimal() == right.GetDecimal(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.Object => left.EnumerateObject().Count() == right.EnumerateObject().Count() &&
                left.EnumerateObject().All(member =>
                    right.TryGetProperty(member.Name, out var other) && SameValue(member.Value, other)),
            JsonValueKind.Array => left.GetArrayLength() == right.GetArrayLength() &&
                left.EnumerateArray().Zip(right.EnumerateArray()).All(pair => SameValue(pair.First, pair.Second)),
            _ => left.GetRawText() == right.GetRawText()
        };
    }
}
