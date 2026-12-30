using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Tower.Domain;

namespace MeOwVERsE.KittenKitten.Tower.Infrastructure;

/// <summary>
/// The transport to a tower over the HTTPS API (spec 3).
/// The client speaks the same protocol against the C# tower and the PHP tower: the paths, the
/// bearer scheme and the envelopes are the ones the basic specification 3.1 and 3.2 fix.
/// </summary>
public interface ITowerTransport
{
    /// <summary>
    /// Pushes the entries of a request and reads the answer of the tower.
    /// </summary>
    /// <param name="connection">The tower and the repository to talk to.</param>
    /// <param name="entries">The entries of the request.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The outcome of every entry, in the order of the request entries.</returns>
    Task<IReadOnlyList<TowerPushOutcome>> PushAsync(TowerConnection connection,
        IReadOnlyList<TowerEntry> entries, CancellationToken cancellationToken = default);

    /// <summary>
    /// Pulls the entries of a repository after the given watermark.
    /// </summary>
    /// <param name="connection">The tower and the repository to talk to.</param>
    /// <param name="since">The watermark the node has applied up to.</param>
    /// <param name="cancellationToken">The token that cancels the call.</param>
    /// <returns>The entries of the answer, in watermark order.</returns>
    Task<IReadOnlyList<TowerEntry>> PullAsync(TowerConnection connection, int since,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The HTTP implementation of the transport to a tower.
/// </summary>
public sealed class HttpTowerTransport(HttpClient client) : ITowerTransport
{
    /// <summary>The protocol version the tower speaks.</summary>
    public const string ProtocolVersion = "v1";

    /// <summary>The name of the response header that carries the protocol version code.</summary>
    public const string VersionHeader = "x-tower-protocol-version";

    /// <summary>
    /// Pushes the entries of a request and reads the answer of the tower.
    /// </summary>
    public async Task<IReadOnlyList<TowerPushOutcome>> PushAsync(TowerConnection connection,
        IReadOnlyList<TowerEntry> entries, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["entries"] = entries.Select(entry => entry.ToWire()).ToArray()
        };
        var response = await SendAsync(connection, HttpMethod.Post, "push", body, cancellationToken)
            .ConfigureAwait(false);
        return ReadResults(response);
    }

    /// <summary>
    /// Pulls the entries of a repository after the given watermark.
    /// </summary>
    public async Task<IReadOnlyList<TowerEntry>> PullAsync(TowerConnection connection, int since,
        CancellationToken cancellationToken = default)
    {
        var path = $"pull?since={since.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        var response = await SendAsync(connection, HttpMethod.Get, path, null, cancellationToken)
            .ConfigureAwait(false);
        using var document = JsonDocument.Parse(response);
        var root = document.RootElement;
        if (!root.TryGetProperty("entries", out var declared) || declared.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The pull answer carries no list of entries.");
        var entries = new List<TowerEntry>();
        foreach (var wire in declared.EnumerateArray()) entries.Add(TowerEntry.FromWire(wire));
        return entries;
    }

    /// <summary>
    /// Sends one request to the tower and returns the body of the answer.
    /// </summary>
    private async Task<string> SendAsync(TowerConnection connection, HttpMethod method, string operation,
        Dictionary<string, object?>? body, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connection.BaseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(connection.Repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(connection.Token);

        var baseUrl = connection.BaseUrl.TrimEnd('/');
        var path = $"{baseUrl}/{connection.Repository}.mewmew/api/{ProtocolVersion}/{operation}";
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.Token);
        request.Headers.Add(VersionHeader, ProtocolVersion);
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var detail = content;
            try
            {
                using var document = JsonDocument.Parse(content);
                if (document.RootElement.TryGetProperty("detail", out var message))
                    detail = message.GetString() ?? content;
            }
            catch (JsonException)
            {
                // A body that is not the error envelope carries no detail to extract.
            }
            throw new InvalidOperationException(
                $"The tower answered {(int)response.StatusCode} {response.StatusCode}: {detail}");
        }
        return content;
    }

    /// <summary>
    /// Reads the per entry results of a push answer.
    /// </summary>
    private static IReadOnlyList<TowerPushOutcome> ReadResults(string content)
    {
        using var document = JsonDocument.Parse(content);
        var root = document.RootElement;
        if (!root.TryGetProperty("results", out var declared) || declared.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The push answer carries no list of results.");
        var outcomes = new List<TowerPushOutcome>();
        foreach (var wire in declared.EnumerateArray())
        {
            outcomes.Add(new TowerPushOutcome(
                Text(wire, "id") ?? string.Empty,
                Text(wire, "status") ?? string.Empty,
                Integer(wire, "watermark"),
                Text(wire, "reason"),
                Text(wire, "detail")));
        }
        return outcomes;
    }

    private static string? Text(JsonElement source, string name)
    {
        if (!source.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static int? Integer(JsonElement source, string name)
    {
        if (!source.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
    }
}
