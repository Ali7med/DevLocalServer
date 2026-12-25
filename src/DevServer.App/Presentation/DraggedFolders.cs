using System.IO;
using System.Windows;

namespace DevServer.App.Presentation;

/// <summary>The folders among what is dragged over the window. A file is none, and nothing is done with one.</summary>
/// <remarks>
/// Windows says where the pointer is many times a second, and whether something is a folder takes a moment to find out,
/// seconds on another computer that does not answer. So it is found out once for what is dragged.
/// </remarks>
/// <param name="isFolder">Asks the disk. Another one is for a test.</param>
internal sealed class DraggedFolders(Func<string, bool>? isFolder = null)
{
    private readonly Func<string, bool> _isFolder = isFolder ?? Directory.Exists;
    private string[] _dragged = [];
    private IReadOnlyList<string> _folders = [];

    public IReadOnlyList<string> In(IDataObject data)
    {
        var dragged = data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files ? files : [];

        if (!dragged.SequenceEqual(_dragged, StringComparer.Ordinal))
        {
            (_dragged, _folders) = (dragged, [.. dragged.Where(_isFolder)]);
        }

        return _folders;
    }

    /// <summary>What was dragged is let go of, or carried out of the window. The next time it may be something else.</summary>
    public void Forget() => (_dragged, _folders) = ([], []);
}
