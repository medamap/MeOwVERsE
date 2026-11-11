using System.Text.Json.Serialization;

namespace MeOwVERsE.KittenKitten.Common.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ErrorKind>))]
public enum ErrorKind { auth, quota, context, model_unavailable, network, sandbox, unknown }

public sealed record AdapterError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("kind")] ErrorKind Kind,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] string Details);

