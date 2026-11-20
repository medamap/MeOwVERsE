using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Verification.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Verification.Infrastructure;

public sealed class SqliteReportRepository(SqliteTicketingDatabase database) : IReportRepository
{
    public Report Save(Report report, IReadOnlyList<VerificationResult> results) => database.Run(() =>
    {
        if (results.Count != report.Claims.Count || !results.Select(r => r.ClaimIndex).Order().SequenceEqual(Enumerable.Range(0, report.Claims.Count)))
            throw new ArgumentException("Exactly one result per claim is required.");
        using var next = database.Command("SELECT COALESCE(MAX(seq),0)+1 FROM reports WHERE ticket_id=$ticket", ("$ticket", report.TicketId.Value));
        var seq = Convert.ToInt32(next.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        var json = ClaimsJson.Serialize(report.Claims);
        database.Execute("""
            INSERT INTO reports(report_id,ticket_id,seq,body_ref,claims_json,submitted_by,submitted_at)
            VALUES($id,$ticket,$seq,$body,$claims,$actor,$time)
            """, ("$id", report.ReportId.ToString()), ("$ticket", report.TicketId.Value), ("$seq", seq),
            ("$body", report.BodyRef), ("$claims", json), ("$actor", report.SubmittedBy.Value), ("$time", Utc(report.SubmittedAt)));
        foreach (var result in results)
            database.Execute("""
                INSERT INTO verifications(verification_id,report_id,claim_index,result,actual_value,verified_at)
                VALUES($id,$report,$index,$result,$actual,$time)
                """, ("$id", result.VerificationId.ToString()), ("$report", report.ReportId.ToString()),
                ("$index", result.ClaimIndex), ("$result", result.Matches), ("$actual", result.ActualValue), ("$time", Utc(result.VerifiedAt)));
        return report with { Seq = seq, Claims = ClaimsJson.Deserialize(json) };
    });

    public Report? Get(Guid reportId) => database.Run(() => Read("report_id=$id", reportId.ToString()).SingleOrDefault());
    public IReadOnlyList<Report> GetByTicket(TicketId ticketId) => database.Run(() => Read("ticket_id=$id", ticketId.Value));
    private IReadOnlyList<Report> Read(string predicate, string value)
    {
        using var command = database.Command("SELECT report_id,ticket_id,seq,body_ref,claims_json,submitted_by,submitted_at FROM reports WHERE " + predicate + " ORDER BY seq", ("$id", value));
        using var reader = command.ExecuteReader();
        List<Report> reports = [];
        while (reader.Read()) reports.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)), reader.GetInt32(2),
            reader.GetString(3), ClaimsJson.Deserialize(reader.GetString(4)), new(reader.GetString(5)), Time(reader.GetString(6))));
        return reports.AsReadOnly();
    }
    public IReadOnlyList<VerificationResult> GetResults(Guid reportId) => database.Run(() =>
    {
        using var command = database.Command("SELECT verification_id,claim_index,result,actual_value,verified_at FROM verifications WHERE report_id=$id ORDER BY claim_index", ("$id", reportId.ToString()));
        using var reader = command.ExecuteReader();
        List<VerificationResult> results = [];
        while (reader.Read()) results.Add(new(Guid.Parse(reader.GetString(0)), reader.GetInt32(1), reader.GetBoolean(2), reader.GetString(3), Time(reader.GetString(4))));
        return (IReadOnlyList<VerificationResult>)results.AsReadOnly();
    });
}
