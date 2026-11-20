using System.Text.Json;
using System.Text.Json.Serialization;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;

namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

public static class ApiEndpointConfiguration
{
    public static ApiEndpoint Load(string reference)
    {
        try
        {
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
            options.Converters.Add(new JsonStringEnumConverter<ApiAuthenticationMethod>(allowIntegerValues: false));
            using var document = JsonDocument.Parse(File.ReadAllText(reference));
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.EnumerateObject().Any(p => p.Name.Equals("authentication", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("API endpoint configuration must explicitly select authentication.");
            var endpoint = document.RootElement.Deserialize<ApiEndpoint>(options) ?? throw new InvalidDataException();
            Validate(endpoint);
            return endpoint;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { throw new InvalidDataException("API endpoint configuration is missing or invalid."); }
    }

    public static void Validate(ApiEndpoint endpoint)
    {
        if (endpoint.BaseUri is not { IsAbsoluteUri: true } uri || uri.Scheme is not ("http" or "https") ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !uri.AbsolutePath.EndsWith('/') || !Enum.IsDefined(endpoint.Authentication) ||
            string.IsNullOrWhiteSpace(endpoint.ModelsPath) || endpoint.ModelsPath.StartsWith('/') ||
            endpoint.ModelsPath.Contains('\\') || endpoint.ModelsPath.Contains('?') || endpoint.ModelsPath.Contains('#') ||
            Uri.UnescapeDataString(endpoint.ModelsPath).Replace('\\', '/').Split('/').Any(p => p is "." or "..") ||
            !Uri.TryCreate(endpoint.ModelsPath, UriKind.Relative, out _) ||
            (endpoint.Authentication == ApiAuthenticationMethod.BearerApiKey &&
                (string.IsNullOrWhiteSpace(endpoint.CredentialReference) ||
                !System.Text.RegularExpressions.Regex.IsMatch(endpoint.CredentialReference, "^[A-Za-z_][A-Za-z0-9_]*$"))) ||
            (endpoint.Authentication == ApiAuthenticationMethod.None && endpoint.CredentialReference is not null))
            throw new InvalidDataException("API endpoint configuration is missing or invalid.");
    }
}
