using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Time;

/// <summary>The real system clock.</summary>
internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
