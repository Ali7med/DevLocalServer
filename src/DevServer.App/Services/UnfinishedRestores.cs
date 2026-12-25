using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// Says at the start which database was being replaced when DevServer or the computer ended, and offers to put back
/// what was in it.
/// </summary>
public sealed class UnfinishedRestores(
    IDatabaseBackups backups,
    IDatabases databases,
    ISuppliedServiceControl services,
    IDialogService dialogs,
    ILogger<UnfinishedRestores> log)
{
    public async Task OfferAsync()
    {
        try
        {
            foreach (var unfinished in await backups.UnfinishedAsync().ConfigureAwait(true))
            {
                await OfferAsync(unfinished).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            // Nobody waits for this, and the rest of DevServer works without it.
            log.LogError(ex, "The unfinished restores could not be dealt with");
        }
    }

    private async Task OfferAsync(UnfinishedRestore unfinished)
    {
        log.LogWarning("The restore of {Database} on {Package} {Version} did not end", unfinished.Database, unfinished.PackageId.Value, unfinished.Version);

        if (unfinished.Saved is null)
        {
            // There was no such database before, so there is nothing to put back.
            dialogs.ShowError(Strings.UnfinishedRestore_Title, Strings.Format(nameof(Strings.UnfinishedRestore_NothingSaved), unfinished.Database));
            await backups.ForgetAsync(unfinished).ConfigureAwait(true);
            return;
        }

        var answer = dialogs.Choose(new DialogContent(
            Strings.UnfinishedRestore_Title,
            Strings.Format(nameof(Strings.UnfinishedRestore_Message), unfinished.Database),
            Strings.UnfinishedRestore_PutBack,
            Strings.UnfinishedRestore_Leave,
            IsDestructive: false)).Answer;

        if (answer != DialogAnswer.Confirmed)
        {
            // Without an answer, as when the installer closes DevServer meanwhile, the next start asks again.
            if (answer == DialogAnswer.Declined)
            {
                await backups.ForgetAsync(unfinished).ConfigureAwait(true);
            }

            return;
        }

        if (await PutBackAsync(unfinished).ConfigureAwait(true) is { } reason)
        {
            dialogs.ShowError(
                Strings.UnfinishedRestore_Title, Strings.Format(nameof(Strings.UnfinishedRestore_Failed), unfinished.Database, reason));
        }
        else
        {
            dialogs.ShowMessage(
                Strings.UnfinishedRestore_Done_Title, Strings.Format(nameof(Strings.UnfinishedRestore_Done), unfinished.Database));
        }
    }

    /// <returns>Why not, or null when it is done.</returns>
    private async Task<string?> PutBackAsync(UnfinishedRestore unfinished)
    {
        if (await databases.ServerAsync(unfinished.PackageId, unfinished.Version).ConfigureAwait(true) is not { } server)
        {
            return Strings.UnfinishedRestore_NoServer;
        }

        if (server is { IsRunning: false, IsAdded: true })
        {
            return ProblemText.Describe(server.Absence);
        }

        if (!server.IsRunning)
        {
            var started = await services.StartAsync(server.PackageId, server.Version).ConfigureAwait(true);

            if (!started.IsSuccess)
            {
                return OperationText.Describe(started, Strings.Databases_StartFailed);
            }
        }

        var done = await backups.PutBackAsync(server, unfinished).ConfigureAwait(true);

        return done.IsSuccess ? null : OperationText.Describe(done, Strings.Databases_RestoreFailed);
    }
}
