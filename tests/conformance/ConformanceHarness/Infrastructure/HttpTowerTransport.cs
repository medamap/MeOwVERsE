using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MeOwVERsE.Conformance.Domain;

namespace MeOwVERsE.Conformance.Infrastructure;

/// <summary>One HTTP exchange with the tower under test.</summary>
public sealed record HttpExchange(int Status, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>Transports conformance probes to the tower under test.</summary>
public interface ITowerTransport
{
    Task<HttpExchange> SendAsync(FixtureRequest request, string? token, CancellationToken cancellationToken);
}

/// <summary>
/// Sends probes over HTTP to a tower. The same transport serves the C# implementation and the PHP
/// implementation: the conformance suite is defined by the fixtures, not by the implementation.
/// </summary>
public sealed class HttpTowerTransport(HttpClient client, string baseUrl) : ITowerTransport
{
    public async Task<HttpExchange> SendAsync(FixtureRequest request, string? token, CancellationToken cancellationToken)
    {
        var path = request.Path.StartsWith('/') ? request.Path : "/" + request.Path;
        var uri = new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), path.TrimStart('/'));
        using var message = new HttpRequestMessage(new HttpMethod(request.Method.ToUpperInvariant()), uri);

        if (!string.IsNullOrEmpty(token))
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (request.Headers is not null)
        {
            foreach (var header in request.Headers)
            {
                // The fixture may carry a placeholder token. The caller supplies the real one.
                if (header.Key.Equals("authorization", StringComparison.OrdinalIgnoreCase)) continue;
                if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value))
                    message.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }
        if (request.Body is { } body && body.ValueKind != JsonValueKind.Undefined)
        {
            message.Content = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var headers = response.Headers
            .Concat(response.Content.Headers)
            .ToDictionary(
                header => header.Key,
                header => string.Join(",", header.Value.Select(value => value.ToString())),
                StringComparer.OrdinalIgnoreCase);
        return new HttpExchange((int)response.StatusCode, headers, text);
    }
}

/// <summary>
/// A transport that records the probes instead of sending them. It lets the harness be exercised
/// before an implementation exists and makes the expected traffic of every fixture inspectable.
/// </summary>
public sealed class RecordingTransport : ITowerTransport
{
    private readonly List<(FixtureRequest Request, string? Token)> _recorded = [];

    public IReadOnlyList<(FixtureRequest Request, string? Token)> Recorded => _recorded;

    public Task<HttpExchange> SendAsync(FixtureRequest request, string? token, CancellationToken cancellationToken)
    {
        _recorded.Add((request, token));
        return Task.FromResult(new HttpExchange(0, new Dictionary<string, string>(), string.Empty));
    }
}
