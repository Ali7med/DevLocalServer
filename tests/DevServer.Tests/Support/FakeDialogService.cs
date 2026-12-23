using DevServer.App.Services;

namespace DevServer.Tests.Support;

/// <summary>An <see cref="IDialogService"/> that answers whatever a test arranges.</summary>
/// <remarks>
/// Never shows anything — the view models under test must not depend on a message box or a
/// folder picker actually appearing, which would make the suite unable to run headless.
/// </remarks>
internal sealed class FakeDialogService : IDialogService
{
    private readonly List<(string Title, string Message)> _errors = [];

    public IReadOnlyList<(string Title, string Message)> Errors => _errors;

    /// <summary>What <see cref="Confirm"/> returns. Defaults to declining, per C23.</summary>
    public bool ConfirmResult { get; init; }

    /// <summary>What <see cref="PickFolder"/> returns. <see langword="null"/> means the user closed it.</summary>
    public string? PickedFolder { get; init; }

    public void ShowError(string title, string message) => _errors.Add((title, message));

    public bool Confirm(string title, string message) => ConfirmResult;

    public string? PickFolder(string title, string? initialDirectory = null) => PickedFolder;

    /// <summary>The pages opened in the browser, in order.</summary>
    public List<Uri> OpenedPages { get; } = [];

    public void OpenPage(Uri page) => OpenedPages.Add(page);

    public List<string> OpenedFolders { get; } = [];

    public bool OpensFolders { get; init; } = true;

    public List<string> OpenedFiles { get; } = [];

    public List<string> Copied { get; } = [];

    /// <summary>Every folder exists unless the test names it here.</summary>
    public HashSet<string> MissingFolders { get; } = [];

    public bool FolderExists(string path) => !MissingFolders.Contains(path);

    bool IDialogService.OpenTextFile(string path)
    {
        OpenedFiles.Add(path);

        return true;
    }

    bool IDialogService.Copy(string text)
    {
        Copied.Add(text);

        return true;
    }

    public bool OpenFolder(string path)
    {
        OpenedFolders.Add(path);

        return OpensFolders;
    }
}
