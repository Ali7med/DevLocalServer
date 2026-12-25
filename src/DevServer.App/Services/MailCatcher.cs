using DevServer.Core.Abstractions;

namespace DevServer.App.Services;

/// <summary>Finds the installed program that keeps the mail the projects send.</summary>
/// <remarks>It is told by its declaration: a page of its own, and a port that mail is sent to. No name is known here.</remarks>
public sealed class MailCatcher(IInstalledServices installed, IDeclaredValueSource values, IWebTools tools)
{
    /// <summary>The word a declaration shows such a port under.</summary>
    private const string MailPlace = "mail";

    /// <summary>The newest one that is installed, or null.</summary>
    public async Task<InstalledService?> FindAsync(CancellationToken cancellationToken = default) =>
        (await installed.ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry =>
            tools.IsPage(entry.Record.PackageId) && PortOf(entry) is not null);

    /// <summary>Where mail is sent to, or null for a program that takes none.</summary>
    public string? PortOf(InstalledService entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Subject.ConfigurationValues
            .Where(value => values.Setting(entry.Record.PackageId, value.Key).Place == MailPlace)
            .Select(value => value.Value)
            .FirstOrDefault();
    }
}
