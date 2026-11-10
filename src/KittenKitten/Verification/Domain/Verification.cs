using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Verification.Domain;

public enum ClaimKind { FileExists, LineCount, FileHash, SetEquals, CommandRerun }
public enum SetSource { DirectoryEntries, FileLines }

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(FileExistsClaim), "file_exists")]
[JsonDerivedType(typeof(LineCountClaim), "line_count")]
[JsonDerivedType(typeof(FileHashClaim), "file_hash")]
[JsonDerivedType(typeof(SetEqualsClaim), "set_equals")]
[JsonDerivedType(typeof(CommandRerunClaim), "command_rerun")]
public abstract record Claim
{
    [JsonIgnore] public abstract ClaimKind Kind { get; }
}
public sealed record FileExistsClaim(string Path, bool Expected = true) : Claim
{ [JsonIgnore] public override ClaimKind Kind => ClaimKind.FileExists; }
public sealed record LineCountClaim(string Path, long Expected) : Claim
{ [JsonIgnore] public override ClaimKind Kind => ClaimKind.LineCount; }
public sealed record FileHashClaim(string Path, string ExpectedSha256) : Claim
{ [JsonIgnore] public override ClaimKind Kind => ClaimKind.FileHash; }
public sealed record SetEqualsClaim(string Path, SetSource Source, IReadOnlyList<string> Expected) : Claim
{ [JsonIgnore] public override ClaimKind Kind => ClaimKind.SetEquals; }
public sealed record CommandRerunClaim(string CommandRef, int ExpectedExitCode) : Claim
{ [JsonIgnore] public override ClaimKind Kind => ClaimKind.CommandRerun; }

public static class ClaimsJson
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) } };
    public static string Serialize(IReadOnlyList<Claim> claims) => JsonSerializer.Serialize(claims, Options);
    public static IReadOnlyList<Claim> Deserialize(string json)
    {
        var claims = JsonSerializer.Deserialize<Claim[]>(json, Options) ?? throw new JsonException("Claims must be an array.");
        for (var i = 0; i < claims.Length; i++)
        {
            if (claims[i] is null) throw new ArgumentException("Null claims are forbidden.");
            if (claims[i] is SetEqualsClaim set)
            {
                ArgumentNullException.ThrowIfNull(set.Expected);
                if (set.Expected.Any(v => v is null)) throw new ArgumentException("Set entries must be strings.");
                claims[i] = set with { Expected = Array.AsReadOnly(set.Expected.ToArray()) };
            }
        }
        return Array.AsReadOnly(claims);
    }
}

public sealed record Report(Guid ReportId, TicketId TicketId, int Seq, string BodyRef,
    IReadOnlyList<Claim> Claims, ActorId SubmittedBy, DateTimeOffset SubmittedAt);
public sealed record VerificationResult(Guid VerificationId, int ClaimIndex, bool Matches,
    string ActualValue, DateTimeOffset VerifiedAt);
public sealed record ClaimMeasurement(bool Matches, string ActualValue)
{
    public static ClaimMeasurement From(bool matches, object actual) => new(matches, JsonSerializer.Serialize(actual));
}
public interface IClaimVerifier
{
    ClaimKind Kind { get; }
    Task<ClaimMeasurement> Verify(Claim claim, string workspaceRoot, CancellationToken cancellationToken = default);
}
public interface IReportRepository
{
    // Assigns seq atomically within a ticket; saves exactly one result for each claim.
    Report Save(Report report, IReadOnlyList<VerificationResult> results);
    Report? Get(Guid reportId);
    IReadOnlyList<Report> GetByTicket(TicketId ticketId);
    IReadOnlyList<VerificationResult> GetResults(Guid reportId);
}
