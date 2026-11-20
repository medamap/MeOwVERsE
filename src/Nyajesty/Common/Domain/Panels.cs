namespace MeOwVERsE.Nyajesty.Common.Domain;

/// <summary>Carries the serialized unified error without exposing backend types to presentation.</summary>
public sealed class PanelOperationException(string message, string errorJson) : Exception(message)
{
    public string ErrorJson { get; } = errorJson;
}

public sealed record PanelSection(string Title, string Content);
public sealed record PanelActor(string Id, string Name);
public sealed record PanelManual(string EventId, string TicketId, string Actor, string Kind);
public sealed record PanelSnapshot(PanelSection[] Sections, PanelActor[] Actors, PanelManual[] ManualOperations);
public interface INyajestyPanelApi
{
    PanelSnapshot Read(string panel);
    Task<string?> ExecuteAsync(string panel, IReadOnlyDictionary<string, string> fields, CancellationToken cancellationToken = default);
}
