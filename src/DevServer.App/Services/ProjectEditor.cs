using DevServer.Core.Abstractions;

namespace DevServer.App.Services;

/// <summary>The program a project's code is opened in: the one the user chose, or the first that is installed.</summary>
public sealed class ProjectEditor(IEditors editors, IApplicationSettingsService settings)
{
    /// <summary>What was found when it was last looked for.</summary>
    public IReadOnlyList<Editor> Found { get; private set; } = [];

    /// <summary>Null when there is none here. One that was chosen and removed since gives way to another.</summary>
    public Editor? Current => Found.FirstOrDefault(editor => editor.Id == settings.Current.Editor) ?? Found.FirstOrDefault();

    public async Task LookAsync(CancellationToken cancellationToken = default) =>
        Found = await editors.FindAsync(cancellationToken).ConfigureAwait(true);

    /// <summary>False when there is none, or when it would not start.</summary>
    public bool Open(string folder) => Current is { } editor && editors.Open(editor, folder);
}
