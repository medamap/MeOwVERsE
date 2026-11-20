using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>Only explicitly registered CLI kinds are executable.</summary>
public sealed class WorkerAdapterResolver(IReadOnlyDictionary<CliKind, IWorkerAdapter> adapters,
    IApiConversationStore? conversationStore = null, string? configurationDirectory = null, IApiErrorClassifier? classifier = null) : IWorkerAdapterResolver
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), IWorkerAdapter> bound = new();

    public IWorkerAdapter? Resolve(ExecutionActor actor)
    {
        if (actor.CliKind != CliKind.OpenAiCompatible || actor.EndpointReference is null || conversationStore is null)
            return actor.CliKind is { } cli ? Resolve(cli) : null;
        try
        {
            var reference = Path.GetFullPath(actor.EndpointReference, configurationDirectory ?? Environment.CurrentDirectory);
            var endpoint = ApiEndpointConfiguration.Load(reference);
            // Include configuration in the cache key; a changed endpoint never inherits an existing binding.
            var identity = reference + System.Text.Json.JsonSerializer.Serialize(endpoint);
            return bound.GetOrAdd((actor.ActorId, identity), _ => new OpenAiCompatibleWorkerAdapter(
                new(actor.ActorId, reference, endpoint), conversationStore, classifier: classifier));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            return new OpenAiCompatibleWorkerAdapter(configurationError: new("api_endpoint_invalid", ErrorKind.unknown,
                "API endpoint configuration is missing or invalid."));
        }
    }

    public IWorkerAdapter? Resolve(CliKind cliKind) => adapters.GetValueOrDefault(cliKind);
}
