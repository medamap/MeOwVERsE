using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class ErrorMapperTests
{
    public static TheoryData<Exception, string, ErrorKind> ExpectedFailures => new()
    {
        { new ArgumentException("invalid"), "cli_failed", ErrorKind.unknown },
        { new ArgumentNullException("input"), "cli_failed", ErrorKind.unknown },
        { new ValidationException("invalid"), "cli_failed", ErrorKind.unknown },
        { new InvalidDataException("invalid data"), "cli_failed", ErrorKind.unknown },
        { new JsonException("invalid JSON"), "cli_failed", ErrorKind.unknown },
        { new FormatException("invalid format"), "cli_failed", ErrorKind.unknown },
        { new OverflowException("invalid range"), "cli_failed", ErrorKind.unknown },
        { new UnauthorizedAccessException("denied"), "auth_required", ErrorKind.auth },
        { new InvalidOperationException("wrong state"), "invalid_status", ErrorKind.unknown },
        { new HandoffNotReadyException("Handoff no_handoff"), "invalid_status", ErrorKind.unknown },
        { new KeyNotFoundException("missing"), "cli_failed", ErrorKind.unknown },
        { new FileNotFoundException("missing"), "cli_failed", ErrorKind.unknown },
        { new DirectoryNotFoundException("missing"), "cli_failed", ErrorKind.unknown }
    };

    [Theory]
    [MemberData(nameof(ExpectedFailures))]
    public void ExpectedFailuresHaveStableCodesAndKeepMessages(Exception exception, string code, ErrorKind kind)
    {
        var mapped = ErrorMapper.FromException(exception);
        Assert.Equal(code, mapped.Code);
        Assert.Equal(kind, mapped.Kind);
        Assert.Equal(exception.Message, mapped.Message);
        Assert.Null(mapped.Details);
        Assert.Equal(mapped, ErrorMapper.FromException(exception));
        var json = JsonSerializer.SerializeToElement(mapped);
        Assert.Equal(new[] { "code", "kind", "message", "details" }, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(kind.ToString(), json.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("details").ValueKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnexpectedFailuresIncludingWrappedOnesDoNotExposeInternals(bool wrapped)
    {
        Exception exception = new Exception("secret database path and credentials");
        if (wrapped) exception = new InvalidOperationException("outer secret", exception);
        var mapped = ErrorMapper.FromException(exception);
        Assert.Equal(new AdapterError("cli_failed", ErrorKind.unknown, ErrorMapper.UnexpectedMessage), mapped);
        Assert.DoesNotContain("secret", JsonSerializer.Serialize(mapped));
    }

    [Fact]
    public void AdapterErrorIsTheSharedDtoAndRetainsStructuredDetails()
    {
        var details = new { status = 429, retry_after = 10 };
        var error = new AdapterError("api_failed", ErrorKind.quota, "API request failed.", details);
        Assert.Same(error, ErrorMapper.FromException(new FrameworkErrorException(error)));
        Assert.Same(details, error.Details);
        var json = JsonSerializer.SerializeToElement(error);
        Assert.Equal(new[] { "code", "kind", "message", "details" }, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(429, json.GetProperty("details").GetProperty("status").GetInt32());
        var roundTrip = JsonSerializer.Deserialize<AdapterError>(json.GetRawText())!;
        Assert.Equal("api_failed", roundTrip.Code);
        Assert.Equal(ErrorKind.quota, roundTrip.Kind);
        Assert.Equal(10, Assert.IsType<JsonElement>(roundTrip.Details).GetProperty("retry_after").GetInt32());
    }
}
