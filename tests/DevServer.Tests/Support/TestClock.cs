using DevServer.Core.Abstractions;

namespace DevServer.Tests.Support;

/// <summary>A clock that does not move, so timestamps in assertions are predictable.</summary>
internal sealed class TestClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
}
