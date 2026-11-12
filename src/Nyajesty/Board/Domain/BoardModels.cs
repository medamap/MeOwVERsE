namespace MeOwVERsE.Nyajesty.Board.Domain;

public sealed record BoardCard(string Id, string Title, string Status, string? Assignee, string Kind,
    int RejectCount, string[] WaitingFor, bool Stalled = false);
public sealed record BoardFilter(string? Status = null, string? Assignee = null, string? Kind = null, string? Keyword = null)
{
    public bool Matches(BoardCard card) =>
        (string.IsNullOrEmpty(Status) || card.Status == Status) &&
        (string.IsNullOrEmpty(Assignee) || card.Assignee == Assignee) &&
        (string.IsNullOrEmpty(Kind) || card.Kind == Kind) &&
        (string.IsNullOrEmpty(Keyword) || (card.Id + " " + card.Title).Contains(Keyword, StringComparison.OrdinalIgnoreCase));
}
public sealed record ManualOperation(string EventId, string TicketId, string Actor, string Kind);
public sealed record BoardSnapshot(BoardCard[] Cards, ManualOperation[] ManualOperations, string[]? Delegations = null);
public sealed record OperationOption(string Target, bool Enabled, string? Reason);
public sealed record AuthorizationOption(string Id, string Actor, string Reason);
public sealed record DetailSection(string Title, string Content);
public sealed record TicketDetail(BoardCard Card, DetailSection[] Sections, OperationOption[] Transitions,
    AuthorizationOption[] Authorizations, bool CanAccept, bool CanCancel);
public sealed record BossOperation(string Action, string Target, string Reason, string? Authorization = null, string? Session = null);
