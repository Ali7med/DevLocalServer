namespace DevServer.Core.Abstractions;

/// <summary>The programs people write code in that this application knows how to find. Which ones is shipped data.</summary>
public interface IEditorSource
{
    Task<IReadOnlyList<KnownEditor>> ReadAsync(CancellationToken cancellationToken = default);
}

/// <param name="Id">What the user's choice is remembered by.</param>
/// <param name="Program">The file that is started, without a folder.</param>
/// <param name="Places">
/// Where it is installed, as folders that begin with a variable of Windows. A <c>*</c> stands for any part of one name.
/// </param>
public sealed record KnownEditor(string Id, string Name, string Program, IReadOnlyList<string> Places);

/// <summary>The programs of <see cref="IEditorSource"/> that are on this computer.</summary>
public interface IEditors
{
    /// <summary>In the order they are declared. Reads only.</summary>
    Task<IReadOnlyList<Editor>> FindAsync(CancellationToken cancellationToken = default);

    /// <summary>Opens a folder in one of them. False when Windows would not start it, or the folder is gone.</summary>
    bool Open(Editor editor, string folder);
}

/// <param name="Path">The whole path of the program.</param>
public sealed record Editor(string Id, string Name, string Path)
{
    /// <summary>What a list, and a screen reader, says for it.</summary>
    public override string ToString() => Name;
}
