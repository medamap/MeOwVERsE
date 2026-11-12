namespace MeOwVERsE.KittenKitten.Doctor.Domain;

public enum DiagnosticSeverity { Warning, Error }
public sealed record Diagnostic(string Code, string Subject, string Message,
    DiagnosticSeverity Severity = DiagnosticSeverity.Error, string? Evidence = null);
public sealed record StalledTicket(string TicketId, string Status, DateTimeOffset UpdatedAt, string Reason);
public interface IDoctorSource
{
    IReadOnlyList<Diagnostic> Diagnose(DateTimeOffset now);
    IReadOnlyList<StalledTicket> ListStalled(DateTimeOffset before);
}
