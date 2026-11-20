using System.Text.Json.Serialization;

namespace MeOwVERsE.KittenKitten.Common.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ErrorKind>))]
public enum ErrorKind { auth, quota, context, model_unavailable, network, sandbox, unknown }

/// <summary>Unified error contract for adapters, CLI and MCP. Details retain existing evidence only.</summary>
public sealed record AdapterError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("kind")] ErrorKind Kind,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] object? Details = null);

/// <summary>Carries an existing error across exception-based ports without losing its classification.</summary>
public sealed class FrameworkErrorException(AdapterError error, string? message = null)
    : Exception(message ?? error.Message)
{
    public AdapterError Error { get; } = error;
}

/// <summary>Deterministic mapping shared by every presentation surface.</summary>
public static class ErrorMapper
{
    public const string UnexpectedMessage = "An unexpected error occurred.";

    public static AdapterError UnexpectedError { get; } = new("cli_failed", ErrorKind.unknown, UnexpectedMessage);

    public static AdapterError FromException(Exception exception)
    {
        if (exception is FrameworkErrorException known) return known.Error;
        // A domain wrapper must not turn an unexpected infrastructure failure into a public message.
        if (exception.InnerException is { } inner && FromException(inner) == UnexpectedError)
            return UnexpectedError;
        return exception switch
        {
            UnauthorizedAccessException => new("auth_required", ErrorKind.auth, exception.Message),
            ArgumentException or InvalidDataException or System.ComponentModel.DataAnnotations.ValidationException or
                System.Text.Json.JsonException or FormatException or OverflowException =>
                new("cli_failed", ErrorKind.unknown, exception.Message),
            KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException =>
                new("cli_failed", ErrorKind.unknown, exception.Message),
            InvalidOperationException => new("invalid_status", ErrorKind.unknown, exception.Message),
            _ => UnexpectedError
        };
    }
}
