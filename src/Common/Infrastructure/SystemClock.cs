using MeOwVERsE.Common.Domain;

namespace MeOwVERsE.Common.Infrastructure;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
}
