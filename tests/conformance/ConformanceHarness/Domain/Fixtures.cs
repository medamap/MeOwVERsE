using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeOwVERsE.Conformance.Domain;

/// <summary>Common envelope of every fixture file. The version fields are the fixture set contract.</summary>
public record FixtureEnvelope
{
    [JsonPropertyName("conformance_version")] public string ConformanceVersion { get; init; } = "";
    [JsonPropertyName("fixture_id")] public string FixtureId { get; init; } = "";
    [JsonPropertyName("title")] public string Title { get; init; } = "";
}

/// <summary>An entry as it appears in a fixture: the wire form plus the recorded digest.</summary>
public sealed record FixtureEntry
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("ticket_id")] public string? TicketId { get; init; }
    [JsonPropertyName("actor_id")] public string? ActorId { get; init; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; init; }
    [JsonPropertyName("payload")] public JsonElement Payload { get; init; }
    [JsonPropertyName("sha256")] public string? Sha256 { get; init; }
    [JsonPropertyName("watermark")] public long? Watermark { get; init; }
}

/// <summary>A request recorded in a golden fixture.</summary>
public sealed record FixtureRequest
{
    [JsonPropertyName("method")] public string Method { get; init; } = "GET";
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("headers")] public Dictionary<string, string>? Headers { get; init; }
    [JsonPropertyName("body")] public JsonElement? Body { get; init; }
    [JsonPropertyName("scope")] public string? Scope { get; init; }
}

/// <summary>A response recorded in a fixture. The golden cases carry expectations instead.</summary>
public sealed record FixtureResponse
{
    [JsonPropertyName("status")] public int Status { get; init; }
    [JsonPropertyName("headers")] public Dictionary<string, string>? Headers { get; init; }
    [JsonPropertyName("body")] public JsonElement? Body { get; init; }
}

/// <summary>One case of a golden fixture: a request and the expectations for the response.</summary>
public sealed record FixtureCase
{
    [JsonPropertyName("case_id")] public string CaseId { get; init; } = "";
    [JsonPropertyName("case_type")] public string CaseType { get; init; } = "";
    [JsonPropertyName("sequence")] public string? Sequence { get; init; }
    /// <summary>The scope the request is sent with. It selects the actor token of the probe.</summary>
    [JsonPropertyName("scope")] public string? Scope { get; init; }
    /// <summary>A probe the harness sends before the request of the case.</summary>
    [JsonPropertyName("before")] public FixtureRequest? Before { get; init; }
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("notes")] public string[]? Notes { get; init; }
    [JsonPropertyName("request")] public FixtureRequest? Request { get; init; }
    [JsonPropertyName("expect")] public FixtureExpectation? Expect { get; init; }
    [JsonPropertyName("response")] public FixtureResponse? Response { get; init; }
    [JsonPropertyName("resulting_entry")] public FixtureEntry? ResultingEntry { get; init; }
    [JsonPropertyName("endpoint")] public FixtureEndpoint? Endpoint { get; init; }
    [JsonPropertyName("requires")] public string? Requires { get; init; }
}

/// <summary>Endpoint description of a golden fixture.</summary>
public sealed record FixtureEndpoint
{
    [JsonPropertyName("method")] public string Method { get; init; } = "";
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("path_parameters")] public Dictionary<string, string>? PathParameters { get; init; }
    [JsonPropertyName("query_parameters")] public Dictionary<string, string>? QueryParameters { get; init; }
    [JsonPropertyName("request_headers")] public Dictionary<string, string>? RequestHeaders { get; init; }
    [JsonPropertyName("version_header")] public string? VersionHeader { get; init; }
}

/// <summary>The golden fixture files of the set, in the order they run.</summary>
public static class GoldenFixtureFiles
{
    /// <summary>
    /// The files that hold the request and response goldens. Every file owns a repository, so the
    /// state it declares is the whole ledger its cases observe.
    /// </summary>
    public static readonly string[] All =
    [
        "push.golden.json",
        "pull.golden.json",
        "queue.golden.json",
        "dequeue.golden.json",
        "lease.golden.json",
        "front.golden.json",
        "front.levels.golden.json"
    ];
}

/// <summary>The golden fixture file shape (push, pull, queue, dequeue).</summary>
public sealed record GoldenFixture : FixtureEnvelope
{
    [JsonPropertyName("spec_refs")] public string[]? SpecRefs { get; init; }
    /// <summary>The repository the fixture owns. It is a ledger of its own in the tower.</summary>
    [JsonPropertyName("repository")] public string? Repository { get; init; }
    /// <summary>The state the cases rely on. The harness pushes it before the cases run.</summary>
    [JsonPropertyName("setup")] public RuleSetup? Setup { get; init; }
    [JsonPropertyName("endpoint")] public FixtureEndpoint? Endpoint { get; init; }
    [JsonPropertyName("cases")] public List<FixtureCase> Cases { get; init; } = [];
    [JsonPropertyName("rejection_reasons")] public Dictionary<string, string>? RejectionReasons { get; init; }
    [JsonPropertyName("inspection_order")] public string[]? InspectionOrder { get; init; }
}

/// <summary>The canonical entry fixture file shape.</summary>
public sealed record CanonicalFixture : FixtureEnvelope
{
    [JsonPropertyName("spec_refs")] public string[]? SpecRefs { get; init; }
    [JsonPropertyName("canonical_form")] public CanonicalFormDescription? CanonicalForm { get; init; }
    [JsonPropertyName("entry_common_fields")] public Dictionary<string, string>? EntryCommonFields { get; init; }
    [JsonPropertyName("kinds")] public string[]? Kinds { get; init; }
    [JsonPropertyName("cases")] public List<CanonicalCase> Cases { get; init; } = [];
    [JsonPropertyName("ordering_cases")] public List<CanonicalOrderingCase> OrderingCases { get; init; } = [];
}

/// <summary>Description of the canonical form as recorded in the fixture.</summary>
public sealed record CanonicalFormDescription
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("algorithm")] public string Algorithm { get; init; } = "";
    [JsonPropertyName("encoding")] public string Encoding { get; init; } = "";
    [JsonPropertyName("rules")] public string[] Rules { get; init; } = [];
    [JsonPropertyName("preimage_scope")] public string PreimageScope { get; init; } = "";
}

/// <summary>A canonical form sample.</summary>
public sealed record CanonicalCase
{
    [JsonPropertyName("case_id")] public string CaseId { get; init; } = "";
    [JsonPropertyName("case_type")] public string CaseType { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("entry")] public FixtureEntry Entry { get; init; } = new();
    [JsonPropertyName("canonical_payload")] public string CanonicalPayload { get; init; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
}

/// <summary>A canonical form ordering sample.</summary>
public sealed record CanonicalOrderingCase
{
    [JsonPropertyName("case_id")] public string CaseId { get; init; } = "";
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("payload_a")] public JsonElement PayloadA { get; init; }
    [JsonPropertyName("payload_b")] public JsonElement? PayloadB { get; init; }
    [JsonPropertyName("canonical_payload")] public string CanonicalPayload { get; init; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
}

/// <summary>The rule case fixture file shape.</summary>
public sealed record RuleFixture : FixtureEnvelope
{
    [JsonPropertyName("spec_refs")] public string[]? SpecRefs { get; init; }
    [JsonPropertyName("purpose")] public string? Purpose { get; init; }
    /// <summary>The repository the rule cases run against. It is a ledger of its own.</summary>
    [JsonPropertyName("repository")] public string? Repository { get; init; }
    [JsonPropertyName("evaluation_model")] public JsonElement? EvaluationModel { get; init; }
    [JsonPropertyName("domain_tree")] public JsonElement? DomainTree { get; init; }
    [JsonPropertyName("setup")] public RuleSetup? Setup { get; init; }
    [JsonPropertyName("scopes")] public JsonElement? Scopes { get; init; }
    [JsonPropertyName("cases")] public List<RuleCase> Cases { get; init; } = [];
    [JsonPropertyName("domain_frozen_cases")] public List<RuleCase> DomainFrozenCases { get; init; } = [];
    [JsonPropertyName("visibility_order")] public string[]? VisibilityOrder { get; init; }
}

/// <summary>The state the rule cases run against. The harness pushes it before the probes.</summary>
public sealed record RuleSetup
{
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("scope")] public string? Scope { get; init; }
    [JsonPropertyName("method")] public string Method { get; init; } = "POST";
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("body")] public JsonElement? Body { get; init; }
}

/// <summary>A rule case: a probe, a request and the expected decision.</summary>
public sealed record RuleCase
{
    [JsonPropertyName("case_id")] public string CaseId { get; init; } = "";
    [JsonPropertyName("case_type")] public string CaseType { get; init; } = "";
    [JsonPropertyName("note")] public string? Note { get; init; }
    [JsonPropertyName("probe")] public string Probe { get; init; } = "";
    [JsonPropertyName("request")] public RuleRequest? Request { get; init; }
    [JsonPropertyName("expected")] public JsonElement? Expected { get; init; }
}

/// <summary>A rule case request. The rules list is a setup step that precedes the probe.</summary>
public sealed record RuleRequest
{
    [JsonPropertyName("method")] public string Method { get; init; } = "GET";
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("scope")] public string? Scope { get; init; }
    [JsonPropertyName("rules")] public JsonElement? Rules { get; init; }
    [JsonPropertyName("body")] public JsonElement? Body { get; init; }
    [JsonPropertyName("subject")] public RuleSubject? Subject { get; init; }
}

/// <summary>The subject of a visibility evaluation and the context the tower evaluates it with.</summary>
public sealed record RuleSubject
{
    [JsonPropertyName("type")] public string Type { get; init; } = "";
    [JsonPropertyName("value")] public string Value { get; init; } = "";
    [JsonPropertyName("domain_id")] public string? DomainId { get; init; }
    [JsonPropertyName("label")] public string? Label { get; init; }
    [JsonPropertyName("milestone")] public string? Milestone { get; init; }
}
