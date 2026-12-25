using DevServer.App.Presentation;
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

    /// <summary>What <see cref="Ask"/> returns. Defaults to declining, per C23.</summary>
    public bool ConfirmResult { get; set; }

    /// <summary>What <see cref="PickFolder"/> returns. <see langword="null"/> means the user closed it.</summary>
    public string? PickedFolder { get; set; }

    public void ShowError(string title, string message) => _errors.Add((title, message));

    /// <summary>The questions whose button says what it does, as they were shown.</summary>
    public List<DialogContent> Asked { get; } = [];

    public bool Ask(DialogContent question)
    {
        Asked.Add(question);
        Questions.Add($"{question.Title} {question.Message}");

        return ConfirmResult;
    }

    /// <summary>What was asked, in order.</summary>
    public List<string> Questions { get; } = [];

    public DialogAnswer Choice { get; set; } = DialogAnswer.Declined;

    /// <summary>The last question with two ways to say yes, as it was shown.</summary>
    public (string Title, string Message, string Confirm, string Further) ChosenFurther { get; private set; }

    /// <summary>What can be chosen beside the last question, or empty, and whether a test chooses it.</summary>
    public string Option { get; private set; } = string.Empty;

    public bool ChoosesOption { get; set; }

    /// <summary>What <see cref="PickFile"/> and <see cref="PickNewFile"/> return.</summary>
    public string? PickedFile { get; set; }

    public string? PickFile(string title, string filter) => PickedFile;

    public string? PickNewFile(string title, string filter, string suggestedName, string extension)
    {
        Suggested = suggestedName;

        return PickedFile;
    }

    /// <summary>The name the last new file was offered under.</summary>
    public string? Suggested { get; private set; }

    public List<(string Title, string Message)> Messages { get; } = [];

    public void ShowMessage(string title, string message) => Messages.Add((title, message));

    /// <summary>What <see cref="Choose"/> was asked, with the answers that were offered.</summary>
    public List<(string Message, string Confirm, string? Alternative, string Decline)> Choices { get; } = [];

    /// <summary>What <see cref="Choose"/> returns, asked while its question is on the screen.</summary>
    public Func<DialogAnswer> Chosen { get; set; } = () => DialogAnswer.Declined;

    public DialogReply Choose(DialogContent question)
    {
        if (question.FurtherLabel is { } further)
        {
            ChosenFurther = (question.Title, question.Message, question.ConfirmLabel, further);
            Option = question.OptionLabel ?? string.Empty;

            return new DialogReply(Choice, question.OptionLabel is not null && ChoosesOption);
        }

        Choices.Add((question.Message, question.ConfirmLabel, question.AlternativeLabel, question.DeclineLabel!));

        return new DialogReply(Chosen());
    }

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
        if (MissingFolders.Contains(path))
        {
            return false;
        }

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
