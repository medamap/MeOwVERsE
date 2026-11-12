namespace MeOwVERsE.Nyajesty.Common.Domain;

public sealed record PanelSection(string Title, string Content);
public sealed record PanelActor(string Id, string Name);
public sealed record PanelManual(string EventId, string TicketId, string Actor, string Kind);
public sealed record PanelSnapshot(PanelSection[] Sections, PanelActor[] Actors, PanelManual[] ManualOperations);
public interface INyajestyPanelApi
{
    PanelSnapshot Read(string panel);
    Task<string?> ExecuteAsync(string panel, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken = default);
}
