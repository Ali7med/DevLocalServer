using DevServer.App.Resources;

namespace DevServer.App.Services;

/// <summary>Whether something is wrong now, for the mark beside Problems in the menu.</summary>
/// <remarks>
/// Two things say so: a server that ended by itself or runs without what it needs, which is looked for all the time, and
/// what the last check of everything found. It is no news that goes when it was seen: it goes when it is put right.
/// </remarks>
public sealed class ProblemsWatch : IDisposable
{
    private readonly IServiceHealthWatcher _health;
    private readonly SynchronizationContext? _screen;
    private int _found;

    /// <param name="screen">Where the menu lives. Null does everything at once, which is what a test wants.</param>
    public ProblemsWatch(IServiceHealthWatcher health, SynchronizationContext? screen = null)
    {
        _health = health;
        _screen = screen;
        _health.HealthChanged += OnHealthChanged;
    }

    public event EventHandler? Changed;

    /// <summary>What is wrong, in a sentence for each. Empty while nothing is known to be.</summary>
    public string Text => string.Join(" ", new[]
    {
        _health.Current is { IsHealthy: false } health
            ? Strings.Format(nameof(Strings.Nav_Problems_Server), health.ServiceDisplayName, TrayIconService.Reason(health.Problem))
            : string.Empty,
        _found > 0 ? Strings.Format(nameof(Strings.Nav_Problems_Found), _found) : string.Empty,
    }.Where(sentence => sentence.Length > 0));

    /// <summary>Everything was checked, and this many things were found besides what <see cref="IServiceHealthWatcher"/> sees.</summary>
    public void Checked(int found)
    {
        if (found != _found)
        {
            _found = found;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnHealthChanged(object? sender, ServiceHealthSnapshot snapshot)
    {
        // Told by the watcher's own loop, which is no thread of the window.
        if (_screen is { } screen)
        {
            screen.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
        }
        else
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => _health.HealthChanged -= OnHealthChanged;
}
