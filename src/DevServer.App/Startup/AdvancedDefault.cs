using DevServer.Core.Abstractions;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.App.Startup;

/// <summary>
/// Decides once whether the pages for advanced users are shown: for whoever has made an environment, or named one, they
/// are where they were. Nobody else has ever needed them, because projects are given theirs (CR-57).
/// </summary>
internal static class AdvancedDefault
{
    public static async Task DecideAsync(
        IApplicationSettingsService settings, IEnvironmentOperations environments, CancellationToken cancellationToken = default)
    {
        if (settings.Current.ShowAdvanced is not null)
        {
            return;
        }

        var hasOwn = (await environments.ListAsync(cancellationToken).ConfigureAwait(false)).Any(environment => !environment.IsAutomatic);
        await settings.UpdateAsync(current => current with { ShowAdvanced = hasOwn }, cancellationToken).ConfigureAwait(false);
    }
}
