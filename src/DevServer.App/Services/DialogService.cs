using System.Diagnostics;
using System.IO;
using System.Windows;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Views;
using DevServer.Core.Configuration;
using Microsoft.Win32;

namespace DevServer.App.Services;

/// <summary>The WPF realization of <see cref="IDialogService"/>.</summary>
/// <remarks>
/// <para>
/// Reports and questions are drawn by this application (<see cref="DialogWindow"/>); the
/// folder picker is not, and deliberately. A file dialog is a Windows surface the user
/// already knows how to drive — it has their pinned places, their recent folders, their
/// search — and a hand-drawn imitation would be a worse file browser wearing the right
/// colours. Theming stops where the operating system's own competence begins.
/// </para>
/// </remarks>
internal sealed class DialogService : IDialogService
{
    private readonly ILocalizationService _localization;

    public DialogService(ILocalizationService localization)
    {
        _localization = localization;
    }

    public void ShowError(string title, string message)
    {
        Show(new DialogContent(
            title,
            message,
            Strings.Common_Ok,
            DeclineLabel: null,
            IsDestructive: false));
    }

    public void ShowMessage(string title, string message) => ShowError(title, message);

    public DialogReply Choose(DialogContent question) => Show(question);

    public string? PickFile(string title, string filter) =>
        Pick(new OpenFileDialog { Title = title, Filter = filter });

    public string? PickNewFile(string title, string filter, string suggestedName, string extension)
    {
        // Windows adds an ending by rules of its own, and a name with two of them, such as .sql.gz, would get a third.
        var chosen = Pick(new SaveFileDialog { Title = title, Filter = filter, FileName = suggestedName, AddExtension = false });

        // It asked about replacing the name that was typed, and not about this one.
        return chosen is not null && !Path.HasExtension(chosen) && $"{chosen}.{extension}" is var ended && !File.Exists(ended) ? ended : chosen;
    }

    private static string? Pick(FileDialog dialog) =>
        (ActiveOwner() is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true ? dialog.FileName : null;

    public string? PickFolder(string title, string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        var owner = ActiveOwner();

        var chosen = owner is not null
            ? dialog.ShowDialog(owner)
            : dialog.ShowDialog();

        return chosen == true ? dialog.FolderName : null;
    }

    /// <summary>Shows the dialog modally and returns what the user answered.</summary>
    /// <remarks>
    /// The owner may not exist yet: a failure during startup is reported before any window
    /// is shown, and an ownerless dialog is still better than a silent failure. Without an
    /// owner there is nothing to centre on, so it centres on the screen instead.
    /// </remarks>
    public void OpenPage(Uri page)
    {
        ArgumentNullException.ThrowIfNull(page);

        // The shell would run a file: address, so only a web page reaches it. Unencrypted is for
        // this computer's own sites.
        if (page.Scheme == Uri.UriSchemeHttps ||
            (page.Scheme == Uri.UriSchemeHttp && (page.Host == "localhost" || page.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))))
        {
            Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
    }

    public bool FolderExists(string path) => Directory.Exists(path);

    public bool OpenTextFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        // Notepad by name: a file such as .conf has no program of its own on most computers, and
        // .php could be run by the one it has.
        var editor = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
        editor.ArgumentList.Add(Path.GetFullPath(path));
        Process.Start(editor)?.Dispose();

        return true;
    }

    public bool Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);

            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false;
        }
    }

    public bool OpenFolder(string path)
    {
        // Only a folder: the shell would run a file.
        if (!Directory.Exists(path))
        {
            return false;
        }

        Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) { UseShellExecute = true, Verb = "open" })?.Dispose();

        return true;
    }

    private DialogReply Show(DialogContent content)
    {
        var owner = ActiveOwner();

        var window = new DialogWindow(content)
        {
            // A window does not inherit its owner's flow direction, so an Arabic shell would
            // otherwise raise a left-to-right dialog over a mirrored window. Taken from the
            // active language rather than from the owner, because the one dialog with no
            // owner — a fatal startup failure — still has a language.
            FlowDirection = _localization.TextDirection == TextDirection.RightToLeft
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight,
        };

        if (owner is not null)
        {
            window.Owner = owner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();

        return new DialogReply(window.Answer, window.IsOptionChosen);
    }

    private static Window? ActiveOwner()
    {
        var owner = Application.Current?.MainWindow;
        return owner is not null && owner.IsLoaded ? owner : null;
    }
}
