using System.Text.Json;
using MeOwVERsE.Conformance.Domain;

namespace MeOwVERsE.Conformance.Application;

/// <summary>
/// Checks the fixture set against itself. The check needs no tower: it verifies that the recorded
/// canonical forms and digests are the ones the canonical form rules produce, and that the
/// manifest digests match the files on disk.
/// This is the mode that can run before any implementation exists.
/// </summary>
public sealed class FixtureConsistencyChecker(FixtureSetLoader loader)
{
    public IReadOnlyList<ComparisonResult> Check()
    {
        var results = new List<ComparisonResult>();
        results.AddRange(CheckManifest());
        results.AddRange(CheckCanonicalForm());
        results.AddRange(CheckGoldenDigests());
        results.AddRange(CheckGoldenExpectations());
        results.AddRange(CheckRuleDigests());
        return results;
    }

    /// <summary>The assertion operators the harness understands.</summary>
    private static readonly HashSet<string> KnownOperators = new(StringComparer.Ordinal)
    {
        "equals", "not_equals", "present", "absent", "null", "not_null",
        "integer_gt", "integer_ge", "integer_lt", "integer_le",
        "timestamp_gt", "timestamp_ge", "timestamp_lt", "timestamp_le",
        "array_length", "array_contains_entry", "array_excludes_entry",
        "array_contains_ticket", "array_excludes_ticket",
        "array_contains_slug", "array_excludes_slug",
        "entries_ordered_by_watermark", "watermark_increased", "watermark_unchanged", "watermark_assigned"
    };

    /// <summary>Checks that every golden case carries a well formed expectation.</summary>
    private IEnumerable<ComparisonResult> CheckGoldenExpectations()
    {
        foreach (var name in GoldenFixtureFiles.All)
        {
            GoldenFixture fixture;
            try { fixture = loader.Load<GoldenFixture>(name); }
            catch (FileNotFoundException) { continue; }
            foreach (var sample in fixture.Cases)
            {
                if (sample.Expect is null)
                {
                    yield return ComparisonResult.Fail(sample.CaseId, "fixture_without_expectation",
                        "The golden case carries no expectation.");
                    continue;
                }
                if (sample.Expect.Assertions.Count == 0)
                {
                    yield return ComparisonResult.Fail(sample.CaseId, "fixture_without_assertion",
                        "The golden case carries no assertion.");
                    continue;
                }
                foreach (var assertion in sample.Expect.Assertions)
                {
                    if (!KnownOperators.Contains(assertion.Op))
                    {
                        yield return ComparisonResult.Fail(sample.CaseId, "unknown_operator",
                            $"The assertion {assertion.Path} uses the unknown operator {assertion.Op}.");
                        continue;
                    }
                    if (assertion.Op is not ("present" or "absent" or "null" or "not_null" or
                        "watermark_increased" or "watermark_unchanged" or "watermark_assigned" or
                        "entries_ordered_by_watermark") && assertion.Value is null)
                    {
                        yield return ComparisonResult.Fail(sample.CaseId, "fixture_without_value",
                            $"The assertion {assertion.Path} carries no value.");
                        continue;
                    }
                    yield return ComparisonResult.Pass($"{sample.CaseId}.{assertion.Path}");
                }
            }
        }
    }

    private IEnumerable<ComparisonResult> CheckManifest()
    {
        var manifest = loader.LoadManifest();
        if (manifest is null)
        {
            yield return ComparisonResult.Fail("manifest.missing", "manifest_missing", "manifest.json was not found.");
            yield break;
        }

        foreach (var file in manifest.Files)
        {
            var path = Path.Combine(loader.Root, file.Name);
            if (!File.Exists(path))
            {
                yield return ComparisonResult.Fail($"manifest.{file.Name}", "fixture_file_missing",
                    $"The manifest lists {file.Name} but the file is absent.");
                continue;
            }
            var digest = FileDigest(path);
            if (!string.Equals(digest, file.Sha256, StringComparison.OrdinalIgnoreCase))
                yield return ComparisonResult.Fail($"manifest.{file.Name}", "manifest_digest_mismatch",
                    $"expected sha256 {file.Sha256}, observed {digest}");
            else
                yield return ComparisonResult.Pass($"manifest.{file.Name}");
        }
    }

    private IEnumerable<ComparisonResult> CheckCanonicalForm()
    {
        var fixture = loader.Load<CanonicalFixture>("entries.canonical.json");
        foreach (var sample in fixture.Cases)
        {
            var canonical = CanonicalJson.Serialize(sample.Entry.Payload);
            if (!string.Equals(canonical, sample.CanonicalPayload, StringComparison.Ordinal))
            {
                yield return ComparisonResult.Fail(sample.CaseId, "canonical_form_mismatch",
                    $"expected {sample.CanonicalPayload}, observed {canonical}");
                continue;
            }
            var digest = CanonicalJson.Sha256(sample.Entry.Payload);
            if (!string.Equals(digest, sample.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                yield return ComparisonResult.Fail(sample.CaseId, "sha256_mismatch",
                    $"expected sha256 {sample.Sha256}, observed {digest}");
                continue;
            }
            yield return ComparisonResult.Pass(sample.CaseId);
        }

        foreach (var sample in fixture.OrderingCases)
        {
            var canonical = CanonicalJson.Serialize(sample.PayloadA);
            if (!string.Equals(canonical, sample.CanonicalPayload, StringComparison.Ordinal))
            {
                yield return ComparisonResult.Fail(sample.CaseId, "canonical_form_mismatch",
                    $"expected {sample.CanonicalPayload}, observed {canonical}");
                continue;
            }
            if (sample.PayloadB is { } second)
            {
                var secondCanonical = CanonicalJson.Serialize(second);
                var differs = !string.Equals(canonical, secondCanonical, StringComparison.Ordinal);
                var expectedDiffers = sample.CaseId.Contains("array_order", StringComparison.Ordinal);
                if (differs != expectedDiffers)
                {
                    yield return ComparisonResult.Fail(sample.CaseId, "ordering_expectation_mismatch",
                        $"The two payloads are {(differs ? "different" : "identical")} in canonical form.");
                    continue;
                }
            }
            yield return ComparisonResult.Pass(sample.CaseId);
        }
    }

    private IEnumerable<ComparisonResult> CheckGoldenDigests()
    {
        foreach (var name in GoldenFixtureFiles.All)
        {
            GoldenFixture fixture;
            try { fixture = loader.Load<GoldenFixture>(name); }
            catch (FileNotFoundException) { continue; }
            foreach (var sample in fixture.Cases)
            {
                // A case whose type declares a deliberate digest defect must keep a digest that
                // does not match the payload. The consistency check verifies that it indeed does
                // not match, so the case cannot silently become a valid one.
                if (sample.CaseType is "hash_mismatch")
                {
                    var declared = sample.Request?.Body;
                    if (declared is not { } body || body.ValueKind != JsonValueKind.Object ||
                        !body.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    {
                        yield return ComparisonResult.Fail(sample.CaseId, "fixture_without_entries",
                            "The hash mismatch case carries no entry to mismatch.");
                        continue;
                    }
                    var entry = entries.EnumerateArray().FirstOrDefault();
                    if (entry.ValueKind != JsonValueKind.Object ||
                        !entry.TryGetProperty("payload", out var mismatchPayload) ||
                        !entry.TryGetProperty("sha256", out var mismatchDigest))
                    {
                        yield return ComparisonResult.Fail(sample.CaseId, "fixture_without_entries",
                            "The hash mismatch case carries no digest to mismatch.");
                        continue;
                    }
                    if (string.Equals(CanonicalJson.Sha256(mismatchPayload), mismatchDigest.GetString(), StringComparison.OrdinalIgnoreCase))
                    {
                        yield return ComparisonResult.Fail(sample.CaseId, "sha256_mismatch",
                            "The hash mismatch case must declare a digest that does not match its payload.");
                        continue;
                    }
                    yield return ComparisonResult.Pass(sample.CaseId, "the declared digest is deliberately wrong");
                    continue;
                }

                foreach (var entry in EntriesOf(sample))
                {
                    var digest = CanonicalJson.Sha256(entry.Payload);
                    if (!string.Equals(digest, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        yield return ComparisonResult.Fail($"{sample.CaseId}", "sha256_mismatch",
                            $"entry {entry.Id}: expected sha256 {entry.Sha256}, observed {digest}");
                }
                if (sample.ResultingEntry is { } resulting)
                {
                    var digest = CanonicalJson.Sha256(resulting.Payload);
                    if (resulting.Sha256 is not null &&
                        !string.Equals(digest, resulting.Sha256, StringComparison.OrdinalIgnoreCase))
                        yield return ComparisonResult.Fail($"{sample.CaseId}", "sha256_mismatch",
                            $"resulting entry {resulting.Id}: expected sha256 {resulting.Sha256}, observed {digest}");
                }
            }
            if (fixture.Setup?.Body is { } setupBody)
            {
                foreach (var entry in EntriesOfBody(setupBody))
                {
                    var digest = CanonicalJson.Sha256(entry.Payload);
                    if (!string.Equals(digest, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                        yield return ComparisonResult.Fail("setup", "sha256_mismatch",
                            $"entry {entry.Id}: expected sha256 {entry.Sha256}, observed {digest}");
                }
            }
        }
    }

    private IEnumerable<ComparisonResult> CheckRuleDigests()
    {
        RuleFixture fixture;
        try { fixture = loader.Load<RuleFixture>("rules.cases.json"); }
        catch (FileNotFoundException) { yield break; }
        foreach (var sample in fixture.Cases.Concat(fixture.DomainFrozenCases))
            foreach (var result in CheckEntries(sample.CaseId, sample.Request?.Body)) yield return result;
        if (fixture.Setup?.Body is { } setupBody)
            foreach (var result in CheckEntries("rule.setup", setupBody)) yield return result;
    }

    /// <summary>Checks the digests of the entries of a request body.</summary>
    private static IEnumerable<ComparisonResult> CheckEntries(string caseId, JsonElement? body)
    {
        if (body is not { } value || value.ValueKind != JsonValueKind.Object) yield break;
        if (!value.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) yield break;
        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("payload", out var payload)) continue;
            if (!entry.TryGetProperty("sha256", out var declared) || declared.ValueKind != JsonValueKind.String) continue;
            var digest = CanonicalJson.Sha256(payload);
            var id = entry.TryGetProperty("id", out var idValue) ? idValue.GetString() : "";
            if (!string.Equals(digest, declared.GetString(), StringComparison.OrdinalIgnoreCase))
                yield return ComparisonResult.Fail(caseId, "sha256_mismatch",
                    $"entry {id}: expected sha256 {declared.GetString()}, observed {digest}");
        }
    }

    private static IEnumerable<FixtureEntry> EntriesOf(FixtureCase sample)
    {
        foreach (var entry in EntriesOfBody(sample.Request?.Body)) yield return entry;
        if (sample.ResultingEntry is not null) yield return sample.ResultingEntry;
    }

    private static IEnumerable<FixtureEntry> EntriesOfBody(JsonElement? body)
    {
        if (body is not { } value || value.ValueKind != JsonValueKind.Object) yield break;
        if (!value.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) yield break;
        foreach (var entry in entries.EnumerateArray())
            yield return new FixtureEntry
            {
                Id = entry.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                Kind = entry.TryGetProperty("kind", out var kind) ? kind.GetString() ?? "" : "",
                Payload = entry.TryGetProperty("payload", out var payload) ? payload : default,
                Sha256 = entry.TryGetProperty("sha256", out var digest) ? digest.GetString() : null
            };
    }

    internal static string FileDigest(string path) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
}
