namespace MeOwVERsE.Common.Domain;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    long UnixTimeSeconds { get; }
}
