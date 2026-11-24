using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Application;

/// <summary>Ends an open manual session when its work is reported. The report transaction enlists this write.</summary>
public sealed class ManualSessionCompletion(ISessionRepository sessions, IExecutionIntentStore intents) : IManualSessionCompletion
{
    public bool CompleteManualSession(TicketId ticketId, Guid reportId, DateTimeOffset now)
    {
        var session = sessions.GetByTicket(ticketId).SingleOrDefault(s => s.EndedAt is null);
        // A process session is never touched by the report path.
        if (session is null || session.CliKind != CliKind.Manual) return false;
        var intent = intents.ForAttempt(session.SessionId);
        sessions.End(session.SessionId, now, exitCode: null, errorKind: null, outcome: "succeeded");
        if (intent is not null)
        {
            var evidence = JsonSerializer.Serialize(new
            {
                Kind = "manual.report_completion",
                ReportId = reportId,
                SessionId = session.SessionId,
                ExternalSessionId = session.ExternalSessionId,
                ExitCode = (int?)null,
                CompletedAt = now
            });
            intents.Change(intent, "finished", now, "manual_report_completion", evidence: evidence, exitObservedAt: now);
        }
        return true;
    }
}
