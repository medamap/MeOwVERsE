namespace MeOwVERsE.Conformance.Application;

/// <summary>Outcome of a single comparison.</summary>
public sealed record ComparisonResult(string CaseId, bool Passed, string? Failure, string? Detail)
{
    public static ComparisonResult Pass(string caseId, string? detail = null) => new(caseId, true, null, detail);
    public static ComparisonResult Fail(string caseId, string failure, string? detail = null) => new(caseId, false, failure, detail);
}
